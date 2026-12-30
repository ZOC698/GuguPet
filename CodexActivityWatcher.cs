using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GuguPet;

public sealed record CodexTaskSummary(
    string ThreadId,
    string Title,
    string State,
    string StatusLabel,
    string Message,
    DateTimeOffset UpdatedAt,
    string Source = "codex")
{
    public string SourceLabel => ActivitySources.Label(Source);
}

public sealed record CodexActivityState(
    string State,
    string Message,
    DateTimeOffset UpdatedAt,
    string ThreadId,
    IReadOnlyList<CodexTaskSummary> Tasks,
    string Source = "codex")
{
    public string SourceLabel => ActivitySources.Label(Source);
}

public static class ActivitySources
{
    public static string Label(string? source) => source?.ToLowerInvariant() switch
    {
        "dsh" => "DSH",
        "antigravity" => "Antigravity",
        _ => "Codex"
    };
}

internal readonly record struct CodexProcessStatus(bool IsRunning, DateTimeOffset? EarliestStartUtc);

public sealed class CodexActivityWatcher : IDisposable
{
    private static readonly TimeSpan ReviewDisplayDuration = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan InterruptedDisplayDuration = TimeSpan.FromSeconds(2.2);
    private static readonly TimeSpan ProcessStartTolerance = TimeSpan.FromMinutes(2);
    private static readonly string[] CodexProcessNames = { "codex", "ChatGPT" };
    private const int TailBytes = 4 * 1024 * 1024;
    private const int TitleTailBytes = 24 * 1024 * 1024;
    private const int MaxTasks = 8;
    private const int MaxSessionCandidates = 64;

    private readonly string _sessionsDirectory;
    private readonly Action<CodexActivityState> _onChanged;
    private readonly Func<CodexProcessStatus>? _observeProcessOverride;
    private readonly object _processGate = new();
    private readonly Dictionary<int, Process> _observedProcesses = new();
    private readonly FileSystemWatcher? _watcher;
    private readonly System.Threading.Timer _debounce;
    private readonly System.Threading.Timer _settleTimer;
    private readonly System.Threading.Timer _pollTimer;
    private readonly Dictionary<string, CachedSnapshot> _snapshotCache = new(StringComparer.OrdinalIgnoreCase);
    private string? _lastSignature;
    private bool _disposed;

    public CodexActivityWatcher(string sessionsDirectory, Action<CodexActivityState> onChanged)
        : this(sessionsDirectory, onChanged, (Func<CodexProcessStatus>?)null)
    {
    }

    public CodexActivityWatcher(
        string sessionsDirectory,
        Action<CodexActivityState> onChanged,
        Func<bool>? isRunning)
        : this(
            sessionsDirectory,
            onChanged,
            isRunning is null ? null : () => new CodexProcessStatus(isRunning(), null))
    {
    }

    internal CodexActivityWatcher(
        string sessionsDirectory,
        Action<CodexActivityState> onChanged,
        Func<CodexProcessStatus>? observeProcess)
    {
        _sessionsDirectory = sessionsDirectory;
        _onChanged = onChanged;
        _observeProcessOverride = observeProcess;
        _debounce = new System.Threading.Timer(_ => Scan(), null, Timeout.Infinite, Timeout.Infinite);
        _settleTimer = new System.Threading.Timer(_ => SettleToIdle(), null, Timeout.Infinite, Timeout.Infinite);
        _pollTimer = new System.Threading.Timer(_ => QueueScan(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));

        if (Directory.Exists(sessionsDirectory))
        {
            _watcher = new FileSystemWatcher(sessionsDirectory, "*.jsonl")
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.DirectoryName,
                EnableRaisingEvents = true
            };
            _watcher.Changed += (_, _) => QueueScan();
            _watcher.Created += (_, _) => QueueScan();
            _watcher.Renamed += (_, _) => QueueScan();
            Scan();
        }
        else
        {
            Publish(new CodexActivityState(
                "idle", LocalizationService.T("未找到 Codex 会话目录"), DateTimeOffset.Now, "", Array.Empty<CodexTaskSummary>()));
        }
    }

    private void QueueScan()
    {
        if (_disposed) return;
        try { _debounce.Change(140, Timeout.Infinite); }
        catch (ObjectDisposedException) { }
    }

    private CodexProcessStatus ObserveProcess()
    {
        if (_observeProcessOverride is not null)
            return _observeProcessOverride();

        lock (_processGate)
        {
            if (_disposed) return new CodexProcessStatus(false, null);

            bool anyLive = false;
            DateTimeOffset? earliestCodexStart = null;
            DateTimeOffset? earliestAnyStart = null;

            foreach (var name in CodexProcessNames)
            {
                var isCodexBinary = name.Equals("codex", StringComparison.OrdinalIgnoreCase);
                Process[] processes;
                try { processes = Process.GetProcessesByName(name); }
                catch { continue; }

                foreach (var process in processes)
                {
                    Process tracked = process;
                    bool ownsInstance = true;
                    if (_observedProcesses.TryGetValue(process.Id, out var existing))
                    {
                        process.Dispose();
                        tracked = existing;
                        ownsInstance = false;
                    }
                    else
                    {
                        try
                        {
                            process.Exited += (_, _) => QueueScan();
                            process.EnableRaisingEvents = true;
                            _observedProcesses[process.Id] = process;
                            ownsInstance = false;
                        }
                        catch (InvalidOperationException)
                        {
                            process.Dispose();
                            continue;
                        }
                        catch (System.ComponentModel.Win32Exception)
                        {
                            // Elevated or inaccessible process handle: still count as live for this poll.
                        }
                    }

                    try
                    {
                        if (!tracked.HasExited)
                        {
                            anyLive = true;
                            TryRecordStartTime(tracked, isCodexBinary, ref earliestCodexStart, ref earliestAnyStart);
                        }
                    }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception)
                    {
                        anyLive = true;
                    }
                    finally
                    {
                        if (ownsInstance) tracked.Dispose();
                    }
                }
            }

            foreach (var id in _observedProcesses.Keys.ToArray())
            {
                bool exited = false;
                try { exited = _observedProcesses[id].HasExited; }
                catch (InvalidOperationException) { exited = true; }
                catch (System.ComponentModel.Win32Exception) { exited = false; }

                if (exited)
                {
                    _observedProcesses[id].Dispose();
                    _observedProcesses.Remove(id);
                }
            }

            return new CodexProcessStatus(anyLive, earliestCodexStart ?? earliestAnyStart);
        }
    }

    private static void TryRecordStartTime(
        Process process,
        bool isCodexBinary,
        ref DateTimeOffset? earliestCodexStart,
        ref DateTimeOffset? earliestAnyStart)
    {
        try
        {
            var startUtc = new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero);
            if (earliestAnyStart is null || startUtc < earliestAnyStart.Value)
                earliestAnyStart = startUtc;
            if (isCodexBinary && (earliestCodexStart is null || startUtc < earliestCodexStart.Value))
                earliestCodexStart = startUtc;
        }
        catch { }
    }

    private static bool IsActiveTurnAlive(DateTimeOffset updatedAt, CodexProcessStatus processStatus)
    {
        if (!processStatus.IsRunning) return false;
        if (processStatus.EarliestStartUtc is DateTimeOffset earliestStart &&
            updatedAt < earliestStart - ProcessStartTolerance)
            return false;
        return true;
    }

    private void Scan()
    {
        if (_disposed) return;
        try
        {
            var processStatus = ObserveProcess();
            var snapshots = new DirectoryInfo(_sessionsDirectory)
                .EnumerateFiles("*.jsonl", SearchOption.AllDirectories)
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .Take(MaxSessionCandidates)
                .Select(ReadCachedSessionSnapshot)
                .Where(snapshot => snapshot is not null)
                .Cast<SessionSnapshot>()
                .Take(MaxTasks)
                .OrderByDescending(snapshot => snapshot.UpdatedAt)
                .ToList();

            var now = DateTimeOffset.Now;
            var tasks = snapshots.Select(snapshot =>
                {
                    var age = now - snapshot.UpdatedAt;
                    var taskState = snapshot.State switch
                    {
                        "review" when age >= ReviewDisplayDuration => "idle",
                        "interrupted" when age >= InterruptedDisplayDuration => "idle",
                        "running" or "waiting" when !IsActiveTurnAlive(snapshot.UpdatedAt, processStatus) => "idle",
                        _ => snapshot.State
                    };
                    return new CodexTaskSummary(
                        snapshot.ThreadId,
                        snapshot.Title,
                        taskState,
                        StatusLabel(taskState),
                        taskState == "idle" ? LocalizationService.T("Codex 已待命") : snapshot.Message,
                        snapshot.UpdatedAt);
                })
                .OrderBy(task => StatePriority(task.State))
                .ThenByDescending(task => task.UpdatedAt)
                .ToList();

            // Put actionable work first: input/approval, blocked, running, then
            // recently completed and idle tasks. The bubble and task list use
            // this same order so the most important task is always first.
            var focus = tasks.FirstOrDefault();
            if (focus is null)
            {
                Publish(new CodexActivityState(
                    "idle", LocalizationService.T("Codex 已待命"), DateTimeOffset.Now, "", tasks));
                return;
            }

            var focusState = focus.State;

            var message = focusState switch
            {
                "running" => string.IsNullOrWhiteSpace(focus.Message) ? LocalizationService.T("Codex 正在处理任务") : focus.Message,
                "waiting" => string.IsNullOrWhiteSpace(focus.Message) ? LocalizationService.T("Codex 需要你的输入") : focus.Message,
                "failed" => string.IsNullOrWhiteSpace(focus.Message) ? LocalizationService.T("Codex 任务出现错误") : focus.Message,
                "review" => string.IsNullOrWhiteSpace(focus.Message) ? LocalizationService.T("Codex 已完成任务") : focus.Message,
                "interrupted" => string.IsNullOrWhiteSpace(focus.Message) ? LocalizationService.T("Codex 任务已中止") : focus.Message,
                _ => LocalizationService.T("Codex 已待命")
            };

            var state = new CodexActivityState(focusState, message, focus.UpdatedAt, focus.ThreadId, tasks);
            Publish(state);
            var nextSettle = tasks
                .Where(task => task.State is "review" or "interrupted")
                .Select(task => task.UpdatedAt + (task.State == "review"
                    ? ReviewDisplayDuration
                    : InterruptedDisplayDuration))
                .DefaultIfEmpty()
                .Min();
            if (nextSettle == default)
                _settleTimer.Change(Timeout.Infinite, Timeout.Infinite);
            else
            {
                var delay = nextSettle <= now ? TimeSpan.Zero : nextSettle - now;
                // A bad system clock or imported session with a future timestamp
                // must not overflow System.Threading.Timer.
                if (delay > ReviewDisplayDuration) delay = ReviewDisplayDuration;
                _settleTimer.Change(delay, Timeout.InfiniteTimeSpan);
            }
        }
        catch (IOException) { QueueScan(); }
        catch (UnauthorizedAccessException) { }
        catch (ObjectDisposedException) { }
    }

    private SessionSnapshot? ReadCachedSessionSnapshot(FileInfo file)
    {
        if (_snapshotCache.TryGetValue(file.FullName, out var cached) &&
            cached.Length == file.Length && cached.LastWriteTimeUtc == file.LastWriteTimeUtc)
            return cached.Snapshot;

        var previousTitle = _snapshotCache.TryGetValue(file.FullName, out var previous)
            ? previous.Snapshot.Title
            : null;
        var snapshot = ReadSessionSnapshot(file, previousTitle);
        if (snapshot is not null)
            _snapshotCache[file.FullName] = new CachedSnapshot(file.Length, file.LastWriteTimeUtc, snapshot);
        return snapshot;
    }

    private SessionSnapshot? ReadSessionSnapshot(FileInfo file, string? previousTitle)
    {
        if (IsSubagentSession(file)) return null;
        using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var start = Math.Max(0, stream.Length - TailBytes);
        stream.Seek(start, SeekOrigin.Begin);
        using var reader = new StreamReader(stream, Encoding.UTF8, true, 8192, leaveOpen: false);
        if (start > 0) reader.ReadLine();

        var threadId = ThreadIdFromName(file.Name);
        var title = !string.IsNullOrWhiteSpace(previousTitle) &&
                    !IsDefaultTaskTitle(previousTitle) &&
                    !IsInternalContextMessage(previousTitle)
            ? previousTitle
            : ReadRecentUserTitle(file) ?? LocalizationService.T("Codex 任务");
        var state = "idle";
        var message = "";
        var updatedAt = new DateTimeOffset(file.LastWriteTimeUtc);
        var lifecycleAt = DateTimeOffset.MinValue;
        string? activeTurnId = null;
        var turnAborted = false;
        var turnClosed = false;
        var pendingToolCalls = new HashSet<string>(StringComparer.Ordinal);
        var pendingWaitingCalls = new HashSet<string>(StringComparer.Ordinal);

        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                var envelope = root.TryGetProperty("type", out var envelopeEl) &&
                               envelopeEl.ValueKind == JsonValueKind.String
                    ? envelopeEl.GetString()
                    : null;
                var timestamp = ReadTimestamp(root, file.LastWriteTimeUtc);

                if (!root.TryGetProperty("payload", out var payload) ||
                    payload.ValueKind != JsonValueKind.Object)
                    continue;

                if (envelope == "compacted")
                {
                    if (!turnAborted && !turnClosed && timestamp >= lifecycleAt)
                    {
                        lifecycleAt = updatedAt = timestamp;
                        if (state != "waiting") state = "running";
                    }
                    continue;
                }

                if (envelope == "turn_context")
                {
                    var contextTurnId = ReadStringProperty(payload, "turn_id");
                    if (!turnAborted && string.IsNullOrEmpty(activeTurnId) && !string.IsNullOrEmpty(contextTurnId))
                        activeTurnId = contextTurnId;
                    continue;
                }

                if (!payload.TryGetProperty("type", out var typeElement) ||
                    typeElement.ValueKind != JsonValueKind.String)
                    continue;

                var type = typeElement.GetString();
                var isEvent = envelope == "event_msg";
                var isResponseItem = envelope == "response_item";
                var turnId = ReadStringProperty(payload, "turn_id");

                // 1. Explicit new-turn openers (can clear a prior completed/aborted turn).
                if (isEvent && type is "task_started" or "turn_started")
                {
                    if (timestamp < lifecycleAt) continue;
                    activeTurnId = turnId;
                    turnAborted = false;
                    turnClosed = false;
                    pendingToolCalls.Clear();
                    pendingWaitingCalls.Clear();
                    lifecycleAt = updatedAt = timestamp;
                    state = "running";
                    message = LocalizationService.T("Codex 正在处理任务");
                    continue;
                }

                var role = isResponseItem && type == "message"
                    ? ReadStringProperty(payload, "role")
                    : null;

                if (isResponseItem && type == "message" &&
                    string.Equals(role, "developer", StringComparison.OrdinalIgnoreCase))
                    continue;

                if ((isEvent && type == "user_message") ||
                    (isResponseItem && type == "message" && string.Equals(role, "user", StringComparison.OrdinalIgnoreCase)))
                {
                    var rawUserText = ExtractUserMessageText(payload);
                    if (string.IsNullOrWhiteSpace(rawUserText)) continue;
                    var candidate = Sanitize(rawUserText, 72);
                    if (!string.IsNullOrWhiteSpace(candidate)) title = candidate;
                    if (timestamp < lifecycleAt) continue;
                    if (turnAborted || turnClosed) activeTurnId = null;
                    turnAborted = false;
                    turnClosed = false;
                    pendingToolCalls.Clear();
                    pendingWaitingCalls.Clear();
                    lifecycleAt = updatedAt = timestamp;
                    state = "running";
                    message = LocalizationService.T("Codex 正在处理任务");
                    continue;
                }

                if (!string.IsNullOrEmpty(turnId) && !string.IsNullOrEmpty(activeTurnId) &&
                    turnId != activeTurnId)
                {
                    // Late events from a previous turn cannot stop or revive the current turn.
                    continue;
                }

                // 2. Explicit turn abort.
                if (isEvent && type == "turn_aborted")
                {
                    if (timestamp < lifecycleAt) continue;
                    activeTurnId = turnId ?? activeTurnId;
                    turnAborted = true;
                    turnClosed = true;
                    pendingToolCalls.Clear();
                    pendingWaitingCalls.Clear();
                    lifecycleAt = updatedAt = timestamp;
                    state = "interrupted";
                    message = LocalizationService.T("Codex 任务已中止");
                    continue;
                }

                // An aborted turn stays interrupted even if buffered progress, tool output,
                // approval requests or completion notifications arrive afterwards.
                // Only an explicit new start or real user input opens the next turn.
                if (turnAborted) continue;

                // 3. Explicit approval / user input requests.
                if (type is "request_user_input" or "approval_request" or "request_approval" or "approval_requested")
                {
                    if (timestamp < lifecycleAt) continue;
                    turnClosed = false;
                    lifecycleAt = updatedAt = timestamp;
                    state = "waiting";
                    message = LocalizationService.T("Codex 需要你的输入或批准");
                    continue;
                }

                // 4. Tool call start & output tracking (covers both waiting prompts and long-running tools).
                if (type is "function_call" or "custom_tool_call")
                {
                    var toolName = ReadStringProperty(payload, "name");
                    var callId = ReadStringProperty(payload, "call_id");
                    if (IsWaitingToolName(toolName))
                    {
                        if (timestamp < lifecycleAt) continue;
                        turnClosed = false;
                        if (!string.IsNullOrEmpty(callId))
                        {
                            pendingToolCalls.Add(callId);
                            pendingWaitingCalls.Add(callId);
                        }
                        lifecycleAt = updatedAt = timestamp;
                        state = "waiting";
                        message = LocalizationService.T("Codex 需要你的输入");
                    }
                    else if (!turnClosed && timestamp >= lifecycleAt)
                    {
                        if (!string.IsNullOrEmpty(callId))
                            pendingToolCalls.Add(callId);
                        lifecycleAt = updatedAt = timestamp;
                        if (state != "waiting")
                        {
                            state = "running";
                            if (string.IsNullOrWhiteSpace(message))
                                message = LocalizationService.T("Codex 正在处理任务");
                        }
                    }
                    continue;
                }

                if (type is "function_call_output" or "custom_tool_call_output")
                {
                    var callId = ReadStringProperty(payload, "call_id");
                    if (!string.IsNullOrEmpty(callId))
                    {
                        pendingToolCalls.Remove(callId);
                        pendingWaitingCalls.Remove(callId);
                    }
                    if (state == "waiting" && pendingWaitingCalls.Count == 0)
                    {
                        turnClosed = false;
                        lifecycleAt = updatedAt = timestamp;
                        state = "running";
                        message = LocalizationService.T("Codex 已收到输入，继续处理");
                    }
                    else if (!turnClosed && timestamp >= lifecycleAt)
                    {
                        lifecycleAt = updatedAt = timestamp;
                        if (state != "waiting")
                        {
                            state = "running";
                            if (string.IsNullOrWhiteSpace(message))
                                message = LocalizationService.T("Codex 正在处理任务");
                        }
                    }
                    continue;
                }

                // 5. Assistant public messages: new response_item(type=message, role=assistant) & legacy agent_message.
                if (isResponseItem && type == "message" &&
                    string.Equals(role, "assistant", StringComparison.OrdinalIgnoreCase))
                {
                    if (timestamp < lifecycleAt) continue;
                    var messagePhase = ReadStringProperty(payload, "phase");
                    var text = ExtractAssistantMessageText(payload);
                    if (string.Equals(messagePhase, "final_answer", StringComparison.OrdinalIgnoreCase))
                    {
                        lifecycleAt = updatedAt = timestamp;
                        state = "review";
                        turnClosed = true;
                        pendingToolCalls.Clear();
                        pendingWaitingCalls.Clear();
                        var candidate = Sanitize(text, 150);
                        message = !string.IsNullOrWhiteSpace(candidate)
                            ? candidate
                            : LocalizationService.T("Codex 已完成任务");
                    }
                    else if (string.Equals(messagePhase, "commentary", StringComparison.OrdinalIgnoreCase) || !turnClosed)
                    {
                        lifecycleAt = updatedAt = timestamp;
                        state = "running";
                        turnClosed = false;
                        var candidate = Sanitize(text, 150);
                        if (!string.IsNullOrWhiteSpace(candidate))
                            message = candidate;
                        else if (string.IsNullOrWhiteSpace(message))
                            message = LocalizationService.T("Codex 正在处理任务");
                    }
                    continue;
                }

                if (type == "agent_message" &&
                    payload.TryGetProperty("phase", out var phase) &&
                    phase.GetString() is "commentary" or "final_answer" &&
                    payload.TryGetProperty("message", out var agentMessage))
                {
                    if (timestamp < lifecycleAt) continue;
                    var messagePhase = phase.GetString();
                    lifecycleAt = updatedAt = timestamp;
                    var isFinal = messagePhase == "final_answer";
                    state = isFinal ? "review" : "running";
                    turnClosed = isFinal;
                    if (isFinal)
                    {
                        pendingToolCalls.Clear();
                        pendingWaitingCalls.Clear();
                    }
                    var candidate = Sanitize(agentMessage.GetString(), 150);
                    message = !string.IsNullOrWhiteSpace(candidate)
                        ? candidate
                        : isFinal
                            ? LocalizationService.T("Codex 已完成任务")
                            : LocalizationService.T("Codex 正在处理任务");
                    continue;
                }

                // 6. Explicit turn completion / error.
                if (type is "task_complete" or "error")
                {
                    if (timestamp < lifecycleAt) continue;
                    lifecycleAt = updatedAt = timestamp;
                    turnClosed = true;
                    pendingToolCalls.Clear();
                    pendingWaitingCalls.Clear();
                    state = type == "task_complete" ? "review" : "failed";
                    if (type == "task_complete" &&
                        payload.TryGetProperty("last_agent_message", out var lastAgentMessage))
                    {
                        var candidate = Sanitize(lastAgentMessage.GetString(), 150);
                        if (!string.IsNullOrWhiteSpace(candidate)) message = candidate;
                    }
                    else if (type == "error" && payload.TryGetProperty("message", out var errorMessage))
                    {
                        var candidate = Sanitize(errorMessage.GetString(), 150);
                        if (!string.IsNullOrWhiteSpace(candidate)) message = candidate;
                    }
                    continue;
                }

                // 7. In-turn progress events (keep active turns fresh and detect active tails,
                //    but NEVER revive an already-completed or aborted turn).
                if (turnClosed || timestamp < lifecycleAt) continue;

                if ((isResponseItem && type is "reasoning" or "web_search_call" or "agent_message") ||
                    (isEvent && type is "exec_command_begin" or "exec_command_end"))
                {
                    lifecycleAt = updatedAt = timestamp;
                    if (state != "waiting")
                    {
                        state = "running";
                        if (string.IsNullOrWhiteSpace(message))
                            message = LocalizationService.T("Codex 正在处理任务");
                    }
                    continue;
                }

                if (isEvent && type == "item_completed" &&
                    payload.TryGetProperty("item", out var completedItem) &&
                    completedItem.ValueKind == JsonValueKind.Object)
                {
                    var itemType = ReadStringProperty(completedItem, "type");
                    if (string.Equals(itemType, "AgentMessage", StringComparison.OrdinalIgnoreCase))
                    {
                        var itemPhase = ReadStringProperty(completedItem, "phase");
                        if (string.Equals(itemPhase, "final_answer", StringComparison.OrdinalIgnoreCase))
                            continue;
                        lifecycleAt = updatedAt = timestamp;
                        if (state != "waiting") state = "running";
                        var candidate = Sanitize(ExtractAssistantMessageText(completedItem), 150);
                        if (!string.IsNullOrWhiteSpace(candidate))
                            message = candidate;
                    }
                    else if (itemType is "Reasoning" or "CommandExecution" or "FileChange" or "McpToolCall"
                        or "WebSearch" or "SubAgentActivity" or "DynamicToolCall" or "ImageView" or "ContextCompaction")
                    {
                        lifecycleAt = updatedAt = timestamp;
                        if (state != "waiting")
                        {
                            state = "running";
                            if (string.IsNullOrWhiteSpace(message))
                                message = LocalizationService.T("Codex 正在处理任务");
                        }
                    }
                }
            }
            catch (JsonException) { }
        }

        if (!turnAborted && !turnClosed && pendingToolCalls.Count > 0 && state == "idle")
            state = pendingWaitingCalls.Count > 0 ? "waiting" : "running";

        return new SessionSnapshot(threadId, title, state, message, updatedAt);
    }

    private static bool IsWaitingToolName(string? name) =>
        name is "request_user_input" or "ask_user" or "request_input" or "request_approval";

    private static string? ReadStringProperty(JsonElement obj, string propertyName) =>
        obj.TryGetProperty(propertyName, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;

    private static string? ExtractUserMessageText(JsonElement payload)
    {
        if (payload.TryGetProperty("message", out var msgEl) && msgEl.ValueKind == JsonValueKind.String)
        {
            var raw = msgEl.GetString();
            return IsInternalContextMessage(raw) ? null : raw;
        }
        return ExtractContentText(payload, filterInternal: true);
    }

    private static string? ExtractAssistantMessageText(JsonElement payload)
    {
        if (payload.TryGetProperty("message", out var msgEl) && msgEl.ValueKind == JsonValueKind.String)
            return msgEl.GetString();
        return ExtractContentText(payload, filterInternal: false);
    }

    private static string? ExtractContentText(JsonElement payload, bool filterInternal)
    {
        if (!payload.TryGetProperty("content", out var contentEl)) return null;
        if (contentEl.ValueKind == JsonValueKind.String)
        {
            var text = contentEl.GetString();
            return filterInternal && IsInternalContextMessage(text) ? null : text;
        }
        if (contentEl.ValueKind != JsonValueKind.Array) return null;

        List<string>? parts = null;
        foreach (var item in contentEl.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var itemType = ReadStringProperty(item, "type");
            if (itemType is not (null or "input_text" or "output_text" or "text")) continue;
            var text = ReadStringProperty(item, "text");
            if (string.IsNullOrWhiteSpace(text)) continue;
            if (filterInternal && IsInternalContextMessage(text)) continue;
            parts ??= new List<string>();
            parts.Add(text);
        }

        if (parts is null || parts.Count == 0) return null;
        return string.Join(" ", parts);
    }

    private static bool IsSubagentSession(FileInfo file)
    {
        try
        {
            using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8, true, 4096, leaveOpen: false);
            var firstLine = reader.ReadLine();
            if (string.IsNullOrWhiteSpace(firstLine)) return false;
            using var document = JsonDocument.Parse(firstLine);
            var root = document.RootElement;
            if (!root.TryGetProperty("type", out var envelopeType) ||
                envelopeType.GetString() != "session_meta" ||
                !root.TryGetProperty("payload", out var payload)) return false;
            if (payload.TryGetProperty("thread_source", out var threadSource) &&
                threadSource.GetString()?.Equals("subagent", StringComparison.OrdinalIgnoreCase) == true)
                return true;
            return payload.TryGetProperty("source", out var source) &&
                   source.ValueKind == JsonValueKind.Object &&
                   source.TryGetProperty("subagent", out _);
        }
        catch (IOException) { return false; }
        catch (JsonException) { return false; }
    }

    private static string? ReadRecentUserTitle(FileInfo file)
    {
        try
        {
            using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var start = Math.Max(0, stream.Length - TitleTailBytes);
            stream.Seek(start, SeekOrigin.Begin);
            using var reader = new StreamReader(stream, Encoding.UTF8, true, 8192, leaveOpen: false);
            if (start > 0) reader.ReadLine();
            string? latest = null;
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                try
                {
                    using var document = JsonDocument.Parse(line);
                    var root = document.RootElement;
                    if (!root.TryGetProperty("payload", out var payload) ||
                        payload.ValueKind != JsonValueKind.Object ||
                        !payload.TryGetProperty("type", out var type)) continue;
                    var typeName = type.GetString();
                    var envelope = ReadStringProperty(root, "type");
                    var isLegacyUser = typeName == "user_message";
                    var isNewUser = envelope == "response_item" && typeName == "message" &&
                                    string.Equals(ReadStringProperty(payload, "role"), "user", StringComparison.OrdinalIgnoreCase);
                    if (!isLegacyUser && !isNewUser) continue;

                    var raw = ExtractUserMessageText(payload);
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    var candidate = Sanitize(raw, 72);
                    if (!string.IsNullOrWhiteSpace(candidate)) latest = candidate;
                }
                catch (JsonException) { }
            }
            return latest;
        }
        catch (IOException) { return null; }
    }

    private void SettleToIdle()
    {
        QueueScan();
    }

    private void Publish(CodexActivityState state)
    {
        var signature = $"{state.State}|{state.Message}|{state.UpdatedAt:O}|" +
                        string.Join(';', state.Tasks.Select(task => $"{task.ThreadId}:{task.State}:{task.UpdatedAt:O}:{task.Message}"));
        if (signature == _lastSignature) return;
        _lastSignature = signature;
        _onChanged(state);
    }

    private static DateTimeOffset ReadTimestamp(JsonElement root, DateTime fallback)
    {
        if (root.TryGetProperty("timestamp", out var timestampElement) &&
            DateTimeOffset.TryParse(timestampElement.GetString(), out var parsed))
            return parsed;
        return new DateTimeOffset(fallback);
    }

    private static string ThreadIdFromName(string filename)
    {
        var match = Regex.Match(filename, @"([0-9a-f]{8}-[0-9a-f-]{27,})", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : Path.GetFileNameWithoutExtension(filename);
    }

    private static string StatusLabel(string state) => state switch
    {
        "running" => LocalizationService.T("运行中"),
        "waiting" => LocalizationService.T("需要输入"),
        "failed" => LocalizationService.T("已阻塞"),
        "review" => LocalizationService.T("已完成"),
        "interrupted" => LocalizationService.T("已中止"),
        _ => LocalizationService.T("待机")
    };

    private static int StatePriority(string state) => state switch
    {
        "waiting" => 0,
        "failed" => 1,
        "running" => 2,
        "interrupted" => 3,
        "review" => 4,
        _ => 5
    };

    private static string Sanitize(string? text, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var value = Regex.Replace(text, @"!\[[^\]]*\]\([^\)]*\)", LocalizationService.T("[图片]"));
        value = Regex.Replace(value, @"\[([^\]]+)\]\([^\)]*\)", "$1");
        value = Regex.Replace(value, @"https?://\S+", LocalizationService.T("[链接]"));
        value = Regex.Replace(value, @"[A-Za-z]:\\[^\s，。；：]+", LocalizationService.T("[本地文件]"));
        value = value.Replace('`', ' ');
        value = Regex.Replace(value, @"\s+", " ").Trim();
        if (value.Length > maxLength)
            value = value[..maxLength].TrimEnd() + "…";
        return value;
    }

    private static bool IsInternalContextMessage(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return true;
        var trimmed = text.TrimStart();
        return trimmed.StartsWith("<environment_context", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("<app-context", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("<codex_internal_context", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("<recommended_plugins", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("<external_codex_apps_open_page", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("<permissions instructions", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("<user_instructions", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("<INSTRUCTIONS", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("<image>", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("# AGENTS.md instructions", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("# Files mentioned by the", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("# Chrome tabs:", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsDefaultTaskTitle(string? title) =>
        string.Equals(title, "Codex 任务", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(title, LocalizationService.T("Codex 任务"), StringComparison.OrdinalIgnoreCase);

    public void Dispose()
    {
        lock (_processGate)
        {
            _disposed = true;
            foreach (var process in _observedProcesses.Values) process.Dispose();
            _observedProcesses.Clear();
        }
        _watcher?.Dispose();
        _debounce.Dispose();
        _settleTimer.Dispose();
        _pollTimer.Dispose();
    }

    private sealed record SessionSnapshot(
        string ThreadId,
        string Title,
        string State,
        string Message,
        DateTimeOffset UpdatedAt);

    private sealed record CachedSnapshot(long Length, DateTime LastWriteTimeUtc, SessionSnapshot Snapshot);
}
