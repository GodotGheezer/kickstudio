namespace KickStudio.Core.Sound;

/// <summary>
/// A SID (MOS 6581/8580) emulator for previews in the editors: cycle-stepped oscillators, noise, ring modulation, sync,
/// the ADSR envelope with its rate and exponential counters, and a state-variable filter. It aims to sound right, not
/// to reproduce every analogue quirk of a real chip.
/// </summary>
public sealed class SidChip
{
    private static readonly int[] RatePeriods = [9, 32, 63, 95, 149, 220, 267, 313, 392, 977, 1954, 3126, 3907, 11720, 19532, 31251];

    private readonly Voice[] _voices = [new(), new(), new()];
    private readonly double _cyclesPerSample;
    private readonly int _sampleRate;
    private double _cycleDebt;
    private byte _cutoffLo, _cutoffHi, _resFilt, _modeVol;
    private double _low, _band;

    public SidChip(double clock = SoundTables.PalClock, int sampleRate = 44100)
    {
        Clock = clock;
        _sampleRate = sampleRate;
        _cyclesPerSample = clock / sampleRate;
    }

    public double Clock { get; }

    public void Reset()
    {
        for (var i = 0; i < 3; i++)
        {
            _voices[i] = new Voice();
        }

        _cutoffLo = _cutoffHi = _resFilt = _modeVol = 0;
        _low = _band = 0;
    }

    public void Write(int register, byte value)
    {
        if (register < 21)
        {
            var v = _voices[register / 7];
            switch (register % 7)
            {
                case 0: v.Freq = (v.Freq & 0xff00) | value; break;
                case 1: v.Freq = (v.Freq & 0x00ff) | (value << 8); break;
                case 2: v.Pw = (v.Pw & 0xf00) | value; break;
                case 3: v.Pw = (v.Pw & 0x0ff) | ((value & 0x0f) << 8); break;
                case 4: v.SetControl(value); break;
                case 5: v.Ad = value; break;
                case 6: v.Sr = value; break;
            }

            return;
        }

        switch (register)
        {
            case 0x15: _cutoffLo = (byte)(value & 7); break;
            case 0x16: _cutoffHi = value; break;
            case 0x17: _resFilt = value; break;
            case 0x18: _modeVol = value; break;
        }
    }

    /// <summary>Writes all 25 registers, in the order a player writes a frame (envelope before control).</summary>
    public void WriteAll(byte[] registers)
    {
        for (var v = 0; v < 3; v++)
        {
            var o = v * 7;
            Write(o, registers[o]);
            Write(o + 1, registers[o + 1]);
            Write(o + 2, registers[o + 2]);
            Write(o + 3, registers[o + 3]);
            Write(o + 5, registers[o + 5]);
            Write(o + 6, registers[o + 6]);
            Write(o + 4, registers[o + 4]);
        }

        for (var r = 0x15; r <= 0x18; r++)
        {
            Write(r, registers[r]);
        }
    }

    /// <summary>The envelope level (0-255) of a voice, for meters.</summary>
    public int Envelope(int voice) => _voices[voice].Counter;

    /// <summary>Renders samples (-1 to 1) into the buffer.</summary>
    public void Render(Span<float> output)
    {
        var cutoff = (_cutoffHi << 3) | _cutoffLo;
        // The filter runs twice per sample. A Chamberlin filter blows up when f + damping nears 2, so f is capped below that.
        var q = 0.707 + ((_resFilt >> 4) * 0.12);
        var damping = 1 / q;
        var fc = Math.Min(30 + (cutoff * 5.8), 12000);
        var f = Math.Min(2 * Math.Sin(Math.PI * fc / (2.0 * _sampleRate)), 1.85 - damping);
        var volume = (_modeVol & 15) / 15.0;
        var voice3Off = (_modeVol & 0x80) != 0;
        for (var s = 0; s < output.Length; s++)
        {
            _cycleDebt += _cyclesPerSample;
            var cycles = (int)_cycleDebt;
            _cycleDebt -= cycles;
            double filtered = 0, direct = 0;
            for (var c = 0; c < cycles; c++)
            {
                Clock1(out var o0, out var o1, out var o2);
                if ((_resFilt & 1) != 0) { filtered += o0; } else { direct += o0; }
                if ((_resFilt & 2) != 0) { filtered += o1; } else { direct += o1; }
                if ((_resFilt & 4) != 0) { filtered += o2; } else if (!voice3Off) { direct += o2; }
            }

            if (cycles > 0)
            {
                filtered /= cycles;
                direct /= cycles;
            }

            // Chamberlin state-variable filter, oversampled 2x.
            var high = 0.0;
            for (var pass = 0; pass < 2; pass++)
            {
                high = filtered - _low - (damping * _band);
                _band += f * high;
                _low += f * _band;
            }

            if (!double.IsFinite(_low) || !double.IsFinite(_band))
            {
                _low = _band = 0;
                high = 0;
            }
            double filterOut = 0;
            if ((_modeVol & 0x10) != 0) { filterOut += _low; }
            if ((_modeVol & 0x20) != 0) { filterOut += _band; }
            if ((_modeVol & 0x40) != 0) { filterOut += high; }

            var mix = (direct + filterOut) * volume / (3 * 2048.0 * 255.0) * 1.8;
            output[s] = double.IsFinite(mix) ? (float)Math.Tanh(mix) : 0f; // soft clip: three loud filtered voices can exceed full scale
        }
    }

    private void Clock1(out double o0, out double o1, out double o2)
    {
        var v0 = _voices[0];
        var v1 = _voices[1];
        var v2 = _voices[2];
        var m0 = v0.Step();
        var m1 = v1.Step();
        var m2 = v2.Step();

        // Hard sync: a voice restarts when the voice before it wraps.
        if (m2 && (v0.Control & 2) != 0) { v0.Acc = 0; }
        if (m0 && (v1.Control & 2) != 0) { v1.Acc = 0; }
        if (m1 && (v2.Control & 2) != 0) { v2.Acc = 0; }

        o0 = v0.Output(v2.Acc);
        o1 = v1.Output(v0.Acc);
        o2 = v2.Output(v1.Acc);
    }

    private sealed class Voice
    {
        public int Freq, Pw, Ad, Sr, Control;
        public uint Acc;
        public uint Noise = 0x7ffff8;
        public int Counter;
        private int _state; // 0 attack, 1 decay/sustain, 2 release
        private int _rateCounter, _expCounter;

        public Voice()
        {
            _state = 2;
        }

        public void SetControl(int value)
        {
            var gateWas = Control & 1;
            Control = value;
            if ((value & 1) != 0 && gateWas == 0)
            {
                _state = 0;
            }
            else if ((value & 1) == 0 && gateWas != 0)
            {
                _state = 2;
            }

            if ((value & 8) != 0)
            {
                Acc = 0;
                Noise = 0x7ffff8;
            }
        }

        /// <summary>One cycle. Returns whether the accumulator's top bit rose (for sync).</summary>
        public bool Step()
        {
            var rose = false;
            if ((Control & 8) == 0)
            {
                var before = Acc;
                Acc = (Acc + (uint)Freq) & 0xffffff;
                rose = (before & 0x800000) == 0 && (Acc & 0x800000) != 0;
                if ((before & 0x080000) == 0 && (Acc & 0x080000) != 0)
                {
                    var bit = ((Noise >> 22) ^ (Noise >> 17)) & 1;
                    Noise = ((Noise << 1) | bit) & 0x7fffff;
                }
            }

            StepEnvelope();
            return rose;
        }

        private void StepEnvelope()
        {
            var rate = _state switch { 0 => Ad >> 4, 1 => Ad & 15, _ => Sr & 15 };
            if (++_rateCounter < RatePeriods[rate])
            {
                return;
            }

            _rateCounter = 0;
            if (_state == 0)
            {
                if (++Counter >= 255)
                {
                    Counter = 255;
                    _state = 1;
                }

                return;
            }

            var period = Counter > 93 ? 1 : Counter > 54 ? 2 : Counter > 26 ? 4 : Counter > 14 ? 8 : Counter > 6 ? 16 : 30;
            if (++_expCounter < period)
            {
                return;
            }

            _expCounter = 0;
            if (_state == 1)
            {
                if (Counter > (Sr >> 4) * 0x11)
                {
                    Counter--;
                }
            }
            else if (Counter > 0)
            {
                Counter--;
            }
        }

        public double Output(uint ringSourceAcc)
        {
            var wave = Control & 0xf0;
            if (wave == 0 || Counter == 0)
            {
                return 0;
            }

            var value = 0xfff;
            if ((wave & 0x10) != 0)
            {
                var msb = (Control & 4) != 0 ? (Acc ^ ringSourceAcc) & 0x800000 : Acc & 0x800000;
                value &= (int)(((msb != 0 ? ~Acc : Acc) >> 11) & 0xffe);
            }

            if ((wave & 0x20) != 0)
            {
                value &= (int)(Acc >> 12);
            }

            if ((wave & 0x40) != 0)
            {
                value &= (Control & 8) != 0 || (Acc >> 12) >= Pw ? 0xfff : 0;
            }

            if ((wave & 0x80) != 0)
            {
                var n = Noise;
                value &= (int)((((n >> 20) & 1) << 11) | (((n >> 18) & 1) << 10) | (((n >> 14) & 1) << 9) | (((n >> 11) & 1) << 8)
                    | (((n >> 9) & 1) << 7) | (((n >> 5) & 1) << 6) | (((n >> 2) & 1) << 5) | ((n & 1) << 4));
            }

            return (value - 0x800) * (double)Counter;
        }
    }
}

/// <summary>
/// Plays a <see cref="SoundPlayer"/> through a <see cref="SidChip"/>: the editors call it from the audio thread to fill
/// sample buffers, and from the UI thread to start music or effects. Frames run at 50 Hz (PAL) or 60 Hz (NTSC).
/// </summary>
public sealed class SoundPreview
{
    private readonly object _lock = new();
    private readonly SidChip _chip;
    private readonly int _sampleRate;
    private readonly double _samplesPerFrame;
    private double _frameDebt;
    private SoundPlayer _player;
    private int _subtune = -1;
    private long _musicFrames;
    private const int MaxCatchUpFrames = 60000;

    public SoundPreview(SoundTables tables, bool ntsc = false, int sampleRate = 44100)
    {
        Ntsc = ntsc;
        _sampleRate = sampleRate;
        _chip = new SidChip(ntsc ? SoundTables.NtscClock : SoundTables.PalClock, sampleRate);
        _samplesPerFrame = ntsc ? sampleRate * 17095 / SoundTables.NtscClock : sampleRate * 19656 / SoundTables.PalClock;
        _player = new SoundPlayer(tables, ntsc);
    }

    public bool Ntsc { get; }

    /// <summary>Frames played since the last <see cref="Reload"/>.</summary>
    public long Frame { get; private set; }

    public bool MusicPlaying { get { lock (_lock) { return _player.MusicPlaying; } } }

    public int OrderPosition(int voice) { lock (_lock) { return _player.OrderPosition(voice); } }

    public int Envelope(int voice) { lock (_lock) { return _chip.Envelope(voice); } }

    /// <summary>Swaps in new tables (after an edit). Playback restarts silent.</summary>
    public void Reload(SoundTables tables)
    {
        lock (_lock)
        {
            _player = new SoundPlayer(tables, Ntsc);
            Frame = 0;
        }
    }

    public SoundTables Tables { get { lock (_lock) { return _player.Tables; } } }

    public (int Pattern, int Row) Position(int voice) { lock (_lock) { return _player.Position(voice); } }

    public bool EffectPlaying { get { lock (_lock) { return _player.EffectPlaying; } } }

    /// <summary>Swaps in edited instruments without stopping the music (see <see cref="SoundPlayer.SwapTables"/>).</summary>
    public bool SwapTables(SoundTables tables) { lock (_lock) { return _player.SwapTables(tables); } }

    /// <summary>Plays effect <paramref name="sfx"/> as a held note on a voice until <see cref="Release"/>.</summary>
    public void Jam(int sfx, int note, int voice)
    {
        lock (_lock)
        {
            var t = _player.Tables;
            if (sfx < 0 || sfx >= t.SfxNote.Length)
            {
                return;
            }

            t.SfxNote[sfx] = (byte)Math.Clamp(note, 0, SoundTables.Notes - 1);
            t.SfxVoice[sfx] = (byte)voice;
            t.SfxGate[sfx] = 255;
            t.SfxLength[sfx] = 255;
            t.SfxPriority[sfx] = 255;
            t.SfxCommand[sfx] = 0;
            _player.PlayEffect(sfx);
        }
    }

    public void Release(int voice) { lock (_lock) { _player.ReleaseEffect(voice); } }

    public int OrderEntry(int voice) { lock (_lock) { return _player.OrderEntry(voice); } }

    /// <summary>The subtune last started, while it plays; -1 otherwise.</summary>
    public int Subtune { get { lock (_lock) { return _player.MusicPlaying ? _subtune : -1; } } }

    public void StartMusic(int subtune) { lock (_lock) { _player.StartMusic(subtune); _subtune = subtune; _musicFrames = 0; } }

    /// <summary>Starts a subtune with voice 1 at order step <paramref name="entry"/> (runs silently up to it).</summary>
    public void StartMusicAt(int subtune, int entry)
    {
        lock (_lock)
        {
            _player.StartMusic(subtune);
            _subtune = subtune;
            _musicFrames = 0;
            for (var f = 0; f < MaxCatchUpFrames && entry > 0 && _player.MusicPlaying; f++)
            {
                _player.Play();
                _musicFrames++;
                if (_player.OrderEntry(0) == entry && _player.Position(0).Row == 0)
                {
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Swaps in new tables. Playing music keeps its place: a changed pattern restarts the tune silently and runs it up to
    /// the same frame, so edits are heard on the next pass without a gap.
    /// </summary>
    public void Update(SoundTables tables)
    {
        lock (_lock)
        {
            if (_player.SwapTables(tables))
            {
                return;
            }

            var playing = _player.MusicPlaying;
            var frames = _musicFrames;
            _player = new SoundPlayer(tables, Ntsc);
            if (playing && _subtune >= 0 && _subtune < tables.SubtuneSpeed.Length)
            {
                _player.StartMusic(_subtune);
                _musicFrames = 0;
                for (var f = 0; f < Math.Min(frames, MaxCatchUpFrames); f++)
                {
                    _player.Play();
                    _musicFrames++;
                }
            }
        }
    }

    public void StopMusic() { lock (_lock) { _player.StopMusic(); } }

    public void PlayEffect(int sfx) { lock (_lock) { _player.PlayEffect(sfx); } }

    /// <summary>Starts an effect from the top and holds it until <see cref="ReleaseHeldEffects"/>. Any other held effect is let go.</summary>
    public void HoldEffect(int sfx)
    {
        lock (_lock)
        {
            _player.ReleaseHeldEffects();
            _player.HoldEffect(sfx);
            _player.PlayEffect(sfx);
        }
    }

    public void ReleaseHeldEffects() { lock (_lock) { _player.ReleaseHeldEffects(); } }

    /// <summary>Silences everything at once.</summary>
    public void Silence()
    {
        lock (_lock)
        {
            _player.Init();
            _chip.Reset();
        }
    }

    public void Render(Span<float> output)
    {
        lock (_lock)
        {
            var done = 0;
            while (done < output.Length)
            {
                if (_frameDebt <= 0)
                {
                    _player.Play();
                    _musicFrames++;
                    _chip.WriteAll(_player.Registers);
                    _frameDebt += _samplesPerFrame;
                    Frame++;
                }

                var n = Math.Min(output.Length - done, (int)Math.Ceiling(_frameDebt));
                _chip.Render(output.Slice(done, n));
                done += n;
                _frameDebt -= n;
            }
        }
    }

    /// <summary>Renders a number of frames to 16-bit mono samples, for WAV export and tests.</summary>
    public short[] RenderFrames(int frames)
    {
        var samples = new float[(int)(frames * _samplesPerFrame)];
        Render(samples);
        return samples.Select(s => (short)(s * 32767)).ToArray();
    }

    public int SampleRate => _sampleRate;

    public static byte[] Wav(short[] samples, int sampleRate)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8);
        w.Write(36 + (samples.Length * 2));
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(sampleRate);
        w.Write(sampleRate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(samples.Length * 2);
        foreach (var s in samples)
        {
            w.Write(s);
        }

        w.Flush();
        return ms.ToArray();
    }
}
