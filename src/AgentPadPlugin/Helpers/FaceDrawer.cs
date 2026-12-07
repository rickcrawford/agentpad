namespace Loupedeck.AgentPadPlugin
{
    using System;
    using System.Collections.Generic;

    using AgentPad.Core;

    /// <summary>Turns a <see cref="KeyFrame"/> into an SDK image: shapes (PNG) → text → show overlay (PNG), with bounded BitmapImage caching.</summary>
    internal static class FaceDrawer
    {
        private static readonly Object CacheGate = new();
        private static readonly (KeyFrame Frame, Int32 W, Int32 H, BitmapImage Image)[] SlotPrimary = new (KeyFrame, Int32, Int32, BitmapImage)[Board.Keys];
        private static readonly (KeyFrame Frame, Int32 W, Int32 H, BitmapImage Image)[] SlotSecondary = new (KeyFrame, Int32, Int32, BitmapImage)[Board.Keys];
        private static readonly Dictionary<(ControlSpec Spec, Int32 W, Int32 H), BitmapImage> ControlCache = new();

        public static (Int32 w, Int32 h) Size(PluginImageSize imageSize)
        {
            // Draw on the full button canvas (not the inset icon area) so the face reaches the edges.
            var w = imageSize.GetButtonWidth();
            var h = imageSize.GetButtonHeight();
            return w > 0 && h > 0 ? (w, h) : (116, 116);
        }

        public static BitmapImage DrawSlot(Int32 key, KeyFrame frame, Int32 w, Int32 h)
        {
            if (key < 0 || key >= Board.Keys || frame == null)
            {
                return Draw(frame, w, h);
            }

            lock (CacheGate)
            {
                var p = SlotPrimary[key];
                if (Object.ReferenceEquals(p.Frame, frame) && p.W == w && p.H == h && p.Image != null)
                {
                    return p.Image;
                }

                var s = SlotSecondary[key];
                if (Object.ReferenceEquals(s.Frame, frame) && s.W == w && s.H == h && s.Image != null)
                {
                    return s.Image;
                }
            }

            var img = Draw(frame, w, h);
            lock (CacheGate)
            {
                if (SlotPrimary[key].Image == null || (SlotPrimary[key].W == w && SlotPrimary[key].H == h))
                {
                    SlotPrimary[key] = (frame, w, h, img);
                }
                else
                {
                    SlotSecondary[key] = (frame, w, h, img);
                }
            }

            return img;
        }

        public static BitmapImage Draw(KeyFrame frame, Int32 w, Int32 h)
        {
            using var b = new BitmapBuilder(w, h);
            b.Clear(BitmapColor.Black);
            b.DrawImage(BitmapImage.FromArray(frame.Png), 0, 0, w, h);
            foreach (var t in frame.Texts)
            {
                b.DrawText(t.Text, t.X, t.Y, t.W, t.H, new BitmapColor(t.Color.R, t.Color.G, t.Color.B), fontSize: t.FontSize);
            }

            if (frame.OverlayPng != null)
            {
                b.DrawImage(BitmapImage.FromArray(frame.OverlayPng), 0, 0, w, h);
            }

            return b.ToImage();
        }

        /// <summary>Renders a detailed Page 2 control/steering key, cached by value-equal <see cref="ControlSpec"/> and dimensions.</summary>
        public static BitmapImage Control(PluginImageSize imageSize, ControlSpec spec)
        {
            var (w, h) = Size(imageSize);
            lock (CacheGate)
            {
                if (ControlCache.TryGetValue((spec, w, h), out var cached))
                {
                    return cached;
                }
            }

            var img = Draw(KeyFace.RenderControl(spec, w, h), w, h);
            lock (CacheGate)
            {
                if (ControlCache.Count >= 48)
                {
                    ControlCache.Clear();
                }

                ControlCache[(spec, w, h)] = img;
            }

            return img;
        }

        /// <summary>A simple labelled face for the utility keys.</summary>
        public static BitmapImage Label(PluginImageSize imageSize, String big, String small, Rgba accent, Boolean lit)
        {
            var (w, h) = Size(imageSize);
            var s = Math.Min(w, h) / 116.0;
            using var c = new Canvas(w, h);
            c.Clear(Theme.Background);
            c.StrokeRoundRect(3 * s, 3 * s, w - (6 * s), h - (6 * s), 10 * s, (lit ? 3 : 1.5) * s, lit ? accent : Theme.Dim);
            var frame = new KeyFrame
            {
                Png = c.ToPng(),
                Texts =
                {
                    new TextOp(big, 0, (Int32)(28 * s), w, (Int32)(36 * s), lit ? accent : Theme.Title, Math.Max(10, (Int32)(26 * s))),
                    new TextOp(small, 0, (Int32)(70 * s), w, (Int32)(18 * s), Theme.Subtle, Math.Max(8, (Int32)(11 * s))),
                },
            };
            return Draw(frame, w, h);
        }
    }
}
