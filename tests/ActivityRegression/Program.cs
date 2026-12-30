using System.Reflection;
using System.Text.Json;
using GuguPet;

var directory = Path.Combine(Path.GetTempPath(), "GuguPet-activity-tests-" + Guid.NewGuid());
Directory.CreateDirectory(directory);
try
{
    using var watcher = new CodexActivityWatcher(Path.Combine(directory, "absent"), _ => { });
    var read = typeof(CodexActivityWatcher).GetMethod("ReadSessionSnapshot", BindingFlags.NonPublic | BindingFlags.Instance)!;

    string Event(string type, string? turn = "a", string envelope = "event_msg", string? message = null, DateTimeOffset? at = null) =>
        JsonSerializer.Serialize(new
        {
            timestamp = at ?? DateTimeOffset.UtcNow,
            type = envelope,
            payload = new { type, turn_id = turn, message, phase = "commentary", reason = "interrupted" }
        });

    string ResponseMessage(string role, string? phase, object[] content, DateTimeOffset? at = null) =>
        JsonSerializer.Serialize(new
        {
            timestamp = at ?? DateTimeOffset.UtcNow,
            type = "response_item",
            payload = new { type = "message", role, phase, content }
        });

    string ToolCall(string type, string name, string callId, DateTimeOffset? at = null) =>
        JsonSerializer.Serialize(new
        {
            timestamp = at ?? DateTimeOffset.UtcNow,
            type = "response_item",
            payload = new { type, name, call_id = callId, status = "completed" }
        });

    string ToolOutput(string type, string callId, DateTimeOffset? at = null) =>
        JsonSerializer.Serialize(new
        {
            timestamp = at ?? DateTimeOffset.UtcNow,
            type = "response_item",
            payload = new { type, call_id = callId, output = "ok" }
        });

    string ItemCompleted(string itemType, string? turn = "a", string? phase = null, DateTimeOffset? at = null) =>
        JsonSerializer.Serialize(new
        {
            timestamp = at ?? DateTimeOffset.UtcNow,
            type = "event_msg",
            payload = new { type = "item_completed", turn_id = turn, item = new { type = itemType, phase } }
        });

    object ReadSnapshot(string name, string? previousTitle, params string[] lines)
    {
        var path = Path.Combine(directory, name + ".jsonl");
        File.WriteAllLines(path, lines);
        return read.Invoke(watcher, new object?[] { new FileInfo(path), previousTitle })!;
    }

    void Check(string name, string expected, params string[] lines)
    {
        var snapshot = ReadSnapshot(name, "Regression", lines);
        var actual = (string)snapshot.GetType().GetProperty("State")!.GetValue(snapshot)!;
        if (actual != expected) throw new Exception($"{name}: expected {expected}, got {actual}");
        Console.WriteLine($"PASS {name}");
    }

    Check("manual-stop", "interrupted", Event("task_started"), Event("turn_aborted"));
    Check("stop-while-waiting", "interrupted", Event("task_started"), Event("approval_request"), Event("turn_aborted"));
    Check("buffered-progress", "interrupted", Event("task_started"), Event("turn_aborted"), Event("agent_message", message: "late"), Event("task_complete"));
    Check("tail-without-start", "interrupted", Event("turn_aborted"), Event("agent_message", message: "late"));
    Check("new-turn", "running", Event("task_started"), Event("turn_aborted"), Event("task_started", "b"));
    Check("new-user-input", "running", Event("task_started"), Event("turn_aborted"), Event("user_message", null, message: "continue"));
    Check("late-old-stop", "running", Event("task_started", "a"), Event("task_started", "b"), Event("turn_aborted", "a"));
    Check("internal-context", "interrupted", Event("turn_aborted"), Event("user_message", null, message: "<environment_context>"));
    Check("ordinary-completion", "review", Event("task_started"), Event("task_complete"));
    Check("ordinary-error", "failed", Event("task_started"), Event("error"));
    Check("non-event-abort", "running", Event("task_started"), Event("turn_aborted", envelope: "response_item"));

    // Newer Codex response_item + tool lifecycle regression tests.
    {
        var snap = ReadSnapshot(
            "new-response-item-user-commentary",
            null,
            ResponseMessage("developer", null, new object[] { new { type = "input_text", text = "system rules" } }),
            ResponseMessage("user", null, new object[]
            {
                new { type = "input_text", text = "# AGENTS.md instructions\n..." },
                new { type = "input_text", text = "<environment_context>win</environment_context>" }
            }),
            ResponseMessage("user", null, new object[]
            {
                new { type = "input_text", text = "# Files mentioned by the user:\nfoo.cs" },
                new { type = "input_text", text = "Fix long running watcher" }
            }),
            ResponseMessage("assistant", "commentary", new object[]
            {
                new { type = "output_text", text = "Inspecting session parser now" }
            }),
            ToolCall("custom_tool_call", "exec", "call-1"));
        var state = (string)snap.GetType().GetProperty("State")!.GetValue(snap)!;
        var title = (string)snap.GetType().GetProperty("Title")!.GetValue(snap)!;
        var message = (string)snap.GetType().GetProperty("Message")!.GetValue(snap)!;
        if (state != "running" || title != "Fix long running watcher" || !message.Contains("Inspecting session parser"))
            throw new Exception($"new-response-item-user-commentary failed: state={state}, title={title}, msg={message}");
        Console.WriteLine("PASS new-response-item-user-commentary");
    }

    Check(
        "new-response-item-final-answer-no-revive",
        "review",
        Event("task_started", "t1"),
        ResponseMessage("assistant", "commentary", new object[] { new { type = "output_text", text = "Working" } }),
        ResponseMessage("assistant", "final_answer", new object[] { new { type = "output_text", text = "All done" } }),
        Event("token_count", "t1"),
        ItemCompleted("AgentMessage", "t1", "final_answer"),
        Event("task_complete", "t1"),
        Event("thread_settings_applied", "t1"));

    Check(
        "new-developer-message-ignored",
        "interrupted",
        Event("task_started", "t1"),
        Event("turn_aborted", "t1"),
        ResponseMessage("developer", null, new object[] { new { type = "input_text", text = "internal" } }));

    Check(
        "tool-call-tail-without-start",
        "running",
        ToolCall("custom_tool_call", "exec", "c1"),
        ToolOutput("custom_tool_call_output", "c1"),
        ItemCompleted("CommandExecution", "t9"),
        ToolCall("function_call", "shell_command", "c2"));

    Check(
        "waiting-tool-call-stays-until-own-output",
        "waiting",
        Event("task_started", "t1"),
        ToolCall("custom_tool_call", "exec", "c-bg"),
        ToolCall("function_call", "request_user_input", "c-wait"),
        ToolOutput("custom_tool_call_output", "c-bg"));

    Check(
        "waiting-tool-call-resumes-on-own-output",
        "running",
        Event("task_started", "t1"),
        ToolCall("function_call", "request_user_input", "c-wait"),
        ToolOutput("function_call_output", "c-wait"));

    // Long-running live watcher tests (no fixed 30-minute timeout; process liveness & start-time guard).
    {
        var longDir = Path.Combine(directory, "long-running");
        Directory.CreateDirectory(longDir);
        var ninetyFiveMinAgo = DateTimeOffset.UtcNow.AddMinutes(-95);
        File.WriteAllLines(Path.Combine(longDir, "rollout-long.jsonl"), new[]
        {
            Event("task_started", "t-long", at: ninetyFiveMinAgo),
            ToolCall("custom_tool_call", "exec", "c-long", at: ninetyFiveMinAgo)
        });

        CodexActivityState? observedLong = null;
        using (var liveLong = new CodexActivityWatcher(longDir, s => observedLong = s, isRunning: () => true))
        {
            if (observedLong?.State != "running")
                throw new Exception($"long-running-no-30min-timeout: expected running, got {observedLong?.State}");
        }
        Console.WriteLine("PASS long-running-no-30min-timeout");

        CodexActivityState? observedClosed = null;
        using (var closedWatcher = new CodexActivityWatcher(longDir, s => observedClosed = s, isRunning: () => false))
        {
            if (observedClosed?.State != "idle")
                throw new Exception($"closed-codex-clears-running: expected idle, got {observedClosed?.State}");
        }
        Console.WriteLine("PASS closed-codex-clears-running");

        // Orphaned pre-start crashed session settles to idle once Codex restarted after it,
        // while a session started after Codex process start remains running indefinitely.
        var processStarted = DateTimeOffset.UtcNow.AddMinutes(-30);
        CodexActivityState? observedOrphan = null;
        using (var orphanWatcher = new CodexActivityWatcher(
            longDir,
            s => observedOrphan = s,
            observeProcess: () => new CodexProcessStatus(true, processStarted)))
        {
            if (observedOrphan?.State != "idle")
                throw new Exception($"orphaned-prestart-session-clears: expected idle, got {observedOrphan?.State}");
        }
        Console.WriteLine("PASS orphaned-prestart-session-clears");

        var processStartedEarlier = DateTimeOffset.UtcNow.AddMinutes(-120);
        CodexActivityState? observedAliveAfterStart = null;
        using (var aliveWatcher = new CodexActivityWatcher(
            longDir,
            s => observedAliveAfterStart = s,
            observeProcess: () => new CodexProcessStatus(true, processStartedEarlier)))
        {
            if (observedAliveAfterStart?.State != "running")
                throw new Exception($"long-session-after-process-start-alive: expected running, got {observedAliveAfterStart?.State}");
        }
        Console.WriteLine("PASS long-session-after-process-start-alive");
    }

    var idle = new CodexActivityState("idle", "", DateTimeOffset.UtcNow, "a", Array.Empty<CodexTaskSummary>());
    var running = idle with { State = "running", ThreadId = "b", Source = "dsh" };
    if (ActivityStateMerger.Merge(idle, running).State != "running") throw new Exception("Other active task was interrupted");
    Console.WriteLine("PASS other-active-source");
    await AntigravityTests.Run(directory, args.Contains("--antigravity-live"));

    var interruptedAnimation = AnimationCatalog.GetSequence("interrupted", reducedMotion: false);
    if (interruptedAnimation.LoopStartIndex != 8 || interruptedAnimation.Frames[0].Row != 19 ||
        interruptedAnimation.Frames[0].Sheet != SpriteSheetKind.IdleActions)
        throw new Exception("Interrupted animation is not a one-shot eight-frame idle-atlas row");
    Console.WriteLine("PASS interrupted-one-shot");

    foreach (var (state, row) in new[] { ("headphones", 20), ("drums", 21) })
    {
        var animation = AnimationCatalog.GetSequence(state, reducedMotion: false);
        if (!AnimationCatalog.IsIdleAction(state) || animation.Frames[0].Row != row ||
            animation.Frames[0].Sheet != SpriteSheetKind.IdleActions || animation.Frames.Count != 30)
            throw new Exception($"{state}: music action is not an eight-frame idle-atlas sequence");
        Console.WriteLine($"PASS {state}-idle-action");
    }

    var liveDirectory = Path.Combine(directory, "live");
    Directory.CreateDirectory(liveDirectory);
    File.WriteAllLines(Path.Combine(liveDirectory, "rollout-live.jsonl"),
        new[] { Event("task_started"), Event("turn_aborted") });
    using var settled = new ManualResetEventSlim();
    var observedInterrupted = false;
    using (var liveWatcher = new CodexActivityWatcher(liveDirectory, state =>
    {
        if (state.State == "interrupted") observedInterrupted = true;
        if (observedInterrupted && state.State == "idle") settled.Set();
    }))
    {
        if (!settled.Wait(TimeSpan.FromSeconds(5)))
            throw new Exception("Interrupted state did not settle to idle");
    }
    Console.WriteLine("PASS interrupted-settles");

    var musicState = new TaskCompletionSource<MusicPlaybackState>(
        TaskCreationOptions.RunContinuationsAsynchronously);
    using (var music = new MusicPlaybackService(state => musicState.TrySetResult(state)))
    {
        await music.SetEnabledAsync(true);
        var observed = await musicState.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (observed.Error is not null)
            throw new Exception($"Windows media-session bridge failed: {observed.Error}");
    }
    Console.WriteLine("PASS windows-media-session-bridge");

    // Dual-mode sound engine regression tests:
    //   Default (VoicePackEnabled=false) = classic procedural synth;
    //   Opt-in (VoicePackEnabled=true)   = curated 39 pure Guga/Gururu v2.1 clips on 5 selected events only.
    {
        var builtInSounds = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "Assets", "sounds"));
        if (!Directory.Exists(builtInSounds))
            throw new Exception($"Missing built-in Assets/sounds at {builtInSounds}");

        var userSounds = Path.Combine(directory, "user-sounds");
        Directory.CreateDirectory(userSounds);
        double fakeClock = 10.0;
        double fakeRoll = 0.05;
        var played = new List<(string Event, string ClipId)>();
        using var soundSvc = new GuguSoundService(
            builtInSounds,
            userSounds,
            clock: () => fakeClock,
            testPlaySink: (ev, id) => played.Add((ev, id)),
            enablePlayback: false,
            nextRandomDouble: () => fakeRoll);

        if (soundSvc.VoicePackEnabled)
            throw new Exception("VoicePackEnabled must default to false");
        if (soundSvc.Summary.BuiltInClipCount != 39 || soundSvc.Summary.CoveredEventCount != 5)
            throw new Exception($"sound-pack-manifest: expected 39 curated clips / 5 events, got {soundSvc.Summary.BuiltInClipCount}/{soundSvc.Summary.CoveredEventCount}");

        var expectedCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["task_complete"] = 7,
            ["roll"] = 15,
            ["dizzy"] = 4,
            ["pomodoro_done"] = 10,
            ["sleep_snore"] = 3
        };
        var loadedCounts = soundSvc.GetVoicePackClipCounts();
        if (loadedCounts.Count != expectedCounts.Count)
            throw new Exception($"sound-pack-groups mismatch: got {loadedCounts.Count}");
        foreach (var (evKey, expectedCount) in expectedCounts)
        {
            if (!loadedCounts.TryGetValue(evKey, out var actualCount) || actualCount != expectedCount)
                throw new Exception($"sound-pack-count mismatch for {evKey}: expected {expectedCount}, got {actualCount}");
        }
        Console.WriteLine("PASS sound-v2.1-39-clip-manifest");

        // 1. Default mode plays classic procedural synth (proc:*), deterministic (100% when off cooldown).
        if (!soundSvc.Play("head_pat") || played[^1].ClipId != "proc:head_pat")
            throw new Exception($"default-procedural-mode failed: {played.LastOrDefault()}");
        fakeRoll = 0.99;
        fakeClock += 2.0;
        if (!soundSvc.Play("head_pat")) throw new Exception("default-mode must trigger deterministically (probability disabled)");
        if (!soundSvc.Play("pomodoro_done") || played[^1].ClipId != "proc:pomodoro_done")
            throw new Exception("default-mode should include procedural pomodoro_done chime");
        if (!soundSvc.PlayPreview() || played[^1].ClipId != "proc:guga_call")
            throw new Exception("default-mode PlayPreview should play proc:guga_call");
        Console.WriteLine("PASS sound-default-classic-procedural-mode");

        // 2. Opt-in Voice Pack mode is hybrid:
        //    - Plays the 39 curated voice WAVs on the 5 vocal events (task_complete, roll, dizzy, pomodoro_done, sleep_snore).
        //    - Keeps lightweight procedural tactile SFX (proc:*) active for clicks, drags, cookies, petting, poking,
        //      jumping, landing, waving, pout, stretch, waiting/interrupted/failed, and instruments!
        //    - Leaves sleep_breath absent so sleep routes cleanly to the 3 soft sleep_snore voice clips.
        soundSvc.VoicePackEnabled = true;
        fakeRoll = 0.99;
        played.Clear();
        fakeClock += 5.0;
        if (soundSvc.HasEvent("sleep_breath"))
            throw new Exception("sleep_breath must stay absent so sleep routes to sleep_snore voice clips");
        foreach (var tactile in new[]
        {
            "click_pat", "click_tap", "click_both", "drag_cookie", "pet_drag",
            "cookie_eat", "head_pat", "belly_poke", "jump", "land",
            "guga_call", "angry_pout", "stretch_yawn",
            "task_waiting", "task_interrupted", "task_failed",
            "music_guitar", "music_drums"
        })
        {
            fakeClock += 8.0;
            if (!soundSvc.HasEvent(tactile) || !soundSvc.Play(tactile) || played[^1].ClipId != $"proc:{tactile}")
                throw new Exception($"voice-pack hybrid tactile SFX failed for {tactile}: {played.LastOrDefault()}");
        }
        Console.WriteLine("PASS sound-voice-pack-hybrid-click-drag-tactile-sfx");

        // 2b. Voice-over-synth shield: clicks/drags/pats MUST NOT cut off an active voice-pack clip,
        //     while a voice-pack clip (roll P1) CAN immediately follow a procedural click (P3) or drag (P2).
        played.Clear();
        fakeClock += 10.0;
        if (!soundSvc.Play("click_pat") || played[^1].ClipId != "proc:click_pat")
            throw new Exception("click_pat should play before roll");
        fakeClock += 0.02;
        if (!soundSvc.Play("roll") || !played[^1].ClipId.StartsWith("builtin:roll_", StringComparison.Ordinal))
            throw new Exception("P1 voice roll should immediately play over P3 procedural click_pat");
        fakeClock += 0.20;
        if (soundSvc.Play("click_pat") || soundSvc.Play("drag_cookie") || soundSvc.Play("pet_drag") || soundSvc.Play("head_pat"))
            throw new Exception("procedural click/drag/pat SFX must not interrupt an active voice-pack vocal clip");
        fakeClock += 3.0;
        if (!soundSvc.Play("pet_drag") || played[^1].ClipId != "proc:pet_drag")
            throw new Exception("pet_drag should resume cleanly after active voice clip finishes");
        Console.WriteLine("PASS sound-voice-shielded-from-tactile-sfx");

        // 3. Exhaustive 39-clip shuffle-bag coverage test:
        //    Every single one of the 39 WAVs across all 5 events MUST play once per full cycle (zero omissions!).
        soundSvc.Reload();
        played.Clear();
        var seenAll39 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (evKey, expectedCount) in expectedCounts)
        {
            var seenInGroup = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < expectedCount; i++)
            {
                fakeClock += 20.0;
                if (!soundSvc.Play(evKey))
                    throw new Exception($"shuffle-bag failed to play {evKey} at step {i}");
                var clipId = played[^1].ClipId;
                if (!seenInGroup.Add(clipId))
                    throw new Exception($"shuffle-bag duplicate within single cycle for {evKey}: {clipId}");
                seenAll39.Add(clipId);
            }
            for (int idx = 1; idx <= expectedCount; idx++)
            {
                var requiredId = $"builtin:{evKey}_{idx:D2}.wav";
                if (!seenInGroup.Contains(requiredId))
                    throw new Exception($"shuffle-bag omitted clip: {requiredId}");
            }
        }
        if (seenAll39.Count != 39)
            throw new Exception($"exhaustive 39-clip coverage failed: saw {seenAll39.Count}/39");
        Console.WriteLine("PASS sound-exhaustive-39-clip-zero-omission-coverage");

        // 4. Preview cycles cleanly through all 5 voice groups in order and records LastPlayedClipName.
        soundSvc.Reload();
        played.Clear();
        var expectedPreviewOrder = new[] { "task_complete", "roll", "dizzy", "pomodoro_done", "sleep_snore" };
        for (int i = 0; i < expectedPreviewOrder.Length; i++)
        {
            if (!soundSvc.PlayPreview())
                throw new Exception($"voice-preview failed at index {i}");
            if (played[^1].Event != expectedPreviewOrder[i])
                throw new Exception($"voice-preview order mismatch at {i}: expected {expectedPreviewOrder[i]}, got {played[^1].Event}");
            if (string.IsNullOrWhiteSpace(soundSvc.LastPlayedClipName) || !soundSvc.LastPlayedClipName.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                throw new Exception($"LastPlayedClipName invalid: {soundSvc.LastPlayedClipName}");
        }
        Console.WriteLine("PASS sound-preview-cycles-all-5-groups");

        // 5. Anti-repeat rotation across 2 full cycles of task_complete (14 plays, zero adjacent repeats).
        played.Clear();
        fakeRoll = 0.05;
        for (int i = 0; i < 14; i++)
        {
            fakeClock += 4.0;
            if (!soundSvc.Play("task_complete")) throw new Exception("task_complete failed to play");
        }
        for (int i = 1; i < played.Count; i++)
            if (played[i].ClipId == played[i - 1].ClipId)
                throw new Exception($"sound-anti-repeat failed at {i}: {played[i].ClipId}");
        Console.WriteLine("PASS sound-anti-repeat-across-cycles");

        // 6. P0 protection:
        //    (a) P0 pomodoro_done MUST NOT be interrupted 20ms later by P0 task_complete (celebrate-fireworks).
        //    (b) P0 task_complete MUST NOT be interrupted by P1 roll while playing.
        played.Clear();
        fakeClock += 10.0;
        if (!soundSvc.Play("pomodoro_done")) throw new Exception("pomodoro_done should play");
        fakeClock += 0.02;
        if (soundSvc.Play("task_complete")) throw new Exception("P0 task_complete (fireworks) must not cut off active P0 pomodoro_done");
        fakeClock += 3.0;
        if (!soundSvc.Play("task_complete")) throw new Exception("task_complete should play after pomodoro_done finishes");
        fakeClock += 0.10;
        if (soundSvc.Play("roll")) throw new Exception("P1 roll must not interrupt active P0 task_complete");
        fakeClock += 2.0;
        if (!soundSvc.Play("roll")) throw new Exception("roll should play after P0 finishes");
        Console.WriteLine("PASS sound-p0-pomodoro-and-priority-protection");

        // 7. System music anti-conflict mutes sleep_snore, while keeping roll audible.
        soundSvc.SystemMusicPlaying = true;
        fakeClock += 25.0;
        if (soundSvc.Play("sleep_snore")) throw new Exception("sleep_snore must mute during system music");
        if (!soundSvc.Play("roll")) throw new Exception("roll must remain audible during system music");
        soundSvc.SystemMusicPlaying = false;
        fakeClock += 25.0;
        if (!soundSvc.Play("sleep_snore")) throw new Exception("sleep_snore should play when system music stops");
        Console.WriteLine("PASS sound-system-music-anti-conflict");

        // 8. Category switches & master switch.
        soundSvc.AiAlertsEnabled = false;
        fakeClock += 10.0;
        if (soundSvc.Play("task_complete")) throw new Exception("AiAlertsEnabled=false should block task_complete");
        soundSvc.AiAlertsEnabled = true;
        soundSvc.Enabled = false;
        if (soundSvc.Play("roll", bypassCooldown: true)) throw new Exception("Enabled=false should block all playback");
        soundSvc.Enabled = true;
        Console.WriteLine("PASS sound-category-and-master-switches");

        // 9. Same-event long-tail cutoff protection (roll_11.wav = 2.454s) + user override + custom probability.
        File.Copy(Path.Combine(builtInSounds, "task_complete_01.wav"), Path.Combine(userSounds, "task_complete_01.wav"), overwrite: true);
        File.Copy(Path.Combine(builtInSounds, "roll_11.wav"), Path.Combine(userSounds, "roll_11.wav"), overwrite: true);
        File.WriteAllText(Path.Combine(userSounds, "pack.json"), """{"overrides":{"task_complete":{"probability":0.20}}}""");
        var reloaded = soundSvc.Reload();
        // Built-in had 39; replacing task_complete (7) and roll (15) with 1 custom each leaves 39 - 22 = 17 built-in + 2 custom.
        if (reloaded.CustomClipCount != 2 || reloaded.BuiltInClipCount != 17)
            throw new Exception($"sound-user-override count mismatch: custom={reloaded.CustomClipCount}, builtIn={reloaded.BuiltInClipCount}");
        played.Clear();
        fakeClock += 10.0;
        if (!soundSvc.Play("roll") || played[^1].ClipId != "custom:roll_11.wav")
            throw new Exception($"long-tail roll_11 did not play: {played.LastOrDefault()}");
        fakeClock += 0.70; // past 0.55s cooldown, still mid-tail of 2.454s roll_11.wav!
        if (soundSvc.Play("roll"))
            throw new Exception("same-event rapid re-scroll must not chop long-tail roll_11.wav mid-tail");
        if (!soundSvc.Play("dizzy"))
            throw new Exception("different P1 event (dizzy) should still be able to interrupt roll");
        fakeClock += 3.0;
        if (!soundSvc.Play("roll"))
            throw new Exception("roll should play cleanly after active clip finishes");

        played.Clear();
        fakeClock += 10.0;
        fakeRoll = 0.25;
        if (soundSvc.Play("task_complete")) throw new Exception("custom probability=0.20 should reject roll=0.25");
        fakeRoll = 0.15;
        if (!soundSvc.Play("task_complete")) throw new Exception("custom probability=0.20 should accept roll=0.15");
        if (played.Count != 1 || !played[0].ClipId.StartsWith("custom:", StringComparison.Ordinal))
            throw new Exception($"sound-user-override did not pick custom clip: {played.FirstOrDefault()}");
        Console.WriteLine("PASS sound-long-tail-protection-and-user-override");
    }

    // Pomodoro timer lifecycle tests (focus -> pause/resume -> complete -> auto break -> complete -> idle).
    {
        var now = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        var completions = new List<(PomodoroPhase Phase, int Count)>();
        using var pomo = new PomodoroTimerService(25, 5, () => now, enableBackgroundTimer: false);
        pomo.PhaseCompleted += (ph, c) => completions.Add((ph, c));

        pomo.StartFocus();
        if (pomo.Current.Phase != PomodoroPhase.Focus || pomo.Current.RemainingText != "25:00")
            throw new Exception($"pomodoro-start failed: {pomo.Current}");

        now = now.AddMinutes(10);
        pomo.Tick();
        if (pomo.Current.RemainingText != "15:00")
            throw new Exception($"pomodoro-tick failed: {pomo.Current.RemainingText}");

        pomo.TogglePause();
        now = now.AddMinutes(5);
        pomo.Tick();
        if (!pomo.Current.IsPaused || pomo.Current.RemainingText != "15:00")
            throw new Exception($"pomodoro-pause failed: {pomo.Current}");

        pomo.TogglePause();
        now = now.AddMinutes(15).AddSeconds(1);
        pomo.Tick();
        if (completions.Count != 1 || completions[0] != (PomodoroPhase.Focus, 1) ||
            pomo.Current.Phase != PomodoroPhase.Break || pomo.Current.CompletedSessions != 1)
            throw new Exception($"pomodoro-focus-complete failed: {pomo.Current}");

        now = now.AddMinutes(5).AddSeconds(1);
        pomo.Tick();
        if (completions.Count != 2 || completions[1] != (PomodoroPhase.Break, 1) ||
            pomo.Current.Phase != PomodoroPhase.Idle)
            throw new Exception($"pomodoro-break-complete failed: {pomo.Current}");

        pomo.StartFocus();
        pomo.Reset();
        if (pomo.Current.Phase != PomodoroPhase.Idle || pomo.Current.RemainingText != "25:00")
            throw new Exception($"pomodoro-reset failed: {pomo.Current}");
        Console.WriteLine("PASS pomodoro-focus-pause-break-lifecycle");
    }
}
finally { Directory.Delete(directory, recursive: true); }

namespace GuguPet
{
    internal static class LocalizationService
    {
        public static string T(string value) => value;
    }
}
