// Cleans JPEG noise from the game's pictures and enlarges them 2x along their edges.
// Works only with what is in the picture, so the drawing style stays the same.
// SPDX-License-Identifier: MIT
using System;

static class Enhance
{
    /// <summary>Returns the picture at twice the size.</summary>
    public static Img Run(Img s)
    {
        int w = s.W, h = s.H, n = w * h;
        float[][] c = { new float[n], new float[n], new float[n] };
        float[] a = new float[n];
        bool opaque = true;
        for (int i = 0; i < n; i++)
        {
            int p = s.P[i];
            c[0][i] = p >> 16 & 255; c[1][i] = p >> 8 & 255; c[2][i] = p & 255; a[i] = p >> 24 & 255;
            if (a[i] < 255) opaque = false;
        }
        bool[] live = opaque ? null : Bleed(c, a, w, h);
        Clean(c, live, w, h);
        bool[] live2 = null;
        if (live != null)
        {
            live2 = new bool[4 * n];
            for (int i = 0; i < 4 * n; i++) live2[i] = live[i / (2 * w) / 2 * w + i % (2 * w) / 2];
        }
        float[][] o = Enlarge(c, live2, w, h);
        float[] oa = opaque ? null : Enlarge(new float[][] { a }, live2, w, h)[0];
        Img r = new Img(2 * w, 2 * h);
        for (int i = 0; i < r.P.Length; i++)
            r.P[i] = (oa == null ? 255 : Byte(oa[i])) << 24 | Byte(o[0][i]) << 16 | Byte(o[1][i]) << 8 | Byte(o[2][i]);
        return r;
    }

    static int Byte(float v) { return v <= 0 ? 0 : v >= 255 ? 255 : (int)(v + 0.5f); }

    /// <summary>Gives hidden pixels near the outline the colour of visible ones.
    /// Returns which pixels matter at all.</summary>
    static bool[] Bleed(float[][] c, float[] a, int w, int h)
    {
        bool[] ok = new bool[w * h];
        for (int i = 0; i < ok.Length; i++) ok[i] = a[i] > 24;
        for (int pass = 0; pass < 6; pass++)
        {
            bool[] next = (bool[])ok.Clone();
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (ok[i]) continue;
                float r = 0, g = 0, b = 0; int k = 0;
                for (int v = Math.Max(0, y - 1); v <= Math.Min(h - 1, y + 1); v++)
                    for (int u = Math.Max(0, x - 1); u <= Math.Min(w - 1, x + 1); u++)
                    {
                        int j = v * w + u;
                        if (ok[j]) { r += c[0][j]; g += c[1][j]; b += c[2][j]; k++; }
                    }
                if (k == 0) continue;
                c[0][i] = r / k; c[1][i] = g / k; c[2][i] = b / k;
                next[i] = true;
            }
            ok = next;
        }
        for (int i = 0; i < ok.Length; i++) ok[i] |= a[i] > 0;
        return ok;
    }

    // How strong the brightness noise filter is, how much texture is kept at least, and how
    // closely the enlarged picture has to match the original when seen at its old size.
    const float LumaNoise = 2.5f, Keep = .45f, Match = .9f;

    static float[] Falloff(float sigma)
    {
        float[] t = new float[1024]; // differences in quarter steps
        for (int i = 0; i < t.Length; i++) { float d = i / 4f; t[i] = (float)Math.Exp(-d * d / (2 * sigma * sigma)); }
        return t;
    }
    static readonly float[] LumaFall = Falloff(LumaNoise), ChromaFall = Falloff(14);

    /// <summary>Bilateral filter guided by brightness. Colour is smoothed more, because JPEG
    /// stores it at half size. Busy texture such as grass and sand keeps its detail.</summary>
    static void Clean(float[][] c, bool[] live, int w, int h)
    {
        int n = w * h;
        float[] y = new float[n], cr = new float[n], cb = new float[n];
        for (int i = 0; i < n; i++)
        {
            y[i] = .299f * c[0][i] + .587f * c[1][i] + .114f * c[2][i];
            cr[i] = c[0][i] - y[i]; cb[i] = c[2][i] - y[i];
        }
        float[] g = Blur(y, w, h, .7f), fy = (float[])y.Clone(), fr = (float[])cr.Clone(), fb = (float[])cb.Clone(), res = new float[n];
        float[] sy = new float[49], sc = new float[49];
        for (int k = 0; k < 49; k++)
        {
            int dx = k % 7 - 3, dy = k / 7 - 3, r2 = dx * dx + dy * dy;
            sy[k] = (float)Math.Exp(-r2 / 3f); sc[k] = (float)Math.Exp(-r2 / 8f);
        }
        for (int v = 0; v < h; v++) for (int u = 0; u < w; u++)
        {
            int i = v * w + u;
            if (live != null && !live[i]) continue;
            float ty = 0, ny = 0, tr = 0, tb = 0, nc = 0, gi = g[i];
            for (int k = 0; k < 49; k++)
            {
                int x = u + k % 7 - 3, z = v + k / 7 - 3;
                if (x < 0 || z < 0 || x >= w || z >= h) continue;
                int j = z * w + x;
                if (live != null && !live[j]) continue;
                int d = (int)(Math.Abs(g[j] - gi) * 4);
                float wy = sy[k] * LumaFall[d], wc = sc[k] * ChromaFall[d];
                ty += y[j] * wy; ny += wy;
                tr += cr[j] * wc; tb += cb[j] * wc; nc += wc;
            }
            fy[i] = ty / ny; fr[i] = tr / nc; fb[i] = tb / nc;
            res[i] = Math.Abs(y[i] - fy[i]);
        }
        float[] act = Blur(res, w, h, 2.5f);
        for (int i = 0; i < n; i++)
        {
            float keep = Math.Max(Keep, Math.Min(.9f, (act[i] - 1.2f) / 3 + Keep));
            float l = fy[i] + (y[i] - fy[i]) * keep;
            c[0][i] = l + fr[i]; c[2][i] = l + fb[i];
            c[1][i] = l - (.299f * fr[i] + .114f * fb[i]) / .587f;
        }
    }

    static float[] Blur(float[] s, int w, int h, float sigma)
    {
        int r = (int)(sigma * 3 + .5f);
        float[] k = new float[2 * r + 1], t = new float[s.Length], o = new float[s.Length];
        float sum = 0;
        for (int i = -r; i <= r; i++) sum += k[i + r] = (float)Math.Exp(-i * i / (2 * sigma * sigma));
        for (int i = 0; i < k.Length; i++) k[i] /= sum;
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            float v = 0;
            for (int i = -r; i <= r; i++) v += k[i + r] * s[y * w + (x + i < 0 ? 0 : x + i >= w ? w - 1 : x + i)];
            t[y * w + x] = v;
        }
        for (int i = -r; i <= r; i++)
        {
            float q = k[i + r];
            for (int y = 0; y < h; y++)
            {
                int from = (y + i < 0 ? 0 : y + i >= h ? h - 1 : y + i) * w, to = y * w;
                for (int x = 0; x < w; x++) o[to + x] += q * t[from + x];
            }
        }
        return o;
    }

    static float[] Double(float[] s, int w, int h)
    {
        // Catmull-Rom at a quarter pixel to either side
        float[] k = { -.0703125f, .8671875f, .2265625f, -.0234375f };
        float[] t = new float[2 * w * h], o = new float[4 * w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            int b = y * w;
            float p0 = s[b + Math.Max(0, x - 2)], p1 = s[b + Math.Max(0, x - 1)], p2 = s[b + x],
                  p3 = s[b + Math.Min(w - 1, x + 1)], p4 = s[b + Math.Min(w - 1, x + 2)];
            t[2 * (b + x)] = k[0] * p3 + k[1] * p2 + k[2] * p1 + k[3] * p0;
            t[2 * (b + x) + 1] = k[0] * p1 + k[1] * p2 + k[2] * p3 + k[3] * p4;
        }
        int W = 2 * w;
        for (int y = 0; y < h; y++)
        {
            int a = Math.Max(0, y - 2) * W, b = Math.Max(0, y - 1) * W, c = y * W, d = Math.Min(h - 1, y + 1) * W, e = Math.Min(h - 1, y + 2) * W;
            for (int x = 0; x < W; x++)
            {
                o[2 * c + x] = k[0] * t[d + x] + k[1] * t[c + x] + k[2] * t[b + x] + k[3] * t[a + x];
                o[2 * c + W + x] = k[0] * t[b + x] + k[1] * t[c + x] + k[2] * t[d + x] + k[3] * t[e + x];
            }
        }
        return o;
    }

    /// <summary>2x cubic, then smoothing along the edge direction, then sharpening
    /// that never leaves the range of the neighbouring pixels (no halos).</summary>
    static float[][] Enlarge(float[][] src, bool[] live, int w, int h)
    {
        int W = 2 * w, H = 2 * h, n = W * H, m = src.Length;
        float[][] up = new float[m][], sm = new float[m][], o = new float[m][];
        for (int c = 0; c < m; c++) up[c] = Double(src[c], w, h);
        float[] y = up[0];
        if (m == 3)
        {
            y = new float[n];
            for (int i = 0; i < n; i++) y[i] = (up[0][i] + up[1][i] + up[2][i]) / 3;
        }
        float[] xx = new float[n], xy = new float[n], yy = new float[n];
        for (int v = 1; v < H - 1; v++) for (int u = 1; u < W - 1; u++)
        {
            int i = v * W + u;
            float gx = (y[i - W + 1] + 2 * y[i + 1] + y[i + W + 1] - y[i - W - 1] - 2 * y[i - 1] - y[i + W - 1]) / 8;
            float gy = (y[i + W - 1] + 2 * y[i + W] + y[i + W + 1] - y[i - W - 1] - 2 * y[i - W] - y[i - W + 1]) / 8;
            xx[i] = gx * gx; xy[i] = gx * gy; yy[i] = gy * gy;
        }
        xx = Blur(xx, W, H, 1.6f); xy = Blur(xy, W, H, 1.6f); yy = Blur(yy, W, H, 1.6f);
        for (int c = 0; c < m; c++) sm[c] = (float[])up[c].Clone();
        float[] at = { -2, -1, 1, 2 }, wt = { .45f, .8f, .8f, .45f };
        for (int v = 0; v < H; v++) for (int u = 0; u < W; u++)
        {
            int i = v * W + u;
            if (live != null && !live[i]) continue;
            double d = xx[i] - yy[i], b = 2 * xy[i], len = Math.Sqrt(d * d + b * b);
            float coh = (float)(len / (xx[i] + yy[i] + 12));
            if (coh < .02f) coh = 0;
            double ang = .5 * Math.Atan2(b, d) + Math.PI / 2;
            float tx = (float)Math.Cos(ang) * coh, ty = (float)Math.Sin(ang) * coh;
            for (int c = 0; c < m; c++)
            {
                float sum = up[c][i];
                if (coh > 0)
                {
                    for (int k = 0; k < 4; k++) sum += wt[k] * Sample(up[c], W, H, u + tx * at[k], v + ty * at[k]);
                    sum /= 3.5f;
                }
                sm[c][i] = sum;
            }
        }
        for (int c = 0; c < m; c++)
        {
            float[] s = sm[c], bl = Blur(s, W, H, 1.5f), r = o[c] = new float[n];
            for (int v = 0; v < H; v++) for (int u = 0; u < W; u++)
            {
                int i = v * W + u;
                if (live != null && !live[i]) { r[i] = s[i]; continue; }
                float lo = s[i], hi = lo;
                for (int q = Math.Max(0, v - 1); q <= Math.Min(H - 1, v + 1); q++)
                    for (int p = Math.Max(0, u - 1); p <= Math.Min(W - 1, u + 1); p++)
                    {
                        float t = s[q * W + p];
                        if (t < lo) lo = t; else if (t > hi) hi = t;
                    }
                float z = s[i] + (s[i] - bl[i]) * .95f;
                r[i] = z < lo ? lo : z > hi ? hi : z;
            }
            for (int pass = 0; pass < 2; pass++) Restore(r, src[c], w, h);
        }
        return o;
    }

    /// <summary>Brings back detail lost while enlarging: shrinks the result, compares it with
    /// the source and adds the difference.</summary>
    static void Restore(float[] big, float[] src, int w, int h)
    {
        float[] diff = new float[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            int i = 4 * y * w + 2 * x;
            diff[y * w + x] = src[y * w + x] - (big[i] + big[i + 1] + big[i + 2 * w] + big[i + 2 * w + 1]) / 4;
        }
        diff = Double(diff, w, h);
        for (int i = 0; i < big.Length; i++) big[i] += Match * diff[i];
    }

    static float Sample(float[] s, int w, int h, float x, float y)
    {
        x = x < 0 ? 0 : x > w - 1.001f ? w - 1.001f : x;
        y = y < 0 ? 0 : y > h - 1.001f ? h - 1.001f : y;
        int ix = (int)x, iy = (int)y, i = iy * w + ix;
        float fx = x - ix, fy = y - iy;
        return (s[i] * (1 - fx) + s[i + 1] * fx) * (1 - fy) + (s[i + w] * (1 - fx) + s[i + w + 1] * fx) * fy;
    }
}
