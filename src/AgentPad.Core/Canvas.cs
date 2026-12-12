namespace AgentPad.Core
{
    using System;
    using System.Buffers;
    using System.Collections.Generic;
    using System.IO;
    using System.IO.Compression;
    using System.Runtime.CompilerServices;
    using System.Runtime.InteropServices;
    using System.Threading;

    public readonly struct Rgba
    {
        public readonly Byte R, G, B, A;

        public Rgba(Byte r, Byte g, Byte b, Byte a = 255)
        {
            this.R = r;
            this.G = g;
            this.B = b;
            this.A = a;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Rgba Hex(String hex)
        {
            var span = hex.AsSpan();
            if (span.Length > 0 && span[0] == '#')
            {
                span = span.Slice(1);
            }

            if (span.Length == 6)
            {
                var r = (Nibble(span[0]) << 4) | Nibble(span[1]);
                var g = (Nibble(span[2]) << 4) | Nibble(span[3]);
                var b = (Nibble(span[4]) << 4) | Nibble(span[5]);
                if ((r | g | b) >= 0)
                {
                    return new Rgba((Byte)r, (Byte)g, (Byte)b);
                }
            }

            var v = UInt32.Parse(span, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
            return new Rgba((Byte)(v >> 16), (Byte)(v >> 8), (Byte)v);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Int32 Nibble(Char c) =>
            (UInt32)(c - '0') <= 9 ? c - '0' :
            (UInt32)(c - 'A') <= 5 ? c - 'A' + 10 :
            (UInt32)(c - 'a') <= 5 ? c - 'a' + 10 : -1;

        public Rgba WithAlpha(Double a) => new Rgba(this.R, this.G, this.B, (Byte)Math.Round(Math.Clamp(a, 0, 1) * 255));

        /// <summary>Mix toward another opaque color (t = 0 keeps this, 1 gives other).</summary>
        public Rgba Mix(Rgba o, Double t)
        {
            t = Math.Clamp(t, 0, 1);
            return new Rgba(
                (Byte)Math.Round(this.R + ((o.R - this.R) * t)),
                (Byte)Math.Round(this.G + ((o.G - this.G) * t)),
                (Byte)Math.Round(this.B + ((o.B - this.B) * t)),
                this.A);
        }
    }

    /// <summary>
    /// Anti-aliased signed-distance-field rasterizer backed by pooled byte buffers (zero LOH allocations)
    /// with both compressed PNG (<see cref="ToPng"/>) and single-allocation stored-ZLib PNG (<see cref="ToFastPng"/>).
    /// </summary>
    public sealed class Canvas : IDisposable
    {
        private static readonly Byte[] PngSig = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        private static readonly Byte[] IhdrType = { (Byte)'I', (Byte)'H', (Byte)'D', (Byte)'R' };
        private static readonly Byte[] IdatType = { (Byte)'I', (Byte)'D', (Byte)'A', (Byte)'T' };
        private static readonly Byte[] IendChunk =
        {
            0x00, 0x00, 0x00, 0x00,
            (Byte)'I', (Byte)'E', (Byte)'N', (Byte)'D',
            0xAE, 0x42, 0x60, 0x82,
        };

        [ThreadStatic]
        private static MemoryStream _tlsPngStream;

        [ThreadStatic]
        private static MemoryStream _tlsZlibStream;

        private Byte[] _px; // straight RGBA, 4 bytes/pixel (rented from ArrayPool<Byte>.Shared)
        private Boolean _hasInk;

        public Canvas(Int32 width, Int32 height)
        {
            this.Width = width;
            this.Height = height;
            this._px = ArrayPool<Byte>.Shared.Rent(width * height * 4);
        }

        public Int32 Width { get; }
        public Int32 Height { get; }

        /// <summary>True when at least one non-transparent pixel has been written since <see cref="Clear"/>.</summary>
        public Boolean HasInk => this._hasInk;

        /// <summary>Global multiplier applied to everything drawn (used to fade old results).</summary>
        public Double Opacity { get; set; } = 1;

        public void Dispose()
        {
            var buf = Interlocked.Exchange(ref this._px, null);
            if (buf != null)
            {
                ArrayPool<Byte>.Shared.Return(buf);
            }
        }

        public void Clear(Rgba c)
        {
            var len = this.Width * this.Height * 4;
            var packed = BitConverter.IsLittleEndian
                ? (UInt32)(c.R | (c.G << 8) | (c.B << 16) | (c.A << 24))
                : (UInt32)((c.R << 24) | (c.G << 16) | (c.B << 8) | c.A);
            MemoryMarshal.Cast<Byte, UInt32>(this._px.AsSpan(0, len)).Fill(packed);
            this._hasInk = c.A > 0;
        }

        // ── signed distance helpers (negative = inside) ─────────────────────────

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Double SdRoundRect(Double px, Double py, Double x, Double y, Double w, Double h, Double r)
        {
            var hw = w * 0.5;
            var hh = h * 0.5;
            var qx = Math.Abs(px - (x + hw)) - (hw - r);
            var qy = Math.Abs(py - (y + hh)) - (hh - r);
            if (qx <= 0 && qy <= 0)
            {
                return Math.Max(qx, qy) - r;
            }

            if (qx <= 0)
            {
                return qy - r;
            }

            if (qy <= 0)
            {
                return qx - r;
            }

            return Math.Sqrt((qx * qx) + (qy * qy)) - r;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Double SdSegmentSq(Double px, Double py, Double ax, Double ay, Double bx, Double by)
        {
            var pax = px - ax;
            var pay = py - ay;
            var bax = bx - ax;
            var bay = by - ay;
            var len2 = (bax * bax) + (bay * bay);
            var h = len2 <= 1e-9 ? 0 : Math.Clamp(((pax * bax) + (pay * bay)) / len2, 0, 1);
            var dx = pax - (bax * h);
            var dy = pay - (bay * h);
            return (dx * dx) + (dy * dy);
        }

        public static Double SdSegment(Double px, Double py, Double ax, Double ay, Double bx, Double by) =>
            Math.Sqrt(SdSegmentSq(px, py, ax, ay, bx, by));

        // ── shapes ──────────────────────────────────────────────────────────────

        public void FillRoundRect(Double x, Double y, Double w, Double h, Double r, Rgba c)
        {
            if (w <= 0 || h <= 0 || x + w < -1 || y + h < -1 || x > this.Width + 1 || y > this.Height + 1)
            {
                return;
            }

            var ca = this.EffectiveAlpha255(c);
            if (ca <= 0)
            {
                return;
            }

            r = Math.Clamp(r, 0, Math.Min(w, h) * 0.5);
            var ix0 = Math.Max(0, (Int32)Math.Floor(x - 1));
            var iy0 = Math.Max(0, (Int32)Math.Floor(y - 1));
            var ix1 = Math.Min(this.Width - 1, (Int32)Math.Ceiling(x + w + 1));
            var iy1 = Math.Min(this.Height - 1, (Int32)Math.Ceiling(y + h + 1));

            var solidY0 = (Int32)Math.Ceiling(y + r + 0.5);
            var solidY1 = (Int32)Math.Floor(y + h - r - 1.5);
            var solidX0 = Math.Max(ix0, (Int32)Math.Ceiling(x + 0.5));
            var solidX1 = Math.Min(ix1, (Int32)Math.Floor(x + w - 1.5));

            var cx = x + (w * 0.5);
            var cy = y + (h * 0.5);
            var hw = (w * 0.5) - r;
            var hh = (h * 0.5) - r;
            var pxBuf = this._px;
            var stride = this.Width;

            for (var py = iy0; py <= iy1; py++)
            {
                var fy = py + 0.5;
                var rowOff = py * stride;
                if (py >= solidY0 && py <= solidY1 && solidX0 <= solidX1)
                {
                    for (var px = ix0; px < solidX0; px++)
                    {
                        this.ShadeRoundRectPixel(pxBuf, (rowOff + px) * 4, px + 0.5, fy, cx, cy, hw, hh, r, c, ca);
                    }

                    this.BlendSpan(pxBuf, (rowOff + solidX0) * 4, (solidX1 - solidX0) + 1, c.R, c.G, c.B, ca);

                    for (var px = solidX1 + 1; px <= ix1; px++)
                    {
                        this.ShadeRoundRectPixel(pxBuf, (rowOff + px) * 4, px + 0.5, fy, cx, cy, hw, hh, r, c, ca);
                    }
                }
                else
                {
                    for (var px = ix0; px <= ix1; px++)
                    {
                        this.ShadeRoundRectPixel(pxBuf, (rowOff + px) * 4, px + 0.5, fy, cx, cy, hw, hh, r, c, ca);
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ShadeRoundRectPixel(
            Byte[] pxBuf,
            Int32 idx,
            Double px,
            Double py,
            Double cx,
            Double cy,
            Double hw,
            Double hh,
            Double r,
            Rgba c,
            Int32 ca)
        {
            var qx = Math.Abs(px - cx) - hw;
            var qy = Math.Abs(py - cy) - hh;
            Double d;
            if (qx <= 0 && qy <= 0)
            {
                d = Math.Max(qx, qy) - r;
            }
            else if (qx <= 0)
            {
                d = qy - r;
            }
            else if (qy <= 0)
            {
                d = qx - r;
            }
            else
            {
                d = Math.Sqrt((qx * qx) + (qy * qy)) - r;
            }

            if (d >= 0.5)
            {
                return;
            }

            var sa = d <= -0.5 ? ca : (Int32)(((0.5 - d) * ca) + 0.5);
            if (sa > 0)
            {
                this.BlendPixel(pxBuf, idx, c.R, c.G, c.B, sa);
            }
        }

        public void StrokeRoundRect(Double x, Double y, Double w, Double h, Double r, Double width, Rgba c)
        {
            if (width <= 0 || w <= 0 || h <= 0 || x + w + width < 0 || y + h + width < 0 || x - width > this.Width || y - width > this.Height)
            {
                return;
            }

            var ca = this.EffectiveAlpha255(c);
            if (ca <= 0)
            {
                return;
            }

            r = Math.Clamp(r, 0, Math.Min(w, h) * 0.5);
            var halfW = width * 0.5;
            var ix0 = Math.Max(0, (Int32)Math.Floor(x - width));
            var iy0 = Math.Max(0, (Int32)Math.Floor(y - width));
            var ix1 = Math.Min(this.Width - 1, (Int32)Math.Ceiling(x + w + width));
            var iy1 = Math.Min(this.Height - 1, (Int32)Math.Ceiling(y + h + width));

            // Skip the hollow interior rectangle where distance to the border exceeds halfW + 0.5.
            var holeX0 = (Int32)Math.Ceiling(x + r + halfW + 1);
            var holeX1 = (Int32)Math.Floor(x + w - r - halfW - 2);
            var holeY0 = (Int32)Math.Ceiling(y + r + halfW + 1);
            var holeY1 = (Int32)Math.Floor(y + h - r - halfW - 2);

            var cx = x + (w * 0.5);
            var cy = y + (h * 0.5);
            var hw = (w * 0.5) - r;
            var hh = (h * 0.5) - r;
            var pxBuf = this._px;
            var stride = this.Width;

            for (var py = iy0; py <= iy1; py++)
            {
                var fy = py + 0.5;
                var rowOff = py * stride;
                var skipHole = py >= holeY0 && py <= holeY1 && holeX0 <= holeX1;
                for (var px = ix0; px <= ix1; px++)
                {
                    if (skipHole && px == holeX0)
                    {
                        px = holeX1;
                        continue;
                    }

                    var qx = Math.Abs((px + 0.5) - cx) - hw;
                    var qy = Math.Abs(fy - cy) - hh;
                    Double sd;
                    if (qx <= 0 && qy <= 0)
                    {
                        sd = Math.Max(qx, qy) - r;
                    }
                    else if (qx <= 0)
                    {
                        sd = qy - r;
                    }
                    else if (qy <= 0)
                    {
                        sd = qx - r;
                    }
                    else
                    {
                        sd = Math.Sqrt((qx * qx) + (qy * qy)) - r;
                    }

                    var d = Math.Abs(sd) - halfW;
                    if (d >= 0.5)
                    {
                        continue;
                    }

                    var sa = d <= -0.5 ? ca : (Int32)(((0.5 - d) * ca) + 0.5);
                    if (sa > 0)
                    {
                        this.BlendPixel(pxBuf, (rowOff + px) * 4, c.R, c.G, c.B, sa);
                    }
                }
            }
        }

        public void FillCircle(Double cx, Double cy, Double r, Rgba c)
        {
            if (r <= 0 || cx + r < -1 || cy + r < -1 || cx - r > this.Width + 1 || cy - r > this.Height + 1)
            {
                return;
            }

            var ca = this.EffectiveAlpha255(c);
            if (ca <= 0)
            {
                return;
            }

            var ix0 = Math.Max(0, (Int32)Math.Floor(cx - r - 1));
            var iy0 = Math.Max(0, (Int32)Math.Floor(cy - r - 1));
            var ix1 = Math.Min(this.Width - 1, (Int32)Math.Ceiling(cx + r + 1));
            var iy1 = Math.Min(this.Height - 1, (Int32)Math.Ceiling(cy + r + 1));

            var rOuter = r + 0.5;
            var rOuter2 = rOuter * rOuter;
            var rInner = Math.Max(0, r - 0.5);
            var rInner2 = r > 0.5 ? rInner * rInner : -1.0;
            var pxBuf = this._px;
            var stride = this.Width;

            for (var py = iy0; py <= iy1; py++)
            {
                var dy = (py + 0.5) - cy;
                var dy2 = dy * dy;
                if (dy2 >= rOuter2)
                {
                    continue;
                }

                var maxDx = Math.Sqrt(rOuter2 - dy2);
                var rowX0 = Math.Max(ix0, (Int32)Math.Ceiling(cx - maxDx - 0.5));
                var rowX1 = Math.Min(ix1, (Int32)Math.Floor(cx + maxDx - 0.5));
                if (rowX0 > rowX1)
                {
                    continue;
                }

                var rowOff = py * stride;
                if (dy2 < rInner2)
                {
                    var innerDx = Math.Sqrt(rInner2 - dy2);
                    var solidX0 = Math.Max(rowX0, (Int32)Math.Ceiling(cx - innerDx - 0.5));
                    var solidX1 = Math.Min(rowX1, (Int32)Math.Floor(cx + innerDx - 0.5));
                    if (solidX0 <= solidX1)
                    {
                        for (var px = rowX0; px < solidX0; px++)
                        {
                            var dx = (px + 0.5) - cx;
                            var d = Math.Sqrt((dx * dx) + dy2) - r;
                            var sa = (Int32)(((0.5 - d) * ca) + 0.5);
                            if (sa > 0)
                            {
                                this.BlendPixel(pxBuf, (rowOff + px) * 4, c.R, c.G, c.B, sa);
                            }
                        }

                        this.BlendSpan(pxBuf, (rowOff + solidX0) * 4, (solidX1 - solidX0) + 1, c.R, c.G, c.B, ca);

                        for (var px = solidX1 + 1; px <= rowX1; px++)
                        {
                            var dx = (px + 0.5) - cx;
                            var d = Math.Sqrt((dx * dx) + dy2) - r;
                            var sa = (Int32)(((0.5 - d) * ca) + 0.5);
                            if (sa > 0)
                            {
                                this.BlendPixel(pxBuf, (rowOff + px) * 4, c.R, c.G, c.B, sa);
                            }
                        }

                        continue;
                    }
                }

                for (var px = rowX0; px <= rowX1; px++)
                {
                    var dx = (px + 0.5) - cx;
                    var d2 = (dx * dx) + dy2;
                    if (d2 >= rOuter2)
                    {
                        continue;
                    }

                    var sa = d2 <= rInner2 ? ca : (Int32)(((0.5 - (Math.Sqrt(d2) - r)) * ca) + 0.5);
                    if (sa > 0)
                    {
                        this.BlendPixel(pxBuf, (rowOff + px) * 4, c.R, c.G, c.B, sa);
                    }
                }
            }
        }

        public void StrokeCircle(Double cx, Double cy, Double r, Double width, Rgba c)
        {
            if (r <= 0 || width <= 0 || cx + r + width < 0 || cy + r + width < 0 || cx - r - width > this.Width || cy - r - width > this.Height)
            {
                return;
            }

            var ca = this.EffectiveAlpha255(c);
            if (ca <= 0)
            {
                return;
            }

            var halfW = width * 0.5;
            var ix0 = Math.Max(0, (Int32)Math.Floor(cx - r - width));
            var iy0 = Math.Max(0, (Int32)Math.Floor(cy - r - width));
            var ix1 = Math.Min(this.Width - 1, (Int32)Math.Ceiling(cx + r + width));
            var iy1 = Math.Min(this.Height - 1, (Int32)Math.Ceiling(cy + r + width));

            var rOuter = r + halfW + 0.5;
            var rOuter2 = rOuter * rOuter;
            var rInner = Math.Max(0, r - halfW - 0.5);
            var rInner2 = r > halfW + 0.5 ? rInner * rInner : -1.0;
            var pxBuf = this._px;
            var stride = this.Width;

            for (var py = iy0; py <= iy1; py++)
            {
                var dy = (py + 0.5) - cy;
                var dy2 = dy * dy;
                if (dy2 >= rOuter2)
                {
                    continue;
                }

                var maxDx = Math.Sqrt(rOuter2 - dy2);
                var rowX0 = Math.Max(ix0, (Int32)Math.Ceiling(cx - maxDx - 0.5));
                var rowX1 = Math.Min(ix1, (Int32)Math.Floor(cx + maxDx - 0.5));
                var holeX0 = 1;
                var holeX1 = 0;
                if (dy2 < rInner2)
                {
                    var innerDx = Math.Sqrt(rInner2 - dy2);
                    holeX0 = (Int32)Math.Ceiling(cx - innerDx - 0.5);
                    holeX1 = (Int32)Math.Floor(cx + innerDx - 0.5);
                }

                var skipHole = holeX0 <= holeX1;
                var rowOff = py * stride;
                for (var px = rowX0; px <= rowX1; px++)
                {
                    if (skipHole && px >= holeX0 && px <= holeX1)
                    {
                        px = holeX1;
                        continue;
                    }

                    var dx = (px + 0.5) - cx;
                    var d2 = (dx * dx) + dy2;
                    if (d2 >= rOuter2 || d2 <= rInner2)
                    {
                        continue;
                    }

                    var d = Math.Abs(Math.Sqrt(d2) - r) - halfW;
                    if (d >= 0.5)
                    {
                        continue;
                    }

                    var sa = d <= -0.5 ? ca : (Int32)(((0.5 - d) * ca) + 0.5);
                    if (sa > 0)
                    {
                        this.BlendPixel(pxBuf, (rowOff + px) * 4, c.R, c.G, c.B, sa);
                    }
                }
            }
        }

        public void FillEllipse(Double cx, Double cy, Double rx, Double ry, Rgba c)
        {
            if (rx <= 0 || ry <= 0 || cx + rx < -1 || cy + ry < -1 || cx - rx > this.Width + 1 || cy - ry > this.Height + 1)
            {
                return;
            }

            var ca = this.EffectiveAlpha255(c);
            if (ca <= 0)
            {
                return;
            }

            var ix0 = Math.Max(0, (Int32)Math.Floor(cx - rx - 1));
            var iy0 = Math.Max(0, (Int32)Math.Floor(cy - ry - 1));
            var ix1 = Math.Min(this.Width - 1, (Int32)Math.Ceiling(cx + rx + 1));
            var iy1 = Math.Min(this.Height - 1, (Int32)Math.Ceiling(cy + ry + 1));

            var invRx = 1.0 / rx;
            var invRy = 1.0 / ry;
            var minR = Math.Min(rx, ry);
            var outerN = 1.0 + (0.5 / minR);
            var outerN2 = outerN * outerN;
            var innerN = Math.Max(0, 1.0 - (0.5 / minR));
            var innerN2 = minR > 0.5 ? innerN * innerN : -1.0;
            var pxBuf = this._px;
            var stride = this.Width;

            for (var py = iy0; py <= iy1; py++)
            {
                var ny = ((py + 0.5) - cy) * invRy;
                var ny2 = ny * ny;
                if (ny2 >= outerN2)
                {
                    continue;
                }

                var maxDx = rx * Math.Sqrt(outerN2 - ny2);
                var rowX0 = Math.Max(ix0, (Int32)Math.Ceiling(cx - maxDx - 0.5));
                var rowX1 = Math.Min(ix1, (Int32)Math.Floor(cx + maxDx - 0.5));
                if (rowX0 > rowX1)
                {
                    continue;
                }

                var rowOff = py * stride;
                if (ny2 < innerN2)
                {
                    var innerDx = rx * Math.Sqrt(innerN2 - ny2);
                    var solidX0 = Math.Max(rowX0, (Int32)Math.Ceiling(cx - innerDx - 0.5));
                    var solidX1 = Math.Min(rowX1, (Int32)Math.Floor(cx + innerDx - 0.5));
                    if (solidX0 <= solidX1)
                    {
                        for (var px = rowX0; px < solidX0; px++)
                        {
                            var nx = ((px + 0.5) - cx) * invRx;
                            var d = (Math.Sqrt((nx * nx) + ny2) - 1.0) * minR;
                            var sa = (Int32)(((0.5 - d) * ca) + 0.5);
                            if (sa > 0)
                            {
                                this.BlendPixel(pxBuf, (rowOff + px) * 4, c.R, c.G, c.B, sa);
                            }
                        }

                        this.BlendSpan(pxBuf, (rowOff + solidX0) * 4, (solidX1 - solidX0) + 1, c.R, c.G, c.B, ca);

                        for (var px = solidX1 + 1; px <= rowX1; px++)
                        {
                            var nx = ((px + 0.5) - cx) * invRx;
                            var d = (Math.Sqrt((nx * nx) + ny2) - 1.0) * minR;
                            var sa = (Int32)(((0.5 - d) * ca) + 0.5);
                            if (sa > 0)
                            {
                                this.BlendPixel(pxBuf, (rowOff + px) * 4, c.R, c.G, c.B, sa);
                            }
                        }

                        continue;
                    }
                }

                for (var px = rowX0; px <= rowX1; px++)
                {
                    var nx = ((px + 0.5) - cx) * invRx;
                    var n2 = (nx * nx) + ny2;
                    if (n2 >= outerN2)
                    {
                        continue;
                    }

                    var sa = n2 <= innerN2 ? ca : (Int32)(((0.5 - ((Math.Sqrt(n2) - 1.0) * minR)) * ca) + 0.5);
                    if (sa > 0)
                    {
                        this.BlendPixel(pxBuf, (rowOff + px) * 4, c.R, c.G, c.B, sa);
                    }
                }
            }
        }

        private readonly record struct PolyEdge(Double Ax, Double Ay, Double Ex, Double Ey, Double InvLen2, Double MinX, Double MinY, Double MaxX, Double MaxY);

        /// <summary>Fills any simple polygon (convex or not).</summary>
        public void FillPolygon(IReadOnlyList<(Double x, Double y)> v, Rgba c)
        {
            if (v == null || v.Count < 3)
            {
                return;
            }

            if (v is List<(Double x, Double y)> list)
            {
                this.FillPolygon(CollectionsMarshal.AsSpan(list), c);
                return;
            }

            if (v is (Double x, Double y)[] arr)
            {
                this.FillPolygon(arr.AsSpan(), c);
                return;
            }

            var n = v.Count;
            if (n <= 64)
            {
                Span<(Double x, Double y)> buf = stackalloc (Double x, Double y)[n];
                for (var i = 0; i < n; i++)
                {
                    buf[i] = v[i];
                }

                this.FillPolygon(buf, c);
                return;
            }

            var rented = ArrayPool<(Double x, Double y)>.Shared.Rent(n);
            try
            {
                for (var i = 0; i < n; i++)
                {
                    rented[i] = v[i];
                }

                this.FillPolygon(rented.AsSpan(0, n), c);
            }
            finally
            {
                ArrayPool<(Double x, Double y)>.Shared.Return(rented);
            }
        }

        public void FillPolygon(ReadOnlySpan<(Double x, Double y)> v, Rgba c)
        {
            var n = v.Length;
            var ca = this.EffectiveAlpha255(c);
            if (n < 3 || ca <= 0)
            {
                return;
            }

            Double x0 = Double.MaxValue, y0 = Double.MaxValue, x1 = Double.MinValue, y1 = Double.MinValue;
            for (var i = 0; i < n; i++)
            {
                var pt = v[i];
                if (pt.x < x0) x0 = pt.x;
                if (pt.y < y0) y0 = pt.y;
                if (pt.x > x1) x1 = pt.x;
                if (pt.y > y1) y1 = pt.y;
            }

            if (x1 < -1 || y1 < -1 || x0 > this.Width + 1 || y0 > this.Height + 1)
            {
                return;
            }

            PolyEdge[] rentedEdges = null;
            Int32[] rentedIdx = null;
            Span<PolyEdge> edges = n <= 64
                ? stackalloc PolyEdge[n]
                : (rentedEdges = ArrayPool<PolyEdge>.Shared.Rent(n)).AsSpan(0, n);
            Span<Int32> crossEdges = n <= 64
                ? stackalloc Int32[n]
                : (rentedIdx = ArrayPool<Int32>.Shared.Rent(n * 2)).AsSpan(0, n);
            Span<Int32> bandEdges = n <= 64
                ? stackalloc Int32[n]
                : rentedIdx.AsSpan(n, n);

            try
            {
                for (Int32 i = 0, j = n - 1; i < n; j = i, i++)
                {
                    var ai = v[i];
                    var aj = v[j];
                    var ex = aj.x - ai.x;
                    var ey = aj.y - ai.y;
                    var len2 = (ex * ex) + (ey * ey);
                    edges[i] = new PolyEdge(
                        ai.x,
                        ai.y,
                        ex,
                        ey,
                        len2 <= 1e-9 ? 0.0 : 1.0 / len2,
                        Math.Min(ai.x, aj.x) - 0.55,
                        Math.Min(ai.y, aj.y) - 0.55,
                        Math.Max(ai.x, aj.x) + 0.55,
                        Math.Max(ai.y, aj.y) + 0.55);
                }

                var ix0 = Math.Max(0, (Int32)Math.Floor(x0 - 1));
                var iy0 = Math.Max(0, (Int32)Math.Floor(y0 - 1));
                var ix1 = Math.Min(this.Width - 1, (Int32)Math.Ceiling(x1 + 1));
                var iy1 = Math.Min(this.Height - 1, (Int32)Math.Ceiling(y1 + 1));
                var pxBuf = this._px;
                var stride = this.Width;

                for (var py = iy0; py <= iy1; py++)
                {
                    var fy = py + 0.5;
                    var crossCount = 0;
                    var bandCount = 0;
                    for (Int32 i = 0, j = n - 1; i < n; j = i, i++)
                    {
                        var yi = v[i].y;
                        var yj = v[j].y;
                        if ((fy >= yi && fy < yj) || (fy < yi && fy >= yj))
                        {
                            crossEdges[crossCount++] = i;
                        }

                        var e = edges[i];
                        if (fy >= e.MinY && fy <= e.MaxY)
                        {
                            bandEdges[bandCount++] = i;
                        }
                    }

                    if (crossCount == 0 && bandCount == 0)
                    {
                        continue;
                    }

                    var rowOff = py * stride;
                    for (var px = ix0; px <= ix1; px++)
                    {
                        var fx = px + 0.5;
                        var inside = false;
                        for (var k = 0; k < crossCount; k++)
                        {
                            var e = edges[crossEdges[k]];
                            var wx = fx - e.Ax;
                            var wy = fy - e.Ay;
                            if ((fy >= e.Ay) == ((e.Ex * wy) > (e.Ey * wx)))
                            {
                                inside = !inside;
                            }
                        }

                        var d2 = 1.0; // Only distances < 0.25 (d < 0.5) affect anti-aliased edge coverage.
                        for (var k = 0; k < bandCount; k++)
                        {
                            var e = edges[bandEdges[k]];
                            if (fx >= e.MinX && fx <= e.MaxX)
                            {
                                var wx = fx - e.Ax;
                                var wy = fy - e.Ay;
                                var h = e.InvLen2 == 0.0 ? 0.0 : Math.Clamp(((wx * e.Ex) + (wy * e.Ey)) * e.InvLen2, 0, 1);
                                var bx = wx - (e.Ex * h);
                                var by = wy - (e.Ey * h);
                                var segD2 = (bx * bx) + (by * by);
                                if (segD2 < d2)
                                {
                                    d2 = segD2;
                                }
                            }
                        }

                        if (!inside && d2 >= 0.25)
                        {
                            continue;
                        }

                        var sa = (inside && d2 >= 0.25)
                            ? ca
                            : (Int32)(((0.5 - ((inside ? -1.0 : 1.0) * Math.Sqrt(d2))) * ca) + 0.5);
                        if (sa > 0)
                        {
                            this.BlendPixel(pxBuf, (rowOff + px) * 4, c.R, c.G, c.B, sa);
                        }
                    }
                }
            }
            finally
            {
                if (rentedEdges != null)
                {
                    ArrayPool<PolyEdge>.Shared.Return(rentedEdges);
                }

                if (rentedIdx != null)
                {
                    ArrayPool<Int32>.Shared.Return(rentedIdx);
                }
            }
        }

        public static Double SdPolygon(Double px, Double py, IReadOnlyList<(Double x, Double y)> v)
        {
            var d = ((px - v[0].x) * (px - v[0].x)) + ((py - v[0].y) * (py - v[0].y));
            var sign = 1.0;
            for (Int32 i = 0, j = v.Count - 1; i < v.Count; j = i, i++)
            {
                var ex = v[j].x - v[i].x;
                var ey = v[j].y - v[i].y;
                var wx = px - v[i].x;
                var wy = py - v[i].y;
                var len2 = (ex * ex) + (ey * ey);
                var h = len2 <= 1e-9 ? 0 : Math.Clamp(((wx * ex) + (wy * ey)) / len2, 0, 1);
                var bx = wx - (ex * h);
                var by = wy - (ey * h);
                d = Math.Min(d, (bx * bx) + (by * by));
                var c1 = py >= v[i].y;
                var c2 = py < v[j].y;
                var c3 = (ex * wy) > (ey * wx);
                if ((c1 && c2 && c3) || (!c1 && !c2 && !c3))
                {
                    sign = -sign;
                }
            }

            return sign * Math.Sqrt(d);
        }

        public void Line(Double ax, Double ay, Double bx, Double by, Double width, Rgba c)
        {
            if (width <= 0 || Math.Max(ax, bx) + width < 0 || Math.Max(ay, by) + width < 0 || Math.Min(ax, bx) - width > this.Width || Math.Min(ay, by) - width > this.Height)
            {
                return;
            }

            var ca = this.EffectiveAlpha255(c);
            if (ca <= 0)
            {
                return;
            }

            var halfW = width * 0.5;
            var ix0 = Math.Max(0, (Int32)Math.Floor(Math.Min(ax, bx) - width));
            var iy0 = Math.Max(0, (Int32)Math.Floor(Math.Min(ay, by) - width));
            var ix1 = Math.Min(this.Width - 1, (Int32)Math.Ceiling(Math.Max(ax, bx) + width));
            var iy1 = Math.Min(this.Height - 1, (Int32)Math.Ceiling(Math.Max(ay, by) + width));

            var bax = bx - ax;
            var bay = by - ay;
            var len2 = (bax * bax) + (bay * bay);
            var invLen2 = len2 <= 1e-9 ? 0.0 : 1.0 / len2;
            var rOuter = halfW + 0.5;
            var rOuter2 = rOuter * rOuter;
            var rInner = Math.Max(0, halfW - 0.5);
            var rInner2 = halfW > 0.5 ? rInner * rInner : -1.0;
            var pxBuf = this._px;
            var stride = this.Width;

            for (var py = iy0; py <= iy1; py++)
            {
                var pay = (py + 0.5) - ay;
                var rowOff = py * stride;
                for (var px = ix0; px <= ix1; px++)
                {
                    var pax = (px + 0.5) - ax;
                    var h = invLen2 == 0.0 ? 0.0 : Math.Clamp(((pax * bax) + (pay * bay)) * invLen2, 0, 1);
                    var dx = pax - (bax * h);
                    var dy = pay - (bay * h);
                    var d2 = (dx * dx) + (dy * dy);
                    if (d2 >= rOuter2)
                    {
                        continue;
                    }

                    var sa = d2 <= rInner2 ? ca : (Int32)(((0.5 - (Math.Sqrt(d2) - halfW)) * ca) + 0.5);
                    if (sa > 0)
                    {
                        this.BlendPixel(pxBuf, (rowOff + px) * 4, c.R, c.G, c.B, sa);
                    }
                }
            }
        }

        public void Polyline(IReadOnlyList<(Double x, Double y)> pts, Double width, Rgba c)
        {
            if (pts == null || pts.Count < 2)
            {
                return;
            }

            if (pts is List<(Double x, Double y)> list)
            {
                this.Polyline(CollectionsMarshal.AsSpan(list), width, c);
                return;
            }

            if (pts is (Double x, Double y)[] arr)
            {
                this.Polyline(arr.AsSpan(), width, c);
                return;
            }

            var n = pts.Count;
            if (n <= 64)
            {
                Span<(Double x, Double y)> buf = stackalloc (Double x, Double y)[n];
                for (var i = 0; i < n; i++)
                {
                    buf[i] = pts[i];
                }

                this.Polyline(buf, width, c);
                return;
            }

            var rented = ArrayPool<(Double x, Double y)>.Shared.Rent(n);
            try
            {
                for (var i = 0; i < n; i++)
                {
                    rented[i] = pts[i];
                }

                this.Polyline(rented.AsSpan(0, n), width, c);
            }
            finally
            {
                ArrayPool<(Double x, Double y)>.Shared.Return(rented);
            }
        }

        public void Polyline(ReadOnlySpan<(Double x, Double y)> pts, Double width, Rgba c)
        {
            var n = pts.Length;
            var ca = this.EffectiveAlpha255(c);
            if (n < 2 || ca <= 0 || width <= 0)
            {
                return;
            }

            if (n == 2)
            {
                this.Line(pts[0].x, pts[0].y, pts[1].x, pts[1].y, width, c);
                return;
            }

            Double x0 = Double.MaxValue, y0 = Double.MaxValue, x1 = Double.MinValue, y1 = Double.MinValue;
            for (var i = 0; i < n; i++)
            {
                var p = pts[i];
                if (p.x < x0) x0 = p.x;
                if (p.y < y0) y0 = p.y;
                if (p.x > x1) x1 = p.x;
                if (p.y > y1) y1 = p.y;
            }

            if (x1 + width < 0 || y1 + width < 0 || x0 - width > this.Width || y0 - width > this.Height)
            {
                return;
            }

            PolyEdge[] rentedSegs = null;
            Int32[] rentedRow = null;
            Span<PolyEdge> segs = n <= 64
                ? stackalloc PolyEdge[n]
                : (rentedSegs = ArrayPool<PolyEdge>.Shared.Rent(n)).AsSpan(0, n);
            Span<Int32> rowSegs = n <= 64
                ? stackalloc Int32[n]
                : (rentedRow = ArrayPool<Int32>.Shared.Rent(n)).AsSpan(0, n);

            try
            {
                var halfW = width * 0.5;
                var pad = halfW + 0.55;
                for (var i = 1; i < n; i++)
                {
                    var a0 = pts[i - 1];
                    var a1 = pts[i];
                    var bax = a1.x - a0.x;
                    var bay = a1.y - a0.y;
                    var len2 = (bax * bax) + (bay * bay);
                    segs[i] = new PolyEdge(
                        a0.x,
                        a0.y,
                        bax,
                        bay,
                        len2 <= 1e-9 ? 0.0 : 1.0 / len2,
                        Math.Min(a0.x, a1.x) - pad,
                        Math.Min(a0.y, a1.y) - pad,
                        Math.Max(a0.x, a1.x) + pad,
                        Math.Max(a0.y, a1.y) + pad);
                }

                var ix0 = Math.Max(0, (Int32)Math.Floor(x0 - width));
                var iy0 = Math.Max(0, (Int32)Math.Floor(y0 - width));
                var ix1 = Math.Min(this.Width - 1, (Int32)Math.Ceiling(x1 + width));
                var iy1 = Math.Min(this.Height - 1, (Int32)Math.Ceiling(y1 + width));
                var rOuter = halfW + 0.5;
                var rOuter2 = rOuter * rOuter;
                var rInner = Math.Max(0, halfW - 0.5);
                var rInner2 = halfW > 0.5 ? rInner * rInner : -1.0;
                var pxBuf = this._px;
                var stride = this.Width;

                for (var py = iy0; py <= iy1; py++)
                {
                    var fy = py + 0.5;
                    var activeCount = 0;
                    var rowMinX = Double.MaxValue;
                    var rowMaxX = Double.MinValue;
                    for (var i = 1; i < n; i++)
                    {
                        var s = segs[i];
                        if (fy >= s.MinY && fy <= s.MaxY)
                        {
                            rowSegs[activeCount++] = i;
                            if (s.MinX < rowMinX) rowMinX = s.MinX;
                            if (s.MaxX > rowMaxX) rowMaxX = s.MaxX;
                        }
                    }

                    if (activeCount == 0)
                    {
                        continue;
                    }

                    var rx0 = Math.Max(ix0, (Int32)Math.Floor(rowMinX));
                    var rx1 = Math.Min(ix1, (Int32)Math.Ceiling(rowMaxX));
                    var rowOff = py * stride;
                    for (var px = rx0; px <= rx1; px++)
                    {
                        var fx = px + 0.5;
                        var minD2 = rOuter2;
                        for (var k = 0; k < activeCount; k++)
                        {
                            var s = segs[rowSegs[k]];
                            if (fx < s.MinX || fx > s.MaxX)
                            {
                                continue;
                            }

                            var pax = fx - s.Ax;
                            var pay = fy - s.Ay;
                            var h = s.InvLen2 == 0.0 ? 0.0 : Math.Clamp(((pax * s.Ex) + (pay * s.Ey)) * s.InvLen2, 0, 1);
                            var dx = pax - (s.Ex * h);
                            var dy = pay - (s.Ey * h);
                            var segD2 = (dx * dx) + (dy * dy);
                            if (segD2 < minD2)
                            {
                                minD2 = segD2;
                            }
                        }

                        if (minD2 >= rOuter2)
                        {
                            continue;
                        }

                        var sa = minD2 <= rInner2 ? ca : (Int32)(((0.5 - (Math.Sqrt(minD2) - halfW)) * ca) + 0.5);
                        if (sa > 0)
                        {
                            this.BlendPixel(pxBuf, (rowOff + px) * 4, c.R, c.G, c.B, sa);
                        }
                    }
                }
            }
            finally
            {
                if (rentedSegs != null)
                {
                    ArrayPool<PolyEdge>.Shared.Return(rentedSegs);
                }

                if (rentedRow != null)
                {
                    ArrayPool<Int32>.Shared.Return(rentedRow);
                }
            }
        }

        /// <summary>
        /// Stroke part of a rounded-rect outline: a "comet" whose head is at <paramref name="head"/>
        /// (0..1 around the perimeter, clockwise from top-left) with a tail fading over <paramref name="length"/>.
        /// </summary>
        public void Comet(Double x, Double y, Double w, Double h, Double r, Double width, Double head, Double length, Rgba c)
        {
            var ca = this.EffectiveAlpha255(c);
            if (ca <= 0 || width <= 0 || length <= 0)
            {
                return;
            }

            r = Math.Clamp(r, 0, Math.Min(w, h) * 0.5);
            var map = PerimeterPath.GetPixelMap(x, y, w, h, r, this.Width, this.Height);

            var halfW = width * 0.5;
            var invLength = 1.0 / length;
            var ix0 = Math.Max(0, (Int32)Math.Floor(x - width));
            var iy0 = Math.Max(0, (Int32)Math.Floor(y - width));
            var ix1 = Math.Min(this.Width - 1, (Int32)Math.Ceiling(x + w + width));
            var iy1 = Math.Min(this.Height - 1, (Int32)Math.Ceiling(y + h + width));

            var holeX0 = (Int32)Math.Ceiling(x + r + halfW + 1);
            var holeX1 = (Int32)Math.Floor(x + w - r - halfW - 2);
            var holeY0 = (Int32)Math.Ceiling(y + r + halfW + 1);
            var holeY1 = (Int32)Math.Floor(y + h - r - halfW - 2);

            var cx = x + (w * 0.5);
            var cy = y + (h * 0.5);
            var hw = (w * 0.5) - r;
            var hh = (h * 0.5) - r;
            var pxBuf = this._px;
            var stride = this.Width;

            for (var py = iy0; py <= iy1; py++)
            {
                var fy = py + 0.5;
                var rowOff = py * stride;
                var skipHole = py >= holeY0 && py <= holeY1 && holeX0 <= holeX1;
                for (var px = ix0; px <= ix1; px++)
                {
                    if (skipHole && px == holeX0)
                    {
                        px = holeX1;
                        continue;
                    }

                    var qx = Math.Abs((px + 0.5) - cx) - hw;
                    var qy = Math.Abs(fy - cy) - hh;
                    Double sd;
                    if (qx <= 0 && qy <= 0)
                    {
                        sd = Math.Max(qx, qy) - r;
                    }
                    else if (qx <= 0)
                    {
                        sd = qy - r;
                    }
                    else if (qy <= 0)
                    {
                        sd = qx - r;
                    }
                    else
                    {
                        sd = Math.Sqrt((qx * qx) + (qy * qy)) - r;
                    }

                    var d = Math.Abs(sd) - halfW;
                    if (d >= 0.5)
                    {
                        continue;
                    }

                    var t = map[rowOff + px];
                    var behind = head - t;
                    if (behind < 0)
                    {
                        behind += 1;
                    }

                    if (behind > length)
                    {
                        continue;
                    }

                    var fade = behind * invLength;
                    var df = d + (fade * fade * 1.6);
                    if (df >= 0.5)
                    {
                        continue;
                    }

                    var sa = df <= -0.5 ? ca : (Int32)(((0.5 - df) * ca) + 0.5);
                    if (sa > 0)
                    {
                        this.BlendPixel(pxBuf, (rowOff + px) * 4, c.R, c.G, c.B, sa);
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private Int32 EffectiveAlpha255(Rgba c) =>
            this.Opacity >= 0.999 ? c.A : (Int32)Math.Round(Math.Clamp((c.A / 255.0) * this.Opacity, 0, 1) * 255);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void BlendSpan(Byte[] px, Int32 startIdx, Int32 count, Byte sr, Byte sg, Byte sb, Int32 sa)
        {
            this._hasInk = true;
            if (sa >= 255)
            {
                var packed = BitConverter.IsLittleEndian
                    ? (UInt32)(sr | (sg << 8) | (sb << 16) | 0xFF000000u)
                    : (UInt32)((sr << 24) | (sg << 16) | (sb << 8) | 0xFFu);
                MemoryMarshal.Cast<Byte, UInt32>(px.AsSpan(startIdx, count * 4)).Fill(packed);
                return;
            }

            var inv = 255 - sa;
            var srBias = (sr * sa) + 128;
            var sgBias = (sg * sa) + 128;
            var sbBias = (sb * sa) + 128;
            var end = startIdx + (count * 4);
            for (var i = startIdx; i < end; i += 4)
            {
                var da = px[i + 3];
                if (da == 255)
                {
                    var rTmp = srBias + (px[i] * inv);
                    var gTmp = sgBias + (px[i + 1] * inv);
                    var bTmp = sbBias + (px[i + 2] * inv);
                    px[i] = (Byte)((rTmp + (rTmp >> 8)) >> 8);
                    px[i + 1] = (Byte)((gTmp + (gTmp >> 8)) >> 8);
                    px[i + 2] = (Byte)((bTmp + (bTmp >> 8)) >> 8);
                }
                else if (da == 0)
                {
                    px[i] = sr;
                    px[i + 1] = sg;
                    px[i + 2] = sb;
                    px[i + 3] = (Byte)sa;
                }
                else
                {
                    this.BlendPixel(px, i, sr, sg, sb, sa);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void BlendPixel(Byte[] px, Int32 i, Byte sr, Byte sg, Byte sb, Int32 sa)
        {
            this._hasInk = true;
            if (sa >= 255)
            {
                px[i] = sr;
                px[i + 1] = sg;
                px[i + 2] = sb;
                px[i + 3] = 255;
                return;
            }

            var da = px[i + 3];
            if (da == 255)
            {
                var inv = 255 - sa;
                var rTmp = (sr * sa) + (px[i] * inv) + 128;
                var gTmp = (sg * sa) + (px[i + 1] * inv) + 128;
                var bTmp = (sb * sa) + (px[i + 2] * inv) + 128;
                px[i] = (Byte)((rTmp + (rTmp >> 8)) >> 8);
                px[i + 1] = (Byte)((gTmp + (gTmp >> 8)) >> 8);
                px[i + 2] = (Byte)((bTmp + (bTmp >> 8)) >> 8);
                return;
            }

            if (da == 0)
            {
                px[i] = sr;
                px[i + 1] = sg;
                px[i + 2] = sb;
                px[i + 3] = (Byte)sa;
                return;
            }

            var wSrc = sa * 255;
            var wDst = da * (255 - sa);
            var outA255 = wSrc + wDst;
            var half = outA255 >> 1;
            px[i] = (Byte)(((sr * wSrc) + (px[i] * wDst) + half) / outA255);
            px[i + 1] = (Byte)(((sg * wSrc) + (px[i + 1] * wDst) + half) / outA255);
            px[i + 2] = (Byte)(((sb * wSrc) + (px[i + 2] * wDst) + half) / outA255);
            var aTmp = outA255 + 128;
            px[i + 3] = (Byte)((aTmp + (aTmp >> 8)) >> 8);
        }

        public Rgba GetPixel(Int32 x, Int32 y)
        {
            var i = ((y * this.Width) + x) * 4;
            return new Rgba(this._px[i], this._px[i + 1], this._px[i + 2], this._px[i + 3]);
        }

        // ── PNG ─────────────────────────────────────────────────────────────────

        /// <summary>
        /// Single-allocation RFC-2083 PNG encoder using uncompressed ZLib stored blocks.
        /// Ideal for live in-memory keypad frames where SkiaSharp decodes the PNG microseconds later:
        /// zero MemoryStream, zero ZLibStream native state, zero intermediate scanline buffer.
        /// </summary>
        public Byte[] ToFastPng()
        {
            var rowBytes = (this.Width * 4) + 1;
            var rawLen = this.Height * rowBytes;
            var blocks = Math.Max(1, (rawLen + 65534) / 65535);
            var zlibLen = 2 + (blocks * 5) + rawLen + 4;
            var totalLen = 8 + 25 + (12 + zlibLen) + 12;

            var png = new Byte[totalLen];
            Buffer.BlockCopy(PngSig, 0, png, 0, 8);

            // IHDR chunk at offset 8..33.
            WriteBE(png, 8, 13u);
            Buffer.BlockCopy(IhdrType, 0, png, 12, 4);
            WriteBE(png, 16, (UInt32)this.Width);
            WriteBE(png, 20, (UInt32)this.Height);
            png[24] = 8; // bit depth
            png[25] = 6; // RGBA
            WriteBE(png, 29, Crc32.Compute(png, 12, 17));

            // IDAT chunk header at offset 33.
            var idatPos = 33;
            WriteBE(png, idatPos, (UInt32)zlibLen);
            Buffer.BlockCopy(IdatType, 0, png, idatPos + 4, 4);
            var dst = idatPos + 8;

            // ZLib header (CMF=0x78, FLG=0x01: deflate, 32K window, check bits valid).
            png[dst++] = 0x78;
            png[dst++] = 0x01;

            UInt32 adlerA = 1;
            UInt32 adlerB = 0;
            var adlerChunk = 0;

            var blockRem = 0;
            var rawRem = rawLen;
            void StartNextBlock()
            {
                var bLen = Math.Min(65535, rawRem);
                var isFinal = bLen == rawRem;
                png[dst++] = isFinal ? (Byte)0x01 : (Byte)0x00;
                png[dst++] = (Byte)(bLen & 0xFF);
                png[dst++] = (Byte)((bLen >> 8) & 0xFF);
                var nLen = (~bLen) & 0xFFFF;
                png[dst++] = (Byte)(nLen & 0xFF);
                png[dst++] = (Byte)((nLen >> 8) & 0xFF);
                blockRem = bLen;
            }

            StartNextBlock();
            var px = this._px;
            var rowPixelBytes = this.Width * 4;
            for (var y = 0; y < this.Height; y++)
            {
                if (blockRem == 0)
                {
                    StartNextBlock();
                }

                // Filter byte 0 (None): adlerA += 0, adlerB += adlerA.
                png[dst++] = 0;
                adlerB += adlerA;
                if (++adlerChunk >= 5550)
                {
                    adlerA %= 65521u;
                    adlerB %= 65521u;
                    adlerChunk = 0;
                }

                blockRem--;
                rawRem--;

                var srcOff = y * rowPixelBytes;
                var remInRow = rowPixelBytes;
                while (remInRow > 0)
                {
                    if (blockRem == 0)
                    {
                        StartNextBlock();
                    }

                    var take = Math.Min(remInRow, blockRem);
                    Buffer.BlockCopy(px, srcOff, png, dst, take);
                    for (var k = 0; k < take; k++)
                    {
                        adlerA += px[srcOff + k];
                        adlerB += adlerA;
                        if (++adlerChunk >= 5550)
                        {
                            adlerA %= 65521u;
                            adlerB %= 65521u;
                            adlerChunk = 0;
                        }
                    }

                    srcOff += take;
                    dst += take;
                    remInRow -= take;
                    blockRem -= take;
                    rawRem -= take;
                }
            }

            adlerA %= 65521u;
            adlerB %= 65521u;
            WriteBE(png, dst, (adlerB << 16) | adlerA);
            dst += 4;

            // IDAT CRC32 covers [type(4) + zlibData(zlibLen)].
            WriteBE(png, dst, Crc32.Compute(png, idatPos + 4, 4 + zlibLen));
            dst += 4;

            // IEND chunk.
            Buffer.BlockCopy(IendChunk, 0, png, dst, 12);
            return png;
        }

        /// <summary>Compressed PNG encoder (used when writing PNG files to disk for icons/docs).</summary>
        public Byte[] ToPng()
        {
            var rowPixelBytes = this.Width * 4;
            var rawLen = this.Height * (rowPixelBytes + 1);
            var raw = ArrayPool<Byte>.Shared.Rent(rawLen);
            try
            {
                var o = 0;
                for (var y = 0; y < this.Height; y++)
                {
                    raw[o++] = 0;
                    Buffer.BlockCopy(this._px, y * rowPixelBytes, raw, o, rowPixelBytes);
                    o += rowPixelBytes;
                }

                var ms = _tlsPngStream ??= new MemoryStream(8192);
                ms.SetLength(0);
                ms.Write(PngSig, 0, 8);

                Span<Byte> ihdr = stackalloc Byte[13];
                WriteBE(ihdr, (UInt32)this.Width);
                WriteBE(ihdr.Slice(4), (UInt32)this.Height);
                ihdr[8] = 8;
                ihdr[9] = 6;
                WriteChunkSpan(ms, IhdrType, ihdr);

                var z = _tlsZlibStream ??= new MemoryStream(8192);
                z.SetLength(0);
                using (var zs = new ZLibStream(z, CompressionLevel.Fastest, leaveOpen: true))
                {
                    zs.Write(raw, 0, rawLen);
                }

                var zBuf = z.GetBuffer();
                WriteChunk(ms, IdatType, zBuf, 0, (Int32)z.Length);

                ms.Write(IendChunk, 0, 12);
                return ms.ToArray();
            }
            finally
            {
                ArrayPool<Byte>.Shared.Return(raw);
            }
        }

        private static void WriteChunkSpan(Stream s, Byte[] typeBytes, ReadOnlySpan<Byte> data)
        {
            Span<Byte> tmp = stackalloc Byte[4];
            WriteBE(tmp, (UInt32)data.Length);
            s.Write(tmp);
            s.Write(typeBytes, 0, 4);
            s.Write(data);
            WriteBE(tmp, Crc32.Compute(typeBytes, data));
            s.Write(tmp);
        }

        private static void WriteChunk(Stream s, Byte[] typeBytes, Byte[] data, Int32 offset, Int32 count)
        {
            Span<Byte> tmp = stackalloc Byte[4];
            WriteBE(tmp, (UInt32)count);
            s.Write(tmp);
            s.Write(typeBytes, 0, 4);
            s.Write(data, offset, count);
            WriteBE(tmp, Crc32.Compute(typeBytes, data, offset, count));
            s.Write(tmp);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteBE(Byte[] b, Int32 o, UInt32 v)
        {
            b[o] = (Byte)(v >> 24);
            b[o + 1] = (Byte)(v >> 16);
            b[o + 2] = (Byte)(v >> 8);
            b[o + 3] = (Byte)v;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteBE(Span<Byte> b, UInt32 v)
        {
            b[0] = (Byte)(v >> 24);
            b[1] = (Byte)(v >> 16);
            b[2] = (Byte)(v >> 8);
            b[3] = (Byte)v;
        }

        private static class Crc32
        {
            private static readonly UInt32[] Table = Build();

            private static UInt32[] Build()
            {
                var t = new UInt32[256];
                for (UInt32 n = 0; n < 256; n++)
                {
                    var c = n;
                    for (var k = 0; k < 8; k++)
                    {
                        c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                    }

                    t[n] = c;
                }

                return t;
            }

            public static UInt32 Compute(Byte[] buf, Int32 offset, Int32 count)
            {
                var c = 0xFFFFFFFFu;
                var end = offset + count;
                var table = Table;
                for (var i = offset; i < end; i++)
                {
                    c = table[(c ^ buf[i]) & 0xFF] ^ (c >> 8);
                }

                return c ^ 0xFFFFFFFFu;
            }

            public static UInt32 Compute(Byte[] a, ReadOnlySpan<Byte> b)
            {
                var c = 0xFFFFFFFFu;
                var table = Table;
                for (var i = 0; i < a.Length; i++)
                {
                    c = table[(c ^ a[i]) & 0xFF] ^ (c >> 8);
                }

                for (var i = 0; i < b.Length; i++)
                {
                    c = table[(c ^ b[i]) & 0xFF] ^ (c >> 8);
                }

                return c ^ 0xFFFFFFFFu;
            }

            public static UInt32 Compute(Byte[] a, Byte[] b, Int32 bOffset, Int32 bCount)
            {
                var c = 0xFFFFFFFFu;
                var table = Table;
                for (var i = 0; i < a.Length; i++)
                {
                    c = table[(c ^ a[i]) & 0xFF] ^ (c >> 8);
                }

                var end = bOffset + bCount;
                for (var i = bOffset; i < end; i++)
                {
                    c = table[(c ^ b[i]) & 0xFF] ^ (c >> 8);
                }

                return c ^ 0xFFFFFFFFu;
            }
        }
    }

    /// <summary>Samples a rounded-rect outline so a pixel can be mapped to its position (0..1) along it. Cached per geometry.</summary>
    internal sealed class PerimeterPath
    {
        private sealed record FastMapSlot((Double, Double, Double, Double, Double) Key, Int32 W, Int32 H, Single[] Map);

        private static readonly Dictionary<(Double, Double, Double, Double, Double), PerimeterPath> Cache = new();
        private static readonly Object Gate = new();
        private static volatile FastMapSlot _lastMap;

        private readonly (Double x, Double y, Double t)[] _pts;

        private PerimeterPath((Double, Double, Double)[] pts) => this._pts = pts;

        public static Single[] GetPixelMap(Double x, Double y, Double w, Double h, Double r, Int32 width, Int32 height)
        {
            var key = (Math.Round(x, 3), Math.Round(y, 3), Math.Round(w, 3), Math.Round(h, 3), Math.Round(r, 3));
            var last = _lastMap;
            if (last != null && last.W == width && last.H == height && last.Key.Equals(key))
            {
                return last.Map;
            }

            var path = Get(x, y, w, h, r, key);
            var map = path.PixelMap(width, height);
            _lastMap = new FastMapSlot(key, width, height, map);
            return map;
        }

        public static PerimeterPath Get(Double x, Double y, Double w, Double h, Double r) =>
            Get(x, y, w, h, r, (Math.Round(x, 3), Math.Round(y, 3), Math.Round(w, 3), Math.Round(h, 3), Math.Round(r, 3)));

        private static PerimeterPath Get(Double x, Double y, Double w, Double h, Double r, (Double, Double, Double, Double, Double) key)
        {
            lock (Gate)
            {
                if (!Cache.TryGetValue(key, out var p))
                {
                    if (Cache.Count > 32)
                    {
                        Cache.Clear();
                    }

                    p = Build(x, y, w, h, r);
                    Cache[key] = p;
                }

                return p;
            }
        }

        private static PerimeterPath Build(Double x, Double y, Double w, Double h, Double r)
        {
            var raw = new List<(Double x, Double y)>();
            void Edge(Double ax, Double ay, Double bx, Double by)
            {
                var n = Math.Max(2, (Int32)(Math.Sqrt(((bx - ax) * (bx - ax)) + ((by - ay) * (by - ay))) / 2));
                for (var i = 0; i < n; i++)
                {
                    raw.Add((ax + ((bx - ax) * i / n), ay + ((by - ay) * i / n)));
                }
            }

            void Arc(Double cx, Double cy, Double a0)
            {
                for (var i = 0; i < 8; i++)
                {
                    var a = a0 + (Math.PI / 2 * i / 8);
                    raw.Add((cx + (r * Math.Cos(a)), cy + (r * Math.Sin(a))));
                }
            }

            Edge(x + r, y, x + w - r, y);
            Arc(x + w - r, y + r, -Math.PI / 2);
            Edge(x + w, y + r, x + w, y + h - r);
            Arc(x + w - r, y + h - r, 0);
            Edge(x + w - r, y + h, x + r, y + h);
            Arc(x + r, y + h - r, Math.PI / 2);
            Edge(x, y + h - r, x, y + r);
            Arc(x + r, y + r, Math.PI);

            var cum = new Double[raw.Count + 1];
            for (var i = 1; i <= raw.Count; i++)
            {
                var a = raw[i - 1];
                var b = raw[i % raw.Count];
                cum[i] = cum[i - 1] + Math.Sqrt(((b.x - a.x) * (b.x - a.x)) + ((b.y - a.y) * (b.y - a.y)));
            }

            var total = cum[raw.Count];
            var pts = new (Double, Double, Double)[raw.Count];
            for (var i = 0; i < raw.Count; i++)
            {
                pts[i] = (raw[i].x, raw[i].y, cum[i] / total);
            }

            return new PerimeterPath(pts);
        }

        private readonly Dictionary<(Int32, Int32), Single[]> _maps = new();

        /// <summary>Position along the outline for every pixel centre (computed once per canvas size, bounded).</summary>
        public Single[] PixelMap(Int32 width, Int32 height)
        {
            lock (this._maps)
            {
                if (this._maps.TryGetValue((width, height), out var m))
                {
                    return m;
                }

                if (this._maps.Count > 8)
                {
                    this._maps.Clear();
                }

                m = new Single[width * height];
                for (var y = 0; y < height; y++)
                {
                    for (var x = 0; x < width; x++)
                    {
                        m[(y * width) + x] = (Single)this.ParamAt(x + 0.5, y + 0.5);
                    }
                }

                this._maps[(width, height)] = m;
                return m;
            }
        }

        public Double ParamAt(Double px, Double py)
        {
            var best = 0.0;
            var bestD = Double.MaxValue;
            foreach (var (x, y, t) in this._pts)
            {
                var d = ((px - x) * (px - x)) + ((py - y) * (py - y));
                if (d < bestD)
                {
                    bestD = d;
                    best = t;
                }
            }

            return best;
        }
    }
}
