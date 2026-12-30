using System.IO;
using System.Media;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using GuguPet.CursorPet;

namespace GuguPet;

public enum SoundCategory
{
    Interaction,
    AiAlerts,
    RestMusic
}

public sealed record SoundEventSpec(
    string Key,
    SoundCategory Category,
    int Priority,
    double CooldownSeconds,
    double TriggerProbability,
    bool MuteDuringSystemMusic = false);

public sealed record SoundPackSummary(
    string PackName,
    string Version,
    int BuiltInClipCount,
    int CustomClipCount,
    int TotalClipCount,
    int CoveredEventCount);

/// <summary>
/// Dual-mode desktop-pet sound engine:
///   1. Default mode (VoicePackEnabled = false): classic lightweight pure-C# procedural
///      synth effects (BeanSoundEffects) for all interactions and alerts.
///   2. Opt-in Voice Pack mode (VoicePackEnabled = true): hybrid mode — plays the curated
///      WAV voice clips in Assets/sounds/ + %LocalAppData%\GuguPet\sounds\ (task_complete,
///      roll, dizzy, pomodoro_done, sleep_snore) with per-event Fisher-Yates shuffle-bag
///      rotation (zero omissions), while automatically keeping lightweight procedural tactile
///      SFX for clicks, drags, drops, cookies, petting, poking, jumping, waving, etc.
///      Procedural SFX never interrupt an active voice-pack vocalization.
/// </summary>
public sealed class GuguSoundService : IDisposable
{
    private static readonly string[] PreviewEventOrder =
    {
        "task_complete",
        "roll",
        "dizzy",
        "pomodoro_done",
        "sleep_snore"
    };

    private static readonly Regex FileNamePattern = new(
        @"^(?<event>[a-z0-9_]+?)(?:_(?<idx>\d+))?\.wav$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Dictionary<string, SoundEventSpec> EventSpecs =
        new SoundEventSpec[]
        {
            // Interaction (P1 voice / P2 tactile / P3 clicks) — deterministic trigger
            new("dizzy", SoundCategory.Interaction, 1, 1.15, 1.0),
            new("roll", SoundCategory.Interaction, 1, 0.55, 1.0),
            new("guga_call", SoundCategory.Interaction, 2, 0.50, 1.0),
            new("head_pat", SoundCategory.Interaction, 2, 0.55, 1.0),
            new("belly_poke", SoundCategory.Interaction, 2, 0.50, 1.0),
            new("cookie_eat", SoundCategory.Interaction, 2, 0.65, 1.0),
            new("drag_cookie", SoundCategory.Interaction, 2, 0.35, 1.0),
            new("pet_drag", SoundCategory.Interaction, 2, 0.35, 1.0),
            new("jump", SoundCategory.Interaction, 2, 0.35, 1.0),
            new("land", SoundCategory.Interaction, 2, 0.30, 1.0),
            new("angry_pout", SoundCategory.Interaction, 2, 0.80, 1.0),
            new("click_pat", SoundCategory.Interaction, 3, 0.11, 1.0),
            new("click_tap", SoundCategory.Interaction, 3, 0.11, 1.0),
            new("click_both", SoundCategory.Interaction, 3, 0.15, 1.0),

            // AI Agent Alerts & Pomodoro (P0)
            new("task_complete", SoundCategory.AiAlerts, 0, 1.80, 1.0),
            new("task_waiting", SoundCategory.AiAlerts, 0, 2.50, 1.0),
            new("task_interrupted", SoundCategory.AiAlerts, 0, 1.40, 1.0),
            new("task_failed", SoundCategory.AiAlerts, 0, 1.80, 1.0),
            new("pomodoro_done", SoundCategory.AiAlerts, 0, 1.80, 1.0),

            // Rest & Idle (P2)
            new("sleep_breath", SoundCategory.RestMusic, 2, 12.0, 1.0, MuteDuringSystemMusic: true),
            new("sleep_snore", SoundCategory.RestMusic, 2, 12.0, 1.0, MuteDuringSystemMusic: true),
            new("stretch_yawn", SoundCategory.RestMusic, 2, 5.00, 1.0),
            new("music_guitar", SoundCategory.RestMusic, 2, 6.00, 1.0, MuteDuringSystemMusic: true),
            new("music_drums", SoundCategory.RestMusic, 2, 6.00, 1.0, MuteDuringSystemMusic: true),
        }.ToDictionary(spec => spec.Key, StringComparer.OrdinalIgnoreCase);

    private readonly string _builtInDirectory;
    private readonly string _userDirectory;
    private readonly Func<double> _clock;
    private readonly Func<double>? _nextRandomDouble;
    private readonly Action<string, string>? _testPlaySink;
    private readonly bool _enablePlayback;
    private readonly Random _random = new();
    private readonly object _gate = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread? _worker;

    private readonly Dictionary<string, List<LoadedClip>> _proceduralClips = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<LoadedClip>> _voicePackClips = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> _probabilityOverrides = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Queue<int>> _variantBags = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _lastVariantIndex = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> _lastPlayedAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SoundPlayer> _players = new(StringComparer.OrdinalIgnoreCase);

    private bool _enabled = true;
    private bool _voicePackEnabled;
    private int _volume = 35;
    private bool _interactionEnabled = true;
    private bool _aiAlertsEnabled = true;
    private bool _restMusicEnabled = true;
    private bool _systemMusicPlaying;

    private int _activePriority = int.MaxValue;
    private string _activeEventKey = "";
    private bool _activeIsVoicePack;
    private double _activeUntil = double.NegativeInfinity;
    private int _previewGroupCursor;

    private bool _exit;
    private bool _disposed;
    private int _pendingOp; // 0=none, 1=play, 2=stop
    private string _pendingClipId = "";

    public SoundPackSummary Summary { get; private set; } = new("Procedural", "1.0.0", 0, 0, 0, 0);
    public string? LastPlayedClipName { get; private set; }
    public string? LastPlayedEventKey { get; private set; }

    public bool Enabled
    {
        get { lock (_gate) return _enabled; }
        set
        {
            lock (_gate)
            {
                if (_enabled == value) return;
                _enabled = value;
                if (!value) QueueStopLocked();
            }
        }
    }

    public bool VoicePackEnabled
    {
        get { lock (_gate) return _voicePackEnabled; }
        set
        {
            lock (_gate)
            {
                if (_voicePackEnabled == value) return;
                _voicePackEnabled = value;
                _variantBags.Clear();
                _lastVariantIndex.Clear();
                _previewGroupCursor = 0;
                _activePriority = int.MaxValue;
                _activeEventKey = "";
                _activeIsVoicePack = false;
                _activeUntil = double.NegativeInfinity;
                QueueStopLocked();
            }
        }
    }

    public int Volume
    {
        get { lock (_gate) return _volume; }
        set
        {
            var clamped = Math.Clamp(value, 0, 100);
            lock (_gate)
            {
                if (_volume == clamped) return;
                _volume = clamped;
                if (clamped == 0) QueueStopLocked();
                if (_enablePlayback) RebuildPlayersLocked();
            }
        }
    }

    public bool InteractionEnabled
    {
        get { lock (_gate) return _interactionEnabled; }
        set { lock (_gate) _interactionEnabled = value; }
    }

    public bool AiAlertsEnabled
    {
        get { lock (_gate) return _aiAlertsEnabled; }
        set { lock (_gate) _aiAlertsEnabled = value; }
    }

    public bool RestMusicEnabled
    {
        get { lock (_gate) return _restMusicEnabled; }
        set { lock (_gate) _restMusicEnabled = value; }
    }

    public bool SystemMusicPlaying
    {
        get { lock (_gate) return _systemMusicPlaying; }
        set { lock (_gate) _systemMusicPlaying = value; }
    }

    public GuguSoundService(string? builtInDirectory = null, string? userDirectory = null)
        : this(
            builtInDirectory ?? Path.Combine(AppContext.BaseDirectory, "Assets", "sounds"),
            userDirectory ?? AppPaths.SoundsDirectory,
            clock: null,
            testPlaySink: null,
            enablePlayback: true,
            nextRandomDouble: null)
    {
    }

    internal GuguSoundService(
        string builtInDirectory,
        string userDirectory,
        Func<double>? clock,
        Action<string, string>? testPlaySink,
        bool enablePlayback,
        Func<double>? nextRandomDouble = null)
    {
        _builtInDirectory = builtInDirectory;
        _userDirectory = userDirectory;
        _clock = clock ?? CreateDefaultClock();
        _nextRandomDouble = nextRandomDouble;
        _testPlaySink = testPlaySink;
        _enablePlayback = enablePlayback;

        BuildProceduralClips();
        Reload();

        if (_enablePlayback)
        {
            _worker = new Thread(AudioLoop) { IsBackground = true, Name = "GuguPet.SoundPackAudio" };
            _worker.Start();
        }
    }

    private static Func<double> CreateDefaultClock()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        return () => sw.Elapsed.TotalSeconds;
    }

    private void BuildProceduralClips()
    {
        _proceduralClips.Clear();
        foreach (var (eventKey, wav) in BeanSoundEffects.BuildProceduralFallbackClips())
        {
            if (TryParseWav(wav, out var wavInfo))
            {
                _proceduralClips[eventKey] = new List<LoadedClip>
                {
                    new($"proc:{eventKey}", eventKey, wav, wavInfo, 1.0, IsCustom: false)
                };
            }
        }
    }

    private bool TryGetActiveVariantsLocked(string eventKey, out List<LoadedClip> variants, out bool isVoicePack)
    {
        if (_voicePackEnabled &&
            _voicePackClips.TryGetValue(eventKey, out var voiceList) &&
            voiceList.Count > 0)
        {
            variants = voiceList;
            isVoicePack = true;
            return true;
        }
        if (_proceduralClips.TryGetValue(eventKey, out var procList) && procList.Count > 0)
        {
            variants = procList;
            isVoicePack = false;
            return true;
        }
        variants = null!;
        isVoicePack = false;
        return false;
    }

    public bool HasEvent(string eventKey)
    {
        if (string.IsNullOrWhiteSpace(eventKey)) return false;
        lock (_gate)
            return TryGetActiveVariantsLocked(eventKey, out _, out _);
    }

    public IReadOnlyDictionary<string, int> GetVoicePackClipCounts()
    {
        lock (_gate)
            return _voicePackClips.ToDictionary(kv => kv.Key, kv => kv.Value.Count, StringComparer.OrdinalIgnoreCase);
    }

    public void ApplySettings(AppSettings settings)
    {
        lock (_gate)
        {
            _enabled = settings.SoundEnabled;
            if (_voicePackEnabled != settings.VoicePackEnabled)
            {
                _voicePackEnabled = settings.VoicePackEnabled;
                _variantBags.Clear();
                _lastVariantIndex.Clear();
                _previewGroupCursor = 0;
            }
            _interactionEnabled = settings.SoundInteractionEnabled;
            _aiAlertsEnabled = settings.SoundAiAlertsEnabled;
            _restMusicEnabled = settings.SoundRestMusicEnabled;
            var newVol = Math.Clamp(settings.BeanSoundVolume, 0, 100);
            bool volChanged = newVol != _volume;
            _volume = newVol;
            if (!_enabled || _volume == 0) QueueStopLocked();
            if (_enablePlayback && (volChanged || _players.Count == 0))
                RebuildPlayersLocked();
        }
    }

    public SoundPackSummary Reload()
    {
        var builtInMeta = ReadPackMeta(_builtInDirectory);
        var userMeta = ReadPackMeta(_userDirectory);
        var builtInClips = ScanDirectory(_builtInDirectory, builtInMeta, isCustom: false);
        var userClips = ScanDirectory(_userDirectory, userMeta, isCustom: true);

        var mergedVoice = new Dictionary<string, List<LoadedClip>>(StringComparer.OrdinalIgnoreCase);
        int builtInCount = 0;
        int customCount = 0;

        foreach (var (key, list) in builtInClips)
        {
            mergedVoice[key] = list;
            builtInCount += list.Count;
        }

        foreach (var (key, list) in userClips)
        {
            if (mergedVoice.TryGetValue(key, out var replaced))
                builtInCount -= replaced.Count;
            mergedVoice[key] = list;
            customCount += list.Count;
        }

        int totalExternal = builtInCount + customCount;

        var mergedProbOverrides = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (builtInMeta?.OverrideProbability is not null)
        {
            foreach (var (k, v) in builtInMeta.OverrideProbability)
                mergedProbOverrides[k] = v;
        }
        if (userMeta?.OverrideProbability is not null)
        {
            foreach (var (k, v) in userMeta.OverrideProbability)
                mergedProbOverrides[k] = v;
        }

        var packName = !string.IsNullOrWhiteSpace(userMeta?.Name)
            ? userMeta!.Name!
            : !string.IsNullOrWhiteSpace(builtInMeta?.Name)
                ? builtInMeta!.Name!
                : "Gugu Built-in Synth";
        var version = !string.IsNullOrWhiteSpace(userMeta?.Version)
            ? userMeta!.Version!
            : !string.IsNullOrWhiteSpace(builtInMeta?.Version)
                ? builtInMeta!.Version!
                : "1.0.0";

        int coveredEvents = mergedVoice.Count;
        var summary = new SoundPackSummary(packName, version, builtInCount, customCount, totalExternal, coveredEvents);

        lock (_gate)
        {
            _voicePackClips.Clear();
            foreach (var (k, v) in mergedVoice) _voicePackClips[k] = v;
            _probabilityOverrides.Clear();
            foreach (var (k, v) in mergedProbOverrides) _probabilityOverrides[k] = v;
            _variantBags.Clear();
            _lastVariantIndex.Clear();
            _previewGroupCursor = 0;
            Summary = summary;
            if (_enablePlayback) RebuildPlayersLocked();
        }

        return summary;
    }

    public bool Play(
        string eventKey,
        bool bypassCooldown = false,
        bool bypassPriority = false,
        bool bypassProbability = false,
        bool bypassCategory = false)
    {
        if (string.IsNullOrWhiteSpace(eventKey)) return false;

        LoadedClip? chosen = null;
        lock (_gate)
        {
            if (_disposed || !_enabled || _volume <= 0) return false;
            if (!TryGetActiveVariantsLocked(eventKey, out var variants, out var isVoicePack)) return false;

            var spec = EventSpecs.TryGetValue(eventKey, out var known)
                ? known
                : new SoundEventSpec(eventKey, SoundCategory.Interaction, 2, 0.50, 1.0);

            if (!bypassCategory && !IsCategoryEnabledLocked(spec.Category)) return false;
            if (spec.MuteDuringSystemMusic && _systemMusicPlaying && !bypassCooldown) return false;

            double now = _clock();
            if (!bypassCooldown &&
                _lastPlayedAt.TryGetValue(eventKey, out var lastTime) &&
                now - lastTime < spec.CooldownSeconds)
            {
                return false;
            }

            if (!bypassPriority && now < _activeUntil)
            {
                bool lowerPriority = spec.Priority > _activePriority;
                bool activeAlertProtected = _activePriority == 0 && spec.Priority == 0;
                bool voiceShieldedFromSynth = _activeIsVoicePack && !isVoicePack && spec.Priority > 0;
                bool sameEventStillPlaying = spec.Priority == _activePriority &&
                    string.Equals(eventKey, _activeEventKey, StringComparison.OrdinalIgnoreCase);
                if (lowerPriority || activeAlertProtected || voiceShieldedFromSynth || sameEventStillPlaying)
                    return false;
            }

            if (!bypassProbability)
            {
                double prob = isVoicePack && _probabilityOverrides.TryGetValue(eventKey, out var ovProb)
                    ? ovProb
                    : spec.TriggerProbability;
                if (prob <= 0.0) return false;
                if (prob < 1.0)
                {
                    double roll = _nextRandomDouble?.Invoke() ?? _random.NextDouble();
                    if (roll >= prob) return false;
                }
            }

            int index = PickVariantIndexLocked(eventKey, variants.Count);
            chosen = variants[index];
            _lastVariantIndex[eventKey] = index;
            _lastPlayedAt[eventKey] = now;
            _activePriority = spec.Priority;
            _activeEventKey = eventKey;
            _activeIsVoicePack = isVoicePack;
            _activeUntil = now + Math.Max(0.08, chosen.WavInfo.DurationSeconds * 0.96);
            LastPlayedEventKey = eventKey;
            int colonIdx = chosen.Id.IndexOf(':');
            LastPlayedClipName = colonIdx >= 0 ? chosen.Id[(colonIdx + 1)..] : chosen.Id;

            if (_enablePlayback)
            {
                _pendingOp = 1;
                _pendingClipId = chosen.Id;
                _wake.Set();
            }
        }

        _testPlaySink?.Invoke(eventKey, chosen.Id);
        return true;
    }

    public bool PlayPreview()
    {
        string target;
        lock (_gate)
        {
            if (_voicePackEnabled && _voicePackClips.Count > 0)
            {
                var groups = new List<string>(_voicePackClips.Count);
                foreach (var key in PreviewEventOrder)
                {
                    if (_voicePackClips.ContainsKey(key))
                        groups.Add(key);
                }
                foreach (var key in _voicePackClips.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
                {
                    if (!groups.Contains(key, StringComparer.OrdinalIgnoreCase))
                        groups.Add(key);
                }
                target = groups[_previewGroupCursor % groups.Count];
                _previewGroupCursor = (_previewGroupCursor + 1) % groups.Count;
            }
            else
            {
                target = "guga_call";
            }
        }
        return Play(target, bypassCooldown: true, bypassPriority: true, bypassProbability: true, bypassCategory: true);
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _activePriority = int.MaxValue;
            _activeEventKey = "";
            _activeIsVoicePack = false;
            _activeUntil = double.NegativeInfinity;
            QueueStopLocked();
        }
    }

    private void QueueStopLocked()
    {
        if (!_enablePlayback) return;
        _pendingOp = 2;
        _pendingClipId = "";
        _wake.Set();
    }

    private bool IsCategoryEnabledLocked(SoundCategory category) => category switch
    {
        SoundCategory.Interaction => _interactionEnabled,
        SoundCategory.AiAlerts => _aiAlertsEnabled,
        SoundCategory.RestMusic => _restMusicEnabled,
        _ => true
    };

    private int PickVariantIndexLocked(string eventKey, int count)
    {
        if (count <= 1) return 0;
        if (!_variantBags.TryGetValue(eventKey, out var bag) || bag.Count == 0)
        {
            var order = new int[count];
            for (int i = 0; i < count; i++) order[i] = i;
            for (int i = count - 1; i > 0; i--)
            {
                int j = _random.Next(i + 1);
                (order[i], order[j]) = (order[j], order[i]);
            }
            if (_lastVariantIndex.TryGetValue(eventKey, out var last) && order[0] == last)
            {
                int swapIdx = 1 + _random.Next(count - 1);
                (order[0], order[swapIdx]) = (order[swapIdx], order[0]);
            }
            bag = new Queue<int>(order);
            _variantBags[eventKey] = bag;
        }
        return bag.Dequeue();
    }

    private void RebuildPlayersLocked()
    {
        DisposePlayersLocked();
        if (_volume <= 0) return;

        double volScale = _volume / 100.0;
        foreach (var dict in new[] { _proceduralClips, _voicePackClips })
        {
            foreach (var variants in dict.Values)
            {
                foreach (var clip in variants)
                {
                    if (_players.ContainsKey(clip.Id)) continue;
                    try
                    {
                        var scaled = ScalePcm16Wav(clip.RawWav, clip.WavInfo, clip.GainLinear * volScale);
                        var player = new SoundPlayer(new MemoryStream(scaled, writable: false));
                        player.Load();
                        _players[clip.Id] = player;
                    }
                    catch { }
                }
            }
        }
    }

    private void DisposePlayersLocked()
    {
        foreach (var sp in _players.Values)
        {
            try { sp.Stop(); } catch { }
            var stream = sp.Stream;
            sp.Dispose();
            stream?.Dispose();
        }
        _players.Clear();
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
                if (op == 1 && !string.IsNullOrEmpty(_pendingClipId))
                    _players.TryGetValue(_pendingClipId, out sp);
            }

            try
            {
                if (op == 1 && sp is not null)
                {
                    sp.Play();
                }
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

    private static Dictionary<string, List<LoadedClip>> ScanDirectory(string directory, PackMetadata? meta, bool isCustom)
    {
        var result = new Dictionary<string, List<LoadedClip>>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return result;

        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(directory, "*.wav", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.OrdinalIgnoreCase); }
        catch { return result; }

        double defaultGainDb = meta?.DefaultGainDb ?? 0.0;
        foreach (var path in files)
        {
            var fileName = Path.GetFileName(path);
            var match = FileNamePattern.Match(fileName);
            if (!match.Success) continue;

            var eventKey = match.Groups["event"].Value.ToLowerInvariant();
            try
            {
                var raw = File.ReadAllBytes(path);
                if (!TryParseWav(raw, out var info)) continue;

                double gainDb = defaultGainDb;
                if (meta?.OverrideGainDb is not null && meta.OverrideGainDb.TryGetValue(eventKey, out var overrideDb))
                    gainDb += overrideDb;
                double gainLinear = Math.Clamp(Math.Pow(10.0, gainDb / 20.0), 0.05, 4.0);

                var id = $"{(isCustom ? "custom" : "builtin")}:{fileName}";
                if (!result.TryGetValue(eventKey, out var list))
                {
                    list = new List<LoadedClip>();
                    result[eventKey] = list;
                }
                list.Add(new LoadedClip(id, eventKey, raw, info, gainLinear, isCustom));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        return result;
    }

    private static PackMetadata? ReadPackMeta(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return null;
        var path = Path.Combine(directory, "pack.json");
        if (!File.Exists(path)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            var root = doc.RootElement;
            string? name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            string? version = root.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            double defaultGainDb = root.TryGetProperty("defaultGainDb", out var dg) && dg.TryGetDouble(out var dVal) ? dVal : 0.0;

            Dictionary<string, double>? gainOverrides = null;
            Dictionary<string, double>? probOverrides = null;
            if (root.TryGetProperty("overrides", out var ov) && ov.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in ov.EnumerateObject())
                {
                    if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                    if (prop.Value.TryGetProperty("gainDb", out var g) && g.TryGetDouble(out var gVal))
                    {
                        gainOverrides ??= new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                        gainOverrides[prop.Name] = gVal;
                    }
                    if (prop.Value.TryGetProperty("probability", out var p) && p.TryGetDouble(out var pVal))
                    {
                        probOverrides ??= new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                        probOverrides[prop.Name] = Math.Clamp(pVal, 0.0, 1.0);
                    }
                }
            }
            return new PackMetadata(name, version, defaultGainDb, gainOverrides, probOverrides);
        }
        catch { return null; }
    }

    internal static bool TryParseWav(byte[] bytes, out WavInfo info)
    {
        info = default;
        if (bytes.Length < 44) return false;
        if (bytes[0] != 'R' || bytes[1] != 'I' || bytes[2] != 'F' || bytes[3] != 'F' ||
            bytes[8] != 'W' || bytes[9] != 'A' || bytes[10] != 'V' || bytes[11] != 'E')
            return false;

        int pos = 12;
        short audioFormat = 0;
        short channels = 0;
        int sampleRate = 0;
        short bitsPerSample = 0;
        int dataOffset = -1;
        int dataLength = 0;

        while (pos + 8 <= bytes.Length)
        {
            string chunkId = Encoding.ASCII.GetString(bytes, pos, 4);
            int chunkSize = BitConverter.ToInt32(bytes, pos + 4);
            int chunkDataStart = pos + 8;
            if (chunkSize < 0 || chunkDataStart + chunkSize > bytes.Length)
                chunkSize = Math.Max(0, bytes.Length - chunkDataStart);

            if (chunkId == "fmt " && chunkSize >= 16)
            {
                audioFormat = BitConverter.ToInt16(bytes, chunkDataStart);
                channels = BitConverter.ToInt16(bytes, chunkDataStart + 2);
                sampleRate = BitConverter.ToInt32(bytes, chunkDataStart + 4);
                bitsPerSample = BitConverter.ToInt16(bytes, chunkDataStart + 14);
            }
            else if (chunkId == "data")
            {
                dataOffset = chunkDataStart;
                dataLength = chunkSize;
                break;
            }

            pos = chunkDataStart + chunkSize + (chunkSize & 1);
        }

        if (audioFormat != 1 || bitsPerSample != 16 || channels < 1 || channels > 2 ||
            sampleRate < 8000 || dataOffset < 0 || dataLength < 2)
            return false;

        int bytesPerSecond = sampleRate * channels * (bitsPerSample / 8);
        double duration = bytesPerSecond > 0 ? (double)dataLength / bytesPerSecond : 0.25;
        info = new WavInfo(dataOffset, dataLength, sampleRate, channels, duration);
        return true;
    }

    internal static byte[] ScalePcm16Wav(byte[] src, WavInfo info, double gain)
    {
        var scaled = (byte[])src.Clone();
        int end = Math.Min(scaled.Length - 1, info.DataOffset + info.DataLength - 1);
        for (int i = info.DataOffset; i < end; i += 2)
        {
            int sample = (int)Math.Round(BitConverter.ToInt16(scaled, i) * gain);
            short clamped = (short)Math.Clamp(sample, short.MinValue, short.MaxValue);
            scaled[i] = (byte)(clamped & 0xFF);
            scaled[i + 1] = (byte)((clamped >> 8) & 0xFF);
        }
        return scaled;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _exit = true;
            _pendingOp = 0;
        }
        if (_enablePlayback)
        {
            _wake.Set();
            _worker?.Join(300);
            lock (_gate) DisposePlayersLocked();
        }
        _wake.Dispose();
    }

    internal readonly record struct WavInfo(int DataOffset, int DataLength, int SampleRate, int Channels, double DurationSeconds);
    private sealed record LoadedClip(string Id, string EventKey, byte[] RawWav, WavInfo WavInfo, double GainLinear, bool IsCustom);
    private sealed record PackMetadata(
        string? Name,
        string? Version,
        double DefaultGainDb,
        Dictionary<string, double>? OverrideGainDb,
        Dictionary<string, double>? OverrideProbability);
}
