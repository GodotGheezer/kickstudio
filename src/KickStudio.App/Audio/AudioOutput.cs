using System.Reflection;
using System.Runtime.InteropServices;
using KickStudio.Core.Sound;

namespace KickStudio.App.Audio;

/// <summary>
/// Plays <see cref="SoundPreview"/> through the computer's speakers with SDL2's audio queue. A background thread keeps
/// about 60 ms queued, so edits are heard almost at once. If no audio device opens, it stays silent and says why.
/// </summary>
public sealed class AudioOutput : IDisposable
{
    public const int SampleRate = 44100;
    private const int ChunkSamples = 512;
    private const int TargetQueuedBytes = SampleRate * 2 * 60 / 1000;

    private static AudioOutput? shared;
    private static readonly object SharedLock = new();

    private readonly Thread? _thread;
    private readonly uint _device;
    private volatile bool _stop;
    private volatile SoundPreview? _source;

    static AudioOutput()
    {
        NativeLibrary.SetDllImportResolver(typeof(AudioOutput).Assembly, Resolve);
    }

    private AudioOutput()
    {
        try
        {
            if (Sdl.SDL_InitSubSystem(Sdl.InitAudio) != 0)
            {
                Error = "SDL could not start audio: " + Sdl.Error();
                return;
            }

            var want = new Sdl.AudioSpec { Freq = SampleRate, Format = Sdl.AudioS16, Channels = 1, Samples = ChunkSamples };
            _device = Sdl.SDL_OpenAudioDevice(IntPtr.Zero, 0, ref want, out _, 0);
            if (_device == 0)
            {
                Error = "No audio device: " + Sdl.Error();
                return;
            }

            Sdl.SDL_PauseAudioDevice(_device, 0);
            _thread = new Thread(Pump) { IsBackground = true, Name = "KickStudio audio", Priority = ThreadPriority.AboveNormal };
            _thread.Start();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            Error = "Audio is not available (SDL2 was not found): " + ex.Message;
        }
    }

    /// <summary>Why there is no sound, or null when audio works.</summary>
    public string? Error { get; }

    public bool Available => Error is null;

    /// <summary>The one audio output, opened on first use.</summary>
    public static AudioOutput Shared
    {
        get
        {
            lock (SharedLock)
            {
                return shared ??= new AudioOutput();
            }
        }
    }

    /// <summary>What to play. Null plays silence. Switching sources clears what is queued, so the change is heard at once.</summary>
    public SoundPreview? Source
    {
        get => _source;
        set
        {
            if (!ReferenceEquals(_source, value))
            {
                _source = value;
                if (_device != 0)
                {
                    Sdl.SDL_ClearQueuedAudio(_device);
                }
            }
        }
    }

    private void Pump()
    {
        var samples = new float[ChunkSamples];
        var pcm = new short[ChunkSamples];
        while (!_stop)
        {
            try
            {
                if (Sdl.SDL_GetQueuedAudioSize(_device) >= TargetQueuedBytes)
                {
                    Thread.Sleep(4);
                    continue;
                }

                var source = _source;
                if (source is null)
                {
                    Array.Clear(samples);
                }
                else
                {
                    source.Render(samples);
                }

                for (var i = 0; i < samples.Length; i++)
                {
                    pcm[i] = (short)(samples[i] * 30000);
                }

                unsafe
                {
                    fixed (short* p = pcm)
                    {
                        Sdl.SDL_QueueAudio(_device, (IntPtr)p, (uint)(pcm.Length * 2));
                    }
                }
            }
            catch (Exception ex)
            {
                CrashLog.Write("Audio", ex);
                Thread.Sleep(100);
            }
        }
    }

    public void Dispose()
    {
        _stop = true;
        _thread?.Join(500);
        if (_device != 0)
        {
            Sdl.SDL_CloseAudioDevice(_device);
        }
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (name != Sdl.Library)
        {
            return IntPtr.Zero;
        }

        string[] candidates = OperatingSystem.IsWindows() ? ["SDL2.dll", "SDL2"]
            : OperatingSystem.IsMacOS() ? ["libSDL2-2.0.dylib", "libSDL2.dylib"]
            : ["libSDL2-2.0.so", "libSDL2-2.0.so.0", "libSDL2.so"];
        foreach (var candidate in candidates)
        {
            if (NativeLibrary.TryLoad(candidate, assembly, path, out var handle))
            {
                return handle;
            }
        }

        return IntPtr.Zero;
    }

    private static class Sdl
    {
        public const string Library = "SDL2";
        public const uint InitAudio = 0x10;
        public const ushort AudioS16 = 0x8010;

        [StructLayout(LayoutKind.Sequential)]
        public struct AudioSpec
        {
            public int Freq;
            public ushort Format;
            public byte Channels;
            public byte Silence;
            public ushort Samples;
            public ushort Padding;
            public uint Size;
            public IntPtr Callback;
            public IntPtr UserData;
        }

        [DllImport(Library)]
        public static extern int SDL_InitSubSystem(uint flags);

        [DllImport(Library)]
        public static extern uint SDL_OpenAudioDevice(IntPtr device, int isCapture, ref AudioSpec desired, out AudioSpec obtained, int allowedChanges);

        [DllImport(Library)]
        public static extern void SDL_PauseAudioDevice(uint device, int pause);

        [DllImport(Library)]
        public static extern int SDL_QueueAudio(uint device, IntPtr data, uint length);

        [DllImport(Library)]
        public static extern uint SDL_GetQueuedAudioSize(uint device);

        [DllImport(Library)]
        public static extern void SDL_ClearQueuedAudio(uint device);

        [DllImport(Library)]
        public static extern void SDL_CloseAudioDevice(uint device);

        [DllImport(Library)]
        private static extern IntPtr SDL_GetError();

        public static string Error() => Marshal.PtrToStringUTF8(SDL_GetError()) ?? "unknown error";
    }
}
