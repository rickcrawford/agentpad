namespace AgentPad.Core
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// The playful bits. Each one still carries information: the fire's size tracks tool-call
    /// activity, George wakes up when a wait gets long, sparkles mark a fresh finish.
    /// All coordinates are in "key units" (a 116-unit key) and scaled by <c>s</c>.
    /// </summary>
    public static class Whimsy
    {
        public static readonly Rgba FlameOuter = Rgba.Hex("#F07A1E");
        public static readonly Rgba FlameMid = Rgba.Hex("#F7A531");
        public static readonly Rgba FlameCore = Rgba.Hex("#FFE07A");
        public static readonly Rgba Log = Rgba.Hex("#6B4A2B");

        private static readonly Rgba PureWhite = Rgba.Hex("#FFFFFF");
        private static readonly Rgba BubbleFill = Rgba.Hex("#BFE3FF").WithAlpha(0.20);
        private static readonly Rgba BubbleStroke = Rgba.Hex("#CBE8FF").WithAlpha(0.9);
        private static readonly Rgba ZedInk = Rgba.Hex("#F2EDE4");
        private static readonly Rgba SmokeGray = Rgba.Hex("#8A8A8A");
        private static readonly Rgba YarnMain = Rgba.Hex("#E85D88");
        private static readonly Rgba YarnLight = Rgba.Hex("#FF94B4");
        private static readonly Rgba YarnDark = Rgba.Hex("#9E2B52");
        private static readonly Rgba VeilBg = Rgba.Hex("#0D0F16");
        private static readonly Rgba LaserRed = Rgba.Hex("#FF2E55");
        private static readonly Rgba LaserHalo = Rgba.Hex("#FF758F");
        private static readonly Rgba BoxFront = Rgba.Hex("#B98552");
        private static readonly Rgba BoxFlap = Rgba.Hex("#D2A16E");
        private static readonly Rgba BoxInside = Rgba.Hex("#6E4826");
        private static readonly Rgba BoxTape = Rgba.Hex("#E5CFA8");

        private static readonly (Double dx, Double hk, Double ph)[] Flames =
        {
            (-8.0, 0.70, 0.0),
            (8.0, 0.75, 2.1),
            (0.0, 1.0, 4.2),
        };

        private static readonly Rgba[] SparkleColors = { FlameCore, Theme.Done, PureWhite, Theme.Running };

        private static readonly (Double bx, Double by, Double delay, Boolean heart)[] PurrBursts =
        {
            (54.0, 88.0, 0.0, true),
            (203.0, 56.0, 0.22, true),
            (350.0, 84.0, 0.44, true),
            (102.0, 52.0, 0.15, false),
            (304.0, 48.0, 0.35, false),
            (203.0, 102.0, 0.55, false),
        };

        // ── Campfire: "cooking" ─────────────────────────────────────────────────

        /// <summary>How hard the agent is working, 0..1, from tool calls in the last 15 s, plus a flare right after each call.</summary>
        public static Double Heat(IReadOnlyList<Int64> beats, Double now)
        {
            var count = beats.Count;
            if (count == 0)
            {
                return 0.25;
            }

            var recent = 0;
            var maxBeat = beats[0];
            for (var i = 0; i < count; i++)
            {
                var b = beats[i];
                if (b > maxBeat)
                {
                    maxBeat = b;
                }

                if (now - b <= 15)
                {
                    recent++;
                }
            }

            var last = now - maxBeat;
            var flare = Math.Max(0, 1 - (last / 1.4)) * 0.3;
            var baseHeat = last > 60 ? 0.12 : 0.35 + (0.55 * Math.Min(1, recent / 4.0));
            return Math.Clamp(baseHeat + flare, 0, 1);
        }

        public static void Campfire(Canvas c, Double cx, Double baseY, Double s, Double now, Double heat, IReadOnlyList<Int64> beats)
        {
            // Logs.
            c.Line((cx - 15) * s, (baseY + 3) * s, (cx + 13) * s, (baseY - 1) * s, 3.4 * s, Log);
            c.Line((cx - 13) * s, (baseY - 1) * s, (cx + 15) * s, (baseY + 3) * s, 3.4 * s, Log);

            // Embers glow even when the fire is low.
            c.FillEllipse(cx * s, (baseY + 0.5) * s, 12 * s, 2.8 * s, FlameOuter.WithAlpha(0.35 + (0.25 * Math.Sin(now * 5))));

            for (var fi = 0; fi < Flames.Length; fi++)
            {
                var (dx, hk, ph) = Flames[fi];
                var flicker = 1 + (0.16 * Math.Sin((now * 9) + ph)) + (0.08 * Math.Sin((now * 17.3) + (ph * 1.7)));
                var h = Math.Max(4, 26 * heat * hk * flicker);
                var w = 7 + (5 * heat * hk);
                var sway = 2.2 * Math.Sin((now * 6) + ph);
                Flame(c, (cx + dx) * s, baseY * s, w * s, h * s, sway * s, FlameOuter);
                Flame(c, (cx + dx) * s, baseY * s, w * 0.66 * s, h * 0.68 * s, sway * 0.8 * s, FlameMid);
                Flame(c, (cx + dx) * s, baseY * s, w * 0.36 * s, h * 0.4 * s, sway * 0.6 * s, FlameCore);
            }

            // A spark floats up from each recent tool call.
            var beatCount = beats.Count;
            for (var bi = 0; bi < beatCount; bi++)
            {
                var b = beats[bi];
                var age = now - b;
                if (age < 0 || age > 1.8)
                {
                    continue;
                }

                var jitter = ((b * 7919) % 13) - 6;
                var sx = cx + jitter + (3 * Math.Sin(age * 6));
                var sy = baseY - 10 - (age * 22);
                c.FillCircle(sx * s, sy * s, 1.3 * s, FlameCore.WithAlpha(1 - (age / 1.8)));
            }
        }

        /// <summary>A teardrop flame: round bottom of width w sitting on baseY, tip h above it, leaning by sway.</summary>
        public static void Flame(Canvas c, Double x, Double baseY, Double w, Double h, Double sway, Rgba col)
        {
            var r = w / 2;
            var cy = baseY - r;
            var tipX = x + sway;
            var tipY = baseY - Math.Max(h, w);
            Span<(Double x, Double y)> pts = stackalloc (Double x, Double y)[16];
            var idx = 0;
            for (var i = 0; i <= 6; i++)
            {
                var a = Math.PI * i / 6; // right → bottom → left
                pts[idx++] = (x + (r * Math.Cos(a)), cy + (r * Math.Sin(a)));
            }

            var ctrlY = cy - ((cy - tipY) * 0.55);
            var ctrlL = (x - (r * 0.85) + (sway * 0.2), ctrlY);
            var ctrlR = (x + (r * 0.85) + (sway * 0.2), ctrlY);
            for (var i = 1; i <= 5; i++)
            {
                pts[idx++] = Bez((x - r, cy), ctrlL, (tipX, tipY), i / 5.0);
            }

            for (var i = 1; i < 5; i++)
            {
                pts[idx++] = Bez((tipX, tipY), ctrlR, (x + r, cy), i / 5.0);
            }

            c.FillPolygon(pts, col);
        }

        private static (Double, Double) Bez((Double x, Double y) a, (Double x, Double y) b, (Double x, Double y) d, Double t)
        {
            var u = 1 - t;
            return ((u * u * a.x) + (2 * u * t * b.x) + (t * t * d.x), (u * u * a.y) + (2 * u * t * b.y) + (t * t * d.y));
        }

        // ── George (Scottish Straight: plush cream-buff coat, round cheeks, olive-gold eyes, white whiskers)
        //    & his friend Willow (Scottish Fold: folded cap ears, plush blue-silver coat, amber eyes) ──

        public static readonly Rgba Fur = Rgba.Hex("#E5BA88");
        public static readonly Rgba Belly = Rgba.Hex("#F1D4AF");
        public static readonly Rgba Tabby = Rgba.Hex("#CB9A67");
        public static readonly Rgba PawFur = Rgba.Hex("#EECA9E");
        public static readonly Rgba Cream = Rgba.Hex("#FAF0E4");
        public static readonly Rgba Whisker = Rgba.Hex("#FFFDF9");
        public static readonly Rgba Iris = Rgba.Hex("#ABA95E");
        public static readonly Rgba IrisGlow = Rgba.Hex("#C5C278");
        public static readonly Rgba Pupil = Rgba.Hex("#181512");
        public static readonly Rgba Ink = Rgba.Hex("#332216");
        public static readonly Rgba InnerEar = Rgba.Hex("#E3A196");
        public static readonly Rgba Nose = Rgba.Hex("#D97E73");
        public static readonly Rgba Blush = Rgba.Hex("#EA928B");

        public readonly record struct CatCoat(
            Rgba Fur,
            Rgba Belly,
            Rgba Stripe,
            Rgba Cream,
            Rgba Paw,
            Rgba Iris,
            Boolean FoldedEars = false);

        public static readonly CatCoat GeorgeCoat = new(Fur, Belly, Tabby, Cream, PawFur, Iris, FoldedEars: false);
        public static readonly CatCoat WillowCoat = new(
            Rgba.Hex("#B6BECC"),
            Rgba.Hex("#DCE1EB"),
            Rgba.Hex("#8E97A8"),
            Rgba.Hex("#F5F7FB"),
            Rgba.Hex("#CBD2DF"),
            Rgba.Hex("#D89643"),
            FoldedEars: true);

        // Kept as aliases so external callers / tests remain source-compatible.
        public static readonly CatCoat GingerCoat = GeorgeCoat;
        public static readonly CatCoat LatteKittenCoat = WillowCoat;

        private const Double O = 1.4; // outline thickness, key units

        private static void FillRoundedTri(Canvas c, (Double x, Double y) p0, (Double x, Double y) p1, (Double x, Double y) p2, Double r, Rgba col)
        {
            Span<(Double x, Double y)> closed = stackalloc (Double x, Double y)[4] { p0, p1, p2, p0 };
            c.FillPolygon(closed.Slice(0, 3), col);
            c.Polyline(closed, r * 2, col);
        }

        private static void FillTri(Canvas c, (Double x, Double y) p0, (Double x, Double y) p1, (Double x, Double y) p2, Rgba col)
        {
            Span<(Double x, Double y)> tri = stackalloc (Double x, Double y)[3] { p0, p1, p2 };
            c.FillPolygon(tri, col);
        }

        private static void StrokeArc(Canvas c, Double cx, Double cy, Double rx, Double ry, Double width, Rgba col, Int32 steps = 6)
        {
            Span<(Double x, Double y)> pts = stackalloc (Double x, Double y)[steps + 1];
            for (var i = 0; i <= steps; i++)
            {
                var t = -1.0 + (2.0 * i / steps);
                pts[i] = (cx + (t * rx), cy + ((1 - (t * t)) * ry));
            }

            c.Polyline(pts, width, col);
        }

        /// <summary>
        /// George the Scottish Straight curled up napping on a warm laptop. Asleep: happy curved eyes,
        /// occasional ear twitch, breathing tummy, glossy nose bubble and drifting z's. <paramref name="awake"/>:
        /// big round olive-gold eyes that blink, waving paw, perked Scottish Straight ears, and a bouncing "!".
        /// </summary>
        public static void SleepingCat(Canvas c, Double ox, Double oy, Double s, Double now, Boolean awake, Rgba alertColor)
        {
            Double X(Double u) => (ox + u) * s;
            Double Y(Double v) => (oy + v) * s;
            var o = O * s;

            var breathe = awake ? 1.0 : 1.0 + (0.065 * Math.Sin(now * 2.2));
            var twitch = awake ? 0.0 : Math.Pow(Math.Max(0, Math.Sin(now * 1.6)), 24) * 1.8;
            var flick = awake ? 2.2 * Math.Sin(now * 8.0) : 0.5 * Math.Sin(now * 1.1);
            var lift = awake ? 1.9 : 0.0;
            Double hx = -8.5, hy = awake ? -3.0 : -1.2;

            // Thick plush Scottish Straight tail wrapped snugly around his hip (solid warm buff-cream).
            var tailEnd = (x: X(-2.4), y: Y(10.5 + (flick * 0.25)));
            Span<(Double x, Double y)> tail = stackalloc (Double x, Double y)[5]
            {
                (X(14.4), Y(0.5)), (X(18.8), Y(4.9)), (X(14.4), Y(9.8)), (X(4.8), Y(11.0)), tailEnd,
            };
            var tailTipStart = (x: X(1.4), y: Y(10.9 + (flick * 0.14)));

            // Neat, slightly shorter & wider-set rounded Scottish Straight ears.
            var earLTip = (x: hx - 7.3, y: hy - 10.7 - lift);
            var earRTip = (x: hx + 7.3 + (twitch * 0.35), y: hy - 10.7 - lift - twitch);
            var earL0 = (X(hx - 8.6), Y(hy - 2.3));
            var earL1 = (X(earLTip.x), Y(earLTip.y));
            var earL2 = (X(hx - 2.2), Y(hy - 7.3));
            var earR0 = (X(hx + 2.2), Y(hy - 7.3));
            var earR1 = (X(earRTip.x), Y(earRTip.y));
            var earR2 = (X(hx + 8.6), Y(hy - 2.3));
            var earRound = 1.35 * s;

            Double bx = X(4.4), by = Y(1.4 - ((breathe - 1) * 7)), brx = 15.6 * s, bry = 9.4 * breathe * s;
            var waveX = hx + 10.8;
            var waveY = hy + 1.2 + (1.5 * Math.Sin(now * 9.0));

            // 1. Unified ink silhouette pass.
            c.Polyline(tail, (4.6 * s) + (2 * o), Ink);
            c.FillCircle(tailEnd.x, tailEnd.y, (2.5 * s) + o, Ink);
            c.FillEllipse(bx, by, brx + o, bry + o, Ink);
            FillRoundedTri(c, earL0, earL1, earL2, earRound + o, Ink);
            FillRoundedTri(c, earR0, earR1, earR2, earRound + o, Ink);
            c.FillEllipse(X(hx), Y(hy), (10.6 * s) + o, (9.3 * s) + o, Ink);
            c.FillEllipse(X(hx), Y(hy + 2.2), (11.9 * s) + o, (7.1 * s) + o, Ink); // wide plush Scottish Straight cheeks
            c.FillEllipse(X(-10.2), Y(8.6), (3.2 * s) + o, (2.1 * s) + o, Ink);
            if (awake)
            {
                c.Line(X(hx + 6.9), Y(hy + 6.2), X(waveX), Y(waveY), (3.9 * s) + (2 * o), Ink);
                c.FillCircle(X(waveX), Y(waveY), (2.5 * s) + o, Ink);
            }
            else
            {
                c.FillEllipse(X(-4.6), Y(9.2), (3.2 * s) + o, (2.1 * s) + o, Ink);
            }

            // 2. Plush champagne-buff & oat-cream fills.
            c.Polyline(tail, 4.6 * s, Fur);
            c.Line(tailTipStart.x, tailTipStart.y, tailEnd.x, tailEnd.y, 4.4 * s, PawFur);
            c.FillCircle(tailEnd.x, tailEnd.y, 2.4 * s, PawFur);
            c.FillEllipse(bx, by, brx, bry, Fur);
            c.FillEllipse(bx + (1.6 * s), by + (3.1 * s), brx * 0.60, bry * 0.46, Belly);

            // Subtle warm honey coat shading along George's plush back.
            c.Line(X(4.0), Y(-6.6 - ((breathe - 1) * 9)), X(3.1), Y(-2.6), 1.6 * s, Tabby.WithAlpha(0.65));
            c.Line(X(8.9), Y(-5.9 - ((breathe - 1) * 9)), X(7.9), Y(-2.2), 1.6 * s, Tabby.WithAlpha(0.65));

            FillRoundedTri(c, earL0, earL1, earL2, earRound, Fur);
            FillRoundedTri(c, earR0, earR1, earR2, earRound, Fur);
            FillTri(c, (X(hx - 7.3), Y(hy - 3.2)), (X(earLTip.x + 0.5), Y(earLTip.y + 1.9)), (X(hx - 3.1), Y(hy - 6.6)), InnerEar);
            FillTri(c, (X(hx + 3.1), Y(hy - 6.6)), (X(earRTip.x - 0.5), Y(earRTip.y + 1.9)), (X(hx + 7.3), Y(hy - 3.2)), InnerEar);

            c.FillEllipse(X(hx), Y(hy), 10.6 * s, 9.3 * s, Fur);
            c.FillEllipse(X(hx), Y(hy + 2.2), 11.9 * s, 7.1 * s, Fur);

            // Soft Scottish Straight forehead "M" shading.
            c.Line(X(hx), Y(hy - 7.8), X(hx), Y(hy - 5.1), 1.15 * s, Tabby.WithAlpha(0.8));
            c.Line(X(hx - 2.6), Y(hy - 7.3), X(hx - 2.0), Y(hy - 5.3), 1.0 * s, Tabby.WithAlpha(0.8));
            c.Line(X(hx + 2.6), Y(hy - 7.3), X(hx + 2.0), Y(hy - 5.3), 1.0 * s, Tabby.WithAlpha(0.8));

            // Tucked paws in warm buff-cream.
            c.FillEllipse(X(-10.2), Y(8.6), 3.2 * s, 2.1 * s, PawFur);
            c.Line(X(-10.8), Y(9.3), X(-10.5), Y(10.2), 0.7 * s, Ink.WithAlpha(0.4));
            if (awake)
            {
                c.Line(X(hx + 6.9), Y(hy + 6.2), X(waveX), Y(waveY), 3.9 * s, Fur);
                c.FillCircle(X(waveX), Y(waveY), 2.5 * s, PawFur);
                c.FillCircle(X(waveX - 0.2), Y(waveY + 0.2), 0.95 * s, Nose);
            }
            else
            {
                c.FillEllipse(X(-4.6), Y(9.2), 3.2 * s, 2.1 * s, PawFur);
                c.Line(X(-5.2), Y(9.9), X(-4.9), Y(10.8), 0.7 * s, Ink.WithAlpha(0.4));
            }

            // 3. Plump ivory-cream peanut whisker pads, terracotta-rose nose, and bright white whiskers.
            c.FillEllipse(X(hx - 2.0), Y(hy + 3.6), 3.1 * s, 2.4 * s, Cream);
            c.FillEllipse(X(hx + 2.0), Y(hy + 3.6), 3.1 * s, 2.4 * s, Cream);
            c.FillEllipse(X(hx), Y(hy + 4.5), 2.8 * s, 1.9 * s, Cream);
            c.FillEllipse(X(hx - 7.2), Y(hy + 2.8), 2.3 * s, 1.4 * s, Blush.WithAlpha(0.55));
            c.FillEllipse(X(hx + 7.2), Y(hy + 2.8), 2.3 * s, 1.4 * s, Blush.WithAlpha(0.55));

            var wWhite = Whisker.WithAlpha(0.92);
            c.Line(X(hx - 7.8), Y(hy + 2.4), X(hx - 12.2), Y(hy + 2.1), 0.85 * s, wWhite);
            c.Line(X(hx - 7.6), Y(hy + 3.7), X(hx - 12.0), Y(hy + 4.9), 0.85 * s, wWhite);
            c.Line(X(hx + 7.8), Y(hy + 2.4), X(hx + 12.2), Y(hy + 2.1), 0.85 * s, wWhite);
            c.Line(X(hx + 7.6), Y(hy + 3.7), X(hx + 12.0), Y(hy + 4.9), 0.85 * s, wWhite);

            FillTri(c, (X(hx - 1.3), Y(hy + 2.0)), (X(hx + 1.3), Y(hy + 2.0)), (X(hx), Y(hy + 3.4)), Nose);
            if (awake)
            {
                c.FillEllipse(X(hx), Y(hy + 4.9), 1.1 * s, 0.9 * s, Nose);
            }

            StrokeArc(c, X(hx - 1.05), Y(hy + 4.1), 1.05 * s, 0.85 * s, 0.85 * s, Ink, 4);
            StrokeArc(c, X(hx + 1.05), Y(hy + 4.1), 1.05 * s, 0.85 * s, 0.85 * s, Ink, 4);

            if (awake)
            {
                var blinking = (now % 3.4) > 3.26;
                for (var ei = 0; ei < 2; ei++)
                {
                    var ex = ei == 0 ? hx - 4.1 : hx + 4.1;
                    if (blinking)
                    {
                        StrokeArc(c, X(ex), Y(hy - 0.1), 2.2 * s, -1.4 * s, 1.2 * s, Ink);
                    }
                    else
                    {
                        // George's big round sage-olive-gold Scottish Straight eyes!
                        c.FillCircle(X(ex), Y(hy - 0.4), 3.05 * s, Ink);
                        c.FillCircle(X(ex), Y(hy - 0.4), 2.4 * s, Iris);
                        c.FillCircle(X(ex), Y(hy - 0.4), 1.5 * s, Pupil);
                        c.FillCircle(X(ex - 0.85), Y(hy - 1.25), 0.85 * s, PureWhite);
                    }
                }

                var alertBob = Math.Abs(Math.Sin(now * 6.5)) * 1.6;
                c.Line(X(hx + 13.5), Y(hy - 18.5 - alertBob), X(hx + 13.5), Y(hy - 12.0 - alertBob), 2.6 * s, alertColor);
                c.FillCircle(X(hx + 13.5), Y(hy - 8.5 - alertBob), 1.45 * s, alertColor);
            }
            else
            {
                StrokeArc(c, X(hx - 4.1), Y(hy - 0.1), 2.1 * s, -1.55 * s, 1.25 * s, Ink);
                StrokeArc(c, X(hx + 4.1), Y(hy - 0.1), 2.1 * s, -1.55 * s, 1.25 * s, Ink);

                var bubble = 1.0 + (2.3 * (0.5 + (0.5 * Math.Sin(now * 2.2))));
                var bx0 = hx + 3.3 + (bubble * 0.6);
                var by0 = hy + 3.3;
                c.FillCircle(X(bx0), Y(by0), bubble * s, BubbleFill);
                c.StrokeCircle(X(bx0), Y(by0), bubble * s, 0.8 * s, BubbleStroke);
                c.FillCircle(X(bx0 - (bubble * 0.35)), Y(by0 - (bubble * 0.35)), Math.Max(0.45, bubble * 0.24) * s, PureWhite.WithAlpha(0.92));

                for (var i = 0; i < 3; i++)
                {
                    var p = ((now / 2.6) + (i / 3.0)) % 1.0;
                    var size = 3.4 + (4.6 * p);
                    var zx = hx + 9.5 + (p * 18) + (1.5 * Math.Sin((p * 6) + i));
                    var zy = hy - 9.5 - (p * 15);
                    var alpha = p < 0.15 ? p / 0.15 : 1 - ((p - 0.15) / 0.85);
                    Zed(c, X(zx), Y(zy), size * s, 1.5 * s, ZedInk.WithAlpha(alpha));
                }
            }
        }

        public static void Zed(Canvas c, Double x, Double y, Double size, Double w, Rgba col)
        {
            var h = size / 2;
            c.Line(x - h, y - h, x + h, y - h, w, col);
            c.Line(x + h, y - h, x - h, y + h, w, col);
            c.Line(x - h, y + h, x + h, y + h, w, col);
        }

        // ── Finish sparkles and error smoke ─────────────────────────────────────

        public static void Star(Canvas c, Double x, Double y, Double r, Rgba col)
        {
            var k = r * 0.28;
            Span<(Double x, Double y)> pts = stackalloc (Double x, Double y)[8]
            {
                (x, y - r), (x + k, y - k), (x + r, y), (x + k, y + k), (x, y + r), (x - k, y + k), (x - r, y), (x - k, y - k),
            };
            c.FillPolygon(pts, col);
        }

        public static void Heart(Canvas c, Double x, Double y, Double r, Rgba col)
        {
            var lobe = r * 0.54;
            c.FillCircle(x - (r * 0.46), y - (r * 0.22), lobe, col);
            c.FillCircle(x + (r * 0.46), y - (r * 0.22), lobe, col);
            FillTri(c, (x - (r * 0.96), y - (r * 0.02)), (x + (r * 0.96), y - (r * 0.02)), (x, y + (r * 0.95)), col);
        }

        /// <summary>A burst of sparkles from (x, y) during the first 1.5 s after finishing.</summary>
        public static void Sparkles(Canvas c, Double x, Double y, Double s, Double age)
        {
            if (age < 0 || age > 1.5)
            {
                return;
            }

            var p = age / 1.5;
            for (var i = 0; i < 7; i++)
            {
                var a = (i * Math.PI * 2 / 7) + 0.4;
                var dist = (6 + (22 * Math.Sqrt(p))) * s;
                var r = (3.2 * (1 - p) + 0.8) * s;
                Star(c, x + (Math.Cos(a) * dist), y + (Math.Sin(a) * dist), r, SparkleColors[i % SparkleColors.Length].WithAlpha(1 - (p * p)));
            }
        }

        /// <summary>Slow grey puffs rising from (x, y): something stopped with an error.</summary>
        public static void Smoke(Canvas c, Double x, Double y, Double s, Double now)
        {
            for (var i = 0; i < 3; i++)
            {
                var p = ((now / 3.2) + (i / 3.0)) % 1.0;
                var px = x + ((4 * Math.Sin((p * 5) + i)) * s);
                var py = y - (p * 20 * s);
                c.FillCircle(px, py, (2.5 + (4 * p)) * s, SmokeGray.WithAlpha(0.55 * (1 - p)));
            }
        }

        // ── George & Willow chasing yarn (for the parade) ───────────────────────

        /// <summary>George (Scottish Straight) or Willow (Scottish Fold) bounding playfully after yarn.</summary>
        public static void RunningCat(Canvas c, Double x, Double y, Double s, Double dir, Double now) =>
            RunningCat(c, x, y, s, dir, now, GeorgeCoat);

        public static void RunningCat(Canvas c, Double x, Double y, Double s, Double dir, Double now, CatCoat coat)
        {
            Double X(Double u) => x + (dir * u * s);
            Double Y(Double v) => y + (v * s);
            var o = O * s;

            var stride = now * 8.2;
            var bob = Math.Abs(Math.Sin(stride)) * 2.1;
            var tilt = Math.Cos(stride) * 0.95;
            var wag = Math.Sin(now * 6.0) * 3.0;
            Double hx = 12.2, hy = -8.6 - bob - (tilt * 0.4);

            Span<(Double hx, Double hy, Double fx, Double fy)> legs = stackalloc (Double, Double, Double, Double)[4];
            for (var i = 0; i < 4; i++)
            {
                var front = i < 2;
                var hipX = front ? 7.2 : -7.4;
                var hipY = (front ? 2.2 + (tilt * 0.4) : 2.2 - (tilt * 0.4)) - bob;
                var phase = stride + (front ? 0.0 : Math.PI * 0.85) + (i % 2 == 0 ? 0.0 : 0.55);
                var swing = Math.Sin(phase) * 5.0;
                var liftPaw = Math.Max(0, Math.Cos(phase)) * 2.8;
                legs[i] = (hipX, hipY, hipX + swing, 10.6 - liftPaw);
            }

            var tailTipPt = (x: X(-16.5 + wag), y: Y(-18.8 - bob));
            var tailMid = (x: X(-19.0 + (wag * 0.45)), y: Y(-14.2 - bob));
            Span<(Double x, Double y)> tail = stackalloc (Double x, Double y)[3]
            {
                (X(-11.8), Y(-2.2 - bob)), (X(-17.8), Y(-7.6 - bob)), tailMid,
            };

            // George has neat upright Scottish Straight ears; Willow has folded-forward Scottish Fold cap ears!
            (Double x, Double y) earB0, earB1, earB2, earF0, earF1, earF2;
            Double earRound;
            if (coat.FoldedEars)
            {
                earB0 = (X(hx - 6.8), Y(hy - 5.2));
                earB1 = (X(hx - 8.6), Y(hy - 7.8));
                earB2 = (X(hx - 2.2), Y(hy - 8.5));
                earF0 = (X(hx + 1.8), Y(hy - 8.5));
                earF1 = (X(hx + 8.6), Y(hy - 7.2));
                earF2 = (X(hx + 7.2), Y(hy - 4.4));
                earRound = 1.45 * s;
            }
            else
            {
                earB0 = (X(hx - 7.4), Y(hy - 3.3));
                earB1 = (X(hx - 5.6), Y(hy - 11.2));
                earB2 = (X(hx - 1.2), Y(hy - 7.6));
                earF0 = (X(hx + 1.4), Y(hy - 7.6));
                earF1 = (X(hx + 6.0), Y(hy - 11.2));
                earF2 = (X(hx + 7.8), Y(hy - 3.0));
                earRound = 1.15 * s;
            }

            // 1. Outlines.
            for (var i = 0; i < 4; i++)
            {
                var (lhx, lhy, fx, fy) = legs[i];
                c.Line(X(lhx), Y(lhy), X(fx), Y(fy), (3.8 * s) + (2 * o), Ink);
                c.FillCircle(X(fx), Y(fy), (2.2 * s) + o, Ink);
            }

            c.Polyline(tail, (4.2 * s) + (2 * o), Ink);
            c.Line(tailMid.x, tailMid.y, tailTipPt.x, tailTipPt.y, (4.2 * s) + (2 * o), Ink);
            c.FillCircle(tailTipPt.x, tailTipPt.y, (2.2 * s) + o, Ink);
            c.FillEllipse(X(0), Y(-bob), (13.4 * s) + o, (8.5 * s) + o, Ink);
            if (!coat.FoldedEars)
            {
                FillRoundedTri(c, earB0, earB1, earB2, earRound + o, Ink);
                FillRoundedTri(c, earF0, earF1, earF2, earRound + o, Ink);
            }

            c.FillEllipse(X(hx), Y(hy), (10.4 * s) + o, (9.2 * s) + o, Ink);
            c.FillEllipse(X(hx + 0.5), Y(hy + 2.1), (11.2 * s) + o, (6.8 * s) + o, Ink);
            if (coat.FoldedEars)
            {
                FillRoundedTri(c, earB0, earB1, earB2, earRound + (o * 0.85), Ink);
                FillRoundedTri(c, earF0, earF1, earF2, earRound + (o * 0.85), Ink);
            }

            // 2. Fills (far legs → body → near legs → head).
            for (var i = 0; i < 4; i += 2)
            {
                var (lhx, lhy, fx, fy) = legs[i];
                c.Line(X(lhx), Y(lhy), X(fx), Y(fy), 3.8 * s, coat.Fur);
                c.FillCircle(X(fx), Y(fy), 2.2 * s, coat.Paw);
            }

            c.Polyline(tail, 4.2 * s, coat.Fur);
            c.Line(tailMid.x, tailMid.y, tailTipPt.x, tailTipPt.y, 4.1 * s, coat.Paw);
            c.FillCircle(tailTipPt.x, tailTipPt.y, 2.1 * s, coat.Paw);

            c.FillEllipse(X(0), Y(-bob), 13.4 * s, 8.5 * s, coat.Fur);
            c.FillEllipse(X(1.2), Y(2.8 - bob), 8.2 * s, 4.0 * s, coat.Belly);
            c.Line(X(-3.2), Y(-7.2 - bob), X(-2.4), Y(-3.2 - bob), 1.5 * s, coat.Stripe.WithAlpha(0.65));
            c.Line(X(1.8), Y(-7.4 - bob), X(2.4), Y(-3.4 - bob), 1.5 * s, coat.Stripe.WithAlpha(0.65));

            for (var i = 1; i < 4; i += 2)
            {
                var (lhx, lhy, fx, fy) = legs[i];
                c.Line(X(lhx), Y(lhy), X(fx), Y(fy), 3.8 * s, coat.Fur);
                c.FillCircle(X(fx), Y(fy), 2.2 * s, coat.Paw);
            }

            if (!coat.FoldedEars)
            {
                FillRoundedTri(c, earB0, earB1, earB2, earRound, coat.Fur);
                FillRoundedTri(c, earF0, earF1, earF2, earRound, coat.Fur);
                FillTri(c, (X(hx - 6.1), Y(hy - 4.1)), (X(hx - 5.1), Y(hy - 9.2)), (X(hx - 2.1), Y(hy - 7.0)), InnerEar);
                FillTri(c, (X(hx + 2.3), Y(hy - 7.0)), (X(hx + 5.6), Y(hy - 9.2)), (X(hx + 6.4), Y(hy - 3.8)), InnerEar);
            }

            c.FillEllipse(X(hx), Y(hy), 10.4 * s, 9.2 * s, coat.Fur);
            c.FillEllipse(X(hx + 0.5), Y(hy + 2.1), 11.2 * s, 6.8 * s, coat.Fur);
            if (coat.FoldedEars)
            {
                // Folded-down Scottish Fold cap ears resting snugly atop Willow's round head!
                FillRoundedTri(c, earB0, earB1, earB2, earRound, coat.Fur);
                FillRoundedTri(c, earF0, earF1, earF2, earRound, coat.Fur);
                c.Line(X(hx - 6.5), Y(hy - 5.0), X(hx - 2.6), Y(hy - 7.6), 0.9 * s, Ink.WithAlpha(0.55));
                c.Line(X(hx + 2.2), Y(hy - 7.6), X(hx + 6.8), Y(hy - 4.5), 0.9 * s, Ink.WithAlpha(0.55));
            }

            c.Line(X(hx - 0.5), Y(hy - 7.8), X(hx - 0.2), Y(hy - 5.3), 1.1 * s, coat.Stripe.WithAlpha(0.75));
            c.Line(X(hx + 2.0), Y(hy - 7.4), X(hx + 1.8), Y(hy - 5.4), 1.0 * s, coat.Stripe.WithAlpha(0.75));

            // 3. Expressive 3/4 Scottish face with round iris & bright white whiskers.
            c.FillEllipse(X(hx + 3.9), Y(hy + 3.6), 4.5 * s, 3.1 * s, coat.Cream);
            c.FillEllipse(X(hx - 1.5), Y(hy + 2.9), 2.3 * s, 1.4 * s, Blush.WithAlpha(0.55));

            c.FillCircle(X(hx + 2.1), Y(hy - 0.7), 2.95 * s, Ink);
            c.FillCircle(X(hx + 2.1), Y(hy - 0.7), 2.3 * s, coat.Iris);
            c.FillCircle(X(hx + 2.1), Y(hy - 0.7), 1.45 * s, Pupil);
            c.FillCircle(X(hx + 2.1 - (dir * 0.75)), Y(hy - 1.55), 0.85 * s, PureWhite);

            FillTri(c, (X(hx + 5.8), Y(hy + 1.7)), (X(hx + 7.9), Y(hy + 2.2)), (X(hx + 6.4), Y(hy + 3.4)), Nose);
            StrokeArc(c, X(hx + 4.9), Y(hy + 3.9), 1.2 * s, 0.85 * s, 0.85 * s, Ink, 4);
            c.Line(X(hx - 3.2), Y(hy + 2.4), X(hx - 7.4), Y(hy + 2.0), 0.85 * s, Whisker.WithAlpha(0.9));
            c.Line(X(hx - 3.1), Y(hy + 3.6), X(hx - 7.3), Y(hy + 4.6), 0.85 * s, Whisker.WithAlpha(0.9));
        }

        public static void YarnBall(Canvas c, Double x, Double y, Double s, Double spin, Double trailDir = 0, Double groundY = Double.NaN)
        {
            var r = 7.2 * s;
            var o = O * s;

            if (trailDir != 0)
            {
                var gy = Double.IsNaN(groundY) ? y + (6 * s) : groundY;
                var startY = y + (r * 0.65);
                Span<(Double x, Double y)> pts = stackalloc (Double x, Double y)[13];
                for (var i = 0; i <= 12; i++)
                {
                    var p = i / 12.0;
                    var tx = x - (trailDir * p * 23 * s);
                    var drop = 1 - Math.Pow(1 - p, 2.6);
                    var wave = Math.Sin((spin * 1.6) - (p * 9.5)) * 3.0 * Math.Sin(p * Math.PI) * s;
                    pts[i] = (tx, startY + ((gy - startY) * drop) + wave);
                }

                c.Polyline(pts, (1.5 * s) + (1.2 * o), Ink);
                c.Polyline(pts, 1.5 * s, YarnMain);
            }

            c.FillCircle(x, y, r + o, Ink);
            c.FillCircle(x, y, r, YarnMain);
            c.FillCircle(x - (2.0 * s), y - (2.2 * s), r * 0.45, YarnLight.WithAlpha(0.55));

            Span<(Double x, Double y)> strand = stackalloc (Double x, Double y)[7];
            for (var i = 0; i < 3; i++)
            {
                var a = spin + (i * Math.PI * 2 / 3);
                var bow = 2.6 * s;
                var p0 = (x + (Math.Cos(a) * r * 0.86), y + (Math.Sin(a) * r * 0.86));
                var p2 = (x - (Math.Cos(a) * r * 0.86), y - (Math.Sin(a) * r * 0.86));
                var ctrl = (x + (-Math.Sin(a) * bow), y + (Math.Cos(a) * bow));
                for (var k = 0; k <= 6; k++)
                {
                    strand[k] = Bez(p0, ctrl, p2, k / 6.0);
                }

                c.Polyline(strand, 1.15 * s, YarnDark);
            }
        }

        // ── Full-pad 9-key George ("video wall" across the entire 3×3 keypad) ───

        /// <summary>
        /// Draws George the Scottish Straight spanning the 3×3 keypad (<c>406 × 406</c> grid):
        /// rounded Scottish Straight ears in Keys 1 &amp; 3, honey forehead M in Key 2, big round
        /// olive-gold tracking eyes + white whiskers in Keys 4 &amp; 6, peanut whisker pads + terracotta
        /// nose in Key 5, kneading buff paws in Keys 7 &amp; 9, and plush cream belly + yarn in Key 8.
        /// </summary>
        public static void GiantCatPad(Canvas c, Double s, Double ox, Double oy, Double t, Double duration)
        {
            Double X(Double gx) => (gx - ox) * s;
            Double Y(Double gy) => (gy - oy) * s;

            var fadeIn = Math.Clamp(t / 0.5, 0, 1);
            var fadeOut = Math.Clamp((duration - t) / 0.6, 0, 1);
            var veil = fadeIn * fadeOut;
            c.FillRoundRect(2 * s, 2 * s, c.Width - (4 * s), c.Height - (4 * s), 10 * s, VeilBg.WithAlpha(0.88 * veil));
            c.StrokeRoundRect(2.5 * s, 2.5 * s, c.Width - (5 * s), c.Height - (5 * s), 9.5 * s, 2 * s, Theme.NeedsYou.WithAlpha(0.35 * veil));

            Double rise = 0;
            if (t < 0.95)
            {
                var p = t / 0.95;
                var u = p - 1;
                var back = 1 + (2.4 * u * u * u) + (1.4 * u * u);
                rise = 370 * (1 - back);
            }
            else if (t > duration - 0.9)
            {
                var p = (t - (duration - 0.9)) / 0.9;
                rise = 380 * p * p * p;
            }

            var purring = t >= 4.75 && t <= duration - 0.7;
            var bob = purring ? Math.Sin(t * 9.5) * 3.2 : Math.Sin(t * 2.8) * 3.5;
            var hy = 188 + rise + bob;
            var o = 5.5 * s;

            // Yarn trajectory: arcs Key 1 → Key 2 → Key 3 → swoops onto George's nose in Key 5 → bounces to Key 8.
            var hasYarn = t >= 0.85 && t <= duration - 0.75;
            Double yarnX = 203, yarnY = 198;
            if (t < 3.4)
            {
                var p = Math.Clamp((t - 0.85) / 2.55, 0, 1);
                yarnX = 48 + (310 * (0.5 - (0.5 * Math.Cos(p * Math.PI * 1.45))));
                yarnY = 92 - (Math.Abs(Math.Sin(p * Math.PI * 3.0)) * 52) + (p * 18);
            }
            else if (t < 4.55)
            {
                var p = (t - 3.4) / 1.15;
                var ease = p * p * (3 - (2 * p));
                yarnX = 298 + ((203 - 298) * ease);
                yarnY = (76 + ((202 - 76) * ease)) - (Math.Sin(p * Math.PI) * 42);
            }
            else
            {
                var p = Math.Clamp((t - 4.55) / 1.3, 0, 1);
                yarnX = 203 + (Math.Sin(p * 5) * 14 * (1 - p));
                yarnY = 202 + (154 * p) - (Math.Abs(Math.Sin(p * Math.PI * 2.2)) * 46 * (1 - (p * 0.6)));
            }

            var earTwitchL = purring ? Math.Sin(t * 12) * 5 : Math.Pow(Math.Max(0, Math.Sin(t * 2.3)), 18) * 8;
            var earTwitchR = purring ? -Math.Sin(t * 12) * 5 : Math.Pow(Math.Max(0, Math.Sin((t * 2.3) + 1.4)), 18) * 8;
            var wag = Math.Sin(t * (purring ? 9.0 : 5.2)) * 12;

            // Thick solid plush buff tail.
            Span<(Double x, Double y)> tailPts = stackalloc (Double x, Double y)[4]
            {
                (X(334), Y(392 + rise)),
                (X(380 + (wag * 0.4)), Y(356 + rise)),
                (X(388 + (wag * 0.8)), Y(318 + rise)),
                (X(374 + wag), Y(294 + rise)),
            };

            // Neat rounded Scottish Straight ears in Keys 1 & 3 (shorter & wider-set than pointed tabby ears).
            var earLTip = (x: 62 - (earTwitchL * 0.45), y: 38 + rise + Math.Abs(earTwitchL * 0.35));
            var earRTip = (x: 344 + (earTwitchR * 0.45), y: 38 + rise + Math.Abs(earTwitchR * 0.35));
            var earL0 = (X(42), Y(hy - 42));
            var earL1 = (X(earLTip.x), Y(earLTip.y));
            var earL2 = (X(142), Y(hy - 95));
            var earR0 = (X(264), Y(hy - 95));
            var earR1 = (X(earRTip.x), Y(earRTip.y));
            var earR2 = (X(364), Y(hy - 42));
            var earRound = 15.0 * s;

            // Silhouette ink pass (tail → torso → ears → round Scottish Straight head & wide plush cheeks).
            c.Polyline(tailPts, (30 * s) + (2 * o), Ink);
            c.FillCircle(tailPts[3].x, tailPts[3].y, (16 * s) + o, Ink);
            c.FillEllipse(X(203), Y(372 + rise), (164 * s) + o, (110 * s) + o, Ink);
            FillRoundedTri(c, earL0, earL1, earL2, earRound + o, Ink);
            FillRoundedTri(c, earR0, earR1, earR2, earRound + o, Ink);
            c.FillEllipse(X(203), Y(hy), (158 * s) + o, (116 * s) + o, Ink);
            c.FillEllipse(X(203), Y(hy + 28), (178 * s) + o, (86 * s) + o, Ink);

            // Plush champagne-buff coat, oat-cream chest, & solid buff tail.
            c.Polyline(tailPts, 30 * s, Fur);
            c.Line(tailPts[2].x, tailPts[2].y, tailPts[3].x, tailPts[3].y, 29 * s, PawFur);
            c.FillCircle(tailPts[3].x, tailPts[3].y, 15.5 * s, PawFur);

            c.FillEllipse(X(203), Y(372 + rise), 164 * s, 110 * s, Fur);
            c.FillEllipse(X(203), Y(384 + rise), 106 * s, 76 * s, Belly);

            FillRoundedTri(c, earL0, earL1, earL2, earRound, Fur);
            FillRoundedTri(c, earR0, earR1, earR2, earRound, Fur);
            FillTri(c, (X(58), Y(hy - 50)), (X(earLTip.x + 6), Y(earLTip.y + 22)), (X(126), Y(hy - 85)), InnerEar);
            FillTri(c, (X(280), Y(hy - 85)), (X(earRTip.x - 6), Y(earRTip.y + 22)), (X(348), Y(hy - 50)), InnerEar);
            // Soft cream ear-furnishing tufts at the base of George's ears.
            c.Line(X(62), Y(hy - 54), X(96), Y(hy - 66), 6.5 * s, Cream.WithAlpha(0.75));
            c.Line(X(344), Y(hy - 54), X(310), Y(hy - 66), 6.5 * s, Cream.WithAlpha(0.75));

            c.FillEllipse(X(203), Y(hy), 158 * s, 116 * s, Fur);
            c.FillEllipse(X(203), Y(hy + 28), 178 * s, 86 * s, Fur);

            // Subtle warm honey forehead "M" shading in Key 2.
            c.Line(X(203), Y(hy - 106), X(203), Y(hy - 68), 10.5 * s, Tabby.WithAlpha(0.72));
            c.Line(X(171), Y(hy - 100), X(179), Y(hy - 70), 9.0 * s, Tabby.WithAlpha(0.72));
            c.Line(X(235), Y(hy - 100), X(227), Y(hy - 70), 9.0 * s, Tabby.WithAlpha(0.72));

            // Plump ivory-cream peanut whisker pads + chin in Key 5, soft cheek warmth, and long curved white whiskers!
            c.FillEllipse(X(178), Y(hy + 38), 32 * s, 23 * s, Cream);
            c.FillEllipse(X(228), Y(hy + 38), 32 * s, 23 * s, Cream);
            c.FillEllipse(X(203), Y(hy + 50), 28 * s, 18 * s, Cream);
            c.FillEllipse(X(46), Y(hy + 44), 22 * s, 13 * s, Blush.WithAlpha(0.50));
            c.FillEllipse(X(360), Y(hy + 44), 22 * s, 13 * s, Blush.WithAlpha(0.50));

            var wWhite = Whisker.WithAlpha(0.95);
            Span<(Double x, Double y)> leftPts = stackalloc (Double x, Double y)[6];
            Span<(Double x, Double y)> rightPts = stackalloc (Double x, Double y)[6];
            for (var wi = 0; wi < 3; wi++)
            {
                var wy0 = hy + 30 + (wi * 10);
                var drop = 6 + (wi * 12);
                for (var k = 0; k <= 5; k++)
                {
                    leftPts[k] = Bez((X(148), Y(wy0)), (X(68), Y(wy0 - 2)), (X(6), Y(wy0 + drop)), k / 5.0);
                    rightPts[k] = Bez((X(258), Y(wy0)), (X(338), Y(wy0 - 2)), (X(400), Y(wy0 + drop)), k / 5.0);
                }

                c.Polyline(leftPts, 3.6 * s, wWhite);
                c.Polyline(rightPts, 3.6 * s, wWhite);
            }

            // Terracotta-rose nose & kitty mouth right in Key 5.
            FillTri(c, (X(188), Y(hy + 17)), (X(218), Y(hy + 17)), (X(203), Y(hy + 33)), Ink);
            FillTri(c, (X(190), Y(hy + 18.5)), (X(216), Y(hy + 18.5)), (X(203), Y(hy + 31.5)), Nose);
            if (purring || (t >= 4.35 && t < 4.75))
            {
                c.FillEllipse(X(203), Y(hy + 48), 11 * s, 10 * s, Nose);
                c.FillEllipse(X(203), Y(hy + 50), 8 * s, 6 * s, InnerEar);
            }

            StrokeArc(c, X(191), Y(hy + 38), 12 * s, 9.5 * s, 5.0 * s, Ink, 6);
            StrokeArc(c, X(215), Y(hy + 38), 12 * s, 9.5 * s, 5.0 * s, Ink, 6);

            // George's big round pale olive-gold Scottish Straight eyes in Keys 4 & 6!
            var blinking = t > 2.42 && t < 2.58;
            for (var ei = 0; ei < 2; ei++)
            {
                var ex = ei == 0 ? 86.0 : 320.0;
                var ey = hy + 6;
                if (purring || blinking)
                {
                    StrokeArc(c, X(ex), Y(ey + 4), 24 * s, -17 * s, 8.5 * s, Ink, 8);
                }
                else
                {
                    var dx = yarnX - ex;
                    var dy = yarnY - ey;
                    var dist = Math.Max(1, Math.Sqrt((dx * dx) + (dy * dy)));
                    var gazeX = (dx / dist) * Math.Min(7.0, dist * 0.055);
                    var gazeY = (dy / dist) * Math.Min(5.5, dist * 0.045);

                    c.FillCircle(X(ex), Y(ey), 29.0 * s, Ink);
                    c.FillCircle(X(ex + (gazeX * 0.35)), Y(ey + (gazeY * 0.35)), 24.2 * s, Iris);
                    c.FillCircle(X(ex + (gazeX * 0.5)), Y(ey + (gazeY * 0.5)), 19.8 * s, IrisGlow);
                    c.FillCircle(X(ex + gazeX), Y(ey + gazeY), 14.2 * s, Pupil);
                    c.FillCircle(X(ex + (gazeX * 0.8) - 8.5), Y(ey + (gazeY * 0.8) - 9.5), 7.8 * s, PureWhite);
                    c.FillCircle(X(ex + (gazeX * 0.8) + 8.5), Y(ey + (gazeY * 0.8) + 7.5), 3.6 * s, PureWhite.WithAlpha(0.9));
                }
            }

            // Kneading warm buff paws in Keys 7 & 9, plus a nose-boop swat!
            var swat = t >= 4.25 && t <= 4.95 ? Math.Sin((t - 4.25) / 0.7 * Math.PI) : 0;
            var kneadL = Math.Sin(t * 7.5) * 10;
            var kneadR = Math.Sin((t * 7.5) + Math.PI) * 10;
            var pawLX = 74 + (swat * 86);
            var pawLY = 352 + rise + (kneadL * (1 - swat)) - (swat * 118);
            var pawRX = 324.0;
            var pawRY = 352 + rise + kneadR;

            GiantPaw(c, cx: X(pawLX), cy: Y(pawLY), s: s, o: o, fur: PawFur);
            GiantPaw(c, cx: X(pawRX), cy: Y(pawRY), s: s, o: o, fur: PawFur);

            if (hasYarn)
            {
                YarnBall(c, X(yarnX), Y(yarnY + (rise * 0.25)), 2.2 * s, t * 7.5);
            }

            if (purring)
            {
                for (var bi = 0; bi < PurrBursts.Length; bi++)
                {
                    var (bx, by, delay, isHeart) = PurrBursts[bi];
                    var age = (t - 4.75 - delay) % 1.45;
                    if (age < 0)
                    {
                        continue;
                    }

                    var p = age / 1.45;
                    var alpha = p < 0.2 ? p / 0.2 : 1 - ((p - 0.2) / 0.8);
                    var fx = X(bx + (Math.Sin((p * 6) + bx) * 8));
                    var fy = Y(by - (p * 42));
                    if (isHeart)
                    {
                        Heart(c, fx, fy, (11 + (4 * p)) * s, Blush.WithAlpha(alpha * veil));
                    }
                    else
                    {
                        Star(c, fx, fy, (9 + (3 * (1 - p))) * s, FlameCore.WithAlpha(alpha * veil));
                    }
                }
            }
        }

        private static void GiantPaw(Canvas c, Double cx, Double cy, Double s, Double o, Rgba fur, Double flipY = 1.0)
        {
            c.FillEllipse(cx, cy, (34 * s) + o, (25 * s) + o, Ink);
            c.FillEllipse(cx, cy, 34 * s, 25 * s, fur);
            c.FillEllipse(cx, cy + (5 * flipY * s), 13 * s, 9.5 * s, Nose.WithAlpha(0.88));
            c.FillCircle(cx - (14 * s), cy - (8 * flipY * s), 5.5 * s, Nose.WithAlpha(0.88));
            c.FillCircle(cx, cy - (11.5 * flipY * s), 5.8 * s, Nose.WithAlpha(0.88));
            c.FillCircle(cx + (14 * s), cy - (8 * flipY * s), 5.5 * s, Nose.WithAlpha(0.88));
        }

        // ── Full-pad 9-key Laser Chase: George & Willow pounce after a red coding-laser dot ──

        /// <summary>
        /// Draws George (Scottish Straight) and Willow (Scottish Fold) darting and pouncing across all 9 keys
        /// after a zipping red laser dot, finishing with George pinning the dot under his paw in Key 5.
        /// </summary>
        public static void LaserChasePad(Canvas c, Double s, Double ox, Double oy, Double t, Double duration)
        {
            Double X(Double gx) => (gx - ox) * s;
            Double Y(Double gy) => (gy - oy) * s;

            var catchAt = duration - 1.25;
            var caught = t >= catchAt;
            var fadeOut = Math.Clamp((duration - t) / 0.45, 0, 1);

            static (Double lx, Double ly) LaserPos(Double tt, Double catchTime)
            {
                if (tt >= catchTime)
                {
                    return (203.0, 214.0);
                }

                var p = Math.Clamp(tt / catchTime, 0, 1);
                // Smooth Lissajous figure-8 sweeping across all 9 keys, converging toward Key 5 at catchTime.
                var converge = p > 0.80 ? (p - 0.80) / 0.20 : 0.0;
                var amp = 1.0 - (converge * converge * 0.88);
                var jitter = Math.Sin(tt * 23.0) * 6.0 * amp;
                var lx = 203.0 + ((Math.Sin((p * Math.PI * 3.2) + 0.35) * 152.0) * amp) + jitter;
                var ly = 212.0 + ((Math.Sin((p * Math.PI * 4.8) - 0.55) * 144.0) * amp) + (Math.Cos(tt * 19.0) * 5.0 * amp);
                return (lx, ly);
            }

            var (dotX, dotY) = LaserPos(t, catchAt);

            // Fading red laser streak trailing behind the dot.
            if (!caught)
            {
                for (var k = 7; k >= 1; k--)
                {
                    var (tx, ty) = LaserPos(Math.Max(0, t - (k * 0.028)), catchAt);
                    var a = (1.0 - (k / 8.0)) * 0.55 * fadeOut;
                    c.FillCircle(X(tx), Y(ty), (2.4 + (3.2 * (1.0 - (k / 8.0)))) * s, LaserRed.WithAlpha(a));
                }
            }

            // Willow flanks from behind/opposite side while George leads the pounce!
            var (gTargetX, gTargetY) = LaserPos(Math.Max(0, t - 0.22), catchAt);
            var (gPrevX, _) = LaserPos(Math.Max(0, t - 0.34), catchAt);
            var gDir = gTargetX >= gPrevX ? 1.0 : -1.0;

            var (wTargetX, wTargetY) = LaserPos(Math.Max(0, t - 0.52), catchAt);
            var (wPrevX, _) = LaserPos(Math.Max(0, t - 0.64), catchAt);
            var wDir = wTargetX >= wPrevX ? 1.0 : -1.0;

            var wHop = caught ? 0.0 : Math.Abs(Math.Sin((t * 7.4) + 1.1)) * 10.0;
            var gHop = caught ? 0.0 : Math.Abs(Math.Sin(t * 8.2)) * 13.0;

            var willowX = caught ? 116.0 : wTargetX - (wDir * 24.0);
            var willowY = (caught ? 236.0 : wTargetY + 10.0) - wHop;
            var georgeX = caught ? 203.0 - 14.0 : gTargetX - (gDir * 18.0);
            var georgeY = (caught ? 210.0 : gTargetY + 4.0) - gHop;

            c.Opacity = fadeOut;
            RunningCat(c, X(willowX), Y(willowY), s * 0.92, caught ? 1.0 : wDir, (t * 1.15) + 0.6, WillowCoat);

            // Draw laser dot under George's paw once caught, or glowing brightly in front when darting!
            var flicker = 0.85 + (0.15 * Math.Sin(t * 38.0));
            var dotScale = caught ? 0.72 : 1.0;
            c.FillCircle(X(dotX), Y(dotY), 12.5 * dotScale * flicker * s, LaserRed.WithAlpha(0.26));
            c.FillCircle(X(dotX), Y(dotY), 7.2 * dotScale * flicker * s, LaserHalo.WithAlpha(0.65));
            c.FillCircle(X(dotX), Y(dotY), 4.3 * dotScale * s, LaserRed);
            c.FillCircle(X(dotX), Y(dotY), 2.0 * dotScale * s, PureWhite);

            RunningCat(c, X(georgeX), Y(georgeY), s * 1.06, caught ? 1.0 : gDir, caught ? catchAt : (t * 1.2), GeorgeCoat);

            if (caught)
            {
                var p = Math.Clamp((t - catchAt) / Math.Max(0.2, duration - catchAt), 0, 1);
                for (var i = 0; i < 6; i++)
                {
                    var a = (i * Math.PI * 2 / 6) + 0.35;
                    var dist = (14 + (38 * Math.Sqrt(p))) * s;
                    var r = ((5.2 * (1 - p)) + 1.4) * s;
                    var col = (i % 2 == 0 ? FlameCore : LaserHalo).WithAlpha(1 - (p * p));
                    Star(c, X(dotX) + (Math.Cos(a) * dist), Y(dotY) + (Math.Sin(a) * dist), r, col);
                }
            }

            c.Opacity = 1.0;
        }

        // ── Full-pad 9-key Cuddle Nap: George & Willow curled up together ───────

        /// <summary>
        /// Draws George (champagne-buff Scottish Straight) and Willow (blue-silver Scottish Fold) curled up
        /// nose-to-shoulder in a cozy yin-yang cuddle pile across the 3×3 keypad with gentle breathing,
        /// intertwined tails, drifting Z's, and warm hearts.
        /// </summary>
        public static void CatNapPilePad(Canvas c, Double s, Double ox, Double oy, Double t, Double duration)
        {
            Double X(Double gx) => (gx - ox) * s;
            Double Y(Double gy) => (gy - oy) * s;

            var fadeIn = Math.Clamp(t / 0.55, 0, 1);
            var fadeOut = Math.Clamp((duration - t) / 0.65, 0, 1);
            var veil = fadeIn * fadeOut;
            c.FillRoundRect(2 * s, 2 * s, c.Width - (4 * s), c.Height - (4 * s), 10 * s, VeilBg.WithAlpha(0.86 * veil));
            c.StrokeRoundRect(2.5 * s, 2.5 * s, c.Width - (5 * s), c.Height - (5 * s), 9.5 * s, 1.8 * s, Blush.WithAlpha(0.30 * veil));
            c.Opacity = veil;

            var o = 4.2 * s;
            var gBreathe = 1.0 + (0.045 * Math.Sin(t * 2.1));
            var wBreathe = 1.0 + (0.045 * Math.Sin((t * 2.45) + 1.3));
            var tailSway = Math.Sin(t * 1.4) * 7.0;
            var gTwitch = Math.Pow(Math.Max(0, Math.Sin(t * 1.7)), 22) * 5.0;

            // Cozy warm cushion halo beneath both curled cats.
            c.FillEllipse(X(203), Y(236), 166 * s, 124 * s, Theme.NeedsYou.WithAlpha(0.10));

            // Intertwined tails curving along the bottom-right (Keys 8 & 9).
            Span<(Double x, Double y)> wTail = stackalloc (Double x, Double y)[4]
            {
                (X(282), Y(168)),
                (X(352), Y(222)),
                (X(344), Y(298)),
                (X(298 + tailSway), Y(334)),
            };
            Span<(Double x, Double y)> gTail = stackalloc (Double x, Double y)[4]
            {
                (X(218), Y(324)),
                (X(292), Y(348)),
                (X(342), Y(320)),
                (X(358 - tailSway), Y(278)),
            };

            // 1. Willow's curled silver body (top-right arc: Keys 2, 3, 5, 6).
            c.Polyline(wTail, (22 * s) + (2 * o), Ink);
            c.FillCircle(wTail[3].x, wTail[3].y, (11 * s) + o, Ink);
            c.FillEllipse(X(254), Y(194), (92 * wBreathe * s) + o, (66 * wBreathe * s) + o, Ink);

            c.Polyline(wTail, 22 * s, WillowCoat.Fur);
            c.Line(wTail[2].x, wTail[2].y, wTail[3].x, wTail[3].y, 21 * s, WillowCoat.Paw);
            c.FillCircle(wTail[3].x, wTail[3].y, 10.5 * s, WillowCoat.Paw);
            c.FillEllipse(X(254), Y(194), 92 * wBreathe * s, 66 * wBreathe * s, WillowCoat.Fur);
            c.FillEllipse(X(238), Y(208), 58 * wBreathe * s, 38 * wBreathe * s, WillowCoat.Belly);
            c.Line(X(272), Y(146), X(260), Y(176), 6.5 * s, WillowCoat.Stripe.WithAlpha(0.65));
            c.Line(X(302), Y(160), X(288), Y(188), 6.5 * s, WillowCoat.Stripe.WithAlpha(0.65));

            // 2. George's curled champagne-buff body (bottom-left arc: Keys 4, 5, 7, 8).
            c.Polyline(gTail, (24 * s) + (2 * o), Ink);
            c.FillCircle(gTail[3].x, gTail[3].y, (12 * s) + o, Ink);
            c.FillEllipse(X(158), Y(266), (104 * gBreathe * s) + o, (72 * gBreathe * s) + o, Ink);

            c.Polyline(gTail, 24 * s, Fur);
            c.Line(gTail[2].x, gTail[2].y, gTail[3].x, gTail[3].y, 23 * s, PawFur);
            c.FillCircle(gTail[3].x, gTail[3].y, 11.5 * s, PawFur);
            c.FillEllipse(X(158), Y(266), 104 * gBreathe * s, 72 * gBreathe * s, Fur);
            c.FillEllipse(X(174), Y(278), 66 * gBreathe * s, 44 * gBreathe * s, Belly);
            c.Line(X(118), Y(222), X(132), Y(254), 7.0 * s, Tabby.WithAlpha(0.65));
            c.Line(X(148), Y(214), X(158), Y(248), 7.0 * s, Tabby.WithAlpha(0.65));

            // 3. Willow's sleeping Scottish Fold head nuzzled beside George (Keys 2, 5, 6).
            Double whx = 242, why = 162 - ((wBreathe - 1) * 35);
            var wEarL0 = (X(whx - 44), Y(why - 24));
            var wEarL1 = (X(whx - 54), Y(why - 44));
            var wEarL2 = (X(whx - 14), Y(why - 50));
            var wEarR0 = (X(whx + 14), Y(why - 50));
            var wEarR1 = (X(whx + 54), Y(why - 44));
            var wEarR2 = (X(whx + 44), Y(why - 24));

            c.FillEllipse(X(whx), Y(why), (60 * s) + o, (50 * s) + o, Ink);
            c.FillEllipse(X(whx), Y(why + 12), (66 * s) + o, (38 * s) + o, Ink);
            FillRoundedTri(c, wEarL0, wEarL1, wEarL2, (8 * s) + (o * 0.8), Ink);
            FillRoundedTri(c, wEarR0, wEarR1, wEarR2, (8 * s) + (o * 0.8), Ink);

            c.FillEllipse(X(whx), Y(why), 60 * s, 50 * s, WillowCoat.Fur);
            c.FillEllipse(X(whx), Y(why + 12), 66 * s, 38 * s, WillowCoat.Fur);
            FillRoundedTri(c, wEarL0, wEarL1, wEarL2, 8 * s, WillowCoat.Fur);
            FillRoundedTri(c, wEarR0, wEarR1, wEarR2, 8 * s, WillowCoat.Fur);
            c.Line(X(whx - 42), Y(why - 24), X(whx - 16), Y(why - 43), 3.6 * s, Ink.WithAlpha(0.50));
            c.Line(X(whx + 16), Y(why - 43), X(whx + 42), Y(why - 24), 3.6 * s, Ink.WithAlpha(0.50));

            c.FillEllipse(X(whx - 11), Y(why + 18), 16 * s, 12 * s, WillowCoat.Cream);
            c.FillEllipse(X(whx + 11), Y(why + 18), 16 * s, 12 * s, WillowCoat.Cream);
            c.FillEllipse(X(whx - 36), Y(why + 16), 11 * s, 7 * s, Blush.WithAlpha(0.52));
            c.FillEllipse(X(whx + 36), Y(why + 16), 11 * s, 7 * s, Blush.WithAlpha(0.52));
            FillTri(c, (X(whx - 7), Y(why + 9)), (X(whx + 7), Y(why + 9)), (X(whx), Y(why + 17)), Nose);
            StrokeArc(c, X(whx - 22), Y(why + 2), 12 * s, -8.5 * s, 4.6 * s, Ink, 6);
            StrokeArc(c, X(whx + 22), Y(why + 2), 12 * s, -8.5 * s, 4.6 * s, Ink, 6);
            c.FillEllipse(X(whx - 24), Y(why + 48), 16 * s, 11 * s, WillowCoat.Paw);

            // 4. George's sleeping Scottish Straight head resting peacefully in Keys 4 & 5.
            Double ghx = 138, ghy = 206 - ((gBreathe - 1) * 40);
            var gEarL0 = (X(ghx - 54), Y(ghy - 18));
            var gEarL1 = (X(ghx - 46), Y(ghy - 68));
            var gEarL2 = (X(ghx - 12), Y(ghy - 46));
            var gEarR0 = (X(ghx + 12), Y(ghy - 46));
            var gEarR1 = (X(ghx + 46 + (gTwitch * 0.4)), Y(ghy - 68 - gTwitch));
            var gEarR2 = (X(ghx + 54), Y(ghy - 18));

            FillRoundedTri(c, gEarL0, gEarL1, gEarL2, (8.5 * s) + o, Ink);
            FillRoundedTri(c, gEarR0, gEarR1, gEarR2, (8.5 * s) + o, Ink);
            c.FillEllipse(X(ghx), Y(ghy), (66 * s) + o, (56 * s) + o, Ink);
            c.FillEllipse(X(ghx), Y(ghy + 14), (74 * s) + o, (42 * s) + o, Ink);
            c.FillEllipse(X(ghx + 34), Y(ghy + 52), (18 * s) + o, (12 * s) + o, Ink);

            FillRoundedTri(c, gEarL0, gEarL1, gEarL2, 8.5 * s, Fur);
            FillRoundedTri(c, gEarR0, gEarR1, gEarR2, 8.5 * s, Fur);
            FillTri(c, (X(ghx - 45), Y(ghy - 24)), (X(ghx - 41), Y(ghy - 56)), (X(ghx - 18), Y(ghy - 42)), InnerEar);
            FillTri(c, (X(ghx + 18), Y(ghy - 42)), (X(ghx + 41 + (gTwitch * 0.3)), Y(ghy - 56 - gTwitch)), (X(ghx + 45), Y(ghy - 24)), InnerEar);

            c.FillEllipse(X(ghx), Y(ghy), 66 * s, 56 * s, Fur);
            c.FillEllipse(X(ghx), Y(ghy + 14), 74 * s, 42 * s, Fur);
            c.FillEllipse(X(ghx + 34), Y(ghy + 52), 18 * s, 12 * s, PawFur);

            c.Line(X(ghx), Y(ghy - 50), X(ghx), Y(ghy - 32), 5.5 * s, Tabby.WithAlpha(0.75));
            c.Line(X(ghx - 15), Y(ghy - 47), X(ghx - 11), Y(ghy - 33), 4.8 * s, Tabby.WithAlpha(0.75));
            c.Line(X(ghx + 15), Y(ghy - 47), X(ghx + 11), Y(ghy - 33), 4.8 * s, Tabby.WithAlpha(0.75));

            c.FillEllipse(X(ghx - 12), Y(ghy + 21), 18 * s, 13 * s, Cream);
            c.FillEllipse(X(ghx + 12), Y(ghy + 21), 18 * s, 13 * s, Cream);
            c.FillEllipse(X(ghx - 42), Y(ghy + 18), 13 * s, 8 * s, Blush.WithAlpha(0.55));
            c.FillEllipse(X(ghx + 42), Y(ghy + 18), 13 * s, 8 * s, Blush.WithAlpha(0.55));
            FillTri(c, (X(ghx - 8), Y(ghy + 10)), (X(ghx + 8), Y(ghy + 10)), (X(ghx), Y(ghy + 19)), Nose);
            StrokeArc(c, X(ghx - 24), Y(ghy + 2), 13 * s, -9.5 * s, 5.0 * s, Ink, 6);
            StrokeArc(c, X(ghx + 24), Y(ghy + 2), 13 * s, -9.5 * s, 5.0 * s, Ink, 6);

            var wWhite = Whisker.WithAlpha(0.90);
            c.Line(X(ghx - 48), Y(ghy + 16), X(ghx - 84), Y(ghy + 13), 2.8 * s, wWhite);
            c.Line(X(ghx - 46), Y(ghy + 24), X(ghx - 82), Y(ghy + 31), 2.8 * s, wWhite);
            c.Line(X(whx + 44), Y(why + 14), X(whx + 78), Y(why + 11), 2.6 * s, wWhite);
            c.Line(X(whx + 42), Y(why + 22), X(whx + 76), Y(why + 28), 2.6 * s, wWhite);

            // Glossy sleep bubble on George's nose.
            var bubble = 5.0 + (7.5 * (0.5 + (0.5 * Math.Sin(t * 2.1))));
            var bbx = ghx + 18 + (bubble * 0.45);
            var bby = ghy + 17;
            c.FillCircle(X(bbx), Y(bby), bubble * s, BubbleFill);
            c.StrokeCircle(X(bbx), Y(bby), bubble * s, 2.0 * s, BubbleStroke);
            c.FillCircle(X(bbx - (bubble * 0.34)), Y(bby - (bubble * 0.34)), Math.Max(1.6, bubble * 0.24) * s, PureWhite.WithAlpha(0.92));

            // Floating Z's & warm cuddle hearts drifting up into Keys 1, 2, 3.
            for (var i = 0; i < 4; i++)
            {
                var p = ((t / 3.0) + (i * 0.25)) % 1.0;
                var alpha = p < 0.18 ? p / 0.18 : 1 - ((p - 0.18) / 0.82);
                var zx = 178 + (i * 22) + (Math.Sin((p * 6) + i) * 14);
                var zy = 140 - (p * 96);
                if (i % 2 == 0)
                {
                    Zed(c, X(zx), Y(zy), (14 + (14 * p)) * s, 3.4 * s, ZedInk.WithAlpha(alpha));
                }
                else
                {
                    Heart(c, X(zx), Y(zy), (10 + (6 * p)) * s, Blush.WithAlpha(alpha));
                }
            }

            c.Opacity = 1.0;
        }

        // ── Full-pad 9-key Peekaboo: George in a cardboard box & upside-down Willow ──

        /// <summary>
        /// Draws George popping up out of a kraft cardboard box on the bottom row while Willow peeks
        /// upside-down from the top bezel reaching a playful silver paw down toward Key 5.
        /// </summary>
        public static void PeekabooPad(Canvas c, Double s, Double ox, Double oy, Double t, Double duration)
        {
            Double X(Double gx) => (gx - ox) * s;
            Double Y(Double gy) => (gy - oy) * s;

            var o = 4.2 * s;
            var boxIn = Math.Clamp(t / 0.35, 0, 1);
            var boxOut = Math.Clamp((duration - t) / 0.45, 0, 1);
            var boxSlide = (1.0 - (boxIn * boxOut)) * 130.0;

            // George's pop height: cautious eye-peek (0.35..1.55s) → full pop & paw wave (1.55..4.35s) → duck back in!
            Double pop = 0;
            if (t >= 0.35 && t < 1.55)
            {
                var p = (t - 0.35) / 1.20;
                pop = 44.0 * Math.Sin(Math.Min(1.0, p * 1.35) * Math.PI * 0.5);
            }
            else if (t >= 1.55 && t < duration - 0.95)
            {
                var p = Math.Clamp((t - 1.55) / 0.48, 0, 1);
                var u = p - 1;
                var spring = 1 + (2.2 * u * u * u) + (1.2 * u * u);
                pop = 44.0 + (78.0 * spring);
            }
            else if (t >= duration - 0.95)
            {
                var p = Math.Clamp((t - (duration - 0.95)) / 0.65, 0, 1);
                pop = 122.0 * (1 - (p * p));
            }

            var boxRimY = 312.0 + boxSlide;
            var gHeadY = 326.0 + boxSlide - pop;
            var gLookX = t < 1.55 ? Math.Sin(t * 5.2) * 8.0 : Math.Sin(t * 2.8) * 3.5;

            // Back interior of cardboard box (drawn behind George).
            c.FillRoundRect(X(118), Y(boxRimY - 8), 170 * s, 96 * s, 6 * s, BoxInside);

            // George popping out of the box (Keys 5, 6 & 8).
            if (pop > 4.0)
            {
                // Draw George's waving arm BEHIND his torso and head so it emerges cleanly from behind his shoulder into Key 6.
                if (pop > 90.0)
                {
                    var wave = Math.Sin(t * 10.5) * 14.0;
                    var wx = 330.0 + (wave * 0.65);
                    var wy = gHeadY + 18.0 - Math.Abs(wave * 0.45);
                    c.Line(X(248), Y(gHeadY + 62), X(wx), Y(wy), (22 * s) + (2 * o * 0.8), Ink);
                    c.Line(X(248), Y(gHeadY + 62), X(wx), Y(wy), 22 * s, Fur);
                    GiantPaw(c, X(wx), Y(wy), s * 0.66, o * 0.85, PawFur);
                }

                var earL0 = (X(203 - 66), Y(gHeadY - 22));
                var earL1 = (X(203 - 56), Y(gHeadY - 82));
                var earL2 = (X(203 - 14), Y(gHeadY - 54));
                var earR0 = (X(203 + 14), Y(gHeadY - 54));
                var earR1 = (X(203 + 56), Y(gHeadY - 82));
                var earR2 = (X(203 + 66), Y(gHeadY - 22));

                c.FillEllipse(X(203), Y(gHeadY + 72), (76 * s) + o, (56 * s) + o, Ink);
                FillRoundedTri(c, earL0, earL1, earL2, (10 * s) + o, Ink);
                FillRoundedTri(c, earR0, earR1, earR2, (10 * s) + o, Ink);
                c.FillEllipse(X(203), Y(gHeadY), (80 * s) + o, (64 * s) + o, Ink);
                c.FillEllipse(X(203), Y(gHeadY + 16), (90 * s) + o, (48 * s) + o, Ink);

                c.FillEllipse(X(203), Y(gHeadY + 72), 76 * s, 56 * s, Fur);
                c.FillEllipse(X(203), Y(gHeadY + 78), 48 * s, 38 * s, Belly);
                FillRoundedTri(c, earL0, earL1, earL2, 10 * s, Fur);
                FillRoundedTri(c, earR0, earR1, earR2, 10 * s, Fur);
                FillTri(c, (X(203 - 55), Y(gHeadY - 28)), (X(203 - 49), Y(gHeadY - 68)), (X(203 - 22), Y(gHeadY - 50)), InnerEar);
                FillTri(c, (X(203 + 22), Y(gHeadY - 50)), (X(203 + 49), Y(gHeadY - 68)), (X(203 + 55), Y(gHeadY - 28)), InnerEar);

                c.FillEllipse(X(203), Y(gHeadY), 80 * s, 64 * s, Fur);
                c.FillEllipse(X(203), Y(gHeadY + 16), 90 * s, 48 * s, Fur);

                c.Line(X(203), Y(gHeadY - 58), X(203), Y(gHeadY - 38), 6.5 * s, Tabby.WithAlpha(0.75));
                c.Line(X(185), Y(gHeadY - 55), X(190), Y(gHeadY - 39), 5.5 * s, Tabby.WithAlpha(0.75));
                c.Line(X(221), Y(gHeadY - 55), X(216), Y(gHeadY - 39), 5.5 * s, Tabby.WithAlpha(0.75));

                c.FillEllipse(X(189), Y(gHeadY + 24), 20 * s, 14 * s, Cream);
                c.FillEllipse(X(217), Y(gHeadY + 24), 20 * s, 14 * s, Cream);
                c.FillEllipse(X(152), Y(gHeadY + 22), 14 * s, 8.5 * s, Blush.WithAlpha(0.50));
                c.FillEllipse(X(254), Y(gHeadY + 22), 14 * s, 8.5 * s, Blush.WithAlpha(0.50));
                FillTri(c, (X(194), Y(gHeadY + 11)), (X(212), Y(gHeadY + 11)), (X(203), Y(gHeadY + 21)), Nose);
                StrokeArc(c, X(196), Y(gHeadY + 25), 8 * s, 6 * s, 3.6 * s, Ink, 5);
                StrokeArc(c, X(210), Y(gHeadY + 25), 8 * s, 6 * s, 3.6 * s, Ink, 5);

                for (var ei = 0; ei < 2; ei++)
                {
                    var ex = ei == 0 ? 164.0 : 242.0;
                    var ey = gHeadY - 2;
                    var gazeY = pop > 80 ? -3.5 : 0.0;
                    c.FillCircle(X(ex), Y(ey), 18.5 * s, Ink);
                    c.FillCircle(X(ex + (gLookX * 0.3)), Y(ey + (gazeY * 0.3)), 15.2 * s, Iris);
                    c.FillCircle(X(ex + gLookX), Y(ey + gazeY), 9.6 * s, Pupil);
                    c.FillCircle(X(ex + (gLookX * 0.7) - 5.2), Y(ey + (gazeY * 0.7) - 5.6), 4.8 * s, PureWhite);
                }

                var wWhite = Whisker.WithAlpha(0.92);
                c.Line(X(144), Y(gHeadY + 18), X(98), Y(gHeadY + 14), 2.8 * s, wWhite);
                c.Line(X(146), Y(gHeadY + 26), X(100), Y(gHeadY + 34), 2.8 * s, wWhite);
                c.Line(X(262), Y(gHeadY + 18), X(308), Y(gHeadY + 14), 2.8 * s, wWhite);
                c.Line(X(260), Y(gHeadY + 26), X(306), Y(gHeadY + 34), 2.8 * s, wWhite);
            }

            // Kraft cardboard box front + angled open flaps in Keys 7, 8, 9 (occludes George's lower torso!).
            Span<(Double x, Double y)> flapL = stackalloc (Double x, Double y)[5]
            {
                (X(114), Y(boxRimY + 4)), (X(76), Y(boxRimY + 24)), (X(84), Y(boxRimY + 42)), (X(118), Y(boxRimY + 22)), (X(114), Y(boxRimY + 4)),
            };
            Span<(Double x, Double y)> flapR = stackalloc (Double x, Double y)[5]
            {
                (X(292), Y(boxRimY + 4)), (X(330), Y(boxRimY + 24)), (X(322), Y(boxRimY + 42)), (X(288), Y(boxRimY + 22)), (X(292), Y(boxRimY + 4)),
            };
            c.Polyline(flapL, o * 1.7, Ink);
            c.Polyline(flapR, o * 1.7, Ink);
            c.FillRoundRect(X(114) - o, Y(boxRimY) - o, (178 * s) + (2 * o), (104 * s) + (2 * o), 8 * s, Ink);
            c.FillPolygon(flapL.Slice(0, 4), BoxFlap);
            c.FillPolygon(flapR.Slice(0, 4), BoxFlap);
            c.FillRoundRect(X(114), Y(boxRimY), 178 * s, 104 * s, 7 * s, BoxFront);
            c.FillRoundRect(X(176), Y(boxRimY + 26), 54 * s, 18 * s, 3 * s, BoxTape);
            c.Line(X(114), Y(boxRimY + 2), X(292), Y(boxRimY + 2), 3.4 * s, Ink);

            // George's front paw(s) gripping the box rim inside Key 8!
            if (pop > 18.0)
            {
                GiantPaw(c, X(162), Y(boxRimY + 2), s * 0.60, o * 0.85, PawFur);
                if (pop <= 90.0)
                {
                    GiantPaw(c, X(244), Y(boxRimY + 2), s * 0.60, o * 0.85, PawFur);
                }
            }

            // Willow peeking upside-down from the top bezel across Keys 1 & 2, reaching a silver paw out from behind her body!
            if (t >= 0.65 && t <= duration - 0.35)
            {
                var wIn = Math.Clamp((t - 0.65) / 0.55, 0, 1);
                var wOut = Math.Clamp((duration - 0.35 - t) / 0.55, 0, 1);
                var wDrop = wIn * wOut;
                var whx = 128.0 + (Math.Sin(t * 2.2) * 10.0);
                var why = -62.0 + (116.0 * wDrop);

                // Draw Willow's reaching arm BEHIND her body and head so the shoulder joint tucks behind her torso.
                var reach = Math.Sin(t * 7.5) * 12.0;
                var px = whx + 94.0 + (reach * 0.35);
                var py = why + 34.0 + (reach * 0.55);
                c.Line(X(whx + 44), Y(why - 10), X(px), Y(py), (20 * s) + (2 * o * 0.8), Ink);
                c.Line(X(whx + 44), Y(why - 10), X(px), Y(py), 20 * s, WillowCoat.Fur);
                GiantPaw(c, X(px), Y(py), s * 0.58, o * 0.8, WillowCoat.Paw, flipY: -1.0);

                var wEarL0 = (X(whx - 48), Y(why + 22));
                var wEarL1 = (X(whx - 58), Y(why + 44));
                var wEarL2 = (X(whx - 16), Y(why + 50));
                var wEarR0 = (X(whx + 16), Y(why + 50));
                var wEarR1 = (X(whx + 58), Y(why + 44));
                var wEarR2 = (X(whx + 48), Y(why + 22));

                c.FillEllipse(X(whx), Y(why - 44), (58 * s) + o, (38 * s) + o, Ink);
                c.FillEllipse(X(whx), Y(why), (64 * s) + o, (52 * s) + o, Ink);
                c.FillEllipse(X(whx), Y(why - 12), (70 * s) + o, (40 * s) + o, Ink);
                FillRoundedTri(c, wEarL0, wEarL1, wEarL2, (8 * s) + (o * 0.8), Ink);
                FillRoundedTri(c, wEarR0, wEarR1, wEarR2, (8 * s) + (o * 0.8), Ink);

                c.FillEllipse(X(whx), Y(why - 44), 58 * s, 38 * s, WillowCoat.Fur);
                c.FillEllipse(X(whx), Y(why - 48), 36 * s, 24 * s, WillowCoat.Belly);
                c.FillEllipse(X(whx), Y(why), 64 * s, 52 * s, WillowCoat.Fur);
                c.FillEllipse(X(whx), Y(why - 12), 70 * s, 40 * s, WillowCoat.Fur);
                FillRoundedTri(c, wEarL0, wEarL1, wEarL2, 8 * s, WillowCoat.Fur);
                FillRoundedTri(c, wEarR0, wEarR1, wEarR2, 8 * s, WillowCoat.Fur);

                // Upside-down face: muzzle near top, big amber eyes below looking down at George!
                c.FillEllipse(X(whx - 11), Y(why - 18), 16 * s, 11 * s, WillowCoat.Cream);
                c.FillEllipse(X(whx + 11), Y(why - 18), 16 * s, 11 * s, WillowCoat.Cream);
                FillTri(c, (X(whx - 7), Y(why - 9)), (X(whx + 7), Y(why - 9)), (X(whx), Y(why - 18)), Nose);

                for (var ei = 0; ei < 2; ei++)
                {
                    var ex = ei == 0 ? whx - 24.0 : whx + 24.0;
                    var ey = why + 8.0;
                    c.FillCircle(X(ex), Y(ey), 15.5 * s, Ink);
                    c.FillCircle(X(ex), Y(ey + 1.5), 12.6 * s, WillowCoat.Iris);
                    c.FillCircle(X(ex), Y(ey + 2.6), 7.8 * s, Pupil);
                    c.FillCircle(X(ex - 4.2), Y(ey - 3.6), 4.0 * s, PureWhite);
                }

                if (pop > 90.0 && wDrop > 0.85)
                {
                    var pulse = 0.65 + (0.35 * Math.Sin(t * 9.0));
                    Heart(c, X(236), Y(40), 10.5 * pulse * s, Blush);
                    Star(c, X(208), Y(22), 9.0 * pulse * s, FlameCore);
                }
            }
        }

        // ── Plugin & Actions sidebar icon: close-up portrait of George ──────────

        /// <summary>
        /// Draws George the Scottish Straight's face badge so he stays crisp and recognizable
        /// from 256x256 Marketplace cards all the way down to 16x16 / 32x32 in Logi Options+.
        /// </summary>
        public static void GeorgeBadge(Canvas c)
        {
            var s = Math.Min(c.Width, c.Height) / 256.0;
            Double U(Double v) => v * s;
            var o = U(6.5);

            c.Clear(new Rgba(0, 0, 0, 0));
            c.FillRoundRect(U(8), U(8), U(240), U(240), U(52), Theme.Background);
            c.StrokeRoundRect(U(13), U(13), U(230), U(230), U(47), U(7.5), Theme.NeedsYou);

            // Neat rounded Scottish Straight upright ears set wide on George's round plush head.
            var earL0 = (U(44), U(120));
            var earL1 = (U(55), U(52));
            var earL2 = (U(102), U(86));
            var earR0 = (U(154), U(86));
            var earR1 = (U(201), U(52));
            var earR2 = (U(212), U(120));
            var earRound = U(11);

            // Bold dark-espresso ink silhouette so 16x16 / 32x32 reads cleanly.
            FillRoundedTri(c, earL0, earL1, earL2, earRound + o, Ink);
            FillRoundedTri(c, earR0, earR1, earR2, earRound + o, Ink);
            c.FillEllipse(U(128), U(142), U(88) + o, U(70) + o, Ink);
            c.FillEllipse(U(128), U(158), U(98) + o, U(53) + o, Ink);

            // Plush champagne-buff coat & warm rose inner ears.
            FillRoundedTri(c, earL0, earL1, earL2, earRound, Fur);
            FillRoundedTri(c, earR0, earR1, earR2, earRound, Fur);
            FillTri(c, (U(56), U(110)), (U(63), U(67)), (U(93), U(89)), InnerEar);
            FillTri(c, (U(163), U(89)), (U(193), U(67)), (U(200), U(110)), InnerEar);
            c.Line(U(61), U(104), U(82), U(96), U(4.5), Cream.WithAlpha(0.75));
            c.Line(U(195), U(104), U(174), U(96), U(4.5), Cream.WithAlpha(0.75));

            c.FillEllipse(U(128), U(142), U(88), U(70), Fur);
            c.FillEllipse(U(128), U(158), U(98), U(53), Fur);

            // Subtle Scottish Straight forehead "M" shading.
            c.Line(U(128), U(84), U(128), U(106), U(6.5), Tabby.WithAlpha(0.75));
            c.Line(U(109), U(87), U(114), U(105), U(5.8), Tabby.WithAlpha(0.75));
            c.Line(U(147), U(87), U(142), U(105), U(5.8), Tabby.WithAlpha(0.75));

            // Plump ivory-cream peanut whisker pads + chin, soft cheek warmth, and curved white whiskers.
            c.FillEllipse(U(111), U(169), U(22), U(16), Cream);
            c.FillEllipse(U(145), U(169), U(22), U(16), Cream);
            c.FillEllipse(U(128), U(178), U(19), U(12), Cream);
            c.FillEllipse(U(56), U(164), U(14), U(9), Blush.WithAlpha(0.48));
            c.FillEllipse(U(200), U(164), U(14), U(9), Blush.WithAlpha(0.48));

            var wWhite = Whisker.WithAlpha(0.95);
            Span<(Double x, Double y)> leftPts = stackalloc (Double x, Double y)[5];
            Span<(Double x, Double y)> rightPts = stackalloc (Double x, Double y)[5];
            for (var wi = 0; wi < 2; wi++)
            {
                var wy0 = 164 + (wi * 10);
                var drop = 5 + (wi * 10);
                for (var k = 0; k <= 4; k++)
                {
                    leftPts[k] = Bez((U(92), U(wy0)), (U(58), U(wy0 - 1)), (U(26), U(wy0 + drop)), k / 4.0);
                    rightPts[k] = Bez((U(164), U(wy0)), (U(198), U(wy0 - 1)), (U(230), U(wy0 + drop)), k / 4.0);
                }

                c.Polyline(leftPts, U(3.4), wWhite);
                c.Polyline(rightPts, U(3.4), wWhite);
            }

            // Terracotta-rose nose & sweet kitty mouth.
            FillTri(c, (U(117), U(154)), (U(139), U(154)), (U(128), U(166)), Ink);
            FillTri(c, (U(119), U(155.5)), (U(137), U(155.5)), (U(128), U(164.5)), Nose);
            StrokeArc(c, U(120), U(169), U(8.5), U(6.5), U(4.0), Ink, 6);
            StrokeArc(c, U(136), U(169), U(8.5), U(6.5), U(4.0), Ink, 6);

            // Big round olive-gold Scottish Straight eyes!
            for (var ei = 0; ei < 2; ei++)
            {
                var ex = ei == 0 ? 86.0 : 170.0;
                var ey = 138.0;
                c.FillCircle(U(ex), U(ey), U(21.5), Ink);
                c.FillCircle(U(ex), U(ey), U(17.6), Iris);
                c.FillCircle(U(ex), U(ey), U(14.0), IrisGlow);
                c.FillCircle(U(ex), U(ey), U(10.2), Pupil);
                c.FillCircle(U(ex - 6.2), U(ey - 6.8), U(5.6), PureWhite);
                c.FillCircle(U(ex + 5.8), U(ey + 5.4), U(2.6), PureWhite.WithAlpha(0.9));
            }
        }
    }
}
