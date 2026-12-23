using KickStudio.Core.Assets;

namespace KickStudio.Core.Sound;

/// <summary>
/// The sound player, step for step the same as the exported 6502 player (<see cref="SoundExporter"/>): it reads the same
/// tables, keeps the same state in bytes, and writes the same SID registers each frame. Slots 0-2 play the music on voices
/// 1-3; slots 3-5 play sound effects, which take over their voice while they last.
/// </summary>
public sealed class SoundPlayer
{
    private const int Slots = 6;
    private SoundTables _t;
    private readonly ushort[] _freq;

    // Editor-only bookkeeping (not in the 6502 player): which pattern and row each music voice is on.
    private readonly int[] _patternIndex = [-1, -1, -1], _pendingPattern = [-1, -1, -1], _rowIndex = new int[3], _entryPos = new int[3], _pendingEntryPos = new int[3];
    private int _subtune;

    // Per slot, the same variables as the 6502 player.
    private readonly byte[] _active = new byte[Slots], _ins = new byte[Slots], _note = new byte[Slots], _trans = new byte[Slots], _gate = new byte[Slots];
    private readonly byte[] _wave = new byte[Slots], _cmd = new byte[Slots], _param = new byte[Slots], _vibDelay = new byte[Slots], _vibCount = new byte[Slots];
    private readonly byte[] _vibDir = new byte[Slots], _pwSpeed = new byte[Slots], _trig = new byte[Slots], _rowWait = new byte[Slots], _ordPos = new byte[Slots];
    private readonly byte[] _filt = new byte[Slots], _gateTimer = new byte[Slots], _lengthTimer = new byte[Slots], _prio = new byte[Slots];
    private readonly byte[] _ctrl = new byte[Slots], _ad = new byte[Slots], _sr = new byte[Slots];
    private readonly ushort[] _slide = new ushort[Slots], _vib = new ushort[Slots], _pw = new ushort[Slots], _outFreq = new ushort[Slots];
    private readonly int[] _patPtr = new int[Slots], _ordBase = new int[Slots];
    private readonly byte[] _pending = new byte[3], _gateOff = new byte[3], _wait = new byte[Slots];

    // Per voice: the effect sfx_hold asked for, the held one that is playing, and the last one started (all number + 1).
    private readonly byte[] _hold = new byte[3], _held = new byte[3], _current = new byte[3];

    private byte _playing, _tick, _speed, _volume, _cutoff, _cutoffSpeed, _filterMode, _resonance;
    private int _freqOffset;
    private readonly bool _keepTempo;
    private int _skip;

    public SoundPlayer(SoundTables tables, bool ntsc = false)
    {
        _t = tables;
        var useNtsc = tables.Timing == VideoTiming.Ntsc || (tables.Timing == VideoTiming.Auto && ntsc);
        _freq = useNtsc ? SoundTables.NtscFrequencies : SoundTables.PalFrequencies;
        _keepTempo = useNtsc && tables.KeepPalTempo;
        Init();
    }

    /// <summary>The 25 SID registers ($d400-$d418) as the last <see cref="Play"/> left them.</summary>
    public byte[] Registers { get; } = new byte[25];

    public bool MusicPlaying => _playing != 0;

    /// <summary>Whether a sound effect is still running on any voice.</summary>
    public bool EffectPlaying => _active[3] != 0 || _active[4] != 0 || _active[5] != 0;

    /// <summary>The order step each music voice is on (for following playback in the tracker).</summary>
    public int OrderPosition(int voice) => _ordPos[voice];

    /// <summary>The pattern a music voice is playing (-1 when stopped), and the row it last played.</summary>
    public (int Pattern, int Row) Position(int voice) => _active[voice] != 0 && _playing != 0 ? (_patternIndex[voice], _rowIndex[voice] - 1) : (-1, -1);

    public SoundTables Tables => _t;

    /// <summary>The order step (index into the voice's order list) a music voice is playing, or -1.</summary>
    public int OrderEntry(int voice)
    {
        if (_active[voice] == 0 || _playing == 0 || _patternIndex[voice] < 0)
        {
            return -1;
        }

        var offsets = _t.OrderEntryOffsets[(_subtune * 3) + voice];
        var entry = -1;
        for (var i = 0; i < offsets.Length && offsets[i] <= _entryPos[voice]; i++)
        {
            entry = i;
        }

        return entry;
    }

    /// <summary>
    /// Swaps in tables whose patterns and order lists are unchanged (an instrument or effect edit), keeping playback going.
    /// Returns false, changing nothing, when the music data differs.
    /// </summary>
    public bool SwapTables(SoundTables tables)
    {
        if (!tables.Data.AsSpan().SequenceEqual(_t.Data) || !tables.PatternOffsets.AsSpan().SequenceEqual(_t.PatternOffsets)
            || !tables.OrderOffsets.AsSpan().SequenceEqual(_t.OrderOffsets) || tables.InstrumentCount != _t.InstrumentCount
            || tables.KeepPalTempo != _t.KeepPalTempo)
        {
            return false;
        }

        _t = tables;
        for (var x = 0; x < Slots; x++)
        {
            if (_wave[x] >= tables.WtWave.Length)
            {
                _wave[x] = tables.WaveStart[_ins[x]];
            }
        }

        return true;
    }

    /// <summary>Editor jamming: lets a held effect go (gate off) and ends it a little later.</summary>
    public void ReleaseEffect(int voice)
    {
        var x = voice + 3;
        if (_active[x] != 0)
        {
            _gate[x] = 0;
            _gateTimer[x] = 0;
            _lengthTimer[x] = Math.Min(_lengthTimer[x], (byte)60);
        }
    }

    /// <summary>sound_init: silence everything.</summary>
    public void Init()
    {
        Array.Clear(_active); Array.Clear(_ins); Array.Clear(_note); Array.Clear(_trans); Array.Clear(_gate); Array.Clear(_wave); Array.Clear(_cmd);
        Array.Clear(_param); Array.Clear(_vibDelay); Array.Clear(_vibCount); Array.Clear(_vibDir); Array.Clear(_pwSpeed); Array.Clear(_trig);
        Array.Clear(_rowWait); Array.Clear(_ordPos); Array.Clear(_filt); Array.Clear(_gateTimer); Array.Clear(_lengthTimer); Array.Clear(_prio);
        Array.Clear(_ctrl); Array.Clear(_ad); Array.Clear(_sr); Array.Clear(_slide); Array.Clear(_vib); Array.Clear(_pw); Array.Clear(_outFreq);
        Array.Clear(_patPtr); Array.Clear(_ordBase); Array.Clear(_pending); Array.Clear(_gateOff); Array.Clear(_wait); Array.Clear(_hold); Array.Clear(_held); Array.Clear(_current); Array.Clear(Registers);
        _playing = _tick = _speed = _cutoff = _cutoffSpeed = _filterMode = _resonance = 0;
        _volume = 15;
        _freqOffset = 0;
        _skip = 0;
    }

    /// <summary>music_start: start a subtune from the top. Sound effects keep playing.</summary>
    public void StartMusic(int subtune)
    {
        if (subtune < 0 || subtune >= _t.SubtuneSpeed.Length)
        {
            return;
        }

        for (var x = 0; x < 3; x++)
        {
            ClearSlot(x);
        }

        _subtune = subtune;
        Array.Fill(_pendingPattern, -1);
        Array.Fill(_patternIndex, -1);
        _speed = _t.SubtuneSpeed[subtune];
        _tick = (byte)(_speed - 1);
        for (var x = 0; x < 3; x++)
        {
            _ordBase[x] = _t.OrderOffsets[(subtune * 3) + x];
            _active[x] = 1;
            NextPattern(x);
        }

        _playing = 1;
    }

    /// <summary>music_stop: gate the music's notes off with the shortest release.</summary>
    public void StopMusic()
    {
        _playing = 0;
        for (var x = 0; x < 3; x++)
        {
            _gate[x] = 0;
            _ctrl[x] &= 0xfe;
            _sr[x] = 0;
        }
    }

    /// <summary>sfx_play: queue a sound effect. The next frame gates its voice off, and the one after starts it.</summary>
    public void PlayEffect(int sfx)
    {
        if (sfx >= 0 && sfx < _t.SfxVoice.Length)
        {
            _pending[_t.SfxVoice[sfx]] = (byte)(sfx + 1);
        }
    }

    /// <summary>sfx_hold: keep an effect sounding until <see cref="ReleaseHeldEffect"/>, and bring it back after another one has used its voice.</summary>
    public void HoldEffect(int sfx)
    {
        if (sfx >= 0 && sfx < _t.SfxVoice.Length && _hold[_t.SfxVoice[sfx]] != sfx + 1)
        {
            SetHold(_t.SfxVoice[sfx], (byte)(sfx + 1));
        }
    }

    /// <summary>sfx_release: let a held effect go. It plays its release and ends.</summary>
    public void ReleaseHeldEffect(int sfx)
    {
        if (sfx >= 0 && sfx < _t.SfxVoice.Length && _hold[_t.SfxVoice[sfx]] == sfx + 1)
        {
            SetHold(_t.SfxVoice[sfx], 0);
        }
    }

    /// <summary>Editor only: lets every held effect go, even one whose voice was edited while it sounded.</summary>
    public void ReleaseHeldEffects()
    {
        for (var v = 0; v < 3; v++)
        {
            SetHold(v, 0);
        }
    }

    private void SetHold(int voice, byte value)
    {
        // The old one is dropped if it was still waiting to start.
        if (_hold[voice] == _pending[voice])
        {
            _pending[voice] = _gateOff[voice] = 0;
        }

        _hold[voice] = value;
    }

    /// <summary>
    /// The effect to hold isn't the one being held: lets the old one go, then starts the new one if its voice is free or has
    /// a lower priority effect. Otherwise it tries again next frame.
    /// </summary>
    private void HoldStep(int x)
    {
        var v = x - 3;
        if (_held[v] != 0)
        {
            var old = _held[v] - 1;
            _held[v] = _gate[x] = _gateTimer[x] = 0;
            _lengthTimer[x] = (byte)Math.Max(1, _t.SfxLength[old] - _t.SfxGate[old]);
            if (_pending[v] == 0)
            {
                _pending[v] = _hold[v];
            }
        }
        else if (_pending[v] == 0)
        {
            if (_active[x] != 0 && _current[v] == _hold[v])
            {
                // Still fading out: open the gate again, so the attack carries on from the level it has reached.
                _held[v] = _hold[v];
                _gate[x] = 1;
            }
            else if (_active[x] == 0 || _prio[x] < _t.SfxPriority[_hold[v] - 1])
            {
                _pending[v] = _hold[v];
            }
        }
    }

    /// <summary>sound_play: one frame (call 50 times a second on PAL, 60 on NTSC).</summary>
    public void Play()
    {
        // NTSC with Keep PAL tempo: every sixth frame does nothing.
        if (_keepTempo && --_skip < 0)
        {
            _skip = 5;
            return;
        }

        // Filter sweep.
        if (_cutoffSpeed != 0)
        {
            var sum = _cutoff + _cutoffSpeed;
            if (_cutoffSpeed < 0x80)
            {
                _cutoff = sum > 255 ? (byte)255 : (byte)sum;
            }
            else
            {
                _cutoff = sum > 255 ? (byte)sum : (byte)0;
            }
        }

        if (_playing != 0)
        {
            _tick++;
            if (_tick >= _speed)
            {
                _tick = 0;
                for (var x = 2; x >= 0; x--)
                {
                    if (_active[x] != 0)
                    {
                        Row(x);
                    }
                }
            }
            else if ((byte)(_tick + 1) == _speed)
            {
                for (var x = 2; x >= 0; x--)
                {
                    if (_active[x] != 0 && _rowWait[x] == 0)
                    {
                        HardRestartCheck(x);
                    }
                }
            }
        }

        for (var x = 5; x >= 3; x--)
        {
            if (_hold[x - 3] != _held[x - 3])
            {
                HoldStep(x);
            }

            var p = _pending[x - 3];
            if (p == 0)
            {
                continue;
            }

            var y = p - 1;
            if (_active[x] != 0 && _t.SfxPriority[y] < _prio[x])
            {
                _pending[x - 3] = _gateOff[x - 3] = 0;
                continue;
            }

            // A taken voice gets one frame of gate off (and a zero envelope) before the effect starts.
            if (_gateOff[x - 3] == 0)
            {
                _gateOff[x - 3] = 1;
                continue;
            }

            _pending[x - 3] = _gateOff[x - 3] = 0;
            _ins[x] = _t.SfxInstrument[y];
            _note[x] = _t.SfxNote[y];
            _cmd[x] = _t.SfxCommand[y];
            _param[x] = _t.SfxParam[y];
            _gateTimer[x] = _t.SfxGate[y];
            _lengthTimer[x] = _t.SfxLength[y];
            _prio[x] = _t.SfxPriority[y];
            _active[x] = 1;
            _current[x - 3] = p;
            _held[x - 3] = _hold[x - 3] == p ? p : (byte)0;
            Trigger(x);
        }

        for (var x = 5; x >= 0; x--)
        {
            if (x < 3 ? _playing != 0 : _active[x] != 0)
            {
                Slot(x);
            }
        }

        for (var x = 5; x >= 3; x--)
        {
            if (_active[x] == 0 || _held[x - 3] != 0)
            {
                continue;
            }

            if (_gateTimer[x] != 0 && --_gateTimer[x] == 0)
            {
                _gate[x] = 0;
            }

            if (--_lengthTimer[x] == 0)
            {
                _active[x] = 0;
            }
        }

        byte route = 0;
        for (var v = 2; v >= 0; v--)
        {
            var x = _active[v + 3] != 0 ? v + 3 : v;
            var o = v * 7;
            Registers[o] = (byte)_outFreq[x];
            Registers[o + 1] = (byte)(_outFreq[x] >> 8);
            Registers[o + 2] = (byte)_pw[x];
            Registers[o + 3] = (byte)(_pw[x] >> 8);
            var gateOff = _gateOff[v] != 0 || (x == v && _wait[v] != 0);
            if (x != v)
            {
                _wait[v] = 1;   // the music stays silent here until its next note
            }

            Registers[o + 5] = gateOff ? (byte)0 : _ad[x];
            Registers[o + 6] = gateOff ? (byte)0 : _sr[x];
            Registers[o + 4] = gateOff ? (byte)(_ctrl[x] & 0xfe) : _ctrl[x];
            if (_filt[x] != 0)
            {
                route |= (byte)(1 << v);
            }
        }

        Registers[0x15] = 0;
        Registers[0x16] = _cutoff;
        Registers[0x17] = (byte)(route | _resonance);
        Registers[0x18] = (byte)(_filterMode | _volume);
    }

    private void ClearSlot(int x)
    {
        _active[x] = _ins[x] = _note[x] = _trans[x] = _gate[x] = _wave[x] = _cmd[x] = _param[x] = 0;
        _vibDelay[x] = _vibCount[x] = _vibDir[x] = _pwSpeed[x] = _trig[x] = _rowWait[x] = _ordPos[x] = 0;
        _filt[x] = _gateTimer[x] = _lengthTimer[x] = _prio[x] = _ctrl[x] = _ad[x] = _sr[x] = 0;
        _slide[x] = _vib[x] = _pw[x] = _outFreq[x] = 0;
        _patPtr[x] = _ordBase[x] = 0;
    }

    private void NextPattern(int x)
    {
        while (true)
        {
            var b = _t.Data[_ordBase[x] + _ordPos[x]];
            if (b == SoundTables.OrderStop)
            {
                _active[x] = 0;
                _gate[x] = 0;
                return;
            }

            if (b == SoundTables.OrderLoop)
            {
                _ordPos[x] = _t.Data[_ordBase[x] + _ordPos[x] + 1];
                continue;
            }

            _ordPos[x]++;
            if (b >= 0x80)
            {
                _trans[x] = (byte)(b - SoundTables.TransposeBase);
                continue;
            }

            _patPtr[x] = _t.PatternOffsets[b];
            _pendingPattern[x] = b;
            _pendingEntryPos[x] = _ordPos[x] - 1;
            return;
        }
    }

    private void Row(int x)
    {
        // The order list is read as soon as a pattern's last byte is, which can be a run of empty rows still to play,
        // so the new pattern only shows once that run is over.
        if (_pendingPattern[x] >= 0 && _rowWait[x] == 0)
        {
            _patternIndex[x] = _pendingPattern[x];
            _entryPos[x] = _pendingEntryPos[x];
            _pendingPattern[x] = -1;
            _rowIndex[x] = 0;
        }

        _rowIndex[x]++;
        if (_rowWait[x] != 0)
        {
            _rowWait[x]--;
            return;
        }

        var ptr = _patPtr[x];
        var y = 0;
        var rowCommand = false;
        while (true)
        {
            var b = _t.Data[ptr + y++];
            if (b < 0x60)
            {
                var n = (byte)(b + _trans[x]);
                if (n >= SoundTables.Notes)
                {
                    n = SoundTables.Notes - 1;
                }

                if (!rowCommand)
                {
                    _cmd[x] = 0;
                }

                if (_cmd[x] == 3)
                {
                    // Re-base the slide on the new note, so the pitch carries on from where it is and slides to the new note.
                    var from = _freq[(byte)(_note[x] + _freqOffset)];
                    _slide[x] = (ushort)(from + _slide[x]);
                    _note[x] = n;
                    _slide[x] = (ushort)(_slide[x] - _freq[(byte)(n + _freqOffset)]);
                }
                else
                {
                    _note[x] = n;
                    Trigger(x);
                }

                break;
            }

            if (b == SoundTables.EmptyRow)
            {
                break;
            }

            if (b == SoundTables.NoteOffRow)
            {
                _gate[x] = 0;
                break;
            }

            if (b < SoundTables.InstrumentBase)
            {
                _rowWait[x] = (byte)(b & 0x3f);
                break;
            }

            if (b < SoundTables.CommandBase)
            {
                _ins[x] = (byte)(b - SoundTables.InstrumentBase);
                continue;
            }

            _cmd[x] = (byte)(b & 0x0f);
            _param[x] = _t.Data[ptr + y++];
            rowCommand = true;
        }

        if (rowCommand)
        {
            var immediate = true;
            switch (_cmd[x])
            {
                case 0xa: _ad[x] = _param[x]; break;
                case 0xb: _sr[x] = _param[x]; break;
                case 0xc: _volume = (byte)(_param[x] & 0x0f); break;
                case SoundTables.SpeedCode: _speed = _param[x] == 0 ? (byte)1 : _param[x]; break;
                default: immediate = false; break;
            }

            if (immediate)
            {
                _cmd[x] = 0;
            }
        }

        _patPtr[x] = ptr + y;
        if (_t.Data[ptr + y] == SoundTables.PatternEnd)
        {
            NextPattern(x);
        }
    }

    /// <summary>On the frame before a row, a voice whose next row starts a note gets its gate and envelope cleared.</summary>
    private void HardRestartCheck(int x)
    {
        var ptr = _patPtr[x];
        var y = 0;
        while (true)
        {
            var b = _t.Data[ptr + y++];
            if (b < 0x60)
            {
                _gate[x] = 0;
                _ad[x] = 0;
                _sr[x] = 0;
                return;
            }

            if (b < SoundTables.InstrumentBase)
            {
                return;
            }

            if (b < SoundTables.CommandBase)
            {
                continue;
            }

            if (b == SoundTables.CommandBase + 3)
            {
                return;
            }

            y++;
        }
    }

    private void Trigger(int x)
    {
        _trig[x] = 1;
        _wait[x] = 0;
        _slide[x] = 0;
        _vib[x] = 0;
        _vibDir[x] = 0;
        _gate[x] = 1;
        var y = _ins[x];
        _ad[x] = _t.Ad[y];
        _sr[x] = _t.Sr[y];
        _wave[x] = _t.WaveStart[y];
        _pw[x] = (ushort)(_t.PwLo[y] | (_t.PwHi[y] << 8));
        _pwSpeed[x] = _t.PwSpeed[y];
        _vibDelay[x] = _t.VibDelay[y];
        _vibCount[x] = (byte)(_t.VibSpeed[y] >> 1);
        if (_vibCount[x] == 0)
        {
            _vibCount[x] = 1;
        }

        if (_t.Filter[y] != 0)
        {
            _filterMode = _t.Filter[y];
            _resonance = _t.Resonance[y];
            _cutoff = _t.Cutoff[y];
            _cutoffSpeed = _t.CutoffSpeed[y];
            _filt[x] = 1;
        }
        else
        {
            _filt[x] = 0;
        }
    }

    private void Slot(int x)
    {
        var y = _ins[x];
        if (_trig[x] != 0)
        {
            _trig[x] = 0;
        }
        else
        {
            if (_t.VibDepth[y] != 0)
            {
                if (_vibDelay[x] != 0)
                {
                    _vibDelay[x]--;
                }
                else
                {
                    _vib[x] = (ushort)(_vibDir[x] == 0 ? _vib[x] + _t.VibDepth[y] : _vib[x] - _t.VibDepth[y]);
                    if (--_vibCount[x] == 0)
                    {
                        _vibCount[x] = _t.VibSpeed[y] == 0 ? (byte)1 : _t.VibSpeed[y];
                        _vibDir[x] ^= 1;
                    }
                }
            }

            switch (_cmd[x])
            {
                case 1:
                    _slide[x] = (ushort)(_slide[x] + _param[x]);
                    break;
                case 2:
                    _slide[x] = (ushort)(_slide[x] - _param[x]);
                    break;
                case 3:
                    if (_slide[x] < 0x8000)
                    {
                        if (_slide[x] != 0)
                        {
                            _slide[x] = (ushort)(_slide[x] - _param[x]);
                            if (_slide[x] >= 0x8000)
                            {
                                _slide[x] = 0;
                            }
                        }
                    }
                    else
                    {
                        _slide[x] = (ushort)(_slide[x] + _param[x]);
                        if (_slide[x] < 0x8000)
                        {
                            _slide[x] = 0;
                        }
                    }

                    break;
            }

            var speed = _pwSpeed[x];
            if (speed != 0)
            {
                _pw[x] = (ushort)(_pw[x] + (sbyte)speed);
                var bounce = false;
                if (speed < 0x80)
                {
                    var max = (ushort)(_t.PwMaxLo[y] | (_t.PwMaxHi[y] << 8));
                    if (_pw[x] >= max)
                    {
                        _pw[x] = max;
                        bounce = true;
                    }
                }
                else
                {
                    var min = (ushort)(_t.PwMinLo[y] | (_t.PwMinHi[y] << 8));
                    if (min >= _pw[x])
                    {
                        _pw[x] = min;
                        bounce = true;
                    }
                }

                if (bounce)
                {
                    _pwSpeed[x] = (byte)(-speed);
                }
            }
        }

        // Wave program step.
        var w = _wave[x];
        _ctrl[x] = (byte)((_t.WtWave[w] & 0xfe) | _gate[x]);
        _wave[x] = _t.WtNext[w];
        var n = _t.WtNote[w];
        n = (n & 0x80) != 0 ? (byte)(n & 0x7f) : (byte)(n + _note[x] - 0x40);
        if (n >= SoundTables.Notes)
        {
            n = SoundTables.Notes - 1;
        }

        _outFreq[x] = (ushort)(_freq[n] + _slide[x] + _vib[x]);
    }
}
