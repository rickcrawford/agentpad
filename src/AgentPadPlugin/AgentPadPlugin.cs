namespace Loupedeck.AgentPadPlugin
{
    using System;
    using System.IO;

    using AgentPad.Core;

    /// <summary>
    /// AgentPad: nine live keys for your coding agents and their sub-agents
    /// (Claude Code, Codex, Antigravity, Gemini CLI), fed by hooks/agent-status.
    /// Commands are auto-discovered by the SDK; they share the one <see cref="Hub"/>.
    /// </summary>
    public class AgentPadPlugin : Plugin
    {
        private static readonly Lazy<AgentHub> SharedHub = new(() => new AgentHub());

        public static AgentHub Hub => SharedHub.Value;

        public override Boolean UsesApplicationApiOnly => true;

        public override Boolean HasNoApplication => true;

        public AgentPadPlugin()
        {
            PluginLog.Init(this.Log);
        }

        public override void Load()
        {
            try
            {
                this.LoadPluginIcons();
                Hub.Start();
                PluginProvisioner.ExtractRuntimeOnStartup();
                PluginLog.Info("AgentPad started; watching " + SlotStore.DefaultDir);
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, "AgentPad failed to start");
            }
        }

        public override void Unload()
        {
            if (SharedHub.IsValueCreated)
            {
                Hub.Stop();
            }
        }

        private void LoadPluginIcons()
        {
            if (this.Info == null)
            {
                return;
            }

            this.Info.DisplayName = "AgentPad";
            this.Info.Icon16x16 = ReadEmbeddedIcon("AgentPad.Embedded.Icon16x16.png", 16);
            this.Info.Icon32x32 = ReadEmbeddedIcon("AgentPad.Embedded.Icon32x32.png", 32);
            this.Info.Icon48x48 = ReadEmbeddedIcon("AgentPad.Embedded.Icon48x48.png", 48);
            this.Info.Icon256x256 = ReadEmbeddedIcon("AgentPad.Embedded.Icon256x256.png", 256);
        }

        private static BitmapImage ReadEmbeddedIcon(String resourceName, Int32 fallbackSize)
        {
            var asm = typeof(AgentPadPlugin).Assembly;
            using var stream = asm.GetManifestResourceStream(resourceName);
            if (stream != null)
            {
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                return BitmapImage.FromArray(ms.ToArray());
            }

            using var canvas = new Canvas(fallbackSize, fallbackSize);
            Whimsy.GeorgeBadge(canvas);
            return BitmapImage.FromArray(canvas.ToPng());
        }
    }
}
