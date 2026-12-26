using System.IO;
using System.Media;
using System.Threading;

namespace GuguPet.CursorPet;

// Pure-C# procedural PCM16 WAV cute penguin sound synthesizer (zero external wav files).
internal sealed class BeanSoundEffects : IDisposable
{
    private const int SampleRate = 22050;
    private readonly Dictionary<string, byte[]> _rawClips = new();
    private readonly Dictionary<string, SoundPlayer> _players = new();
    private readonly object _gate = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _worker;

    private bool _exit;
    private bool _disposed;
    private int _pendingOp; // 0=none, 1=play, 2=stop
    private string _pendingName = "";
    private string _previousState = "";
    private double _lastPat = -1;
    private double _lastVoice = -1;

    public int Volume { get; private set; } = 35;

    public BeanSoundEffects()
    {
        BuildRawClips();
        SetVolume(Volume);
        _worker = new Thread(AudioLoop) { IsBackground = true, Name = "GuguPet.BeanAudio" };
        _worker.Start();
    }

    private void BuildRawClips()
    {
        // 1. "guga": playful two-syllable cute penguin chirp ("gu-ga!")
        _rawClips["guga"] = Synthesize(0.32, (t, dur) =>
        {
            double s1 = t < 0.13 ? Env(t, 0.015, 0.13) * Chirp(t, 520, 680, 0.13) : 0;
            double t2 = t - 0.145;
            double s2 = t2 >= 0 && t2 < 0.165 ? Env(t2, 0.012, 0.165) * Chirp(t2, 640, 880, 0.165) : 0;
            return (s1 * 0.72 + s2 * 0.85) * 0.48;
        });

        // 2. "pat": soft plush flipper slap (left click)
        _rawClips["pat"] = Synthesize(0.095, (t, dur) =>
        {
            double e = Math.Exp(-t * 42.0) * Math.Min(1.0, t / 0.004);
            double freq = 260 + 190 * Math.Exp(-t * 35.0);
            return e * (Math.Sin(2 * Math.PI * freq * t) * 0.75 + Math.Sin(4 * Math.PI * freq * t) * 0.25) * 0.55;
        });

        // 3. "tap": slightly brighter right flipper tap (right click)
        _rawClips["tap"] = Synthesize(0.095, (t, dur) =>
        {
            double e = Math.Exp(-t * 44.0) * Math.Min(1.0, t / 0.004);
            double freq = 340 + 230 * Math.Exp(-t * 38.0);
            return e * (Math.Sin(2 * Math.PI * freq * t) * 0.75 + Math.Sin(4 * Math.PI * freq * t) * 0.25) * 0.52;
        });

        // 4. "both": cheerful double-flipper clap (middle click)
        _rawClips["both"] = Synthesize(0.14, (t, dur) =>
        {
            double e1 = Math.Exp(-t * 34.0) * Math.Min(1.0, t / 0.004);
            double t2 = t - 0.032;
            double e2 = t2 > 0 ? Math.Exp(-t2 * 30.0) * Math.Min(1.0, t2 / 0.004) : 0;
            double w1 = Math.Sin(2 * Math.PI * (320 + 180 * Math.Exp(-t * 30)) * t);
            double w2 = t2 > 0 ? Math.Sin(2 * Math.PI * (480 + 200 * Math.Exp(-t2 * 28)) * t2) : 0;
            return (e1 * w1 * 0.55 + e2 * w2 * 0.65) * 0.52;
        });

        // 5. "roll": playful soft upward-downward somersault whoosh
        _rawClips["roll"] = Synthesize(0.24, (t, dur) =>
        {
            double u = t / dur;
            double e = Math.Sin(u * Math.PI);
            double freq = 290 + 260 * Math.Sin(u * Math.PI);
            return e * e * Math.Sin(2 * Math.PI * freq * t) * 0.34;
        });

        // 6. "happy": sweet 3-note cute chime for petting & spin dance
        _rawClips["happy"] = Synthesize(0.30, (t, dur) =>
        {
            double n1 = t < 0.11 ? Env(t, 0.01, 0.11) * Math.Sin(2 * Math.PI * 659.25 * t) : 0;
            double t2 = t - 0.085;
            double n2 = t2 >= 0 && t2 < 0.11 ? Env(t2, 0.01, 0.11) * Math.Sin(2 * Math.PI * 783.99 * t2) : 0;
            double t3 = t - 0.17;
            double n3 = t3 >= 0 && t3 < 0.13 ? Env(t3, 0.01, 0.13) * Math.Sin(2 * Math.PI * 1046.5 * t3) : 0;
            return (n1 + n2 + n3) * 0.34;
        });

        // 7. "dizzy": cute comical descending wobble
        _rawClips["dizzy"] = Synthesize(0.38, (t, dur) =>
        {
            double u = t / dur;
            double e = Env(t, 0.015, dur);
            double wobble = 540 - 260 * u + Math.Sin(t * 48.0) * 55.0;
            return e * Math.Sin(2 * Math.PI * wobble * t) * 0.38;
        });

        // 8. "cookie": cute crisp nibble pop
        _rawClips["cookie"] = Synthesize(0.11, (t, dur) =>
        {
            double e = Math.Exp(-t * 36.0) * Math.Min(1.0, t / 0.005);
            double freq = 420 + 360 * (t / dur);
            return e * Math.Sin(2 * Math.PI * freq * t) * 0.36;
        });
    }

    private static double Env(double t, double attack, double dur)
    {
        if (t < 0 || t >= dur) return 0;
        double a = t < attack ? t / attack : 1.0;
        double r = (dur - t) / Math.Max(0.01, dur - attack);
        return a * Math.Pow(Math.Clamp(r, 0, 1), 1.35);
    }

    private static double Chirp(double t, double f0, double f1, double dur)
    {
        double u = Math.Clamp(t / dur, 0, 1);
        double phase = 2.0 * Math.PI * (f0 * t + 0.5 * (f1 - f0) * t * u);
        return Math.Sin(phase) * 0.78 + Math.Sin(phase * 2.0) * 0.22;
    }

    private static byte[] Synthesize(double seconds, Func<double, double, double> fn)
    {
        int sampleCount = Math.Max(64, (int)(SampleRate * seconds));
        int dataBytes = sampleCount * 2;
        byte[] wav = new byte[44 + dataBytes];

        // RIFF / WAVE PCM16 mono header
        WriteAscii(wav, 0, "RIFF");
        WriteInt32(wav, 4, 36 + dataBytes);
        WriteAscii(wav, 8, "WAVE");
        WriteAscii(wav, 12, "fmt ");
        WriteInt32(wav, 16, 16);
        WriteInt16(wav, 20, 1); // PCM
        WriteInt16(wav, 22, 1); // Mono
        WriteInt32(wav, 24, SampleRate);
        WriteInt32(wav, 28, SampleRate * 2);
        WriteInt16(wav, 32, 2);
        WriteInt16(wav, 34, 16);
        WriteAscii(wav, 36, "data");
        WriteInt32(wav, 40, dataBytes);

        for (int i = 0; i < sampleCount; i++)
        {
            double t = i / (double)SampleRate;
            double v = Math.Clamp(fn(t, seconds), -0.98, 0.98);
            short pcm = (short)Math.Round(v * 32000.0);
            int off = 44 + i * 2;
            wav[off] = (byte)(pcm & 0xff);
            wav[off + 1] = (byte)((pcm >> 8) & 0xff);
        }
        return wav;
    }

    private static void WriteAscii(byte[] b, int off, string s)
    {
        for (int i = 0; i < s.Length; i++) b[off + i] = (byte)s[i];
    }

    private static void WriteInt32(byte[] b, int off, int v)
    {
        b[off] = (byte)(v & 0xff);
        b[off + 1] = (byte)((v >> 8) & 0xff);
        b[off + 2] = (byte)((v >> 16) & 0xff);
        b[off + 3] = (byte)((v >> 24) & 0xff);
    }

    private static void WriteInt16(byte[] b, int off, short v)
    {
        b[off] = (byte)(v & 0xff);
        b[off + 1] = (byte)((v >> 8) & 0xff);
    }

    public void SetVolume(int level)
    {
        level = Math.Clamp(level, 0, 100);
        lock (_gate)
        {
            _pendingOp = 0;
            _pendingName = "";
            foreach (var sp in _players.Values)
            {
                try { sp.Stop(); } catch { }
                var s = sp.Stream;
                sp.Dispose();
                s?.Dispose();
            }
            _players.Clear();
            Volume = level;
            if (level == 0) return;

            foreach (var (name, src) in _rawClips)
            {
                var scaled = (byte[])src.Clone();
                for (int i = 44; i < scaled.Length - 1; i += 2)
                {
                    int sample = BitConverter.ToInt16(scaled, i) * level / 100;
                    scaled[i] = (byte)(sample & 0xff);
                    scaled[i + 1] = (byte)((sample >> 8) & 0xff);
                }
                var player = new SoundPlayer(new MemoryStream(scaled, writable: false));
                player.Load();
                _players[name] = player;
            }
        }
    }

    public void PlayCue(string name)
    {
        if (Volume <= 0 || _disposed) return;
        lock (_gate)
        {
            _pendingOp = 1;
            _pendingName = name;
        }
        _wake.Set();
    }

    public void Step(string state, double now, int hit, bool voice)
    {
        if (state != _previousState)
        {
            switch (state)
            {
                case "dragCookie": PlayCue("cookie"); break;
                case "roll": PlayCue("roll"); break;
                case "pet":
                case "purrSpin": PlayCue("happy"); break;
                case "dizzyFall": PlayCue("dizzy"); break;
                case "call": voice = true; break;
            }
            _previousState = state;
        }

        if (hit > 0 && now - _lastPat > 0.11)
        {
            _lastPat = now;
            PlayCue(hit == 3 ? "both" : hit == 2 ? "tap" : "pat");
        }

        if (voice && now - _lastVoice > 0.45)
        {
            _lastVoice = now;
            PlayCue("guga");
        }
    }

    public void Stop()
    {
        if (_disposed) return;
        lock (_gate)
        {
            _pendingOp = 2;
        }
        _wake.Set();
    }

    private void AudioLoop()
    {
        while (true)
        {
            _wake.WaitOne();
            int op;
            SoundPlayer? sp = null;
            lock (_gate)
            {
                if (_exit) return;
                op = _pendingOp;
                _pendingOp = 0;
                if (op == 1 && !string.IsNullOrEmpty(_pendingName))
                    _players.TryGetValue(_pendingName, out sp);
            }
            try
            {
                if (op == 1 && sp is not null) sp.Play();
                else if (op == 2)
                {
                    lock (_gate)
                    {
                        foreach (var p in _players.Values)
                        {
                            try { p.Stop(); } catch { }
                        }
                    }
                }
            }
            catch (InvalidOperationException) { }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_gate)
        {
            _exit = true;
            _pendingOp = 0;
        }
        _wake.Set();
        _worker.Join(300);
        lock (_gate)
        {
            foreach (var sp in _players.Values)
            {
                try { sp.Stop(); } catch { }
                var s = sp.Stream;
                sp.Dispose();
                s?.Dispose();
            }
            _players.Clear();
        }
        _wake.Dispose();
    }
}
