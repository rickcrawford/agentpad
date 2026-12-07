namespace Loupedeck.AgentPadPlugin
{
    using System;

    using AgentPad.Core;

    /// <summary>
    /// The nine agent keys ("Agent 1" … "Agent 9" in the Options+ action list). Drag them onto
    /// the keypad in order. Press: jump to that agent's terminal tab (or, on the overflow key,
    /// page through the agents that don't fit).
    /// </summary>
    public class AgentSlotCommand : PluginDynamicCommand
    {
        public AgentSlotCommand()
            : base()
        {
            // Draw the whole key face ourselves (no Options+ icon inset or label strip).
            this.SetWidget(true);

            for (var i = 1; i <= Board.Keys; i++)
            {
                this.AddParameter(i.ToString(), $"Agent {i}", "Agent keys");
            }

            AgentPadPlugin.Hub.KeyChanged += key => this.ActionImageChanged((key + 1).ToString());
        }

        protected override void RunCommand(String actionParameter)
        {
            if (TryKey(actionParameter, out var key))
            {
                AgentPadPlugin.Hub.Press(key);
            }
        }

        protected override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize) => "";

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            var (w, h) = FaceDrawer.Size(imageSize);
            if (!TryKey(actionParameter, out var key))
            {
                return FaceDrawer.Draw(KeyFace.Render(Tile.Empty, w, h, 0), w, h);
            }

            try
            {
                return FaceDrawer.DrawSlot(key, AgentPadPlugin.Hub.Render(key, w, h), w, h);
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, $"AgentPad: failed to draw key {key + 1}");
                return FaceDrawer.Draw(KeyFace.Render(Tile.Empty, w, h, 0), w, h);
            }
        }

        private static Boolean TryKey(String parameter, out Int32 key)
        {
            key = -1;
            if (String.IsNullOrEmpty(parameter))
            {
                return false;
            }

            // The service may hand us "1" or a longer name ending in the parameter.
            var last = parameter[parameter.Length - 1];
            if (last < '1' || last > '9')
            {
                return false;
            }

            key = last - '1';
            return true;
        }
    }
}
