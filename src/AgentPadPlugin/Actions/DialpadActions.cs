namespace Loupedeck.AgentPadPlugin
{
    using System;

    using AgentPad.Core;

    /// <summary>
    /// MX Creative Dialpad large dial: scrubs across active agent sessions (focusing each terminal)
    /// or highlights options A..G when an interactive keypad question is on screen.
    /// </summary>
    public class AgentScrubDial : PluginDynamicAdjustment
    {
        private String _lastLabel = "agents";

        public AgentScrubDial()
            : base(displayName: "Scrub agents & choices", description: "Turn to cycle active agents or question options A to G", groupName: "Agent dialpad", hasReset: true)
        {
        }

        protected override void ApplyAdjustment(String actionParameter, Int32 diff)
        {
            var lbl = AgentPadPlugin.Hub.Scrub(diff);
            if (!String.IsNullOrEmpty(lbl))
            {
                this._lastLabel = lbl;
            }

            this.AdjustmentValueChanged(actionParameter);
        }

        protected override void RunCommand(String actionParameter)
        {
            AgentPadPlugin.Hub.ConfirmSelection();
            this.AdjustmentValueChanged(actionParameter);
        }

        protected override String GetAdjustmentValue(String actionParameter) => this._lastLabel;
    }

    /// <summary>
    /// MX Creative Dialpad roller: opt-in hardware knobs for agent effort depth, autonomy posture,
    /// and keypad animation calm/speed. Agents read effort &amp; mode via MCP or <c>~/.agentboard/mode.json</c>.
    /// </summary>
    public class AgentSteeringDial : PluginDynamicAdjustment
    {
        private String _calmLabel = "10 fps";

        public AgentSteeringDial()
            : base(hasReset: false)
        {
            this.AddParameter("effort", "Agent effort roller (fast..max)", "Agent dialpad");
            this.AddParameter("mode", "Autonomy mode roller (plan..autopilot)", "Agent dialpad");
            this.AddParameter("calm", "Keypad motion / calm roller", "Agent dialpad");
            AgentPadPlugin.Hub.SteeringChanged += () => this.AdjustmentValueChanged();
        }

        protected override void ApplyAdjustment(String actionParameter, Int32 diff)
        {
            if (diff == 0)
            {
                return;
            }

            var step = diff > 0 ? 1 : -1;
            switch (Tail(actionParameter))
            {
                case "mode":
                    AgentPadPlugin.Hub.StepMode(step);
                    break;
                case "calm":
                    this._calmLabel = AgentPadPlugin.Hub.StepCalmFps(step);
                    break;
                default:
                    AgentPadPlugin.Hub.StepEffort(step);
                    break;
            }

            this.AdjustmentValueChanged(actionParameter);
        }

        protected override String GetAdjustmentValue(String actionParameter)
        {
            var st = AgentPadPlugin.Hub.CurrentSteering;
            return Tail(actionParameter) switch
            {
                "mode" => st.Mode,
                "calm" => this._calmLabel,
                _ => st.Effort,
            };
        }

        private static String Tail(String p)
        {
            if (String.IsNullOrEmpty(p))
            {
                return "effort";
            }

            var sep = p.LastIndexOf("___", StringComparison.Ordinal);
            if (sep >= 0 && sep + 3 < p.Length)
            {
                return p.Substring(sep + 3);
            }

            var idx = p.LastIndexOf('.');
            return idx >= 0 && idx < p.Length - 1 ? p.Substring(idx + 1) : p;
        }
    }

    /// <summary>
    /// Tactile button actions designed for the 4 corner buttons on the MX Creative Dialpad
    /// (and also usable on LCD keypad pages, where they show live mode/status).
    /// </summary>
    public class DialpadButtonCommand : PluginDynamicCommand
    {
        public DialpadButtonCommand()
            : base()
        {
            this.SetWidget(true);
            this.AddParameter("confirm", "Confirm choice / Focus selected", "Agent dialpad");
            this.AddParameter("recommended", "Accept recommended / Next waiting", "Agent dialpad");
            this.AddParameter("mode", "Cycle autonomy mode", "Agent dialpad");
            this.AddParameter("effort", "Cycle effort depth", "Agent dialpad");

            AgentPadPlugin.Hub.SteeringChanged += () => this.ActionImageChanged();
            AgentPadPlugin.Hub.WaitingChanged += () => this.ActionImageChanged();
        }

        protected override void RunCommand(String actionParameter)
        {
            switch (Tail(actionParameter))
            {
                case "confirm":
                    AgentPadPlugin.Hub.ConfirmSelection();
                    break;
                case "recommended":
                    AgentPadPlugin.Hub.AcceptRecommended();
                    break;
                case "mode":
                    AgentPadPlugin.Hub.StepMode(1);
                    break;
                case "effort":
                    AgentPadPlugin.Hub.StepEffort(1);
                    break;
            }
        }

        protected override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize) => "";

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            var st = AgentPadPlugin.Hub.CurrentSteering;
            var hasQ = AgentPadPlugin.Hub.HasActiveQuestion;
            return Tail(actionParameter) switch
            {
                "confirm" => FaceDrawer.Control(imageSize, ControlDeck.ConfirmChoice(hasQ)),
                "recommended" => FaceDrawer.Control(imageSize, ControlDeck.AcceptRecommended(hasQ, AgentPadPlugin.Hub.WaitingCount)),
                "mode" => FaceDrawer.Control(imageSize, ControlDeck.Autonomy(st.Mode)),
                _ => FaceDrawer.Control(imageSize, ControlDeck.Effort(st.Effort)),
            };
        }

        private static String Tail(String p)
        {
            if (String.IsNullOrEmpty(p))
            {
                return "confirm";
            }

            var sep = p.LastIndexOf("___", StringComparison.Ordinal);
            if (sep >= 0 && sep + 3 < p.Length)
            {
                return p.Substring(sep + 3);
            }

            var idx = p.LastIndexOf('.');
            return idx >= 0 && idx < p.Length - 1 ? p.Substring(idx + 1) : p;
        }
    }

    /// <summary>
    /// Page 3 keypad actions: model pool toggles (<c>on</c> / <c>low</c> / <c>off</c> with embedded quota bars),
    /// general quota/spend gauges, global dispatch pause, graceful per-agent stop arming, and sticky alert acknowledgement.
    /// </summary>
    public class PoolControlCommand : PluginDynamicCommand
    {
        public PoolControlCommand()
            : base()
        {
            this.SetWidget(true);
            this.AddParameter("pool_claude", "Claude pool (on / low / off)", "Agent pools & gauges");
            this.AddParameter("pool_codex", "Codex pool (on / low / off)", "Agent pools & gauges");
            this.AddParameter("pool_agy", "Antigravity pool (on / low / off)", "Agent pools & gauges");
            this.AddParameter("pool_deepseek", "DeepSeek pool (on / low / off)", "Agent pools & gauges");
            this.AddParameter("meter_1", "Quota / spend gauge 1", "Agent pools & gauges");
            this.AddParameter("meter_2", "Quota / spend gauge 2", "Agent pools & gauges");
            this.AddParameter("pause", "Pause / resume agent dispatch", "Agent pools & gauges");
            this.AddParameter("stop", "Request graceful agent stop", "Agent pools & gauges");
            this.AddParameter("ack_alerts", "Acknowledge sticky alerts", "Agent pools & gauges");

            AgentPadPlugin.Hub.SteeringChanged += () => this.ActionImageChanged();
            AgentPadPlugin.Hub.SummaryChanged += () => this.ActionImageChanged("ack_alerts");
            AgentPadPlugin.Hub.WaitingChanged += () => this.ActionImageChanged("ack_alerts");
        }

        protected override void RunCommand(String actionParameter)
        {
            switch (Tail(actionParameter))
            {
                case "pool_claude":
                    AgentPadPlugin.Hub.StepPool("claude", 1);
                    break;
                case "pool_codex":
                    AgentPadPlugin.Hub.StepPool("codex", 1);
                    break;
                case "pool_agy":
                    AgentPadPlugin.Hub.StepPool("agy", 1);
                    break;
                case "pool_deepseek":
                    AgentPadPlugin.Hub.StepPool("deepseek", 1);
                    break;
                case "pause":
                    AgentPadPlugin.Hub.TogglePause();
                    break;
                case "stop":
                    AgentPadPlugin.Hub.ArmOrRequestStop();
                    break;
                case "ack_alerts":
                    AgentPadPlugin.Hub.AcknowledgeAllAlerts();
                    break;
                default:
                    AgentPadPlugin.Hub.Refresh();
                    break;
            }
        }

        protected override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize) => "";

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            var st = AgentPadPlugin.Hub.CurrentSteering;
            var sum = AgentPadPlugin.Hub.Summary;
            return Tail(actionParameter) switch
            {
                "pool_claude" => FaceDrawer.Control(imageSize, ControlDeck.ModelPool("claude", st.GetPool("claude"), AgentPadPlugin.Hub.GetPoolMeter("claude"))),
                "pool_codex" => FaceDrawer.Control(imageSize, ControlDeck.ModelPool("codex", st.GetPool("codex"), AgentPadPlugin.Hub.GetPoolMeter("codex"))),
                "pool_agy" => FaceDrawer.Control(imageSize, ControlDeck.ModelPool("agy", st.GetPool("agy"), AgentPadPlugin.Hub.GetPoolMeter("agy"))),
                "pool_deepseek" => FaceDrawer.Control(imageSize, ControlDeck.ModelPool("deepseek", st.GetPool("deepseek"), AgentPadPlugin.Hub.GetPoolMeter("deepseek"))),
                "meter_1" => FaceDrawer.Control(imageSize, ControlDeck.Meter(AgentPadPlugin.Hub.GetGeneralMeter(0), 1)),
                "meter_2" => FaceDrawer.Control(imageSize, ControlDeck.Meter(AgentPadPlugin.Hub.GetGeneralMeter(1), 2)),
                "pause" => FaceDrawer.Control(imageSize, ControlDeck.PauseDispatch(st.Paused)),
                "stop" => FaceDrawer.Control(imageSize, ControlDeck.StopAgent(AgentPadPlugin.Hub.IsStopArmed, AgentPadPlugin.Hub.SelectedAgentTitle)),
                _ => FaceDrawer.Control(imageSize, ControlDeck.AckAlerts(sum.Alerts)),
            };
        }

        private static String Tail(String p)
        {
            if (String.IsNullOrEmpty(p))
            {
                return "pool_claude";
            }

            var sep = p.LastIndexOf("___", StringComparison.Ordinal);
            if (sep >= 0 && sep + 3 < p.Length)
            {
                return p.Substring(sep + 3);
            }

            var idx = p.LastIndexOf('.');
            return idx >= 0 && idx < p.Length - 1 ? p.Substring(idx + 1) : p;
        }
    }
}
