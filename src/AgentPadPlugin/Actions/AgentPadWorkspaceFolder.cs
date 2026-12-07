namespace Loupedeck.AgentPadPlugin
{
    using System;
    using System.Collections.Generic;

    using AgentPad.Core;

    /// <summary>
    /// Single-button setup in Logi Options+: drag "AgentPad Workspace (all 9 keys)" onto any 1 key
    /// instead of mapping Agent 1 through Agent 9 individually. When closed, the key shows a live
    /// status badge. Tap to open all 9 AgentPad keys on Page 1 (and controls on Page 2 via &gt;);
    /// hold any key for half a second (or tap EXIT on Page 2) to return to your profile.
    /// </summary>
    public class AgentPadWorkspaceFolder : PluginDynamicFolder
    {
        private const String DynamicFolderEntryAction = "#DynamicFolder";

        private readonly Object _btnGate = new();
        private readonly Dictionary<Int32, (String Param, Boolean LongPressed)> _held = new();
        private Boolean _closing;
        private String[] _actions = Array.Empty<String>();
        private volatile Boolean _isLoaded;
        private volatile Boolean _isOpen;
        private Action<Int32> _onKeyChanged;
        private Action _onSummaryChanged;
        private Action _onWaitingChanged;
        private Action _onSteeringChanged;
        private Action _onSetupCompleted;

        public AgentPadWorkspaceFolder()
        {
            this.DisplayName = "AgentPad Workspace (all 9 keys)";
            this.Description = "One-button setup: tap to open all 9 AgentPad keys and controls; hold any key to exit";
            this.GroupName = "Agent keys";
        }

        public override Boolean Load()
        {
            var list = new List<String>(18);
            for (var i = 0; i < Board.Keys; i++)
            {
                list.Add(this.CreateCommandName(SlotParam(i)));
            }

            list.Add(this.CreateCommandName("next_waiting"));
            list.Add(this.CreateCommandName("accept_rec"));
            list.Add(this.CreateCommandName("clear_done"));
            list.Add(this.CreateCommandName("cycle_mode"));
            list.Add(this.CreateCommandName("cycle_effort"));
            list.Add(this.CreateCommandName("toggle_idle"));
            list.Add(this.CreateCommandName("cycle_motion"));
            list.Add(this.CreateCommandName("setup_hooks"));
            list.Add(this.CreateCommandName("exit"));
            this._actions = list.ToArray();

            this._onKeyChanged = key =>
            {
                if (this._isLoaded && this._isOpen && this.Plugin != null)
                {
                    this.CommandImageChanged(SlotParam(key));
                }
            };
            this._onSummaryChanged = () =>
            {
                if (this._isLoaded && this.Plugin != null)
                {
                    this.RefreshClosedEntryButton();
                    if (this._isOpen)
                    {
                        this.CommandImageChanged("next_waiting");
                        this.CommandImageChanged("clear_done");
                    }
                }
            };
            this._onWaitingChanged = () =>
            {
                if (this._isLoaded && this._isOpen && this.Plugin != null)
                {
                    this.CommandImageChanged("next_waiting");
                    this.CommandImageChanged("accept_rec");
                }
            };
            this._onSteeringChanged = () =>
            {
                if (this._isLoaded && this._isOpen && this.Plugin != null)
                {
                    this.CommandImageChanged("cycle_mode");
                    this.CommandImageChanged("cycle_effort");
                    this.CommandImageChanged("toggle_idle");
                    this.CommandImageChanged("cycle_motion");
                    this.CommandImageChanged("clear_done");
                    this.CommandImageChanged("accept_rec");
                }
            };
            this._onSetupCompleted = () =>
            {
                if (this._isLoaded && this._isOpen && this.Plugin != null)
                {
                    this.CommandImageChanged("setup_hooks");
                }
            };

            this._isLoaded = true;
            AgentPadPlugin.Hub.KeyChanged += this._onKeyChanged;
            AgentPadPlugin.Hub.SummaryChanged += this._onSummaryChanged;
            AgentPadPlugin.Hub.WaitingChanged += this._onWaitingChanged;
            AgentPadPlugin.Hub.SteeringChanged += this._onSteeringChanged;
            PluginProvisioner.SetupCompleted += this._onSetupCompleted;
            return true;
        }

        public override Boolean Unload()
        {
            this._isLoaded = false;
            if (this._onKeyChanged != null)
            {
                AgentPadPlugin.Hub.KeyChanged -= this._onKeyChanged;
            }

            if (this._onSummaryChanged != null)
            {
                AgentPadPlugin.Hub.SummaryChanged -= this._onSummaryChanged;
            }

            if (this._onWaitingChanged != null)
            {
                AgentPadPlugin.Hub.WaitingChanged -= this._onWaitingChanged;
            }

            if (this._onSteeringChanged != null)
            {
                AgentPadPlugin.Hub.SteeringChanged -= this._onSteeringChanged;
            }

            if (this._onSetupCompleted != null)
            {
                PluginProvisioner.SetupCompleted -= this._onSetupCompleted;
            }

            return true;
        }

        // EncoderArea skips injecting a Slot 0 Back tile on MxCreativeKeypad so all 9 LCD keys stay intact.
        public override PluginDynamicFolderNavigation GetNavigationArea(DeviceType _) =>
            PluginDynamicFolderNavigation.EncoderArea;

        public override Boolean Activate()
        {
            this._isOpen = true;
            lock (this._btnGate)
            {
                this._held.Clear();
                this._closing = false;
            }

            if (this._isLoaded && this.Plugin != null)
            {
                this.CommandImageChanged(null);
            }

            return true;
        }

        public override Boolean Deactivate()
        {
            this._isOpen = false;
            lock (this._btnGate)
            {
                this._held.Clear();
                this._closing = false;
            }

            if (this._isLoaded && this.Plugin != null)
            {
                this.RefreshClosedEntryButton();
            }

            return true;
        }

        public override String GetButtonDisplayName(PluginImageSize imageSize) => "";

        public override BitmapImage GetButtonImage(PluginImageSize imageSize)
        {
            var (w, h) = FaceDrawer.Size(imageSize);
            try
            {
                return FaceDrawer.Draw(AgentPadPlugin.Hub.RenderWorkspaceEntry(w, h), w, h);
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, "AgentPad: failed to draw workspace entry button");
                return FaceDrawer.Draw(KeyFace.Render(Tile.Empty, w, h, 0), w, h);
            }
        }

        public override IEnumerable<String> GetButtonPressActionNames(DeviceType deviceType) => this._actions;

        public override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize) => "";

        public override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            var (w, h) = FaceDrawer.Size(imageSize);
            var param = CleanParam(actionParameter);

            if (TrySlot(param, out var key))
            {
                try
                {
                    return FaceDrawer.DrawSlot(key, AgentPadPlugin.Hub.Render(key, w, h), w, h);
                }
                catch (Exception ex)
                {
                    PluginLog.Error(ex, $"AgentPad: failed to draw workspace key {key + 1}");
                    return FaceDrawer.Draw(KeyFace.Render(Tile.Empty, w, h, 0), w, h);
                }
            }

            var st = AgentPadPlugin.Hub.CurrentSteering;
            var cfg = AgentPadPlugin.Hub.Settings;
            var sum = AgentPadPlugin.Hub.Summary;
            var hasQ = AgentPadPlugin.Hub.HasActiveQuestion;
            var waiting = AgentPadPlugin.Hub.WaitingCount;
            return param switch
            {
                "next_waiting" => FaceDrawer.Control(imageSize, ControlDeck.Waiting(sum)),
                "accept_rec" => FaceDrawer.Control(imageSize, ControlDeck.AcceptRecommended(hasQ, waiting)),
                "clear_done" => FaceDrawer.Control(imageSize, ControlDeck.ClearFinished(sum.Clearable)),
                "cycle_mode" => FaceDrawer.Control(imageSize, ControlDeck.Autonomy(st.Mode)),
                "cycle_effort" => FaceDrawer.Control(imageSize, ControlDeck.Effort(st.Effort)),
                "toggle_idle" => FaceDrawer.Control(imageSize, ControlDeck.IdleCats(cfg.IdleShows, cfg.IdleSeconds)),
                "cycle_motion" => FaceDrawer.Control(imageSize, ControlDeck.Motion(cfg.Animations, cfg.Fps)),
                "setup_hooks" => FaceDrawer.Control(imageSize, ControlDeck.SetupHooks(PluginProvisioner.LastSetupTargetCount)),
                "show_giant" => FaceDrawer.Control(imageSize, ControlDeck.ShowPreview("giant")),
                "show_parade" => FaceDrawer.Control(imageSize, ControlDeck.ShowPreview("parade")),
                "show_confetti" => FaceDrawer.Control(imageSize, ControlDeck.ShowPreview("confetti")),
                "exit" => FaceDrawer.Control(imageSize, ControlDeck.ExitWorkspace()),
                _ => FaceDrawer.Draw(KeyFace.Render(Tile.Empty, w, h, 0), w, h),
            };
        }

        public override Boolean ProcessButtonEvent2(String actionParameter, DeviceButtonEvent2 buttonEvent)
        {
            if (buttonEvent == null)
            {
                return false;
            }

            var param = CleanParam(actionParameter);
            var cid = buttonEvent.ControlId;

            if (buttonEvent.IsPress())
            {
                lock (this._btnGate)
                {
                    if (!this._closing)
                    {
                        this._held[cid] = (param, false);
                    }
                }

                return true;
            }

            if (buttonEvent.IsLongPress())
            {
                lock (this._btnGate)
                {
                    this._closing = true;
                    this._held.Clear();
                }

                this.Close();
                return true;
            }

            if (buttonEvent.IsRelease())
            {
                var shouldRun = false;
                lock (this._btnGate)
                {
                    if (!this._closing && this._held.TryGetValue(cid, out var state))
                    {
                        this._held.Remove(cid);
                        shouldRun = !state.LongPressed && String.Equals(state.Param, param, StringComparison.Ordinal);
                    }
                }

                if (shouldRun)
                {
                    this.RunCommand(param);
                }

                return true;
            }

            return true;
        }

        public override void RunCommand(String actionParameter)
        {
            var param = CleanParam(actionParameter);
            if (TrySlot(param, out var key))
            {
                AgentPadPlugin.Hub.Press(key);
                return;
            }

            switch (param)
            {
                case "next_waiting":
                    AgentPadPlugin.Hub.FocusNextWaiting();
                    break;
                case "accept_rec":
                    AgentPadPlugin.Hub.AcceptRecommended();
                    break;
                case "clear_done":
                    AgentPadPlugin.Hub.ClearFinished();
                    break;
                case "cycle_mode":
                    AgentPadPlugin.Hub.StepMode(1);
                    break;
                case "cycle_effort":
                    AgentPadPlugin.Hub.StepEffort(1);
                    break;
                case "toggle_idle":
                    AgentPadPlugin.Hub.ToggleIdleShows();
                    break;
                case "cycle_motion":
                    AgentPadPlugin.Hub.CycleCalmFps();
                    break;
                case "setup_hooks":
                    PluginProvisioner.SetupHooksAndProfiles();
                    break;
                case "show_giant":
                    AgentPadPlugin.Hub.PlayShow(ShowKind.GiantCat);
                    break;
                case "show_parade":
                    AgentPadPlugin.Hub.PlayShow(ShowKind.CatParade);
                    break;
                case "show_confetti":
                    AgentPadPlugin.Hub.PlayShow(ShowKind.Confetti);
                    break;
                case "exit":
                    lock (this._btnGate)
                    {
                        this._closing = true;
                        this._held.Clear();
                    }

                    this.Close();
                    break;
            }
        }

        private void RefreshClosedEntryButton() =>
            this.Plugin?.OnActionImageChanged(DynamicFolderEntryAction, this.Name, false);

        private static String SlotParam(Int32 key) => "slot" + (key + 1);

        private static Boolean TrySlot(String param, out Int32 key)
        {
            key = -1;
            if (param == null || param.Length != 5 || !param.StartsWith("slot", StringComparison.Ordinal))
            {
                return false;
            }

            var c = param[4];
            if (c < '1' || c > '9')
            {
                return false;
            }

            key = c - '1';
            return true;
        }

        private static String CleanParam(String actionParameter)
        {
            if (String.IsNullOrEmpty(actionParameter))
            {
                return "";
            }

            var sep = actionParameter.LastIndexOf("___", StringComparison.Ordinal);
            if (sep >= 0 && sep + 3 < actionParameter.Length)
            {
                return actionParameter.Substring(sep + 3);
            }

            var idx = actionParameter.LastIndexOf(':');
            return idx >= 0 && idx < actionParameter.Length - 1 ? actionParameter.Substring(idx + 1) : actionParameter;
        }
    }
}
