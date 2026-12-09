// AgentPad tests + preview renderer. No test framework needed (runs anywhere `dotnet` does).
//   dotnet run --project tests/AgentPad.Tests                 → run tests
//   dotnet run --project tests/AgentPad.Tests -- preview out/  → also write preview frames (see tools/preview.py)
namespace AgentPad.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text.Json;
    using System.Text.Json.Nodes;
    using AgentPad.Core;

    internal static class Program
    {
        private static Int32 _passed;
        private static readonly List<String> Failures = new();

        private static Int32 Main(String[] args)
        {
            Run(nameof(ParsesHookFile), ParsesHookFile);
            Run(nameof(BoardFillsKeysInOrder), BoardFillsKeysInOrder);
            Run(nameof(BoardKeepsAgentsOnTheirKey), BoardKeepsAgentsOnTheirKey);
            Run(nameof(BoardOverflowUsesKeyNine), BoardOverflowUsesKeyNine);
            Run(nameof(WaitingAgentSwapsInForLeastUrgent), WaitingAgentSwapsInForLeastUrgent);
            Run(nameof(OverflowPagesAndReturns), OverflowPagesAndReturns);
            Run(nameof(DeadProcessIsRemoved), DeadProcessIsRemoved);
            Run(nameof(InterruptedSubagentBecomesDone), InterruptedSubagentBecomesDone);
            Run(nameof(OldSubagentResultExpires), OldSubagentResultExpires);
            Run(nameof(FinishedSessionStaysGreenThenExpires), FinishedSessionStaysGreenThenExpires);
            Run(nameof(StoreReadsAndDeletesFiles), StoreReadsAndDeletesFiles);
            Run(nameof(HeatTracksActivity), HeatTracksActivity);
            Run(nameof(ParadeRunsWhenJobFinishes), ParadeRunsWhenJobFinishes);
            Run(nameof(GiantCatRandomlyAppearsWhenJobsRunning), GiantCatRandomlyAppearsWhenJobsRunning);
            Run(nameof(IdleComputerShowsPlayAndSnapBackOnInput), IdleComputerShowsPlayAndSnapBackOnInput);
            Run(nameof(NoShowWhileSomethingWaits), NoShowWhileSomethingWaits);
            Run(nameof(ControlDeckRendersAllCardsAtEverySize), ControlDeckRendersAllCardsAtEverySize);
            Run(nameof(RendersEveryStateAtEverySize), RendersEveryStateAtEverySize);
            Run(nameof(PngIsValid), PngIsValid);
            Run(nameof(AnimatedFlagMatchesState), AnimatedFlagMatchesState);
            Run(nameof(TextFitsAndClocksFormat), TextFitsAndClocksFormat);
            Run(nameof(TtyValidationBlocksInjection), TtyValidationBlocksInjection);
            Run(nameof(HubEndToEnd), HubEndToEnd);
            Run(nameof(ParentFireUsesSubagentActivity), ParentFireUsesSubagentActivity);
            Run(nameof(EmptyBoardShowsLaunchpadAndExitsOnAgent), EmptyBoardShowsLaunchpadAndExitsOnAgent);
            Run(nameof(LaunchpadAutoDetectsAppsAndQuotesSafely), LaunchpadAutoDetectsAppsAndQuotesSafely);
            Run(nameof(IdleRefreshSkipsRedundantKeyRedraws), IdleRefreshSkipsRedundantKeyRedraws);
            Run(nameof(OversizedSlotFilesAreSkipped), OversizedSlotFilesAreSkipped);
            Run(nameof(QuestionDeckAnswersViaKeypadAndDialpad), QuestionDeckAnswersViaKeypadAndDialpad);
            Run(nameof(SteeringStorePersistsModeAndEffort), SteeringStorePersistsModeAndEffort);
            Run(nameof(WorkspaceSummaryAndEntryBadgeRenderCleanly), WorkspaceSummaryAndEntryBadgeRenderCleanly);
            Run(nameof(HookBootstrapExtractsSafelyAndConfiguresIdempotently), HookBootstrapExtractsSafelyAndConfiguresIdempotently);
            Run(nameof(RenderingAllocatesZeroLohAndCachesDuplicateFrames), RenderingAllocatesZeroLohAndCachesDuplicateFrames);

            Console.WriteLine();
            Console.WriteLine($"{_passed} passed, {Failures.Count} failed");
            foreach (var f in Failures)
            {
                Console.WriteLine("  FAIL " + f);
            }

            if (args.Length >= 2 && args[0] == "preview")
            {
                Preview.Write(args[1]);
            }

            if (args.Length >= 2 && args[0] == "icon")
            {
                Preview.Icon(args[1]);
            }

            if (args.Length >= 1 && args[0] == "bench")
            {
                RunBench();
            }

            return Failures.Count == 0 ? 0 : 1;
        }

        private static void RunBench()
        {
            var b = new Board();
            var recs = new List<AgentRecord>
            {
                A("s1", AgentState.Running, 1000),
                A("s2", AgentState.Running, 1000),
                A("s3", AgentState.Running, 1000),
                A("s4", AgentState.Running, 1000),
                A("s5", AgentState.NeedsYou, 1000),
                A("s6", AgentState.Done, 1000),
            };
            foreach (var r in recs)
            {
                r.Beats.AddRange(new Int64[] { 995, 997, 999, 1000 });
            }

            b.Update(recs, 1001);
            var show = new Show(ShowKind.GiantCat, 1000, 7.2, 7);

            // Warmup JIT.
            for (var i = 0; i < 9; i++)
            {
                KeyFace.Render(b.Tiles[i], 116, 116, 1001.5, show, i);
            }

            GC.Collect(2, GCCollectionMode.Forced, true);
            var g0Before = GC.CollectionCount(0);
            var g2Before = GC.CollectionCount(2);
            var memBefore = GC.GetAllocatedBytesForCurrentThread();
            var sw = System.Diagnostics.Stopwatch.StartNew();

            // 50 ticks of normal 6-agent board + 50 ticks with GiantCat show (900 key renders total = ~10s at 10 FPS).
            for (var tick = 0; tick < 50; tick++)
            {
                var t = 1001.0 + (tick * 0.1);
                for (var i = 0; i < 9; i++)
                {
                    KeyFace.Render(b.Tiles[i], 116, 116, t, null, i);
                }
            }

            for (var tick = 0; tick < 50; tick++)
            {
                var t = 1001.0 + (tick * 0.1);
                for (var i = 0; i < 9; i++)
                {
                    KeyFace.Render(b.Tiles[i], 116, 116, t, show, i);
                }
            }

            sw.Stop();
            var allocMb = (GC.GetAllocatedBytesForCurrentThread() - memBefore) / (1024.0 * 1024.0);
            var g0 = GC.CollectionCount(0) - g0Before;
            var g2 = GC.CollectionCount(2) - g2Before;
            Console.WriteLine($"BENCH 900 key renders: {sw.Elapsed.TotalMilliseconds:F1} ms | {allocMb:F2} MB allocated | Gen0={g0} Gen2/LOH={g2}");
        }

        private static void Run(String name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine("  ok   " + name);
            }
            catch (Exception ex)
            {
                Failures.Add($"{name}: {ex.Message}");
                Console.WriteLine("  FAIL " + name + ": " + ex.Message);
            }
        }

        private static void Assert(Boolean cond, String msg)
        {
            if (!cond)
            {
                throw new Exception(msg);
            }
        }

        internal static AgentRecord A(String key, AgentState st, Int64 ts = 1000, String session = null, Boolean sub = false, Int64 since = 0, Int32 pid = 0) =>
            new AgentRecord
            {
                Key = key, Tool = "claude", Session = session ?? key, IsSubagent = sub, Project = "proj-" + key,
                AgentType = sub ? "worker" : "", State = st, Ts = ts, Since = since == 0 ? ts : since, Pid = pid,
            };

        private static String[] Keys(Board b) => b.Tiles.Select(t => t.Kind == TileKind.Agent ? t.Agent.Key : t.Kind.ToString()).ToArray();

        // ── tests ───────────────────────────────────────────────────────────────

        private static void ParsesHookFile()
        {
            var json = "{\"tool\":\"codex\",\"kind\":\"subagent\",\"session\":\"s1\",\"agent\":\"a1\",\"agent_type\":\"reviewer\",\"project\":\"api\"," +
                       "\"state\":\"needs_you\",\"event\":\"PermissionRequest\",\"detail\":\"Bash\",\"tty\":\"/dev/ttys004\",\"pid\":\"4242\",\"ts\":1700,\"since\":1690,\"beats\":[1680,1685]}";
            var r = AgentRecord.Parse("s1--a1", json);
            Assert(r.Tool == "codex" && r.IsSubagent && r.AgentType == "reviewer" && r.Title == "reviewer", "fields");
            Assert(r.State == AgentState.NeedsYou && r.Pid == 4242 && r.Since == 1690 && r.Beats.Count == 2, "state/pid/since/beats");
            Assert(KeyFace.Subtitle(r) == "Allow? Bash", "subtitle: " + KeyFace.Subtitle(r));
        }

        private static void BoardFillsKeysInOrder()
        {
            var b = new Board();
            b.Update(new[] { A("a", AgentState.Running), A("b", AgentState.Done) }, 1000);
            var k = Keys(b);
            Assert(k[0] == "a" && k[1] == "b" && k[2] == "Empty", String.Join(",", k));
        }

        private static void BoardKeepsAgentsOnTheirKey()
        {
            var b = new Board();
            b.Update(new[] { A("a", AgentState.Running), A("b", AgentState.Running), A("c", AgentState.Running) }, 1000);
            // b finishes, a starts needing you, d arrives: nobody should move.
            b.Update(new[] { A("a", AgentState.NeedsYou), A("b", AgentState.Done), A("c", AgentState.Running), A("d", AgentState.Running) }, 1001);
            var k = Keys(b);
            Assert(k[0] == "a" && k[1] == "b" && k[2] == "c" && k[3] == "d", String.Join(",", k));
            // b disappears: its key frees up, the others stay put, and the next newcomer takes it.
            b.Update(new[] { A("a", AgentState.NeedsYou), A("c", AgentState.Running), A("d", AgentState.Running), A("e", AgentState.Running) }, 1002);
            k = Keys(b);
            Assert(k[0] == "a" && k[1] == "e" && k[2] == "c" && k[3] == "d", String.Join(",", k));
        }

        private static void BoardOverflowUsesKeyNine()
        {
            var b = new Board();
            var list = Enumerable.Range(0, 11).Select(i => A("x" + i, AgentState.Running, 1000 + i)).ToList();
            b.Update(list, 2000);
            Assert(b.Tiles[8].Kind == TileKind.Overflow, "key 9 should be overflow");
            Assert(b.Tiles[8].Hidden.Count == 3, "hidden count " + b.Tiles[8].Hidden.Count);
            Assert(b.Tiles.Take(8).All(t => t.Kind == TileKind.Agent), "keys 1-8 hold agents");
        }

        private static void WaitingAgentSwapsInForLeastUrgent()
        {
            // Agents arrive one at a time, so keys 1-9 fill in order.
            var b = new Board();
            var list = new List<AgentRecord>();
            for (var i = 0; i < 9; i++)
            {
                list.Add(A("r" + i, AgentState.Running, 1000 + i));
                b.Update(list, 1500 + i);
            }

            // Two more arrive: key 9 becomes the overflow key. Equal urgency, so nobody is displaced.
            list.Add(A("h1", AgentState.Running, 1100));
            list.Add(A("h2", AgentState.Running, 1101));
            b.Update(list, 2000);
            var before = Keys(b);
            Assert(String.Join(",", before) == "r0,r1,r2,r3,r4,r5,r6,r7,Overflow", "overflow setup: " + String.Join(",", before));

            // h2 now needs you: it takes the key of the least urgent visible agent (oldest running = r0).
            var list2 = list.Select(r => r.Key == "h2" ? A("h2", AgentState.NeedsYou, 1200) : r).ToList();
            b.Update(list2, 2001);
            var after = Keys(b);
            Assert(after[0] == "h2", "waiting agent should take r0's key: " + String.Join(",", after));
            for (var i = 0; i < 8; i++)
            {
                if (i != 0)
                {
                    Assert(before[i] == after[i], $"key {i} moved: {before[i]} → {after[i]}");
                }
            }
        }

        private static void OverflowPagesAndReturns()
        {
            var b = new Board();
            var list = Enumerable.Range(0, 12).Select(i => A("x" + i, AgentState.Running, 1000 + i)).ToList();
            b.Update(list, 2000);
            var first = Keys(b);
            b.NextPage(2001);
            b.Update(list, 2001);
            Assert(b.Page == 1 && b.Tiles[8].OnLaterPage, "page 2");
            var hidden = b.Tiles.Take(8).Where(t => t.Kind == TileKind.Agent).Select(t => t.Agent.Key).ToList();
            Assert(hidden.Count == 4 && hidden.All(h => !first.Contains(h)), "page 2 shows the hidden agents");
            b.NextPage(2002);
            b.Update(list, 2002);
            Assert(b.Page == 0, "wraps back to page 1");
            b.NextPage(2003);
            b.Update(list, 2003 + 30);
            Assert(b.Page == 0, "times out back to page 1");
        }

        private static void DeadProcessIsRemoved()
        {
            var keep = SlotStore.Apply(new List<AgentRecord> { A("a", AgentState.Running, pid: 11), A("b", AgentState.Running, pid: 12) },
                1000, pid => pid == 11, out var expired);
            Assert(keep.Count == 1 && keep[0].Key == "a" && expired.SequenceEqual(new[] { "b" }), "dead pid expired");
        }

        private static void InterruptedSubagentBecomesDone()
        {
            var parent = A("s", AgentState.Done, ts: 1050);
            var sub = A("s--1", AgentState.Running, ts: 1000, session: "s", sub: true);
            var keep = SlotStore.Apply(new List<AgentRecord> { parent, sub }, 1060, _ => true, out _);
            Assert(keep.Single(r => r.Key == "s--1").State == AgentState.Done, "sub-agent should be done");
        }

        private static void OldSubagentResultExpires()
        {
            var sub = A("s--1", AgentState.Done, ts: 1000, session: "s", sub: true);
            SlotStore.Apply(new List<AgentRecord> { sub }, 1000 + 46, _ => true, out var expired);
            Assert(expired.Contains("s--1"), "sub-agent done box expires after 45s");
        }

        private static void FinishedSessionStaysGreenThenExpires()
        {
            var stillGreen = SlotStore.Apply(new List<AgentRecord> { A("s", AgentState.Done, ts: 1000) }, 1000 + 30, _ => true, out var notYet);
            Assert(notYet.Count == 0 && stillGreen.Count == 1 && stillGreen[0].State == AgentState.Done, "session stays green during DoneSeconds window");

            var afterTtl = SlotStore.Apply(new List<AgentRecord> { A("s", AgentState.Done, ts: 1000) }, 1000 + 46, _ => true, out var expired);
            Assert(afterTtl.Count == 0 && expired.SequenceEqual(new[] { "s" }), "finished session disappears after 45s instead of piling up");
        }

        private static void StoreReadsAndDeletesFiles()
        {
            var dir = Path.Combine(Path.GetTempPath(), "agentpad-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "good.json"), "{\"tool\":\"claude\",\"kind\":\"session\",\"session\":\"good\",\"state\":\"running\",\"ts\":100000}");
            File.WriteAllText(Path.Combine(dir, "stale.json"), "{\"tool\":\"claude\",\"kind\":\"session\",\"session\":\"stale\",\"state\":\"running\",\"ts\":1}");
            File.WriteAllText(Path.Combine(dir, "broken.json"), "{not json");
            var store = new SlotStore(dir, () => 100010, _ => true);
            var list = store.Load();
            Assert(list.Count == 1 && list[0].Key == "good", "loads only the good record");
            Assert(!File.Exists(Path.Combine(dir, "stale.json")), "stale file deleted");
            Assert(File.Exists(Path.Combine(dir, "broken.json")), "unparseable file left alone");
            Directory.Delete(dir, true);
        }

        private static void HeatTracksActivity()
        {
            var busy = Whimsy.Heat(new List<Int64> { 990, 993, 996, 999 }, 1000);
            var quiet = Whimsy.Heat(new List<Int64> { 900 }, 1000);
            var none = Whimsy.Heat(new List<Int64>(), 1000);
            Assert(busy > 0.85 && quiet < 0.2 && none < busy, $"busy {busy:0.00} quiet {quiet:0.00} none {none:0.00}");
        }

        private static void ParadeRunsWhenJobFinishes()
        {
            var ch = new Choreographer(1);
            var b = new Board();
            // Fill 8 keys so key index 4 (5th button, middle of the middle row!) holds agent "e".
            var initial = Enumerable.Range(0, 8)
                .Select(i => A(((Char)('a' + i)).ToString(), AgentState.Running))
                .ToArray();
            b.Update(initial, 1000);
            ch.Update(b.Tiles, 1000);
            Assert(ch.Current == null, "no immediate show on start");

            // Agent "e" on key index 4 (middle button -> row 1) finishes while others keep running:
            // George & Willow run ONLY across the middle row buttons (keys 3, 4, 5)!
            initial[4] = A("e", AgentState.Done);
            b.Update(initial, 1001);
            ch.Update(b.Tiles, 1001);
            Assert(ch.Current?.Kind == ShowKind.CatParade, "parade when middle job finishes: " + ch.Current?.Kind);
            Assert(ch.Current.Rows != null && ch.Current.Rows.SequenceEqual(new[] { 1 }),
                "middle button finish targets row 1: " + String.Join(",", ch.Current.Rows ?? Array.Empty<Int32>()));
            Assert(Math.Abs(ch.Current.Duration - ShowRenderer.ParadeRowSeconds) < 0.01, "1-row duration: " + ch.Current.Duration);

            var middleOverlays = 0;
            for (var k = 0; k < 9; k++)
            {
                // At t=1003.3 (halfway through the 4.6s middle-row parade), George & Willow are right across the middle row!
                var frame = KeyFace.Render(b.Tiles[k], 116, 116, 1003.3, ch.Current, k);
                var inMiddleRow = k >= 3 && k <= 5;
                Assert(ch.Current.AffectsKey(k) == inMiddleRow, $"AffectsKey({k})");
                if (!inMiddleRow)
                {
                    Assert(frame.OverlayPng == null, $"no OverlayPng outside middle row on key {k}");
                }
                else if (frame.OverlayPng != null)
                {
                    middleOverlays++;
                }
            }

            Assert(middleOverlays >= 1, "cats drawn on middle row buttons");

            // Mid-parade, agent "h" on key index 7 (bottom row -> row 2) also finishes: row 2 queues right behind row 1!
            initial[7] = A("h", AgentState.Done);
            b.Update(initial, 1002);
            ch.Update(b.Tiles, 1002);
            Assert(ch.Current.Rows.SequenceEqual(new[] { 1, 2 }), "appended bottom row: " + String.Join(",", ch.Current.Rows));
            Assert(Math.Abs(ch.Current.Duration - (2 * ShowRenderer.ParadeRowSeconds)) < 0.01, "2-row duration");

            ch.Update(b.Tiles, 1001 + 12);
            Assert(ch.Current == null, "show ends");

            // Manual preview Play() with no row filter still runs across all 3 rows.
            ch.Play(ShowKind.CatParade, 1020);
            Assert(ch.Current.Rows == null && ch.Current.AffectsKey(0) && ch.Current.AffectsKey(4) && ch.Current.AffectsKey(8), "full-pad preview");
        }

        private static void GiantCatRandomlyAppearsWhenJobsRunning()
        {
            var ch = new Choreographer(1);
            var b = new Board();
            // Even 1 running agent alongside Done/Idle sessions gets random Giant George visits!
            var mixed = new[] { A("a", AgentState.Running), A("b", AgentState.Done), A("c", AgentState.Idle) };
            b.Update(mixed, 1000);
            ch.Update(b.Tiles, 1000);
            ch.Update(b.Tiles, 1000 + Choreographer.FirstRunningMin - 1);
            Assert(ch.Current == null, "not before min delay");
            ch.Update(b.Tiles, 1000 + Choreographer.FirstRunningMax + 1);
            Assert(ch.Current?.Kind == ShowKind.GiantCat, "giant George appears while running: " + ch.Current?.Kind);

            var second = 1000 + Choreographer.FirstRunningMax + Choreographer.RunningMaxGap + 20;
            ch.Update(b.Tiles, second);
            Assert(ch.Current?.Kind == ShowKind.GiantCat, "giant George visits again while still running: " + ch.Current?.Kind);
        }

        private static void IdleComputerShowsPlayAndSnapBackOnInput()
        {
            var ch = new Choreographer(2);
            var b = new Board();
            b.Update(Array.Empty<AgentRecord>(), 2000, Launchpad.Resolve(null, _ => true));

            // Disabled: never plays when idle.
            ch.Update(b.Tiles, 2000, idleShowsEnabled: false, systemIdleSeconds: 600, idleThresholdSeconds: 120);
            Assert(ch.Current == null, "idle shows disabled");

            // Enabled, below threshold: no show.
            ch.Update(b.Tiles, 2001, idleShowsEnabled: true, systemIdleSeconds: 45, idleThresholdSeconds: 120);
            Assert(ch.Current == null, "not idle long enough yet");

            // Crosses threshold: George visits automatically!
            ch.Update(b.Tiles, 2120, idleShowsEnabled: true, systemIdleSeconds: 125, idleThresholdSeconds: 120);
            Assert(ch.Current != null && ch.IsIdleShowActive, "idle show started");

            // User touches mouse/keyboard mid-show: snaps back immediately!
            Assert(ch.CancelIfUserActive(0.2) && ch.Current == null, "snaps back immediately on user input");
        }

        private static void NoShowWhileSomethingWaits()
        {
            var ch = new Choreographer(1);
            var b = new Board();
            b.Update(new[] { A("a", AgentState.Running) }, 1000);
            ch.Update(b.Tiles, 1000);
            ch.Update(b.Tiles, 1000 + Choreographer.FirstRunningMax + 1);
            Assert(ch.Current?.Kind == ShowKind.GiantCat, "running show started");

            // The moment an agent needs you, even an active show is cancelled immediately!
            b.Update(new[] { A("a", AgentState.Running), A("c", AgentState.NeedsYou) }, (Int64)(1000 + Choreographer.FirstRunningMax + 2));
            ch.Update(b.Tiles, 1000 + Choreographer.FirstRunningMax + 2);
            Assert(ch.Current == null, "active show cancelled immediately when something waits");

            b.Update(new[] { A("a", AgentState.Done), A("c", AgentState.NeedsYou) }, 2000);
            ch.Update(b.Tiles, 2000);
            Assert(ch.Current == null, "no parade while something waits");
        }

        private static void ControlDeckRendersAllCardsAtEverySize()
        {
            var specs = new[]
            {
                ControlDeck.Waiting(new WorkspaceSummary(2, 0, false, 1, false, "", 1)),
                ControlDeck.Waiting(new WorkspaceSummary(1, 2, true, 0, true, "auth", 0)),
                ControlDeck.AcceptRecommended(true, 1),
                ControlDeck.ConfirmChoice(false),
                ControlDeck.ClearFinished(3),
                ControlDeck.Autonomy("plan"),
                ControlDeck.Autonomy("careful"),
                ControlDeck.Autonomy("standard"),
                ControlDeck.Autonomy("autopilot"),
                ControlDeck.Effort("fast"),
                ControlDeck.Effort("balanced"),
                ControlDeck.Effort("deep"),
                ControlDeck.Effort("max"),
                ControlDeck.IdleCats(true, 120),
                ControlDeck.IdleCats(false, 120),
                ControlDeck.Motion(true, 10),
                ControlDeck.Motion(false, 0),
                ControlDeck.SetupHooks(-1),
                ControlDeck.SetupHooks(5),
                ControlDeck.ShowPreview("giant"),
                ControlDeck.ShowPreview("parade"),
                ControlDeck.ExitWorkspace(),
            };

            foreach (var size in new[] { 116, 96, 80 })
            {
                foreach (var spec in specs)
                {
                    var f = KeyFace.RenderControl(spec, size, size);
                    Assert(f.Png != null && f.Png.Length > 100, $"control png {spec.Header}");
                    Assert(f.Texts.All(t => t.X >= 0 && t.Y >= 0 && t.X + t.W <= size + 1 && t.Y + t.H <= size + 1),
                        $"control text fits at {size}px: {spec.Header}/{spec.Title}");
                }
            }
        }

        private static IEnumerable<Tile> AllTiles(Int64 now)
        {
            foreach (AgentState st in Enum.GetValues(typeof(AgentState)))
            {
                foreach (var sub in new[] { false, true })
                {
                    var r = A("k" + st + sub, st, ts: now - 5, sub: sub, since: now - 5);
                    r.Beats.AddRange(new Int64[] { now - 3, now - 1 });
                    yield return new Tile { Kind = TileKind.Agent, Agent = r };
                }
            }

            yield return Tile.Empty;
            yield return new Tile { Kind = TileKind.Overflow, Hidden = new[] { A("h", AgentState.NeedsYou), A("i", AgentState.Running) } };
            yield return new Tile { Kind = TileKind.Overflow, OnLaterPage = true };
            foreach (var spec in Launchpad.AllBuiltIns)
            {
                yield return new Tile { Kind = TileKind.Launcher, Launcher = spec };
            }

            var progRec = A("prog", AgentState.Running, ts: now - 5, since: now - 5);
            progRec.Progress = 64;
            yield return new Tile { Kind = TileKind.Agent, Agent = progRec, Selected = true };

            var q = QuestionPrompt.Parse("q1", "{\"question\":\"Auth token storage?\",\"project\":\"myapp\",\"tool\":\"claude\",\"options\":[\"HttpOnly Cookie\",\"LocalStorage\",\"In-Memory\"],\"recommended\":0}");
            foreach (var qt in Board.BuildQuestionTiles(q, 0))
            {
                yield return qt;
            }
        }

        private static void RendersEveryStateAtEverySize()
        {
            foreach (var size in new[] { 116, 96, 80 })
            {
                foreach (var tile in AllTiles(1000))
                {
                    foreach (var show in new[] { null, new Show(ShowKind.GiantCat, 997.5, 7.2, 3), new Show(ShowKind.CatParade, 998, 6.6, 3), new Show(ShowKind.Confetti, 999, 4.2, 3), new Show(ShowKind.ShootingStar, 999.5, 2.8, 3) })
                    {
                        for (var key = 0; key < 9; key += 4)
                        {
                            var f = KeyFace.Render(tile, size, size, 1000.25, show, key);
                            Assert(f.Png != null && f.Png.Length > 100, "png");
                            Assert(f.Texts.All(t => t.X >= 0 && t.Y >= 0 && t.X + t.W <= size + 1 && t.Y + t.H <= size + 1), $"text inside key at {size}px");
                        }
                    }
                }
            }
        }

        private static void PngIsValid()
        {
            using var c = new Canvas(4, 3);
            c.Clear(new Rgba(10, 20, 30));
            foreach (var png in new[] { c.ToPng(), c.ToFastPng() })
            {
                Assert(png[0] == 0x89 && png[1] == (Byte)'P' && png[2] == (Byte)'N' && png[3] == (Byte)'G', "signature");

                static UInt32 ReadU32(Byte[] b, Int32 o) => ((UInt32)b[o] << 24) | ((UInt32)b[o + 1] << 16) | ((UInt32)b[o + 2] << 8) | b[o + 3];
                var w = ReadU32(png, 16);
                var h = ReadU32(png, 20);
                Assert(w == 4 && h == 3 && png[24] == 8 && png[25] == 6, $"IHDR {w}x{h} bd={png[24]} ct={png[25]}");

                using var idat = new MemoryStream();
                var pos = 8;
                var sawIend = false;
                while (pos < png.Length)
                {
                    var len = (Int32)ReadU32(png, pos);
                    var kind = System.Text.Encoding.ASCII.GetString(png, pos + 4, 4);
                    if (kind == "IDAT")
                    {
                        idat.Write(png, pos + 8, len);
                    }
                    else if (kind == "IEND")
                    {
                        sawIend = true;
                    }

                    pos += 12 + len;
                }

                Assert(sawIend && pos == png.Length, "chunks aligned to IEND");
                idat.Position = 0;
                using var zs = new System.IO.Compression.ZLibStream(idat, System.IO.Compression.CompressionMode.Decompress);
                using var rawStream = new MemoryStream();
                zs.CopyTo(rawStream);
                var raw = rawStream.ToArray();
                Assert(raw.Length == 3 * ((4 * 4) + 1), "scanline byte count: " + raw.Length);
                Assert(raw[0] == 0 && raw[1] == 10 && raw[2] == 20 && raw[3] == 30 && raw[4] == 255,
                    $"pixel(0,0)=({raw[1]},{raw[2]},{raw[3]},{raw[4]})");
            }
        }

        private static void AnimatedFlagMatchesState()
        {
            Boolean Anim(AgentState st, Double inState = 5) =>
                KeyFace.Render(new Tile { Kind = TileKind.Agent, Agent = A("x", st, ts: 1000, since: 1000) }, 116, 116, 1000 + inState).Animated;
            Assert(Anim(AgentState.Running) && Anim(AgentState.NeedsYou) && Anim(AgentState.Error), "running / needs you / error animate");
            Assert(Anim(AgentState.Done, 0.3) && !Anim(AgentState.Done, 30), "done animates only while sparkling");
            Assert(!Anim(AgentState.Idle), "idle is static");
            Assert(!KeyFace.Render(new Tile { Kind = TileKind.Launcher, Launcher = Launchpad.GetById("claude") }, 116, 116, 1000).Animated, "launcher is static");
        }

        private static void TextFitsAndClocksFormat()
        {
            Assert(KeyFace.Fit("short", 100, 14) == "short", "short text untouched");
            var f = KeyFace.Fit("a-very-long-project-name-that-wont-fit", 100, 14);
            Assert(f.EndsWith("…") && f.Length <= 13, "truncated: " + f);
            Assert(KeyFace.Clock(75) == "1:15" && KeyFace.Clock(3725) == "1h02", "clock");
            Assert(KeyFace.Ago(30) == "just now" && KeyFace.Ago(300) == "5m ago", "ago");
        }

        private static void TtyValidationBlocksInjection()
        {
            Assert(TerminalFocus.IsValidTty("/dev/ttys004"), "valid mac tty");
            Assert(!TerminalFocus.IsValidTty("/dev/ttys004\" & do shell script \"rm -rf ~"), "injection rejected");
            Assert(!TerminalFocus.IsValidTty(""), "empty rejected");
        }

        private static void ParentFireUsesSubagentActivity()
        {
            var parent = A("s", AgentState.Running, ts: 900);
            var sub = A("s--1", AgentState.Running, ts: 999, session: "s", sub: true);
            sub.Beats.AddRange(new Int64[] { 995, 998 });
            var keep = SlotStore.Apply(new List<AgentRecord> { parent, sub }, 1000, _ => true, out _);
            Assert(keep.Single(r => r.Key == "s").Beats.SequenceEqual(new Int64[] { 995, 998 }), "parent inherits sub-agent beats");
        }

        private static void HubEndToEnd()
        {
            var dir = Path.Combine(Path.GetTempPath(), "agentpad-hub-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            void Put(String key, String state, Int64 ts) => File.WriteAllText(Path.Combine(dir, key + ".json"),
                $"{{\"tool\":\"claude\",\"kind\":\"session\",\"session\":\"{key}\",\"project\":\"{key}\",\"state\":\"{state}\",\"ts\":{ts},\"since\":{ts}}}");
            Put("one", "running", 5000);
            Put("two", "needs_you", 5001);
            Put("three", "done", 5002);
            var now = 5010.0;
            var hub = new AgentHub(new SlotStore(dir, () => (Int64)now, _ => true), () => now, idleSeconds: () => 0);
            var changed = new HashSet<Int32>();
            var waitingEvents = 0;
            hub.KeyChanged += k => changed.Add(k);
            hub.WaitingChanged += () => waitingEvents++;
            hub.Refresh();
            Assert(changed.Count == 9 && hub.WaitingCount == 1 && waitingEvents == 1, $"refresh events {changed.Count}/{hub.WaitingCount}/{waitingEvents}");
            var titles = Enumerable.Range(0, 9).Select(i => hub.Render(i, 116, 116).Texts.Select(t => t.Text).ToList()).ToList();
            Assert(titles.Count(t => t.Contains("one") || t.Contains("two") || t.Contains("three")) == 3, "three agents drawn");
            Assert(hub.FocusNextWaiting(), "a waiting agent exists");
            Assert(hub.ClearFinished() == 1 && !File.Exists(Path.Combine(dir, "three.json")), "clear removes the done agent");
            Directory.Delete(dir, true);
        }

        private static void EmptyBoardShowsLaunchpadAndExitsOnAgent()
        {
            var b = new Board();
            var launchers = Launchpad.Resolve(null, _ => true, isWindows: false);
            b.Update(Array.Empty<AgentRecord>(), 1000, launchers);
            Assert(b.Tiles.All(t => t.Kind == TileKind.Launcher), "all 9 keys are launchers when empty");
            var ids = b.Tiles.Select(t => t.Launcher.Id).ToArray();
            Assert(String.Join(",", ids) == "claude,agy,codex,copilot,gemini,cursor,vscode,iterm,terminal", "default order: " + String.Join(",", ids));

            // A newly started session (even in idle SessionStart state) exits the launchpad immediately.
            b.Update(new[] { A("s1", AgentState.Idle, ts: 1000, since: 1000) }, 1005, launchers);
            Assert(b.Tiles[0].Kind == TileKind.Agent && b.Tiles[0].Agent.Key == "s1" && b.Tiles[1].Kind == TileKind.Empty, "active board shown");

            // Once all sessions have been idle for over 15 minutes, the launchpad returns.
            b.Update(new[] { A("s1", AgentState.Idle, ts: 1000, since: 1000) }, 1000 + 905, launchers);
            Assert(b.Tiles.All(t => t.Kind == TileKind.Launcher), "dormant idle board returns to launchpad");
        }

        private static void LaunchpadAutoDetectsAppsAndQuotesSafely()
        {
            var ghosttyList = Launchpad.Resolve(null, app => app == "Ghostty", isWindows: false);
            Assert(ghosttyList[7].Id == "ghostty", "slot 8 picks Ghostty when iTerm2 isn't installed: " + ghosttyList[7].Id);

            var custom = Launchpad.Resolve(new[] { "claude", "copilot", "my-agent" }, _ => false);
            Assert(custom.Count == 3 && custom[1].Target.Contains("gh copilot") && custom[2].Title == "My-agent", "custom launchers");

            var quoted = Launchpad.BuildShellCommand(Launchpad.GetById("claude"), "/tmp/dir with 'quotes' $(evil)");
            Assert(quoted.StartsWith("cd '/tmp/dir with '\\''quotes'\\'' $(evil)' && "), "safe POSIX single-quoting: " + quoted);

            var winList = Launchpad.Resolve(null, _ => false, isWindows: true);
            Assert(winList[7].Id == "wt" && winList[8].Id == "pwsh", $"windows defaults: {winList[7].Id},{winList[8].Id}");
            var psQuoted = Launchpad.BuildPowerShellCommand(Launchpad.GetById("claude"), @"C:\Users\o'neil\code");
            Assert(psQuoted.Contains("Set-Location -LiteralPath 'C:\\Users\\o''neil\\code'"), "safe PowerShell single-quoting: " + psQuoted);
        }

        private static void IdleRefreshSkipsRedundantKeyRedraws()
        {
            var dir = Path.Combine(Path.GetTempPath(), "agentpad-quiet-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var now = 9000.0;
            var hub = new AgentHub(new SlotStore(dir, () => (Int64)now, _ => true), () => now, idleSeconds: () => 0);
            var redraws = 0;
            hub.KeyChanged += _ => redraws++;
            hub.Refresh();
            Assert(redraws == 9, "initial draw touches all 9 keys: " + redraws);
            redraws = 0;
            now += 1;
            hub.Refresh();
            Assert(redraws == 0, "unchanged launchpad triggers 0 USB redraws: " + redraws);
            Directory.Delete(dir, true);
        }

        private static void OversizedSlotFilesAreSkipped()
        {
            var dir = Path.Combine(Path.GetTempPath(), "agentpad-dos-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "huge.json"), new String('x', 80_000));
            var store = new SlotStore(dir, () => 1000, _ => true);
            Assert(store.Load().Count == 0, "oversized file safely ignored");
            Directory.Delete(dir, true);
        }

        private static void QuestionDeckAnswersViaKeypadAndDialpad()
        {
            var root = Path.Combine(Path.GetTempPath(), "agentpad-q-" + Guid.NewGuid().ToString("N"));
            var slotsDir = Path.Combine(root, "slots");
            var qDir = Path.Combine(root, "questions");
            var aDir = Path.Combine(root, "answers");
            Directory.CreateDirectory(slotsDir);
            Directory.CreateDirectory(qDir);
            var now = 5000.0;
            File.WriteAllText(Path.Combine(qDir, "q1.json"),
                "{\"id\":\"q1\",\"tool\":\"claude\",\"project\":\"auth\",\"question\":\"Auth token storage?\",\"options\":[\"HttpOnly Cookie\",\"LocalStorage\",\"In-Memory\"],\"recommended\":0,\"ts\":5000,\"expires\":5300}");

            var hub = new AgentHub(new SlotStore(slotsDir, () => (Int64)now, _ => true), () => now, new PromptStore(root, () => (Int64)now, _ => true), idleSeconds: () => 0);
            hub.Refresh();
            Assert(hub.HasActiveQuestion && hub.WaitingCount == 1, "question active");

            // Dialpad scrub +1 moves selection from recommended index 0 ("HttpOnly Cookie") to index 1 ("LocalStorage"), then ConfirmSelection submits it.
            var lbl = hub.Scrub(1);
            Assert(lbl == "B: LocalStorage", "scrub label: " + lbl);
            Assert(hub.ConfirmSelection(), "confirmed via dialpad");
            Assert(!hub.HasActiveQuestion && !File.Exists(Path.Combine(qDir, "q1.json")), "question cleared after answer");

            var ansJson = File.ReadAllText(Path.Combine(aDir, "q1.json"));
            using var doc = JsonDocument.Parse(ansJson);
            Assert(doc.RootElement.GetProperty("selected_index").GetInt32() == 1
                && doc.RootElement.GetProperty("selected_option").GetString() == "LocalStorage"
                && doc.RootElement.GetProperty("via").GetString() == "dialpad", "answer json: " + ansJson);
            Directory.Delete(root, true);
        }

        private static void SteeringStorePersistsModeAndEffort()
        {
            var root = Path.Combine(Path.GetTempPath(), "agentpad-steer-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "slots"));
            var hub = new AgentHub(new SlotStore(Path.Combine(root, "slots"), () => 1000, _ => true), () => 1000, steering: new SteeringStore(root), idleSeconds: () => 0);
            Assert(hub.CurrentSteering.Mode == "standard" && hub.CurrentSteering.Effort == "balanced", "defaults");
            hub.StepMode(1);
            hub.StepEffort(1);
            var reloaded = new SteeringStore(root).Load();
            Assert(reloaded.Mode == "autopilot" && reloaded.Effort == "deep", $"persisted: {reloaded.Mode}/{reloaded.Effort}");
            Assert(hub.Settings.IdleShows, "idleShows defaults to true");
            Assert(!hub.ToggleIdleShows() && !PadSettings.Load(root).IdleShows, "ToggleIdleShows persists false to config.json");
            Assert(hub.ToggleIdleShows() && PadSettings.Load(root).IdleShows, "ToggleIdleShows persists true to config.json");
            Directory.Delete(root, true);
        }

        private static void WorkspaceSummaryAndEntryBadgeRenderCleanly()
        {
            var root = Path.Combine(Path.GetTempPath(), "agentpad-ws-" + Guid.NewGuid().ToString("N"));
            var slotsDir = Path.Combine(root, "slots");
            var qDir = Path.Combine(root, "questions");
            Directory.CreateDirectory(slotsDir);
            Directory.CreateDirectory(qDir);
            var now = 8000.0;
            var hub = new AgentHub(new SlotStore(slotsDir, () => (Int64)now, _ => true), () => now, new PromptStore(root, () => (Int64)now, _ => true), idleSeconds: () => 0);
            var summaryEvents = 0;
            hub.SummaryChanged += () => summaryEvents++;

            hub.Refresh();
            var baselineEvents = summaryEvents;
            now += 1;
            hub.Refresh();
            Assert(summaryEvents == baselineEvents, "idle workspace badge triggers 0 redundant redraws");

            var idleFrame = hub.RenderWorkspaceEntry(116, 116);
            Assert(idleFrame.Texts.Any(t => t.Text == "AgentPad"), "idle workspace entry shows AgentPad");

            void PutSlot(String key, String state, Int64 since) => File.WriteAllText(Path.Combine(slotsDir, key + ".json"),
                $"{{\"tool\":\"claude\",\"kind\":\"session\",\"session\":\"{key}\",\"project\":\"{key}\",\"state\":\"{state}\",\"ts\":{(Int64)now},\"since\":{since}}}");

            PutSlot("api", "running", (Int64)now);
            PutSlot("docs", "done", (Int64)now);
            hub.Refresh();
            Assert(hub.Summary.Running == 1 && hub.Summary.Done == 1 && summaryEvents > baselineEvents, "running summary updated");
            var runFrame = hub.RenderWorkspaceEntry(116, 116);
            Assert(runFrame.Texts.Any(t => t.Text == "api") && runFrame.Texts.Any(t => t.Text == "1 done"), "running entry shows active label + done count");

            PutSlot("billing", "needs_you", (Int64)now - 150);
            hub.Refresh();
            Assert(hub.Summary.Waiting == 1 && hub.Summary.UrgentWaiting, "urgent waiting summary");

            File.WriteAllText(Path.Combine(qDir, "q1.json"),
                "{\"id\":\"q1\",\"tool\":\"claude\",\"project\":\"auth\",\"question\":\"Pick DB?\",\"options\":[\"Postgres\",\"SQLite\"],\"ts\":8000,\"expires\":8300}");
            hub.Refresh();
            Assert(hub.Summary.HasQuestion && hub.Summary.Waiting == 2, "question counted in workspace summary");

            foreach (var size in new[] { 116, 96, 80 })
            {
                foreach (var s in new[]
                {
                    new WorkspaceSummary(0, 0, false, 0, false, ""),
                    new WorkspaceSummary(2, 0, false, 1, false, ""),
                    new WorkspaceSummary(1, 1, true, 0, false, "very-long-service-name-here"),
                    new WorkspaceSummary(1, 2, false, 0, true, "auth"),
                })
                {
                    var f = KeyFace.RenderWorkspaceEntry(s, size, size, now);
                    Assert(f.Png != null && f.Png.Length > 100, "workspace png");
                    Assert(f.Texts.All(t => t.X >= 0 && t.Y >= 0 && t.X + t.W <= size + 1 && t.Y + t.H <= size + 1), $"workspace text fits at {size}px");
                }
            }

            Directory.Delete(root, true);
        }

        private static void RenderingAllocatesZeroLohAndCachesDuplicateFrames()
        {
            var dir = Path.Combine(Path.GetTempPath(), "agentpad-perf-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "s1.json"),
                "{\"tool\":\"claude\",\"kind\":\"session\",\"session\":\"s1\",\"project\":\"api\",\"state\":\"running\",\"ts\":1000,\"since\":990,\"beats\":[995,998,999]}");
            var now = 1000.05;
            var hub = new AgentHub(new SlotStore(dir, () => (Int64)now, _ => true), () => now, idleSeconds: () => 0);
            hub.Refresh();

            // Warmup & prime cache at both keypad (116x116) and Options+ preview (80x80) sizes.
            var first116 = hub.Render(0, 116, 116);
            var first80 = hub.Render(0, 80, 80);

            var before = GC.GetAllocatedBytesForCurrentThread();
            var second116 = hub.Render(0, 116, 116);
            var second80 = hub.Render(0, 80, 80);
            var cachedAlloc = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert(Object.ReferenceEquals(first116, second116) && Object.ReferenceEquals(first80, second80), "dual-size frame cache hit");
            Assert(cachedAlloc < 512, "cache hit allocates virtually nothing: " + cachedAlloc);
            Assert(first116.Png.Length < 85_000, "PNG frame stays below 85 KB LOH threshold: " + first116.Png.Length);

            Assert(SlotStore.IsProcessAlive(Environment.ProcessId), "current process detected alive via fast syscall");
            Assert(!SlotStore.IsProcessAlive(Int32.MaxValue), "bogus PID detected dead");

            Directory.Delete(dir, true);
        }

        private static void HookBootstrapExtractsSafelyAndConfiguresIdempotently()
        {
            var home = Path.Combine(Path.GetTempPath(), "agentpad-boot-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(home, "Downloads"));
            Directory.CreateDirectory(Path.Combine(home, ".claude"));
            Directory.CreateDirectory(Path.Combine(home, ".codex"));
            Directory.CreateDirectory(Path.Combine(home, ".gemini", "antigravity-cli"));
            Directory.CreateDirectory(Path.Combine(home, ".cursor"));
            Directory.CreateDirectory(Path.Combine(home, ".copilot"));
            File.WriteAllText(
                Path.Combine(home, ".claude", "settings.json"),
                "{\"theme\":\"dark\",\"hooks\":{\"Stop\":[{\"hooks\":[{\"type\":\"command\",\"command\":\"/usr/local/bin/other-hook\"}]}]}}\n");
            File.WriteAllText(Path.Combine(home, ".gemini", "settings.json"), "{}\n");

            var assets = new Dictionary<String, Byte[]>
            {
                ["agent-status"] = System.Text.Encoding.UTF8.GetBytes("#!/bin/sh\necho ok\n"),
                ["agentpad"] = System.Text.Encoding.UTF8.GetBytes("#!/bin/sh\necho cli\n"),
                ["agentpad-mcp.py"] = System.Text.Encoding.UTF8.GetBytes("# mcp\n"),
                ["agent-status.ps1"] = System.Text.Encoding.UTF8.GetBytes("# ps1\n"),
                ["agentpad.ps1"] = System.Text.Encoding.UTF8.GetBytes("# cli ps1\n"),
                ["agentpad.cmd"] = System.Text.Encoding.UTF8.GetBytes("@echo off\r\n"),
                ["AgentPad-Keypad.lp5"] = new Byte[] { 0x50, 0x4B, 0x03, 0x04 },
                ["AgentPad-Dialpad.lp5"] = new Byte[] { 0x50, 0x4B, 0x03, 0x04 },
            };

            // 1. Startup extraction only writes ~/.agentboard/bin and never touches ~/.claude or ~/Downloads.
            var extracted = HookBootstrap.ExtractRuntimeFiles(assets, home, exportDownloads: false, isWindowsOverride: false);
            Assert(extracted == 3, $"expected 3 unix bin files, got {extracted}");
            Assert(File.Exists(Path.Combine(home, ".agentboard", "bin", "agent-status")), "agent-status extracted");
            Assert(!File.Exists(Path.Combine(home, "Downloads", "AgentPad", "AgentPad-Keypad.lp5")), "startup does not write Downloads");
            Assert(!File.Exists(Path.Combine(home, ".claude", "settings.json.agentpad.bak")), "startup does not touch ~/.claude/settings.json");

            // 2. Explicit user setup wires hooks + MCP, creates .agentpad.bak backups, preserves user hooks, and exports Downloads/AgentPad/*.lp5.
            var res = HookBootstrap.ConfigureAgentHooks(assets, home, wireMcp: true, exportDownloads: true, isWindowsOverride: false);
            Assert(res.UpdatedFiles > 0 && res.ConfiguredTargets.Contains("claude") && res.ConfiguredTargets.Contains("agy"), "configured unix hooks");
            Assert(File.Exists(Path.Combine(home, ".claude", "settings.json.agentpad.bak")), "created .agentpad.bak backup");
            Assert(File.Exists(Path.Combine(home, "Downloads", "AgentPad", "AgentPad-Keypad.lp5")), "exported Keypad .lp5 to Downloads/AgentPad");
            var claudeText = File.ReadAllText(Path.Combine(home, ".claude", "settings.json"));
            Assert(claudeText.Contains("other-hook") && claudeText.Contains("agent-status"), "preserved user hook alongside agent-status");
            var copilotFile = Path.Combine(home, ".copilot", "hooks", "agentpad.json");
            Assert(res.ConfiguredTargets.Contains("copilot") && File.Exists(copilotFile), "wrote ~/.copilot/hooks/agentpad.json");
            var copilot = JsonNode.Parse(File.ReadAllText(copilotFile));
            Assert((Int32)copilot["version"] == 1 && ((String)copilot["hooks"]["PreToolUse"][0]["bash"]).Contains("agent-status\" copilot"), "copilot hook runs agent-status copilot via bash");

            // 3. Immediate re-run is idempotent (0 files rewritten).
            var res2 = HookBootstrap.ConfigureAgentHooks(assets, home, wireMcp: true, exportDownloads: true, isWindowsOverride: false);
            Assert(res2.UpdatedFiles == 0, $"expected idempotent 0 updates, got {res2.UpdatedFiles}");

            // 4. Windows mode writes powershell.exe hook + MCP commands cleanly.
            var homeWin = Path.Combine(Path.GetTempPath(), "agentpad-boot-win-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(homeWin, ".claude"));
            Directory.CreateDirectory(Path.Combine(homeWin, ".copilot"));
            var resWin = HookBootstrap.ConfigureAgentHooks(assets, homeWin, wireMcp: true, exportDownloads: true, isWindowsOverride: true);
            Assert(resWin.UpdatedFiles > 0 && File.Exists(Path.Combine(homeWin, ".agentboard", "bin", "agent-status.ps1")), "windows scripts extracted");
            var claudeMcp = File.ReadAllText(Path.Combine(homeWin, ".claude.json"));
            Assert(claudeMcp.Contains("powershell.exe") && claudeMcp.Contains("agentpad.ps1"), "windows MCP uses powershell.exe");
            var copilotWin = JsonNode.Parse(File.ReadAllText(Path.Combine(homeWin, ".copilot", "hooks", "agentpad.json")));
            Assert(((String)copilotWin["hooks"]["Stop"][0]["powershell"]).StartsWith("powershell.exe") && copilotWin["hooks"]["Stop"][0]["bash"] == null, "windows copilot hook uses the powershell key");

            Directory.Delete(home, true);
            Directory.Delete(homeWin, true);
        }
    }

    /// <summary>Writes frames of a scripted scenario for tools/preview.py to turn into a GIF and contact sheet.</summary>
    internal static class Preview
    {
        public static void Write(String outDir)
        {
            Directory.CreateDirectory(outDir);
            const Int64 T0 = 100000;
            var frames = new List<Object>();

            void Scene(String name, Func<Double, (List<AgentRecord> recs, Show show)> at, Double from, Double to, Double fps, IReadOnlyList<LauncherSpec> launchers = null)
            {
                var board = new Board();
                for (var t = from; t < to; t += 1 / fps)
                {
                    var (recs, show) = at(t);
                    board.Update(recs, (Int64)t, launchers);
                    var keys = new List<Object>();
                    for (var i = 0; i < 9; i++)
                    {
                        var f = KeyFace.Render(board.Tiles[i], 116, 116, t, show, i);
                        var idx = frames.Count;
                        var basePath = $"{name}_{idx:0000}_{i}";
                        File.WriteAllBytes(Path.Combine(outDir, basePath + ".png"), f.Png);
                        if (f.OverlayPng != null)
                        {
                            File.WriteAllBytes(Path.Combine(outDir, basePath + "_o.png"), f.OverlayPng);
                        }

                        keys.Add(new
                        {
                            png = basePath + ".png",
                            overlay = f.OverlayPng != null ? basePath + "_o.png" : null,
                            texts = f.Texts.Select(x => new { x.Text, x.X, x.Y, x.W, x.H, x.FontSize, color = new Int32[] { x.Color.R, x.Color.G, x.Color.B, x.Color.A } }),
                        });
                    }

                    frames.Add(new { scene = name, t, keys });
                }
            }

            AgentRecord R(String key, String tool, AgentState st, String project, Double since, String type = null, String sess = null, String detail = "", String ev = "", params Double[] beats)
            {
                var r = new AgentRecord
                {
                    Key = key, Tool = tool, State = st, Project = project, Since = (Int64)since, Ts = (Int64)since,
                    IsSubagent = type != null, AgentType = type ?? "", Session = sess ?? key, Detail = detail, Event = ev,
                };
                r.Beats.AddRange(beats.Select(b => (Int64)b));
                return r;
            }

            // Scene 0: idle Launchpad when no agents are running.
            Scene("launchpad", _ => (new List<AgentRecord>(), null), T0, T0 + 0.05, 10, Launchpad.Resolve(null, _ => true));

            // Scene 0b: interactive multiple-choice Question Deck on the keypad.
            var qSample = QuestionPrompt.Parse("q-demo",
                "{\"id\":\"q-demo\",\"tool\":\"claude\",\"project\":\"billing\",\"question\":\"Session token storage?\",\"options\":[{\"label\":\"HttpOnly Cookie\",\"detail\":\"XSS-safe\",\"recommended\":true},{\"label\":\"LocalStorage\",\"detail\":\"SPA-only\"},{\"label\":\"In-Memory\",\"detail\":\"Ephemeral\"}]}");
            {
                var qBoard = new Board();
                qBoard.Update(new List<AgentRecord>(), T0, null, qSample, 0);
                var qKeys = new List<Object>();
                for (var i = 0; i < 9; i++)
                {
                    var f = KeyFace.Render(qBoard.Tiles[i], 116, 116, T0);
                    var basePath = $"question_0000_{i}";
                    File.WriteAllBytes(Path.Combine(outDir, basePath + ".png"), f.Png);
                    qKeys.Add(new
                    {
                        png = basePath + ".png",
                        overlay = (String)null,
                        texts = f.Texts.Select(x => new { x.Text, x.X, x.Y, x.W, x.H, x.FontSize, color = new Int32[] { x.Color.R, x.Color.G, x.Color.B, x.Color.A } }),
                    });
                }

                frames.Add(new { scene = "question", t = (Double)T0, keys = qKeys });
            }

            // Scene 0c: Page 2 Controls & Agent Steering deck.
            {
                var ctrlSpecs = new[]
                {
                    ControlDeck.Waiting(new WorkspaceSummary(3, 0, false, 1, false, "", 2)),
                    ControlDeck.AcceptRecommended(false, 0),
                    ControlDeck.ClearFinished(2),
                    ControlDeck.Autonomy("standard"),
                    ControlDeck.Effort("balanced"),
                    ControlDeck.IdleCats(true, 120),
                    ControlDeck.Motion(true, 10),
                    ControlDeck.SetupHooks(6),
                    ControlDeck.ShowPreview("giant"),
                };
                var cKeys = new List<Object>();
                for (var i = 0; i < 9; i++)
                {
                    var f = KeyFace.RenderControl(ctrlSpecs[i], 116, 116);
                    var basePath = $"controls_0000_{i}";
                    File.WriteAllBytes(Path.Combine(outDir, basePath + ".png"), f.Png);
                    cKeys.Add(new
                    {
                        png = basePath + ".png",
                        overlay = (String)null,
                        texts = f.Texts.Select(x => new { x.Text, x.X, x.Y, x.W, x.H, x.FontSize, color = new Int32[] { x.Color.R, x.Color.G, x.Color.B, x.Color.A } }),
                    });
                }

                frames.Add(new { scene = "controls", t = (Double)T0, keys = cKeys });
            }

            // Scene 1: a normal mixed board, 4 seconds.
            Scene("board", t =>
            {
                var beatsA = Enumerable.Range(0, 30).Select(i => T0 - 60 + (i * 2.3)).Where(b => b <= t).ToArray();
                var recs = new List<AgentRecord>
                {
                    R("s1", "claude", AgentState.Running, "myapp", T0 - 134, detail: "Bash", beats: beatsA),
                    R("s1--a", "claude", AgentState.Running, "myapp", T0 - 41, "code-reviewer", "s1", beats: beatsA.Where((_, i) => i % 3 == 0).ToArray()),
                    R("s2", "claude", AgentState.NeedsYou, "billing", T0 - 12, detail: "Bash", ev: "PermissionRequest"),
                    R("s3", "codex", AgentState.Done, "api", T0 + 1.2, detail: "All tests pass"),
                    R("s4", "agy", AgentState.Running, "web", T0 - 302, detail: "edit_file", beats: new[] { T0 - 90.0 }),
                    R("s1--b", "claude", AgentState.NeedsYou, "myapp", T0 - 151, "migrator", "s1", "Write", "PermissionRequest"),
                    R("s1--c", "claude", AgentState.Done, "myapp", T0 - 240, "test-runner", "s1"),
                    R("s5", "codex", AgentState.Idle, "docs", T0 - 1200),
                    R("s6", "claude", AgentState.Error, "infra", T0 - 30, detail: "rate_limit"),
                    R("s7", "agy", AgentState.Running, "mobile", T0 - 20),
                };
                return (recs, null);
            }, T0, T0 + 4, 10);

            // Scenes 2–4: the shows, on a board where everyone is busy.
            List<AgentRecord> Busy(Double t) => Enumerable.Range(0, 9).Select(i =>
                R("b" + i, new[] { "claude", "codex", "agy" }[i % 3], AgentState.Running, new[] { "myapp", "api", "web", "infra", "docs", "billing", "mobile", "auth", "search" }[i],
                  T0 - (40 * (i + 1)), i % 4 == 1 ? "explorer" : null, "b0", beats: Enumerable.Range(0, 20).Select(k => T0 - 30 + (k * (1.7 + (i * 0.2)))).Where(b => b <= t).ToArray())).ToList();

            Scene("giant", t => (Busy(t), new Show(ShowKind.GiantCat, T0, 7.2, 7)), T0, T0 + 7.2, 12);
            var paradeDur = Choreographer.DurationOf(ShowKind.CatParade);
            Scene("parade", t => (Busy(t), new Show(ShowKind.CatParade, T0, paradeDur, 7)), T0, T0 + paradeDur, 12);
            Scene("star", t => (Busy(t), new Show(ShowKind.ShootingStar, T0, 2.8, 7)), T0, T0 + 2.8, 15);
            Scene("confetti", t => (Busy(t).Select(r => { r.State = AgentState.Done; r.Since = (Int64)T0; return r; }).ToList(),
                new Show(ShowKind.Confetti, T0, 4.2, 7)), T0, T0 + 4.2, 12);

            File.WriteAllText(Path.Combine(outDir, "frames.json"), JsonSerializer.Serialize(frames));
            Icon(Path.Combine(outDir, "icon.png"));
            Console.WriteLine($"preview: {frames.Count} frames written to {outDir}");
        }

        /// <summary>The plugin icon: George the Scottish Straight's portrait badge.</summary>
        public static void Icon(String path)
        {
            var c = new Canvas(256, 256);
            Whimsy.GeorgeBadge(c);
            File.WriteAllBytes(path, c.ToPng());
        }
    }
}
