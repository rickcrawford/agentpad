namespace AgentPad.Core
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    /// <summary>A line of text to draw on top of the key image (centred in its box, like the SDK's DrawText).</summary>
    public sealed record TextOp(String Text, Int32 X, Int32 Y, Int32 W, Int32 H, Rgba Color, Int32 FontSize);

    public sealed class KeyFrame
    {
        public Byte[] Png { get; init; }
        public List<TextOp> Texts { get; init; } = new List<TextOp>();

        /// <summary>Drawn on top of the text, for shows that cross all nine keys. Null when no show is playing.</summary>
        public Byte[] OverlayPng { get; init; }

        /// <summary>True when the face changes faster than once a second and should be redrawn at the animation rate.</summary>
        public Boolean Animated { get; init; }
    }

    public sealed record ControlSpec(
        String Header,
        String Badge,
        String Title,
        String Detail,
        String Footer,
        Rgba Accent,
        Boolean Lit = false,
        Int32 StepFill = 0,
        Int32 StepCount = 0,
        Double MeterRatio = -1);

    public static class ControlDeck
    {
        public static ControlSpec Waiting(WorkspaceSummary summary)
        {
            var n = summary.Waiting;
            var col = summary.UrgentWaiting ? Theme.Urgent : Theme.NeedsYou;
            var detail = n > 0
                ? (summary.HasQuestion ? "choice waiting" : "permission prompt")
                : (summary.Running > 0 ? $"{summary.Running} run · {summary.Done} done" : "no open prompts");
            return new ControlSpec(
                "WAITING",
                n.ToString(),
                n == 0 ? "All Clear" : (n == 1 ? "1 Waiting" : $"{n} Waiting"),
                detail,
                n > 0 ? "tap: jump to tab" : "queue empty",
                col,
                Lit: n > 0);
        }

        public static ControlSpec AcceptRecommended(Boolean hasQuestion, Int32 waiting) =>
            new(
                "QUICK REPLY",
                "REC",
                "Accept REC",
                hasQuestion ? "picks REC option" : (waiting > 0 ? $"{waiting} waiting on pad" : "for MCP prompts"),
                hasQuestion ? "tap: accept now" : "tap: focus waiting",
                Rgba.Hex("#34D399"),
                Lit: hasQuestion || waiting > 0);

        public static ControlSpec ConfirmChoice(Boolean hasQuestion) =>
            new(
                "DIAL PICK",
                "OK",
                hasQuestion ? "Confirm" : "Focus Tab",
                hasQuestion ? "dial-picked A..G" : "selected agent",
                "tap: confirm",
                Theme.Running,
                Lit: hasQuestion);

        public static ControlSpec ClearFinished(Int32 clearable) =>
            new(
                "CLEANUP",
                clearable > 0 ? clearable.ToString() : "0",
                "Clear Done",
                clearable > 0 ? $"{clearable} done / idle" : "board is clean",
                clearable > 0 ? "tap: clear pad" : "nothing to clear",
                Theme.Done,
                Lit: clearable > 0);

        public static ControlSpec Autonomy(String mode)
        {
            var (idx, title, detail, col) = (mode ?? "standard") switch
            {
                "plan" => (1, "Plan", "read-only plan", Rgba.Hex("#38BDF8")),
                "careful" => (2, "Careful", "ask before edits", Theme.NeedsYou),
                "autopilot" => (4, "Autopilot", "hands-off run", Rgba.Hex("#34D399")),
                _ => (3, "Standard", "normal approvals", Theme.NeedsYou),
            };
            return new ControlSpec("AUTONOMY", $"{idx}/4", title, detail, "tap: next mode", col, Lit: mode != "standard", StepFill: idx, StepCount: 4);
        }

        public static ControlSpec Effort(String effort)
        {
            var col = Rgba.Hex("#A57CF0");
            var (idx, title, detail) = (effort ?? "balanced") switch
            {
                "fast" => (1, "Fast", "quick pass"),
                "deep" => (3, "Deep", "thorough check"),
                "max" => (4, "Max", "deepest thinking"),
                _ => (2, "Balanced", "default depth"),
            };
            return new ControlSpec("EFFORT", $"{idx}/4", title, detail, "tap: next depth", col, Lit: effort != "balanced", StepFill: idx, StepCount: 4);
        }

        public static ControlSpec IdleCats(Boolean enabled, Int32 idleSeconds)
        {
            var mins = Math.Max(1, (Int32)Math.Round(Math.Max(15, idleSeconds) / 60.0));
            var waitText = idleSeconds < 90 ? $"after {Math.Max(15, idleSeconds)}s idle" : $"after {mins}m idle";
            return new ControlSpec(
                "IDLE CATS",
                enabled ? "ON" : "OFF",
                enabled ? "Idle Shows" : "Shows Off",
                enabled ? waitText : "only while active",
                "tap: on / off",
                Rgba.Hex("#E5BA88"),
                Lit: enabled,
                StepFill: enabled ? 4 : 0,
                StepCount: 4);
        }

        public static ControlSpec Motion(Boolean animations, Int32 fps)
        {
            var col = Theme.Running;
            if (!animations || fps <= 0)
            {
                return new ControlSpec("MOTION", "0", "Calm Pad", "static keys", "tap: speed", col, Lit: false, StepFill: 0, StepCount: 4);
            }

            var fill = fps <= 4 ? 1 : fps <= 6 ? 2 : fps <= 10 ? 3 : 4;
            return new ControlSpec("MOTION", "FPS", $"{fps} FPS", "live animations", "tap: speed / calm", col, Lit: fps != 6, StepFill: fill, StepCount: 4);
        }

        public static ControlSpec SetupHooks(Int32 wiredCount)
        {
            if (wiredCount >= 0)
            {
                return new ControlSpec(
                    "SETUP",
                    "OK",
                    "MCP Ready",
                    wiredCount > 0 ? $"{wiredCount} configs wired" : "CLI in ~/.agentboard",
                    "tap: re-sync",
                    Theme.Done,
                    Lit: true);
            }

            return new ControlSpec(
                "SETUP",
                "MCP",
                "Hooks+MCP",
                "Claude·Codex·Agy",
                "tap: wire configs",
                Rgba.Hex("#38BDF8"),
                Lit: false);
        }

        public static ControlSpec ShowPreview(String kind) => (kind ?? "giant") switch
        {
            "parade" => new ControlSpec("PREVIEW", "2x", "Parade", "George & Willow", "tap: play now", Rgba.Hex("#E5BA88")),
            "laser" => new ControlSpec("PREVIEW", "DOT", "Laser", "9-key laser chase", "tap: play now", Rgba.Hex("#FF2E55")),
            "cuddle" or "nap" => new ControlSpec("PREVIEW", "ZZZ", "Cuddle", "George & Willow nap", "tap: play now", Rgba.Hex("#EA928B")),
            "peekaboo" or "box" => new ControlSpec("PREVIEW", "BOX", "Peekaboo", "box & bezel pop", "tap: play now", Rgba.Hex("#D2A16E")),
            "star" => new ControlSpec("PREVIEW", "*", "Star", "shooting star", "tap: play now", Theme.Running),
            "confetti" => new ControlSpec("PREVIEW", "!", "Confetti", "finish burst", "tap: play now", Theme.Done),
            _ => new ControlSpec("PREVIEW", "3x3", "George", "all 9 keys show", "tap: play now", Rgba.Hex("#E5BA88")),
        };

        public static ControlSpec ExitWorkspace() =>
            new("WORKSPACE", "<<", "Exit", "back to profile", "tap or hold 0.5s", Theme.Title);

        public static ControlSpec ModelPool(String pool, String level, MeterRecord meter = null)
        {
            var normPool = (pool ?? "claude").Trim().ToLowerInvariant();
            var title = normPool switch
            {
                "claude" => "Claude",
                "codex" => "Codex",
                "agy" or "antigravity" => "Antigravity",
                "deepseek" => "DeepSeek",
                _ => normPool.Length > 0 ? Char.ToUpperInvariant(normPool[0]) + normPool.Substring(1) : "Pool",
            };
            var normLevel = (level ?? "on").Trim().ToLowerInvariant();
            var (badge, fill, baseCol, defaultDetail) = normLevel switch
            {
                "low" => ("LOW", 2, Theme.NeedsYou, "conserve quota"),
                "off" => ("OFF", 0, Theme.Idle, "do not dispatch"),
                _ => ("ON", 3, Rgba.Hex("#34D399"), "open for tasks"),
            };

            if (meter != null)
            {
                var col = normLevel == "off"
                    ? Theme.Idle
                    : (meter.IsCritical ? Theme.Urgent : (meter.IsWarning ? Theme.NeedsYou : baseCol));
                return new ControlSpec(
                    "POOL",
                    badge,
                    title,
                    $"{meter.FormatReading()} · {defaultDetail}",
                    "tap: on / low / off",
                    col,
                    Lit: normLevel != "off",
                    MeterRatio: meter.Ratio);
            }

            return new ControlSpec(
                "POOL",
                badge,
                title,
                defaultDetail,
                "tap: on / low / off",
                baseCol,
                Lit: normLevel != "off",
                StepFill: fill,
                StepCount: 3);
        }

        public static ControlSpec Meter(MeterRecord meter, Int32 slotNumber = 1)
        {
            if (meter == null)
            {
                return new ControlSpec(
                    $"GAUGE {slotNumber}",
                    "--",
                    "No Meter",
                    "quota or spend",
                    "agentpad meter …",
                    Theme.Idle,
                    Lit: false,
                    MeterRatio: 0);
            }

            var col = meter.IsCritical ? Theme.Urgent : (meter.IsWarning ? Theme.NeedsYou : Theme.Running);
            var badge = meter.IsCritical ? "MAX" : (meter.IsWarning ? "WARN" : "OK");
            var footer = meter.Warn > 0 ? $"warn >= {meter.Warn:0.#}" : "live gauge";
            return new ControlSpec(
                "GAUGE",
                badge,
                meter.FormatReading(),
                meter.Name,
                footer,
                col,
                Lit: true,
                MeterRatio: meter.Ratio);
        }

        public static ControlSpec PauseDispatch(Boolean paused) =>
            new(
                "DISPATCH",
                paused ? "HOLD" : "LIVE",
                paused ? "Paused" : "Active",
                paused ? "hold next step" : "dispatch enabled",
                "tap: pause / resume",
                paused ? Theme.NeedsYou : Theme.Done,
                Lit: paused,
                StepFill: paused ? 0 : 4,
                StepCount: 4);

        public static ControlSpec StopAgent(Boolean armed, String selectedTitle = "") =>
            armed
                ? new ControlSpec("GRACEFUL", "ARM", "Tap Agent", "sets stop_requested", "tap here: cancel", Theme.Urgent, Lit: true)
                : new ControlSpec(
                    "GRACEFUL",
                    "STOP",
                    "Stop Agent",
                    !String.IsNullOrEmpty(selectedTitle) ? $"stop {selectedTitle}" : "arm graceful stop",
                    "tap: select agent",
                    Rgba.Hex("#F87171"),
                    Lit: !String.IsNullOrEmpty(selectedTitle));

        public static ControlSpec AckAlerts(Int32 count) =>
            new(
                "INCIDENTS",
                count.ToString(),
                count == 0 ? "No Alerts" : (count == 1 ? "1 Alert" : $"{count} Alerts"),
                count > 0 ? "sticky on pad" : "all acknowledged",
                count > 0 ? "tap: ack all" : "board clean",
                Theme.Urgent,
                Lit: count > 0);
    }

    public static class Theme
    {
        public static readonly Rgba Background = Rgba.Hex("#0B0B0C");
        public static readonly Rgba Running = Rgba.Hex("#378ADD");
        public static readonly Rgba NeedsYou = Rgba.Hex("#EF9F27");
        public static readonly Rgba Urgent = Rgba.Hex("#E24B4A");
        public static readonly Rgba Done = Rgba.Hex("#7DB83A");
        public static readonly Rgba Stale = Rgba.Hex("#C98A2C");
        public static readonly Rgba Idle = Rgba.Hex("#5F5E5A");
        public static readonly Rgba Title = Rgba.Hex("#F2F2F2");
        public static readonly Rgba Subtle = Rgba.Hex("#9A9A9A");
        public static readonly Rgba Dim = Rgba.Hex("#2A2A2A");
        public static readonly Rgba OnAmber = Rgba.Hex("#412402");
        public static readonly Rgba OnRed = Rgba.Hex("#501313");

        private static readonly Rgba ClaudeColor = Rgba.Hex("#D97757");
        private static readonly Rgba CodexColor = Rgba.Hex("#10A37F");
        private static readonly Rgba AgyColor = Rgba.Hex("#A57CF0");
        private static readonly Rgba GeminiColor = Rgba.Hex("#4C8DF6");
        private static readonly Rgba DefaultToolColor = Rgba.Hex("#888780");

        public static Rgba ToolColor(String tool) => tool switch
        {
            "claude" => ClaudeColor,
            "codex" => CodexColor,
            "agy" or "antigravity" => AgyColor,
            "gemini" => GeminiColor,
            _ => DefaultToolColor,
        };

        public static String ToolLetter(String tool) => tool switch
        {
            "claude" => "C",
            "codex" => "X",
            "agy" or "antigravity" => "A",
            "gemini" => "G",
            "" => "?",
            _ => tool.Substring(0, 1).ToUpperInvariant(),
        };
    }

    /// <summary>Draws one key. Pure function of (tile, size, wall-clock time), so it can be previewed and tested off-device.</summary>
    public static class KeyFace
    {
        /// <summary>A needs-you key turns red and pulses faster after this long.</summary>
        public const Double EscalateAfterSeconds = 120;

        private sealed record EmptyFrameSlot(Int32 W, Int32 H, KeyFrame Frame);

        private static readonly Rgba GreenRec = Rgba.Hex("#34D399");
        private static readonly Rgba GreenRecDarkText = Rgba.Hex("#072418");
        private static readonly Rgba BlueInfo = Rgba.Hex("#79C0FF");
        private static readonly Rgba BadgeCircleBg = Rgba.Hex("#1C1C1E");
        private static readonly Rgba PillDarkBg = Rgba.Hex("#252830");
        private static readonly Rgba ConnectorGray = Rgba.Hex("#6A6A6A");
        private static readonly Rgba ProgressTextGray = Rgba.Hex("#BBBBBB");
        private static readonly Rgba ProgressTrackBg = Rgba.Hex("#1F242D");
        private static readonly Rgba ControlTrackBg = Rgba.Hex("#23262E");
        private static readonly Rgba ControlBorderDim = Rgba.Hex("#30333B");
        private static readonly Rgba OverflowBorderDim = Rgba.Hex("#3A3A3A");
        private static readonly Rgba QuestionBorderDim = Rgba.Hex("#4B5563");
        private static readonly Rgba EntryIdleBorder = Rgba.Hex("#383A42");
        private static readonly Rgba[] EntryPalette =
        {
            Rgba.Hex("#D97757"), Rgba.Hex("#A57CF0"), Rgba.Hex("#10A37F"),
            Rgba.Hex("#79C0FF"), Rgba.Hex("#4C8DF6"), Rgba.Hex("#38BDF8"),
            Rgba.Hex("#34D399"), Rgba.Hex("#EF9F27"), Rgba.Hex("#888780"),
        };

        private static volatile EmptyFrameSlot _emptyCache;

        public static KeyFrame Render(Tile tile, Int32 width, Int32 height, Double nowSeconds, Show show = null, Int32 keyIndex = -1)
        {
            var frame = RenderBase(tile, width, height, nowSeconds);
            if (show == null || !show.IsActive(nowSeconds) || !show.AffectsKey(keyIndex))
            {
                return frame;
            }

            using var overlay = new Canvas(width, height);
            overlay.Clear(new Rgba(0, 0, 0, 0));
            ShowRenderer.Draw(overlay, show, keyIndex, nowSeconds);
            return new KeyFrame
            {
                Png = frame.Png,
                Texts = frame.Texts,
                OverlayPng = overlay.HasInk ? overlay.ToPng() : null,
                Animated = true,
            };
        }

        /// <summary>Draws the single-key workspace launcher/status tile for <c>AgentPadWorkspaceFolder</c>.</summary>
        public static KeyFrame RenderWorkspaceEntry(WorkspaceSummary summary, Int32 width, Int32 height, Double nowSeconds)
        {
            using var c = new Canvas(width, height);
            c.Clear(Theme.Background);
            var texts = new List<TextOp>();
            var s = Math.Min(width, height) / 116.0;
            Double W = width, H = height;
            var boxW = (Int32)(W - (14 * s));

            if (summary.HasQuestion)
            {
                c.FillRoundRect(2 * s, 2 * s, W - (4 * s), H - (4 * s), 10 * s, Theme.NeedsYou.WithAlpha(0.14));
                c.StrokeRoundRect(2.5 * s, 2.5 * s, W - (5 * s), H - (5 * s), 9.5 * s, 2.8 * s, Theme.NeedsYou);
                c.FillCircle(17 * s, 17 * s, 8.5 * s, Theme.NeedsYou);
                texts.Add(new TextOp("?", (Int32)(9 * s), (Int32)(9 * s), (Int32)(16 * s), (Int32)(16 * s), Theme.OnAmber, Font(12, s)));
                c.FillRoundRect(W - (44 * s), 9 * s, 36 * s, 16 * s, 5 * s, GreenRec.WithAlpha(0.22));
                texts.Add(new TextOp("ASK", (Int32)(W - (44 * s)), (Int32)(9 * s), (Int32)(36 * s), (Int32)(16 * s), GreenRec, Font(9, s)));

                var qLabel = summary.ActiveLabel?.Length > 0 ? summary.ActiveLabel : "question";
                texts.Add(new TextOp(Fit(qLabel, boxW, Font(13, s)), (Int32)(7 * s), (Int32)(38 * s), boxW, (Int32)(20 * s), Theme.Title, Font(13, s)));
                texts.Add(new TextOp("needs choice", (Int32)(7 * s), (Int32)(60 * s), boxW, (Int32)(16 * s), Theme.NeedsYou, Font(10, s)));
                texts.Add(new TextOp("tap to answer", (Int32)(7 * s), (Int32)(86 * s), boxW, (Int32)(15 * s), GreenRec, Font(10, s)));
                return new KeyFrame { Png = c.ToPng(), Texts = texts };
            }

            if (summary.Waiting > 0)
            {
                var col = summary.UrgentWaiting ? Theme.Urgent : Theme.NeedsYou;
                c.FillRoundRect(2 * s, 2 * s, W - (4 * s), H - (4 * s), 10 * s, col.WithAlpha(0.14));
                c.StrokeRoundRect(2.5 * s, 2.5 * s, W - (5 * s), H - (5 * s), 9.5 * s, 2.8 * s, col);

                var title = summary.Waiting == 1 && summary.ActiveLabel?.Length > 0 ? summary.ActiveLabel : $"{summary.Waiting} waiting";
                var sub = summary.Waiting == 1 ? "needs you" : (summary.Running > 0 ? $"{summary.Running} running" : "tap to open");
                texts.Add(new TextOp(Fit(title, boxW, Font(13, s)), (Int32)(7 * s), (Int32)(12 * s), boxW, (Int32)(19 * s), Theme.Title, Font(13, s)));
                texts.Add(new TextOp(Fit(sub, boxW, Font(10, s)), (Int32)(7 * s), (Int32)(32 * s), boxW, (Int32)(15 * s), col, Font(10, s)));
                Whimsy.SleepingCat(c, 56, 95, s, nowSeconds, summary.UrgentWaiting, col);
                return new KeyFrame { Png = c.ToPng(), Texts = texts };
            }

            if (summary.Running > 0)
            {
                c.StrokeRoundRect(2.5 * s, 2.5 * s, W - (5 * s), H - (5 * s), 9.5 * s, 2.4 * s, Theme.Running);
                var title = summary.Running == 1 && summary.ActiveLabel?.Length > 0 ? summary.ActiveLabel : $"{summary.Running} running";
                var sub = summary.Done > 0 ? $"{summary.Done} done" : "agents busy";
                texts.Add(new TextOp(Fit(title, boxW, Font(13, s)), (Int32)(7 * s), (Int32)(12 * s), boxW, (Int32)(19 * s), Theme.Title, Font(13, s)));
                texts.Add(new TextOp(Fit(sub, boxW, Font(10, s)), (Int32)(7 * s), (Int32)(32 * s), boxW, (Int32)(15 * s), Theme.Running, Font(10, s)));
                Whimsy.Campfire(c, 58, 97, s, nowSeconds, 0.72, Array.Empty<Int64>());
                return new KeyFrame { Png = c.ToPng(), Texts = texts };
            }

            var borderCol = summary.Done > 0 ? Theme.Done : EntryIdleBorder;
            c.StrokeRoundRect(2.5 * s, 2.5 * s, W - (5 * s), H - (5 * s), 9.5 * s, 1.8 * s, borderCol);

            for (var r = 0; r < 3; r++)
            {
                for (var col = 0; col < 3; col++)
                {
                    var cellCol = EntryPalette[(r * 3) + col];
                    var kx = (40 + (col * 13)) * s;
                    var ky = (14 + (r * 13)) * s;
                    c.FillRoundRect(kx, ky, 10 * s, 10 * s, 2.6 * s, cellCol.WithAlpha(0.28));
                    c.StrokeRoundRect(kx, ky, 10 * s, 10 * s, 2.6 * s, 1.2 * s, cellCol.WithAlpha(0.85));
                }
            }

            texts.Add(new TextOp("AgentPad", (Int32)(7 * s), (Int32)(60 * s), boxW, (Int32)(18 * s), Theme.Title, Font(13, s)));
            texts.Add(new TextOp(summary.Done > 0 ? $"{summary.Done} done" : "all 9 keys", (Int32)(7 * s), (Int32)(80 * s), boxW, (Int32)(15 * s),
                summary.Done > 0 ? Theme.Done : Theme.Subtle, Font(10, s)));
            return new KeyFrame { Png = c.ToPng(), Texts = texts };
        }

        /// <summary>Renders a detailed Page 2 control/steering key with header badge, value, plain-English detail, and optional 4-step meter.</summary>
        public static KeyFrame RenderControl(ControlSpec spec, Int32 width, Int32 height)
        {
            using var c = new Canvas(width, height);
            c.Clear(Theme.Background);
            var texts = new List<TextOp>();
            var s = Math.Min(width, height) / 116.0;
            Double W = width, H = height;
            var boxW = (Int32)(W - (12 * s));

            c.FillRoundRect(2 * s, 2 * s, W - (4 * s), H - (4 * s), 10 * s, spec.Accent.WithAlpha(spec.Lit ? 0.13 : 0.05));
            c.StrokeRoundRect(2.5 * s, 2.5 * s, W - (5 * s), H - (5 * s), 9.5 * s, (spec.Lit ? 2.5 : 1.5) * s, spec.Lit ? spec.Accent : ControlBorderDim);

            // Top category pill + right status badge.
            c.FillRoundRect(7 * s, 8 * s, 66 * s, 15 * s, 4.5 * s, spec.Accent.WithAlpha(0.16));
            texts.Add(new TextOp(Fit(spec.Header, (Int32)(62 * s), Font(8, s)), (Int32)(9 * s), (Int32)(8 * s), (Int32)(62 * s), (Int32)(15 * s), spec.Accent, Font(8, s)));

            if (!String.IsNullOrEmpty(spec.Badge))
            {
                c.FillRoundRect(W - (33 * s), 8 * s, 26 * s, 15 * s, 4.5 * s, spec.Accent.WithAlpha(spec.Lit ? 0.30 : 0.16));
                texts.Add(new TextOp(Fit(spec.Badge, (Int32)(24 * s), Font(8, s)), (Int32)(W - (32 * s)), (Int32)(8 * s), (Int32)(24 * s), (Int32)(15 * s),
                    spec.Lit ? Theme.Title : spec.Accent, Font(8, s)));
            }

            // Center current setting/state + plain-English explanation.
            texts.Add(new TextOp(Fit(spec.Title, boxW, Font(15, s)), (Int32)(6 * s), (Int32)(29 * s), boxW, (Int32)(21 * s), Theme.Title, Font(15, s)));
            texts.Add(new TextOp(Fit(spec.Detail, boxW, Font(10, s)), (Int32)(6 * s), (Int32)(53 * s), boxW, (Int32)(15 * s),
                spec.Lit ? spec.Accent : Theme.Subtle, Font(10, s)));

            // Continuous gauge bar, segmented step meter, or subtle divider line.
            if (spec.MeterRatio >= 0)
            {
                var totalW = W - (22 * s);
                c.FillRoundRect(11 * s, 75 * s, totalW, 5.5 * s, 2.5 * s, ControlTrackBg);
                if (spec.MeterRatio > 0)
                {
                    var fillW = Math.Max(4.5 * s, totalW * Math.Clamp(spec.MeterRatio, 0.0, 1.0));
                    c.FillRoundRect(11 * s, 75 * s, fillW, 5.5 * s, 2.5 * s, spec.Accent);
                }
            }
            else if (spec.StepCount > 0)
            {
                var totalW = W - (22 * s);
                var gap = 4.0 * s;
                var segW = (totalW - (gap * (spec.StepCount - 1))) / spec.StepCount;
                for (var i = 0; i < spec.StepCount; i++)
                {
                    var sx = (11 * s) + (i * (segW + gap));
                    var filled = i < spec.StepFill;
                    c.FillRoundRect(sx, 75 * s, segW, 5.5 * s, 2.5 * s, filled ? spec.Accent : ControlTrackBg);
                }
            }
            else
            {
                c.Line(14 * s, 78 * s, W - (14 * s), 78 * s, 1.2 * s, spec.Accent.WithAlpha(0.24));
            }

            // Action hint along the bottom.
            texts.Add(new TextOp(Fit(spec.Footer, boxW, Font(9, s)), (Int32)(6 * s), (Int32)(87 * s), boxW, (Int32)(14 * s),
                Theme.Subtle, Font(9, s)));

            return new KeyFrame { Png = c.ToPng(), Texts = texts };
        }

        private static KeyFrame RenderBase(Tile tile, Int32 width, Int32 height, Double nowSeconds)
        {
            if (tile.Kind == TileKind.Empty)
            {
                var cached = _emptyCache;
                if (cached != null && cached.W == width && cached.H == height)
                {
                    return cached.Frame;
                }

                using var ec = new Canvas(width, height);
                ec.Clear(Theme.Background);
                var es = Math.Min(width, height) / 116.0;
                ec.StrokeRoundRect(2 * es, 2 * es, width - (4 * es), height - (4 * es), 10 * es, 1.2 * es, Theme.Dim.WithAlpha(0.6));
                var ef = new KeyFrame { Png = ec.ToPng(), Texts = new List<TextOp>(0), Animated = false };
                _emptyCache = new EmptyFrameSlot(width, height, ef);
                return ef;
            }

            using var c = new Canvas(width, height);
            c.Clear(Theme.Background);
            var texts = new List<TextOp>(6);
            var s = Math.Min(width, height) / 116.0;
            var animated = false;

            switch (tile.Kind)
            {
                case TileKind.Agent:
                    animated = DrawAgent(c, texts, tile.Agent, s, nowSeconds, tile.IsSubagentViewParent);
                    break;
                case TileKind.Overflow:
                    animated = DrawOverflow(c, texts, tile, s, nowSeconds);
                    break;
                case TileKind.Launcher:
                    Launchpad.DrawTile(c, texts, tile.Launcher, s);
                    break;
                case TileKind.QuestionHeader:
                    animated = DrawQuestionHeader(c, texts, tile.Question, s, nowSeconds);
                    break;
                case TileKind.QuestionOption:
                    DrawQuestionOption(c, texts, tile.Question, tile.OptionIndex, tile.Selected, s);
                    break;
                case TileKind.QuestionTerminal:
                    DrawQuestionTerminal(c, texts, s);
                    break;
                case TileKind.ExpiredNotice:
                    DrawExpiredNotice(c, texts, tile.ExpiredNotice, s);
                    break;
                default:
                    c.StrokeRoundRect(2 * s, 2 * s, width - (4 * s), height - (4 * s), 10 * s, 1.2 * s, Theme.Dim.WithAlpha(0.6));
                    break;
            }

            if (tile.Selected && tile.Kind == TileKind.Agent)
            {
                DrawDialHalo(c, s, BlueInfo);
            }

            return new KeyFrame { Png = c.ToPng(), Texts = texts, Animated = animated };
        }

        private static Boolean HasWaitingOrAlertSubagent(List<AgentRecord> subs)
        {
            for (var i = 0; i < subs.Count; i++)
            {
                var sub = subs[i];
                if (sub.State == AgentState.NeedsYou || sub.IsUnacknowledgedAlert)
                {
                    return true;
                }
            }

            return false;
        }

        private static Boolean DrawAgent(Canvas c, List<TextOp> texts, AgentRecord a, Double s, Double now, Boolean isSubagentViewParent = false)
        {
            Double W = c.Width, H = c.Height;
            Double fx = 2 * s, fy = 2 * s, fw = W - (4 * s), fh = H - (4 * s), fr = 10 * s;
            var inState = Math.Max(0, now - a.Since);
            var isStale = a.IsStale(now);
            var isStickyAlert = a.IsUnacknowledgedAlert;
            var isAckedAlert = a.Sticky && a.Acknowledged;
            var alertCol = String.Equals(a.AlertLevel, "amber", StringComparison.OrdinalIgnoreCase) ? Theme.NeedsYou : Theme.Urgent;
            var subWaiting = !isSubagentViewParent && HasWaitingOrAlertSubagent(a.Subagents);
            var animated = false;

            if (a.IsSubagent && !a.Sticky && (a.State == AgentState.Done || a.State == AgentState.Error || a.State == AgentState.Idle))
            {
                c.Opacity = 1 - (0.65 * Math.Clamp(inState / SlotStore.SubagentDoneTtl.TotalSeconds, 0, 1));
            }

            // Frame and state treatment.
            if (isStickyAlert)
            {
                var p = 0.5 + (0.5 * Math.Sin(now * 4.5));
                c.FillRoundRect(fx, fy, fw, fh, fr, alertCol.WithAlpha(0.12 + (0.20 * p)));
                c.StrokeRoundRect(fx + (1.5 * s), fy + (1.5 * s), fw - (3 * s), fh - (3 * s), fr - s, 3 * s, alertCol);
                animated = true;
            }
            else if (isAckedAlert)
            {
                c.StrokeRoundRect(fx + s, fy + s, fw - (2 * s), fh - (2 * s), fr - s, 2 * s, Theme.Done);
            }
            else if (isStale)
            {
                c.FillRoundRect(fx, fy, fw, fh, fr, Theme.Stale.WithAlpha(0.08));
                c.StrokeRoundRect(fx + s, fy + s, fw - (2 * s), fh - (2 * s), fr - s, 2.2 * s, Theme.Stale);
            }
            else
            {
                switch (a.State)
                {
                    case AgentState.Running:
                    {
                        c.StrokeRoundRect(fx, fy, fw, fh, fr, 2 * s, Theme.Running.WithAlpha(0.22));
                        var head = (now * 0.45) % 1.0;
                        c.Comet(fx, fy, fw, fh, fr, 3.2 * s, head, 0.28, Theme.Running);
                        animated = true;
                        break;
                    }

                    case AgentState.NeedsYou:
                    {
                        var urgent = inState > EscalateAfterSeconds;
                        var col = urgent ? Theme.Urgent : Theme.NeedsYou;
                        var speed = urgent ? 7.0 : 3.2;
                        var p = 0.5 + (0.5 * Math.Sin(now * speed));
                        c.FillRoundRect(fx, fy, fw, fh, fr, col.WithAlpha(0.10 + (0.22 * p)));
                        c.StrokeRoundRect(fx + (1.5 * s), fy + (1.5 * s), fw - (3 * s), fh - (3 * s), fr - s, 3 * s, col);
                        animated = true;
                        break;
                    }

                    case AgentState.Done:
                        c.StrokeRoundRect(fx + s, fy + s, fw - (2 * s), fh - (2 * s), fr - s, 2 * s, Theme.Done);
                        animated = inState < 1.6;
                        break;

                    case AgentState.Error:
                        c.StrokeRoundRect(fx + s, fy + s, fw - (2 * s), fh - (2 * s), fr - s, 2.5 * s, Theme.Urgent);
                        animated = true;
                        break;

                    default:
                        c.StrokeRoundRect(fx + s, fy + s, fw - (2 * s), fh - (2 * s), fr - s, 1.5 * s, Theme.Dim);
                        break;
                }
            }

            if (isSubagentViewParent)
            {
                c.StrokeRoundRect(1.2 * s, 1.2 * s, W - (2.4 * s), H - (2.4 * s), 10.5 * s, 1.6 * s, Theme.ToolColor(a.EffectiveTool).WithAlpha(0.85));
            }

            // Tool badge, top left; sub-agents get a connector stub, parents/alerts/stop-requests get a live status pill.
            var tool = a.EffectiveTool;
            var tc = Theme.ToolColor(tool);
            c.FillCircle(17 * s, 17 * s, 9 * s, BadgeCircleBg);
            c.StrokeCircle(17 * s, 17 * s, 9 * s, 1.6 * s, tc);
            texts.Add(new TextOp(Theme.ToolLetter(tool), (Int32)(8 * s), (Int32)(9 * s), (Int32)(18 * s), (Int32)(16 * s), Theme.Title, Font(11, s)));

            var hasOpen = !String.IsNullOrEmpty(a.OpenTarget);
            if (isSubagentViewParent)
            {
                c.FillRoundRect(28 * s, 9 * s, 48 * s, 15 * s, 4.5 * s, tc.WithAlpha(0.22));
                texts.Add(new TextOp("← back", (Int32)(28 * s), (Int32)(9 * s), (Int32)(48 * s), (Int32)(15 * s), Theme.Title, Font(8, s)));
            }
            else if (isStickyAlert)
            {
                var lbl = hasOpen ? "ALERT ↗" : "ALERT";
                c.FillRoundRect(28 * s, 9 * s, 52 * s, 15 * s, 4.5 * s, alertCol.WithAlpha(0.26));
                texts.Add(new TextOp(lbl, (Int32)(28 * s), (Int32)(9 * s), (Int32)(52 * s), (Int32)(15 * s), Theme.Title, Font(8, s)));
            }
            else if (isAckedAlert)
            {
                c.FillRoundRect(28 * s, 9 * s, 48 * s, 15 * s, 4.5 * s, Theme.Done.WithAlpha(0.24));
                texts.Add(new TextOp("ACK", (Int32)(28 * s), (Int32)(9 * s), (Int32)(48 * s), (Int32)(15 * s), Theme.Done, Font(8, s)));
            }
            else if (a.StopRequested && (a.State == AgentState.Running || a.State == AgentState.NeedsYou))
            {
                c.FillRoundRect(28 * s, 9 * s, 54 * s, 15 * s, 4.5 * s, Theme.Urgent.WithAlpha(0.26));
                texts.Add(new TextOp("STOPPING", (Int32)(28 * s), (Int32)(9 * s), (Int32)(54 * s), (Int32)(15 * s), Theme.Title, Font(8, s)));
            }
            else if (a.Subagents.Count > 0)
            {
                var pillCol = subWaiting ? Theme.NeedsYou : BlueInfo;
                c.FillRoundRect(28 * s, 9 * s, 54 * s, 15 * s, 4.5 * s, pillCol.WithAlpha(subWaiting ? 0.24 : 0.14));
                var dots = Math.Min(3, a.Subagents.Count);
                for (var i = 0; i < dots; i++)
                {
                    var sub = a.Subagents[i];
                    var dotCol = sub.IsStale(now) ? Theme.Stale : StateColor(sub.State);
                    c.FillCircle((34 + (i * 7)) * s, 16.5 * s, 2.4 * s, dotCol);
                }

                var badgeX = (Int32)((32 + (dots * 7)) * s);
                var badgeW = Math.Max(14, (Int32)(82 * s) - badgeX);
                var badgeText = Board.HasMultipleRunningSubagents(a) ? $"{a.Subagents.Count}▸" : a.Subagents.Count.ToString();
                texts.Add(new TextOp(badgeText, badgeX, (Int32)(9 * s), badgeW, (Int32)(15 * s), pillCol, Font(8, s)));
                if (subWaiting)
                {
                    animated = true;
                }
            }
            else if (hasOpen)
            {
                c.FillRoundRect(28 * s, 9 * s, 22 * s, 15 * s, 4.5 * s, PillDarkBg);
                texts.Add(new TextOp("↗", (Int32)(28 * s), (Int32)(9 * s), (Int32)(22 * s), (Int32)(15 * s), BlueInfo, Font(9, s)));
            }
            else if (a.IsSubagent)
            {
                c.Line(28 * s, 17 * s, 37 * s, 17 * s, 1.4 * s, ConnectorGray);
                c.FillCircle(39 * s, 17 * s, 2.2 * s, ConnectorGray);
            }

            // Status glyph, top right.
            DrawGlyph(c, texts, a, s, now, inState, isStale, isStickyAlert, alertCol);

            // Body lines: Name (or fallback), Who (harness · model), Detail (second primary line), Task · Step, and Subagents.
            var boxW = (Int32)(W - (12 * s));
            var xLeft = (Int32)(6 * s);
            var who = a.WhoLabel;
            var work = a.TaskStepLabel;
            var subLine = !isSubagentViewParent && a.Subagents.Count > 0 ? SubagentsLine(a, now, boxW, Font(8, s)) : "";
            var subtitle = Subtitle(a, isStale);

            var extraLines = (who.Length > 0 ? 1 : 0) + (work.Length > 0 ? 1 : 0) + (subLine.Length > 0 ? 1 : 0);
            if (extraLines == 0)
            {
                var titleFont = FitsAt(a.Title, boxW, Font(14, s))
                    ? Font(14, s)
                    : (FitsAt(a.Title, boxW, Font(12, s)) ? Font(12, s) : Font(10, s));
                var subFont = FitsAt(subtitle, boxW, Font(11, s)) ? Font(11, s) : Font(10, s);
                texts.Add(new TextOp(Fit(a.Title, boxW, titleFont), xLeft, (Int32)(33 * s), boxW, (Int32)(20 * s), Theme.Title, titleFont));
                texts.Add(new TextOp(Fit(subtitle, boxW, subFont), xLeft, (Int32)(54 * s), boxW, (Int32)(16 * s), SubtitleColor(a, inState, isStale), subFont));
            }
            else
            {
                var rowCount = 2 + extraLines;
                var titlePx = extraLines >= 3 ? 10 : (FitsAt(a.Title, boxW, Font(12, s)) ? 12 : 10);
                var subPx = extraLines >= 3 ? 9 : (FitsAt(subtitle, boxW, Font(10, s)) ? 10 : 9);
                (Double StartY, Double StepY, Double RowH) layout = rowCount switch
                {
                    3 => (26.0, 16.5, 14.5),
                    4 => (24.5, 13.8, 12.8),
                    _ => (23.0, 11.6, 11.2),
                };

                var rowIdx = 0;
                void AddRow(String txt, Rgba col, Int32 px)
                {
                    var fSize = Font(px, s);
                    var ry = (Int32)((layout.StartY + (rowIdx * layout.StepY)) * s);
                    var rh = Math.Max(fSize, (Int32)(layout.RowH * s));
                    texts.Add(new TextOp(Fit(txt, boxW, fSize), xLeft, ry, boxW, rh, col, fSize));
                    rowIdx++;
                }

                AddRow(a.Title, Theme.Title, titlePx);
                if (who.Length > 0)
                {
                    AddRow(who, tc, 8);
                }

                AddRow(subtitle, SubtitleColor(a, inState, isStale), subPx);
                if (work.Length > 0)
                {
                    AddRow(work, BlueInfo, 8);
                }

                if (subLine.Length > 0)
                {
                    AddRow(subLine, subWaiting ? Theme.NeedsYou : Theme.Subtle, 8);
                }
            }

            // Bottom status bar.
            DrawStatusBar(c, texts, a, s, now, inState, isStale);
            return animated;
        }

        private static String SubagentsLine(AgentRecord parent, Double now, Int32 boxWidth, Int32 fontSize)
        {
            static String ShortState(AgentRecord s, Double nowSec) =>
                s.IsStale(nowSec) ? "stale" : s.State switch
                {
                    AgentState.NeedsYou => "wait",
                    AgentState.Error => "err",
                    AgentState.Running => "run",
                    AgentState.Done => "done",
                    _ => "idle",
                };

            static String LabelOf(AgentRecord s) =>
                !String.IsNullOrEmpty(s.EffectiveRole) ? s.EffectiveRole : s.Title;

            if (parent.Subagents.Count == 1)
            {
                var s0 = parent.Subagents[0];
                return $"└ {LabelOf(s0)} · {ShortState(s0, now)}";
            }

            var first = parent.Subagents[0];
            var second = parent.Subagents[1];
            var extra = parent.Subagents.Count > 2 ? $" +{parent.Subagents.Count - 2}" : "";
            var two = $"└ {LabelOf(first)}:{ShortState(first, now)} · {LabelOf(second)}:{ShortState(second, now)}{extra}";
            if (FitsAt(two, boxWidth, fontSize))
            {
                return two;
            }

            var waitingCount = parent.WaitingSubagentCount;
            if (waitingCount > 0)
            {
                return $"└ {parent.Subagents.Count} sub · {waitingCount} wait";
            }

            return $"└ {LabelOf(first)}:{ShortState(first, now)} +{parent.Subagents.Count - 1}";
        }

        private static void DrawGlyph(Canvas c, List<TextOp> texts, AgentRecord a, Double s, Double now, Double inState, Boolean isStale = false, Boolean isStickyAlert = false, Rgba alertCol = default)
        {
            var gx = c.Width - (19 * s);
            var gy = 17 * s;
            if (isStickyAlert)
            {
                c.FillCircle(gx, gy, 8 * s, alertCol);
                texts.Add(new TextOp("!", (Int32)(gx - (8 * s)), (Int32)(gy - (8 * s)), (Int32)(16 * s), (Int32)(16 * s), Theme.OnRed, Font(12, s)));
                return;
            }

            if (isStale)
            {
                c.StrokeCircle(gx, gy, 7.5 * s, 1.8 * s, Theme.Stale);
                c.Line(gx, gy, gx, gy - (4.2 * s), 1.8 * s, Theme.Stale);
                c.Line(gx, gy, gx + (3.2 * s), gy + (1.8 * s), 1.8 * s, Theme.Stale);
                return;
            }

            switch (a.State)
            {
                case AgentState.Done:
                {
                    // The checkmark draws itself once, over 0.6 s, when the agent finishes.
                    var p = Math.Clamp(inState / 0.6, 0, 1);
                    var p0 = (x: gx - (7 * s), y: gy);
                    var p1 = (x: gx - (2 * s), y: gy + (5 * s));
                    var p2 = (x: gx + (8 * s), y: gy - (7 * s));
                    if (p < 0.35)
                    {
                        var q = p / 0.35;
                        c.Line(p0.x, p0.y, p0.x + ((p1.x - p0.x) * q), p0.y + ((p1.y - p0.y) * q), 3.2 * s, Theme.Done);
                    }
                    else
                    {
                        var q = (p - 0.35) / 0.65;
                        Span<(Double x, Double y)> pts = stackalloc (Double x, Double y)[3]
                        {
                            p0,
                            p1,
                            (p1.x + ((p2.x - p1.x) * q), p1.y + ((p2.y - p1.y) * q)),
                        };
                        c.Polyline(pts, 3.2 * s, Theme.Done);
                    }

                    break;
                }

                case AgentState.NeedsYou:
                {
                    var col = inState > EscalateAfterSeconds ? Theme.Urgent : Theme.NeedsYou;
                    c.FillCircle(gx, gy, 8 * s, col);
                    texts.Add(new TextOp("!", (Int32)(gx - (8 * s)), (Int32)(gy - (8 * s)), (Int32)(16 * s), (Int32)(16 * s),
                        inState > EscalateAfterSeconds ? Theme.OnRed : Theme.OnAmber, Font(12, s)));
                    break;
                }

                case AgentState.Error:
                    c.StrokeCircle(gx, gy, 7.5 * s, 2 * s, Theme.Urgent);
                    c.Line(gx - (3.5 * s), gy - (3.5 * s), gx + (3.5 * s), gy + (3.5 * s), 2 * s, Theme.Urgent);
                    c.Line(gx - (3.5 * s), gy + (3.5 * s), gx + (3.5 * s), gy - (3.5 * s), 2 * s, Theme.Urgent);
                    break;

                case AgentState.Running:
                {
                    // Three dots that light in sequence.
                    for (var i = 0; i < 3; i++)
                    {
                        var phase = ((now * 2.2) - (i * 0.33)) % 1.0;
                        var lit = phase < 0 ? 0 : Math.Max(0, 1 - (phase * 2.5));
                        c.FillCircle(gx - (7 * s) + (i * 7 * s), gy, 2.3 * s, Theme.Running.WithAlpha(0.3 + (0.7 * lit)));
                    }

                    break;
                }
            }
        }

        private static void DrawStatusBar(Canvas c, List<TextOp> texts, AgentRecord a, Double s, Double now, Double inState, Boolean isStale = false)
        {
            Double W = c.Width;
            var small = Font(10, s);
            if (a.IsUnacknowledgedAlert)
            {
                var col = String.Equals(a.AlertLevel, "amber", StringComparison.OrdinalIgnoreCase) ? Theme.NeedsYou : Theme.Urgent;
                c.FillRoundRect(10 * s, 98 * s, W - (20 * s), 5 * s, 2.5 * s, col);
                texts.Add(new TextOp($"tap to ack · {ElapsedCompact(inState)}", (Int32)(6 * s), (Int32)(79 * s), (Int32)(W - (12 * s)), (Int32)(15 * s), col, Font(9, s)));
                return;
            }

            if (a.Sticky && a.Acknowledged)
            {
                c.FillRoundRect(10 * s, 98 * s, W - (20 * s), 5 * s, 2.5 * s, Theme.Done);
                texts.Add(new TextOp("acknowledged " + Ago(inState), (Int32)(6 * s), (Int32)(78 * s), (Int32)(W - (12 * s)), (Int32)(16 * s), Theme.Done, Font(9, s)));
                return;
            }

            if (isStale)
            {
                if (a.Progress >= 0)
                {
                    texts.Add(new TextOp("stale", (Int32)(8 * s), (Int32)(83 * s), (Int32)(34 * s), (Int32)(16 * s), Theme.Stale, Font(9, s)));
                    texts.Add(new TextOp(ElapsedCompact(a.StaleSeconds(now)), (Int32)(42 * s), (Int32)(83 * s), (Int32)(30 * s), (Int32)(16 * s), Theme.Subtle, Font(9, s)));
                    texts.Add(new TextOp($"{a.Progress}%", (Int32)(W - (42 * s)), (Int32)(83 * s), (Int32)(36 * s), (Int32)(16 * s), ProgressTextGray, Font(10, s)));
                    var pw = W - (20 * s);
                    c.FillRoundRect(10 * s, 104 * s, pw, 4 * s, 2 * s, ProgressTrackBg);
                    var fillW = Math.Max(4 * s, pw * Math.Clamp(a.Progress / 100.0, 0, 1));
                    c.FillRoundRect(10 * s, 104 * s, fillW, 4 * s, 2 * s, Theme.Stale);
                }
                else
                {
                    c.FillRoundRect(10 * s, 98 * s, W - (20 * s), 5 * s, 2.5 * s, Theme.Stale.WithAlpha(0.8));
                    texts.Add(new TextOp("stale " + Ago(a.StaleSeconds(now)), (Int32)(6 * s), (Int32)(80 * s), (Int32)(W - (12 * s)), (Int32)(16 * s), Theme.Stale, small));
                }

                return;
            }

            switch (a.State)
            {
                case AgentState.Running:
                {
                    // Campfire: the flames grow with each tool call and die to embers when nothing happens.
                    var fireX = a.Progress >= 0 ? 27 : 34;
                    var fireY = a.Progress >= 0 ? 96 : 101;
                    Whimsy.Campfire(c, fireX, fireY, s, now, Whimsy.Heat(a.Beats, now), a.Beats);
                    if (a.Progress >= 0)
                    {
                        texts.Add(new TextOp(ElapsedCompact(inState), (Int32)(44 * s), (Int32)(83 * s), (Int32)(32 * s), (Int32)(16 * s), Theme.Subtle, Font(9, s)));
                        texts.Add(new TextOp($"{a.Progress}%", (Int32)(W - (40 * s)), (Int32)(83 * s), (Int32)(34 * s), (Int32)(16 * s), ProgressTextGray, Font(10, s)));
                        var pw = W - (20 * s);
                        c.FillRoundRect(10 * s, 104 * s, pw, 4 * s, 2 * s, ProgressTrackBg);
                        var fillW = Math.Max(4 * s, pw * Math.Clamp(a.Progress / 100.0, 0, 1));
                        c.FillRoundRect(10 * s, 104 * s, fillW, 4 * s, 2 * s, Theme.Running);
                    }
                    else
                    {
                        texts.Add(new TextOp(ElapsedCompact(inState), (Int32)(W - (52 * s)), (Int32)(88 * s), (Int32)(46 * s), (Int32)(16 * s), ProgressTextGray, Font(11, s)));
                    }

                    break;
                }

                case AgentState.NeedsYou:
                {
                    // A cat naps while the agent waits on you. Leave it too long and the cat wakes up.
                    var urgent = inState > EscalateAfterSeconds;
                    Whimsy.SleepingCat(c, 28, 96, s, now, urgent, urgent ? Theme.Urgent : Theme.NeedsYou);
                    texts.Add(new TextOp("wait " + ElapsedCompact(inState), (Int32)(W - (62 * s)), (Int32)(88 * s), (Int32)(56 * s), (Int32)(16 * s),
                        urgent ? Theme.Urgent : Theme.NeedsYou, Font(10, s)));
                    break;
                }

                case AgentState.Done:
                    c.FillRoundRect(10 * s, 98 * s, W - (20 * s), 5 * s, 2.5 * s, Theme.Done);
                    texts.Add(new TextOp("done " + Ago(inState), (Int32)(6 * s), (Int32)(78 * s), (Int32)(W - (12 * s)), (Int32)(16 * s), Theme.Subtle, small));
                    Whimsy.Sparkles(c, W - (19 * s), 17 * s, s, inState);
                    break;

                case AgentState.Error:
                    c.FillRoundRect(10 * s, 98 * s, W - (20 * s), 5 * s, 2.5 * s, Theme.Urgent);
                    texts.Add(new TextOp("stopped " + Ago(inState), (Int32)(6 * s), (Int32)(78 * s), (Int32)(W - (12 * s)), (Int32)(16 * s), Theme.Subtle, small));
                    Whimsy.Smoke(c, W - (19 * s), 12 * s, s, now);
                    break;

                default:
                    c.FillRoundRect(10 * s, 98 * s, W - (20 * s), 5 * s, 2.5 * s, Theme.Dim);
                    texts.Add(new TextOp("idle " + Ago(inState), (Int32)(6 * s), (Int32)(78 * s), (Int32)(W - (12 * s)), (Int32)(16 * s), Theme.Idle, small));
                    break;
            }
        }

        private static Boolean DrawOverflow(Canvas c, List<TextOp> texts, Tile tile, Double s, Double now)
        {
            Double W = c.Width, H = c.Height;
            var waiting = false;
            for (var i = 0; i < tile.Hidden.Count; i++)
            {
                if (tile.Hidden[i].State == AgentState.NeedsYou)
                {
                    waiting = true;
                    break;
                }
            }

            if (waiting)
            {
                var p = 0.5 + (0.5 * Math.Sin(now * 3.2));
                c.StrokeRoundRect(3.5 * s, 3.5 * s, W - (7 * s), H - (7 * s), 9 * s, 3 * s, Theme.NeedsYou.WithAlpha(0.4 + (0.6 * p)));
            }
            else
            {
                c.StrokeRoundRect(3 * s, 3 * s, W - (6 * s), H - (6 * s), 9 * s, 1.5 * s, OverflowBorderDim);
            }

            if (tile.OnLaterPage)
            {
                texts.Add(new TextOp("back", 0, (Int32)(30 * s), (Int32)W, (Int32)(30 * s), Theme.Title, Font(20, s)));
                texts.Add(new TextOp("to first page", 0, (Int32)(64 * s), (Int32)W, (Int32)(16 * s), Theme.Subtle, Font(10, s)));
                return waiting;
            }

            texts.Add(new TextOp("+" + tile.Hidden.Count, 0, (Int32)(24 * s), (Int32)W, (Int32)(38 * s), Theme.Title, Font(28, s)));
            var dotCount = Math.Min(4, tile.Hidden.Count);
            var dx = 14 * s;
            var startX = (W / 2) - ((dotCount - 1) * dx / 2);
            for (var i = 0; i < dotCount; i++)
            {
                c.FillCircle(startX + (i * dx), 76 * s, 4.5 * s, StateColor(tile.Hidden[i].State));
            }

            texts.Add(new TextOp(waiting ? "one needs you" : "more agents", 0, (Int32)(88 * s), (Int32)W, (Int32)(16 * s),
                waiting ? Theme.NeedsYou : Theme.Subtle, Font(10, s)));
            return waiting;
        }

        private static Boolean DrawQuestionHeader(Canvas c, List<TextOp> texts, QuestionPrompt q, Double s, Double now)
        {
            Double W = c.Width, H = c.Height;
            var pulse = 0.5 + (0.5 * Math.Sin(now * 3.4));
            c.FillRoundRect(2 * s, 2 * s, W - (4 * s), H - (4 * s), 10 * s, Theme.NeedsYou.WithAlpha(0.10 + (0.12 * pulse)));
            c.StrokeRoundRect(2.5 * s, 2.5 * s, W - (5 * s), H - (5 * s), 9.5 * s, 2.6 * s, Theme.NeedsYou);

            var tc = Theme.ToolColor(q.Tool);
            c.FillCircle(16 * s, 16 * s, 8.5 * s, BadgeCircleBg);
            c.StrokeCircle(16 * s, 16 * s, 8.5 * s, 1.5 * s, tc);
            texts.Add(new TextOp(Theme.ToolLetter(q.Tool), (Int32)(8 * s), (Int32)(8 * s), (Int32)(16 * s), (Int32)(16 * s), Theme.Title, Font(10, s)));
            texts.Add(new TextOp("?", (Int32)(W - (24 * s)), (Int32)(8 * s), (Int32)(18 * s), (Int32)(16 * s), Theme.NeedsYou, Font(13, s)));

            var boxW = (Int32)(W - (12 * s));
            var lines = WrapLines(q.Question.Length > 0 ? q.Question : q.Project, boxW, Font(11, s), 3);
            for (var i = 0; i < lines.Count; i++)
            {
                texts.Add(new TextOp(lines[i], (Int32)(6 * s), (Int32)((32 + (i * 17)) * s), boxW, (Int32)(16 * s), Theme.Title, Font(11, s)));
            }

            texts.Add(new TextOp(Fit(q.Project, boxW, Font(10, s)), (Int32)(6 * s), (Int32)(92 * s), boxW, (Int32)(14 * s), Theme.NeedsYou, Font(10, s)));
            return true;
        }

        private static void DrawQuestionOption(Canvas c, List<TextOp> texts, QuestionPrompt q, Int32 idx, Boolean selected, Double s)
        {
            Double W = c.Width, H = c.Height;
            var opt = q.Options[idx];
            var letter = ((Char)('A' + idx)).ToString();
            var border = opt.Recommended ? GreenRec : QuestionBorderDim;

            c.FillRoundRect(2 * s, 2 * s, W - (4 * s), H - (4 * s), 10 * s, (opt.Recommended ? GreenRec : Theme.Running).WithAlpha(opt.Recommended ? 0.12 : 0.05));
            c.StrokeRoundRect(2.5 * s, 2.5 * s, W - (5 * s), H - (5 * s), 9.5 * s, (opt.Recommended ? 2.6 : 1.8) * s, border);

            // Option letter badge top-left.
            c.FillRoundRect(8 * s, 8 * s, 22 * s, 20 * s, 6 * s, opt.Recommended ? GreenRec : PillDarkBg);
            texts.Add(new TextOp(letter, (Int32)(8 * s), (Int32)(9 * s), (Int32)(22 * s), (Int32)(18 * s),
                opt.Recommended ? GreenRecDarkText : Theme.Title, Font(12, s)));

            if (opt.Recommended)
            {
                c.FillRoundRect(W - (44 * s), 9 * s, 36 * s, 16 * s, 5 * s, GreenRec.WithAlpha(0.22));
                texts.Add(new TextOp("REC", (Int32)(W - (44 * s)), (Int32)(9 * s), (Int32)(36 * s), (Int32)(16 * s), GreenRec, Font(9, s)));
            }

            var boxW = (Int32)(W - (12 * s));
            var lines = WrapLines(opt.Label, boxW, Font(12, s), 2);
            for (var i = 0; i < lines.Count; i++)
            {
                texts.Add(new TextOp(lines[i], (Int32)(6 * s), (Int32)((38 + (i * 18)) * s), boxW, (Int32)(18 * s), Theme.Title, Font(12, s)));
            }

            if (!String.IsNullOrEmpty(opt.Detail))
            {
                texts.Add(new TextOp(Fit(opt.Detail, boxW, Font(10, s)), (Int32)(6 * s), (Int32)(84 * s), boxW, (Int32)(15 * s), Theme.Subtle, Font(10, s)));
            }
            else if (opt.Recommended)
            {
                texts.Add(new TextOp("recommended", (Int32)(6 * s), (Int32)(86 * s), boxW, (Int32)(14 * s), GreenRec, Font(10, s)));
            }

            if (selected)
            {
                DrawDialHalo(c, s, BlueInfo);
            }
        }

        private static void DrawQuestionTerminal(Canvas c, List<TextOp> texts, Double s)
        {
            Double W = c.Width, H = c.Height;
            c.StrokeRoundRect(3 * s, 3 * s, W - (6 * s), H - (6 * s), 9.5 * s, 1.6 * s, QuestionBorderDim);
            texts.Add(new TextOp(">_", 0, (Int32)(24 * s), (Int32)W, (Int32)(30 * s), Theme.Title, Font(22, s)));
            texts.Add(new TextOp("type in", 0, (Int32)(62 * s), (Int32)W, (Int32)(16 * s), Theme.Subtle, Font(10, s)));
            texts.Add(new TextOp("terminal", 0, (Int32)(78 * s), (Int32)W, (Int32)(16 * s), Theme.Subtle, Font(10, s)));
        }

        private static void DrawExpiredNotice(Canvas c, List<TextOp> texts, ExpiredQuestionNotice notice, Double s)
        {
            Double W = c.Width, H = c.Height;
            var boxW = (Int32)(W - (12 * s));
            c.FillRoundRect(2 * s, 2 * s, W - (4 * s), H - (4 * s), 10 * s, Theme.Stale.WithAlpha(0.14));
            c.StrokeRoundRect(2.5 * s, 2.5 * s, W - (5 * s), H - (5 * s), 9.5 * s, 2.2 * s, Theme.Stale);
            c.FillRoundRect(8 * s, 9 * s, 54 * s, 15 * s, 4.5 * s, Theme.Stale.WithAlpha(0.26));
            texts.Add(new TextOp("EXPIRED", (Int32)(8 * s), (Int32)(9 * s), (Int32)(54 * s), (Int32)(15 * s), Theme.Title, Font(8, s)));

            var qText = !String.IsNullOrEmpty(notice?.Question) ? notice.Question : (notice?.Project ?? "question");
            texts.Add(new TextOp(Fit(qText, boxW, Font(11, s)), (Int32)(6 * s), (Int32)(34 * s), boxW, (Int32)(17 * s), Theme.Title, Font(11, s)));

            var outcome = notice != null && notice.HadDefault
                ? $"default: {notice.ChosenOption}"
                : "timed out";
            texts.Add(new TextOp(Fit(outcome, boxW, Font(10, s)), (Int32)(6 * s), (Int32)(56 * s), boxW, (Int32)(15 * s), Theme.Stale, Font(10, s)));
            texts.Add(new TextOp("tap to dismiss", (Int32)(6 * s), (Int32)(86 * s), boxW, (Int32)(14 * s), Theme.Subtle, Font(9, s)));
        }

        private static void DrawDialHalo(Canvas c, Double s, Rgba col)
        {
            Double W = c.Width, H = c.Height;
            c.StrokeRoundRect(1.2 * s, 1.2 * s, W - (2.4 * s), H - (2.4 * s), 10.5 * s, 2.2 * s, col);
        }

        private static List<String> WrapLines(String text, Int32 boxWidth, Int32 fontSize, Int32 maxLines)
        {
            text = (text ?? "").Replace('\n', ' ').Trim();
            var maxChars = Math.Max(5, (Int32)(boxWidth / (fontSize * GlyphWidth)));
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var lines = new List<String>();
            var cur = "";
            foreach (var w in words)
            {
                var next = cur.Length == 0 ? w : cur + " " + w;
                if (next.Length <= maxChars)
                {
                    cur = next;
                }
                else
                {
                    if (cur.Length > 0)
                    {
                        lines.Add(cur);
                        if (lines.Count == maxLines - 1)
                        {
                            cur = w;
                            continue;
                        }
                    }

                    cur = Fit(w, boxWidth, fontSize);
                    if (lines.Count >= maxLines)
                    {
                        break;
                    }
                }
            }

            if (cur.Length > 0 && lines.Count < maxLines)
            {
                lines.Add(Fit(cur, boxWidth, fontSize));
            }
            else if (cur.Length > 0 && lines.Count == maxLines)
            {
                lines[maxLines - 1] = Fit(lines[maxLines - 1] + " " + cur, boxWidth, fontSize);
            }

            return lines;
        }

        public static Rgba StateColor(AgentState st) => st switch
        {
            AgentState.NeedsYou => Theme.NeedsYou,
            AgentState.Error => Theme.Urgent,
            AgentState.Running => Theme.Running,
            AgentState.Done => Theme.Done,
            _ => Theme.Idle,
        };

        public static String Subtitle(AgentRecord a, Boolean isStale = false)
        {
            if (a.State == AgentState.NeedsYou && !isStale)
            {
                return a.Event == "PermissionRequest" && a.Detail.Length > 0 ? "Allow? " + a.Detail : (a.Detail.Length > 0 ? a.Detail : "needs you");
            }

            if (a.Detail.Length > 0 && !String.Equals(a.Title, a.Detail, StringComparison.Ordinal))
            {
                return a.Detail;
            }

            if (a.IsSubagent && a.Project.Length > 0)
            {
                return a.Project;
            }

            if (isStale)
            {
                return "stale";
            }

            return a.State switch
            {
                AgentState.Running => "working",
                AgentState.Done => "your turn",
                AgentState.Error => "error",
                _ => "idle",
            };
        }

        private static Rgba SubtitleColor(AgentRecord a, Double inState, Boolean isStale = false)
        {
            if (isStale)
            {
                return Theme.Stale;
            }

            return a.State switch
            {
                AgentState.NeedsYou => inState > EscalateAfterSeconds ? Theme.Urgent : Theme.NeedsYou,
                AgentState.Error => Theme.Urgent,
                _ => Theme.Subtle,
            };
        }

        private static Int32 Font(Int32 px, Double s) => Math.Max(8, (Int32)Math.Round(px * s));

        // Average glyph width as a share of font size. Deliberately generous: the keypad's font isn't known in advance.
        private const Double GlyphWidth = 0.64;

        private static Boolean FitsAt(String text, Int32 boxWidth, Int32 fontSize) => (text ?? "").Length * fontSize * GlyphWidth <= boxWidth;

        /// <summary>DrawText clips instead of wrapping, so trim to fit with an ellipsis (approximate glyph width).</summary>
        public static String Fit(String text, Int32 boxWidth, Int32 fontSize)
        {
            if (String.IsNullOrEmpty(text))
            {
                return "";
            }

            if (text.IndexOf('\n') >= 0)
            {
                text = text.Replace('\n', ' ');
            }

            text = text.Trim();
            var max = Math.Max(3, (Int32)(boxWidth / (fontSize * GlyphWidth)));
            return text.Length <= max ? text : text.Substring(0, max - 1).TrimEnd() + "…";
        }

        public static String Clock(Double seconds)
        {
            var t = (Int64)Math.Max(0, seconds);
            return t < 3600 ? $"{t / 60}:{t % 60:00}" : $"{t / 3600}h{t % 3600 / 60:00}";
        }

        public static String ElapsedCompact(Double seconds)
        {
            var t = (Int64)Math.Max(0, seconds);
            if (t < 60)
            {
                return $"{t}s";
            }

            if (t < 3600)
            {
                return $"{t / 60}m";
            }

            return $"{t / 3600}h{t % 3600 / 60:00}";
        }

        public static String Ago(Double seconds)
        {
            var t = (Int64)Math.Max(0, seconds);
            return t < 60 ? "just now" : t < 3600 ? $"{t / 60}m ago" : $"{t / 3600}h ago";
        }
    }
}
