// Builds widescreen artwork from the player's own game files.
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

/// <summary>32-bit image with direct pixel access (0xAARRGGBB).</summary>
class Img
{
    public readonly int W, H;
    public readonly int[] P;
    public Img(int w, int h) { W = w; H = h; P = new int[w * h]; }

    public static Img From(Image src)
    {
        Img r = new Img(src.Width, src.Height);
        using (Bitmap b = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(b))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImage(src, new Rectangle(0, 0, b.Width, b.Height), 0, 0, b.Width, b.Height, GraphicsUnit.Pixel);
            }
            BitmapData d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(d.Scan0, r.P, 0, r.P.Length);
            b.UnlockBits(d);
        }
        return r;
    }

    public byte[] ToPng()
    {
        using (Bitmap b = new Bitmap(W, H, PixelFormat.Format32bppArgb))
        {
            BitmapData d = b.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(P, 0, d.Scan0, P.Length);
            b.UnlockBits(d);
            using (MemoryStream m = new MemoryStream()) { b.Save(m, ImageFormat.Png); return m.ToArray(); }
        }
    }

    public Img Crop(int x, int y, int w, int h)
    {
        Img r = new Img(w, h);
        for (int j = 0; j < h; j++) Array.Copy(P, (y + j) * W + x, r.P, j * w, w);
        return r;
    }

    public void Paste(Img s, int x, int y)
    {
        for (int j = 0; j < s.H; j++) Array.Copy(s.P, j * s.W, P, (y + j) * W + x, s.W);
    }

    public Img FlipX()
    {
        Img r = new Img(W, H);
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) r.P[y * W + x] = P[y * W + W - 1 - x];
        return r;
    }
}

static class Art
{
    /// <summary>JNG: JPEG colour plus JPEG or deflated alpha, in PNG-style chunks.</summary>
    public static Img DecodeJng(byte[] b)
    {
        if (b.Length < 8 || b[1] != 'J' || b[2] != 'N' || b[3] != 'G')
            using (Image i = Image.FromStream(new MemoryStream(b))) return Img.From(i);
        MemoryStream color = new MemoryStream(), alphaJ = new MemoryStream(), alphaZ = new MemoryStream();
        byte alphaBits = 8;
        int w = 0, h = 0;
        for (int p = 8; p + 12 <= b.Length; )
        {
            int n = Be(b, p);
            string t = System.Text.Encoding.ASCII.GetString(b, p + 4, 4);
            if (t == "JHDR") { w = Be(b, p + 8); h = Be(b, p + 12); alphaBits = b[p + 20]; }
            else if (t == "JDAT") color.Write(b, p + 8, n);
            else if (t == "JDAA") alphaJ.Write(b, p + 8, n);
            else if (t == "IDAT") alphaZ.Write(b, p + 8, n);
            p += 12 + n;
        }
        Img r;
        using (Image i = Image.FromStream(color)) r = Img.From(i);
        Img a = null;
        if (alphaJ.Length > 0) using (Image i = Image.FromStream(alphaJ)) a = Img.From(i);
        else if (alphaZ.Length > 0) using (Image i = Image.FromStream(GrayPng(w, h, alphaBits, alphaZ.ToArray()))) a = Img.From(i);
        for (int k = 0; k < r.P.Length; k++)
            r.P[k] = (r.P[k] & 0xffffff) | (a == null ? unchecked((int)0xff000000) : (a.P[k] & 0xff) << 24);
        return r;
    }

    static int Be(byte[] b, int p) { return b[p] << 24 | b[p + 1] << 16 | b[p + 2] << 8 | b[p + 3]; }

    static Stream GrayPng(int w, int h, byte bits, byte[] idat)
    {
        MemoryStream m = new MemoryStream();
        m.Write(new byte[] { 0x89, 0x50, 0x4e, 0x47, 13, 10, 26, 10 }, 0, 8);
        byte[] hd = new byte[13];
        for (int i = 0; i < 4; i++) { hd[i] = (byte)(w >> (24 - 8 * i)); hd[4 + i] = (byte)(h >> (24 - 8 * i)); }
        hd[8] = bits;
        Chunk(m, "IHDR", hd); Chunk(m, "IDAT", idat); Chunk(m, "IEND", new byte[0]);
        m.Position = 0;
        return m;
    }

    static void Chunk(Stream m, string t, byte[] d)
    {
        byte[] n = { (byte)(d.Length >> 24), (byte)(d.Length >> 16), (byte)(d.Length >> 8), (byte)d.Length };
        byte[] body = new byte[4 + d.Length];
        for (int i = 0; i < 4; i++) body[i] = (byte)t[i];
        d.CopyTo(body, 4);
        uint c = 0xffffffff;
        foreach (byte x in body) { c ^= x; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xedb88320 ^ (c >> 1) : c >> 1; }
        c = ~c;
        m.Write(n, 0, 4); m.Write(body, 0, body.Length);
        m.Write(new byte[] { (byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c }, 0, 4);
    }

    /// <summary>Uncompressed 32-bit or DXT3/DXT5 DDS, first mip only.</summary>
    public static Img DecodeDds(byte[] b)
    {
        int h = BitConverter.ToInt32(b, 12), w = BitConverter.ToInt32(b, 16);
        string cc = System.Text.Encoding.ASCII.GetString(b, 84, 4);
        Img r = new Img(w, h);
        if (cc != "DXT3" && cc != "DXT5" && cc != "DXT1")
        {
            if (BitConverter.ToInt32(b, 88) != 32) throw new NotSupportedException("DDS format");
            Buffer.BlockCopy(b, 128, r.P, 0, w * h * 4);
            return r;
        }
        int p = 128;
        int[] c = new int[4]; int[] a = new int[16];
        for (int by = 0; by < h; by += 4) for (int bx = 0; bx < w; bx += 4)
        {
            for (int i = 0; i < 16; i++) a[i] = 255;
            if (cc == "DXT3") for (int i = 0; i < 16; i++) a[i] = ((b[p + i / 2] >> (4 * (i & 1))) & 15) * 17;
            if (cc == "DXT5")
            {
                int a0 = b[p], a1 = b[p + 1]; ulong bits = 0;
                for (int i = 0; i < 6; i++) bits |= (ulong)b[p + 2 + i] << (8 * i);
                for (int i = 0; i < 16; i++)
                {
                    int k = (int)(bits >> (3 * i)) & 7;
                    a[i] = k == 0 ? a0 : k == 1 ? a1 : a0 > a1 ? ((8 - k) * a0 + (k - 1) * a1) / 7
                         : k == 6 ? 0 : k == 7 ? 255 : ((6 - k) * a0 + (k - 1) * a1) / 5;
                }
            }
            if (cc != "DXT1") p += 8;
            int c0 = b[p] | b[p + 1] << 8, c1 = b[p + 2] | b[p + 3] << 8;
            c[0] = Rgb565(c0); c[1] = Rgb565(c1);
            bool four = cc != "DXT1" || c0 > c1;
            c[2] = four ? Mix(c[0], c[1], 2, 1) : Mix(c[0], c[1], 1, 1);
            c[3] = four ? Mix(c[0], c[1], 1, 2) : 0;
            uint idx = BitConverter.ToUInt32(b, p + 4); p += 8;
            for (int i = 0; i < 16; i++)
            {
                int x = bx + (i & 3), y = by + i / 4, k = (int)(idx >> (2 * i)) & 3;
                if (x < w && y < h) r.P[y * w + x] = c[k] | (!four && k == 3 ? 0 : a[i]) << 24;
            }
        }
        return r;
    }
    static int Rgb565(int v)
    {
        int r = v >> 11 & 31, g = v >> 5 & 63, b = v & 31;
        return (r << 3 | r >> 2) << 16 | (g << 2 | g >> 4) << 8 | (b << 3 | b >> 2);
    }
    static int Mix(int a, int b, int m, int n)
    {
        int s = m + n;
        return ((a >> 16 & 255) * m + (b >> 16 & 255) * n) / s << 16 | ((a >> 8 & 255) * m + (b >> 8 & 255) * n) / s << 8
             | ((a & 255) * m + (b & 255) * n) / s;
    }

    // ------------------------------------------------------------- scaling

    /// <summary>Catmull-Rom resize with edge sharpening limited to the local
    /// source range, so edges get crisp without halos.</summary>
    public static Img Resize(Img s, int w, int h, float sharpen)
    {
        float[][] ch = new float[4][];
        for (int c = 0; c < 4; c++) ch[c] = new float[w * h];
        float sx = (float)s.W / w, sy = (float)s.H / h;
        Img r = new Img(w, h);
        System.Threading.Tasks.Parallel.For(0, h, delegate(int y)
        {
            float fy = (y + 0.5f) * sy - 0.5f; int iy = (int)Math.Floor(fy); float ty = fy - iy;
            float[] wy = Cubic(ty), v = new float[4], lo = new float[4], hi = new float[4], mean = new float[4];
            for (int x = 0; x < w; x++)
            {
                float fx = (x + 0.5f) * sx - 0.5f; int ix = (int)Math.Floor(fx); float tx = fx - ix;
                float[] wx = Cubic(tx);
                for (int c = 0; c < 4; c++) { v[c] = mean[c] = 0; lo[c] = 255; hi[c] = 0; }
                for (int j = 0; j < 4; j++) for (int i = 0; i < 4; i++)
                {
                    int px = s.P[Clamp(iy - 1 + j, s.H) * s.W + Clamp(ix - 1 + i, s.W)];
                    float k = wx[i] * wy[j];
                    for (int c = 0; c < 4; c++)
                    {
                        float q = px >> (8 * c) & 255;
                        v[c] += q * k; mean[c] += q / 16f;
                        if (i > 0 && i < 3 && j > 0 && j < 3) { if (q < lo[c]) lo[c] = q; if (q > hi[c]) hi[c] = q; }
                    }
                }
                int o = 0;
                for (int c = 0; c < 4; c++)
                {
                    float q = v[c] + (v[c] - mean[c]) * sharpen;
                    q = q < lo[c] ? lo[c] : q > hi[c] ? hi[c] : q;
                    o |= (int)(q + 0.5f) << (8 * c);
                }
                r.P[y * w + x] = o;
            }
        });
        return r;
    }
    static int Clamp(int v, int n) { return v < 0 ? 0 : v >= n ? n - 1 : v; }
    static float[] Cubic(float t)
    {
        float t2 = t * t, t3 = t2 * t;
        return new float[] { -0.5f * t3 + t2 - 0.5f * t, 1.5f * t3 - 2.5f * t2 + 1, -1.5f * t3 + 2 * t2 + 0.5f * t, 0.5f * t3 - 0.5f * t2 };
    }

    // ----------------------------------------------------------- extension

    static int Dist(int a, int b)
    {
        int r = (a >> 16 & 255) - (b >> 16 & 255), g = (a >> 8 & 255) - (b >> 8 & 255), l = (a & 255) - (b & 255);
        return r * r + g * g + l * l;
    }

    /// <summary>Image quilting: grows `side` columns of texture on both sides,
    /// using patches of `tex` joined along minimum-error cuts.</summary>
    public static Img GrowSides(Img src, Img tex, int side, int seed)
    {
        Img right = GrowRight(src, tex, side, seed);
        return GrowRight(right.FlipX(), tex, side, seed + 1).FlipX();
    }

    static Img GrowRight(Img src, Img tex, int side, int seed)
    {
        const int ov = 20, bw = 72;
        int bh = tex.H, ovY = bh * 2 / 5;
        Random rnd = new Random(seed);
        Img o = new Img(src.W + side, src.H);
        o.Paste(src, 0, 0);
        for (int y = 0; ; y += bh - ovY)
        {
            int h = Math.Min(bh, src.H - y);
            for (int x = src.W - ov; x < o.W - ov || x == src.W - ov; x += bw - ov)
            {
                int w = Math.Min(bw, o.W - x), best = 0; long bestE = long.MaxValue;
                for (int k = 0; k < 160; k++)
                {
                    int tx = rnd.Next(tex.W - bw); long e = 0;
                    for (int j = 0; j < h; j += 2)
                        for (int i = 0; i < w; i += 2)
                            if (i < ov || (y > 0 && j < ovY && x + i >= src.W)) e += Dist(o.P[(y + j) * o.W + x + i], tex.P[j * tex.W + tx + i]);
                    if (e < bestE) { bestE = e; best = tx; }
                }
                int[] cutX = CutVertical(o, tex, x, y, best, Math.Min(ov, w), h);
                int[] cutY = y > 0 ? CutHorizontal(o, tex, x, y, best, w, Math.Min(ovY, h)) : new int[w];
                for (int j = 0; j < h; j++) for (int i = cutX[j]; i < w; i++)
                    if (j >= cutY[i] || (y > 0 && x + i < src.W && false)) o.P[(y + j) * o.W + x + i] = tex.P[j * tex.W + best + i];
            }
            if (y + bh >= src.H) break;
        }
        return o;
    }

    static int[] CutVertical(Img o, Img t, int x, int y, int tx, int ov, int h)
    {
        long[,] c = new long[h, ov];
        for (int j = 0; j < h; j++) for (int i = 0; i < ov; i++)
        {
            long m = 0;
            if (j > 0) { m = c[j - 1, i]; if (i > 0) m = Math.Min(m, c[j - 1, i - 1]); if (i < ov - 1) m = Math.Min(m, c[j - 1, i + 1]); }
            c[j, i] = m + Dist(o.P[(y + j) * o.W + x + i], t.P[j * t.W + tx + i]);
        }
        return Trace(c, h, ov);
    }
    static int[] CutHorizontal(Img o, Img t, int x, int y, int tx, int w, int ov)
    {
        long[,] c = new long[w, ov];
        for (int i = 0; i < w; i++) for (int j = 0; j < ov; j++)
        {
            long m = 0;
            if (i > 0) { m = c[i - 1, j]; if (j > 0) m = Math.Min(m, c[i - 1, j - 1]); if (j < ov - 1) m = Math.Min(m, c[i - 1, j + 1]); }
            c[i, j] = m + Dist(o.P[(y + j) * o.W + x + i], t.P[j * t.W + tx + i]);
        }
        return Trace(c, w, ov);
    }
    static int[] Trace(long[,] c, int n, int ov)
    {
        int[] cut = new int[n]; int b = 0;
        for (int i = 1; i < ov; i++) if (c[n - 1, i] < c[n - 1, b]) b = i;
        for (int j = n - 1; j >= 0; j--)
        {
            cut[j] = b;
            if (j == 0) break;
            int k = b;
            if (b > 0 && c[j - 1, b - 1] < c[j - 1, k]) k = b - 1;
            if (b < ov - 1 && c[j - 1, b + 1] < c[j - 1, k]) k = b + 1;
            b = k;
        }
        return cut;
    }

    /// <summary>Content-aware widening (seam insertion).</summary>
    public static Img SeamWiden(Img s, int add)
    {
        while (add > 0)
        {
            int n = Math.Min(add, s.W / 6);
            s = InsertSeams(s, n);
            add -= n;
        }
        return s;
    }

    static Img InsertSeams(Img s, int n)
    {
        int w = s.W, h = s.H;
        int[][] px = new int[h][], pos = new int[h][];
        bool[,] dup = new bool[h, s.W];
        for (int y = 0; y < h; y++)
        {
            px[y] = new int[w]; pos[y] = new int[w];
            for (int x = 0; x < w; x++) { px[y][x] = s.P[y * w + x]; pos[y][x] = x; }
        }
        int[,] c = new int[h, w];
        for (int k = 0; k < n; k++, w--)
        {
            for (int y = 0; y < h; y++)
            {
                int[] r = px[y], u = px[y > 0 ? y - 1 : 0];
                for (int x = 0; x < w; x++)
                {
                    int e = (int)Math.Sqrt(Dist(r[x > 0 ? x - 1 : 0], r[x < w - 1 ? x + 1 : x])) + (int)Math.Sqrt(Dist(r[x], u[x]));
                    if (x < 3 || x >= w - 3) e += 1000;
                    int m = 0;
                    if (y > 0) { m = c[y - 1, x]; if (x > 0) m = Math.Min(m, c[y - 1, x - 1]); if (x < w - 1) m = Math.Min(m, c[y - 1, x + 1]); }
                    c[y, x] = e + m;
                }
            }
            int b = 0;
            for (int x = 1; x < w; x++) if (c[h - 1, x] < c[h - 1, b]) b = x;
            for (int y = h - 1; y >= 0; y--)
            {
                dup[y, pos[y][b]] = true;
                Array.Copy(px[y], b + 1, px[y], b, w - b - 1);
                Array.Copy(pos[y], b + 1, pos[y], b, w - b - 1);
                if (y == 0) break;
                int q = b;
                if (b > 0 && c[y - 1, b - 1] < c[y - 1, q]) q = b - 1;
                if (b < w - 1 && c[y - 1, b + 1] < c[y - 1, q]) q = b + 1;
                b = q;
            }
        }
        Img o = new Img(s.W + n, h);
        for (int y = 0; y < h; y++)
            for (int x = 0, d = y * o.W; x < s.W; x++)
            {
                int p = s.P[y * s.W + x];
                o.P[d++] = p;
                if (dup[y, x]) o.P[d++] = Mix(p, s.P[y * s.W + Math.Min(x + 1, s.W - 1)], 1, 1) | (p & unchecked((int)0xff000000));
            }
        return o;
    }

    /// <summary>Moves the frame outward and fills the gap from the few columns next to it.
    /// Rows near the top and bottom use a wider edge so rounded corners stay intact.</summary>
    public static Img GrowFrame(Img s, int side, int edge, int sample, int cornerTop, int cornerBottom)
    {
        Random rnd = new Random(7);
        Img o = new Img(s.W + 2 * side, s.H);
        o.Paste(s, side, 0);
        for (int y = 0; y < s.H; y++)
        {
            bool corner = y < cornerTop || y >= s.H - cornerBottom;
            int e = corner ? 46 : edge, n = corner ? 1 : sample;
            for (int x = 0; x < side + e; x++)
            {
                int yl = y, yr = y, l = x, r = x;
                if (x >= e)
                {
                    l = e + rnd.Next(n); r = e + rnd.Next(n);
                    if (n > 1) // break up streaks in noisy textures
                    {
                        yl = Math.Max(cornerTop, Math.Min(s.H - cornerBottom - 1, y + rnd.Next(-3, 4)));
                        yr = Math.Max(cornerTop, Math.Min(s.H - cornerBottom - 1, y + rnd.Next(-3, 4)));
                    }
                }
                o.P[y * o.W + x] = s.P[yl * s.W + l];
                o.P[y * o.W + o.W - 1 - x] = s.P[yr * s.W + s.W - 1 - r];
            }
        }
        return o;
    }

    /// <summary>Horizontal piecewise-linear stretch: from[i] maps to to[i].</summary>
    public static Img Stretch(Img s, float[] from, float[] to, int w)
    {
        Img o = new Img(w, s.H);
        for (int x = 0, k = 0; x < w; x++)
        {
            while (k < to.Length - 2 && x >= to[k + 1]) k++;
            float f = from[k] + (x - to[k]) * (from[k + 1] - from[k]) / (to[k + 1] - to[k]);
            int i = Clamp((int)f, s.W), j = Clamp(i + 1, s.W); int m = (int)((f - i) * 256);
            for (int y = 0; y < s.H; y++)
            {
                int a = s.P[y * s.W + i], b = s.P[y * s.W + j], r = 0;
                for (int c = 0; c < 32; c += 8) r |= (((a >> c & 255) * (256 - m) + (b >> c & 255) * m) >> 8) << c;
                o.P[y * w + x] = r;
            }
        }
        return o;
    }
}
