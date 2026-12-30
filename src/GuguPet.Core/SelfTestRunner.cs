using GuguPet.CursorPet;
using GuguPet.Platform;
using GuguPet.Rendering;

namespace GuguPet;

/// <summary>
/// Headless self-test suite embedded into the app (--self-test / --render-qa)
/// so macOS, Linux, and Windows CI runners validate real asset loading,
/// 3D/2D SkiaSharp rendering, 39-clip voice pack, state machine, and Pomodoro.
/// </summary>
public static class SelfTestRunner
{
    public sealed record SelfTestResult(bool Passed, IReadOnlyList<string> Checks, string? QaImagePath);

    public static SelfTestResult Run(IPlatformHost? host = null, string? renderQaPath = null)
    {
        var checks = new List<string>();
        bool allPass = true;

        void Check(string name, Func<string> fn)
        {
            try
            {
                var detail = fn();
                checks.Add($"PASS {name}: {detail}");
            }
            catch (Exception ex)
            {
                allPass = false;
                checks.Add($"FAIL {name}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        Check("locales", () =>
        {
            LocalizationService.Initialize("en-US");
            var count = LocalizationService.InstalledLanguages.Count;
            if (count < 3) throw new InvalidOperationException($"Expected >=3 locales, got {count}");
            var translated = LocalizationService.T("投喂饼干");
            if (string.IsNullOrWhiteSpace(translated) || translated == "投喂饼干")
                throw new InvalidOperationException($"en-US translation missing for '投喂饼干' (got '{translated}')");
            return $"{count} locales loaded, en-US ok";
        });

        Check("sound-pack-v2.1-39-clips", () =>
        {
            var builtInDir = Path.Combine(AppContext.BaseDirectory, "Assets", "sounds");
            var emptyUser = Path.Combine(Path.GetTempPath(), "gugupet-selftest-empty-" + Guid.NewGuid().ToString("N"));
            double clock = 0.0;
            var played = new List<(string EventKey, string ClipId)>();
            using var svc = new GuguSoundService(
                builtInDir,
                emptyUser,
                new NullAudioBackend(),
                () => clock,
                (ev, id) => played.Add((ev, id)),
                enablePlayback: false);

            var counts = svc.GetVoicePackClipCounts();
            int total = counts.Values.Sum();
            if (total != 39) throw new InvalidOperationException($"Expected 39 built-in voice clips, got {total}");

            // Hybrid mode check: clicks still use procedural tactile SFX while voice pack is ON
            svc.VoicePackEnabled = true;
            svc.Enabled = true;
            svc.Volume = 50;
            if (!svc.Play("click_pat")) throw new InvalidOperationException("click_pat failed in hybrid mode");
            if (!played[^1].ClipId.StartsWith("proc:", StringComparison.Ordinal))
                throw new InvalidOperationException($"Expected procedural click_pat, got {played[^1].ClipId}");

            // Exhaustive 39-clip shuffle bag check
            svc.Reload();
            var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (ev, expectedCount) in counts)
            {
                for (int i = 0; i < expectedCount; i++)
                {
                    clock += 20.0;
                    if (!svc.Play(ev)) throw new InvalidOperationException($"Failed to play {ev} #{i + 1}");
                    unique.Add(played[^1].ClipId);
                }
            }
            if (unique.Count != 39) throw new InvalidOperationException($"Expected 39 unique clips, got {unique.Count}");
            return $"39/39 clips verified, hybrid tactile SFX ok";
        });

        Check("pomodoro-lifecycle", () =>
        {
            var now = DateTimeOffset.UtcNow;
            int completed = 0;
            using var pomo = new PomodoroTimerService(1, 1, () => now, enableBackgroundTimer: false);
            pomo.PhaseCompleted += (_, count) => completed = count;
            pomo.StartFocus();
            if (pomo.Current.Phase != PomodoroPhase.Focus) throw new InvalidOperationException("Did not enter Focus");
            now = now.AddSeconds(61);
            pomo.Tick();
            if (completed != 1 || pomo.Current.Phase != PomodoroPhase.Break)
                throw new InvalidOperationException($"Expected Break after 1 focus session, got {pomo.Current.Phase}");
            return "Focus -> Break transition verified";
        });

        Check("controller-autonomous-and-cursor-follow", () =>
        {
            var ctrl = new BeanGuguController();
            ctrl.SetPosition(960, 540);
            var input = new BeanFrameInput
            {
                Time = 0.0,
                Dt = 1.0 / 60.0,
                PointerX = 960,
                PointerY = 540,
                AreaWidth = 1920,
                AreaHeight = 1080,
                Unit = 1.5f,
                FollowCursor = false,
                WorkLeft = 0,
                WorkTop = 0,
                WorkRight = 1920,
                WorkBottom = 1040,
                ExposedEdges = new[] { DisplayEdge.Left, DisplayEdge.Right, DisplayEdge.Top, DisplayEdge.Bottom },
                AutoRoam = true,
                RoamSpeed = 72,
                AnimationSpeed = 1.0,
                GazeEnabled = true,
                GazeHoldSeconds = 1.5
            };
            for (int f = 0; f < 30; f++)
            {
                input.Time += input.Dt;
                ctrl.Step(input);
            }
            input.FollowCursor = true;
            input.PointerX = 1100;
            input.PointerY = 600;
            for (int f = 0; f < 30; f++)
            {
                input.Time += input.Dt;
                ctrl.Step(input);
            }
            if (!double.IsFinite(ctrl.X) || !double.IsFinite(ctrl.Y))
                throw new InvalidOperationException("Controller produced non-finite coordinates");
            return $"60 frames stepped cleanly (state={ctrl.State})";
        });

        Check("diagnostics-sanitization", () =>
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var sample = $"Error reading {Path.Combine(home, "secret-folder", "file.txt")}";
            var clean = DiagnosticLogger.Sanitize(sample);
            if (!string.IsNullOrEmpty(home) && home.Length > 2 && clean.Contains(home, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("User profile path was not sanitized!");
            var report = DiagnosticLogger.BuildReport(host, host?.CreateAudioBackend(), new AppSettings(), 1.0, "Clay 3D");
            if (!report.Contains("GuguPet Cross-Platform Diagnostic Report", StringComparison.Ordinal))
                throw new InvalidOperationException("Diagnostic report header missing");
            return "sanitization & report ok";
        });

        string? qaOut = null;
        Check("skiasharp-3d-2d-render-qa", () =>
        {
            var target = string.IsNullOrWhiteSpace(renderQaPath)
                ? Path.Combine(Path.GetTempPath(), $"gugupet-render-qa-{Guid.NewGuid():N}.png")
                : renderQaPath;
            var qa = RenderQaGenerator.GenerateContactSheet(target);
            qaOut = qa.OutputPath;
            if (qa.NonEmptyTiles != qa.TotalTiles)
                throw new InvalidOperationException($"Only {qa.NonEmptyTiles}/{qa.TotalTiles} QA tiles rendered non-empty pixels");
            if (!File.Exists(qa.OutputPath) || new FileInfo(qa.OutputPath).Length < 30_000)
                throw new InvalidOperationException("QA PNG file too small or missing");
            if (string.IsNullOrWhiteSpace(renderQaPath))
                try { File.Delete(qa.OutputPath); } catch { }
            return $"{qa.NonEmptyTiles}/{qa.TotalTiles} tiles rendered ({qa.Width}x{qa.Height})";
        });

        return new SelfTestResult(allPass, checks, qaOut);
    }
}
