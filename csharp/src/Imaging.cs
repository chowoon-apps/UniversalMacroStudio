using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace UMS
{
    /// <summary>화면 한 장. 픽셀은 R,G,B 순서 3바이트.</summary>
    public sealed class Frame
    {
        public readonly int W, H; public readonly byte[] Px;
        public Frame(int w, int h, byte[] px = null)
        {
            if (w < 1 || h < 1) throw new UserError("이미지 크기 오류");
            W = w; H = h; Px = px ?? new byte[w * h * 3];
        }
        public static Frame Solid(int w, int h, Color c) { var f = new Frame(w, h); f.Fill(0, 0, w, h, c); return f; }
        public void Fill(int x, int y, int w, int h, Color c)
        {
            for (int j = y; j < y + h; j++) for (int i = x; i < x + w; i++) { int p = (j * W + i) * 3; Px[p] = c.R; Px[p + 1] = c.G; Px[p + 2] = c.B; }
        }
        public static Frame FromBitmap(Bitmap b)
        {
            var f = new Frame(b.Width, b.Height);
            var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[b.Width * 4]; int p = 0;
                for (int y = 0; y < b.Height; y++)
                {
                    Marshal.Copy(d.Scan0 + y * d.Stride, row, 0, row.Length);
                    for (int i = 0; i < row.Length; i += 4) { f.Px[p++] = row[i + 2]; f.Px[p++] = row[i + 1]; f.Px[p++] = row[i]; }
                }
            }
            finally { b.UnlockBits(d); }
            return f;
        }
        public static Frame FromPng(byte[] data)
        {
            using (var ms = new MemoryStream(data)) using (var b = new Bitmap(ms)) return FromBitmap(b);
        }
        public static Frame FromBase64(string s) { return FromPng(Convert.FromBase64String(s)); }
        /// <summary>압축하지 않은 screencap 출력. 형식을 모르면 null을 돌려주고 PNG 방식으로 넘어갑니다.</summary>
        public static Frame FromRaw(byte[] d)
        {
            if (d == null || d.Length < 16) return null;
            int w = BitConverter.ToInt32(d, 0), h = BitConverter.ToInt32(d, 4), fmt = BitConverter.ToInt32(d, 8);
            if (w < 1 || h < 1 || w > 10000 || h > 10000 || (fmt != 1 && fmt != 2 && fmt != 5)) return null;
            long body = (long)w * h * 4; int head = d.Length - body == 12 ? 12 : d.Length - body == 16 ? 16 : 0;
            if (head == 0) return null;
            var f = new Frame(w, h); var px = f.Px; int r = fmt == 5 ? 2 : 0, b = 2 - r;
            for (int s = head, p = 0; p < px.Length; s += 4, p += 3) { px[p] = d[s + r]; px[p + 1] = d[s + 1]; px[p + 2] = d[s + b]; }
            return f;
        }
        public Bitmap ToBitmap()
        {
            var b = new Bitmap(W, H, PixelFormat.Format24bppRgb);
            var d = b.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            try
            {
                var row = new byte[W * 3];
                for (int y = 0; y < H; y++)
                {
                    int p = y * W * 3;
                    for (int i = 0; i < row.Length; i += 3) { row[i] = Px[p + i + 2]; row[i + 1] = Px[p + i + 1]; row[i + 2] = Px[p + i]; }
                    Marshal.Copy(row, 0, d.Scan0 + y * d.Stride, row.Length);
                }
            }
            finally { b.UnlockBits(d); }
            return b;
        }
        public byte[] ToPng() { using (var b = ToBitmap()) using (var ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); return ms.ToArray(); } }
        public string ToBase64() { return Convert.ToBase64String(ToPng()); }
        /// <summary>양 끝을 포함하는 영역을 잘라냅니다.</summary>
        public Frame Crop(int l, int t, int r, int b)
        {
            l = Math.Max(0, l); t = Math.Max(0, t); r = Math.Min(W - 1, r); b = Math.Min(H - 1, b);
            var f = new Frame(r - l + 1, b - t + 1);
            for (int y = t; y <= b; y++) Buffer.BlockCopy(Px, (y * W + l) * 3, f.Px, (y - t) * f.W * 3, f.W * 3);
            return f;
        }
    }

    /// <summary>한 채널 또는 세 채널 그림의 확대·축소. Python 버전이 쓰던 Pillow와 같은 계산식입니다(예전 쿠폰 판정·OCR 결과 유지).</summary>
    static class Resample
    {
        public enum Kind { Bilinear, Bicubic, Lanczos }
        static double Weight(Kind k, double x)
        {
            x = Math.Abs(x);
            if (k == Kind.Bilinear) return x < 1 ? 1 - x : 0;
            if (k == Kind.Bicubic) { const double a = -0.5; if (x < 1) return ((a + 2) * x - (a + 3)) * x * x + 1; if (x < 2) return (((x - 5) * x + 8) * x - 4) * a; return 0; }
            if (x == 0) return 1; if (x >= 3) return 0;
            double p = Math.PI * x; return Math.Sin(p) / p * Math.Sin(p / 3) / (p / 3);
        }
        static byte[] Axis(byte[] src, int n, int count, int step, int lineStep, int ch, int outN, Kind kind, bool horizontal)
        {
            // src: n픽셀짜리 줄이 count개. 결과도 같은 배치(가로: 줄 유지, 세로: 폭 유지)
            double scale = (double)n / outN, fs = Math.Max(scale, 1), sup = (kind == Kind.Bilinear ? 1 : kind == Kind.Bicubic ? 2 : 3) * fs;
            var dst = new byte[(long)outN * count * ch];
            for (int o = 0; o < outN; o++)
            {
                double c = (o + .5) * scale; int lo = Math.Max(0, (int)(c - sup + .5)), hi = Math.Min(n, (int)(c + sup + .5));
                var w = new double[hi - lo]; double sum = 0;
                for (int i = lo; i < hi; i++) sum += w[i - lo] = Weight(kind, (i - c + .5) / fs);
                for (int line = 0; line < count; line++)
                    for (int q = 0; q < ch; q++)
                    {
                        double v = 0;
                        for (int i = lo; i < hi; i++) v += w[i - lo] * src[(line * lineStep + i * step) * ch + q];
                        v = Math.Floor(v / sum + .5);
                        int at = horizontal ? line * outN + o : o * count + line;
                        dst[at * ch + q] = (byte)Math.Max(0, Math.Min(255, v));
                    }
            }
            return dst;
        }
        public static byte[] Run(byte[] src, int w, int h, int ch, int nw, int nh, Kind k)
        {
            var a = nw == w ? src : Axis(src, w, h, 1, w, ch, nw, k, true);
            return nh == h ? a : Axis(a, h, nw, nw, 1, ch, nh, k, false);
        }
        public static byte[] Gray(Frame f)
        {
            var g = new byte[f.W * f.H];
            for (int i = 0, p = 0; i < g.Length; i++, p += 3) g[i] = (byte)((f.Px[p] * 19595 + f.Px[p + 1] * 38470 + f.Px[p + 2] * 7471 + 0x8000) >> 16);
            return g;
        }
    }

    public struct Match { public int[] Box; public double Score; public bool Found; }

    /// <summary>
    /// 등록 이미지를 화면에서 찾습니다. OpenCV의 TM_SQDIFF_NORMED와 같은 점수(1 - 차이)를 계산하며, 외부 라이브러리 없이 동작합니다.
    /// 색 차이의 합 = ΣT² + ΣI² - 2ΣTI 이고, ΣTI를 조각별 고속 푸리에 변환으로 한 번에 구합니다.
    /// </summary>
    public static unsafe class Finder
    {
        sealed class Template
        {
            public Frame Img; public double Sum2;           // 원본 값의 제곱합
            public double Shift2;                             // 128을 뺀 값의 제곱합
            public readonly Dictionary<long, float[][]> Spectra = new Dictionary<long, float[][]>();
        }
        static readonly Dictionary<string, Template> cache = new Dictionary<string, Template>();
        static Template Load(string png)
        {
            lock (cache)
            {
                Template t;
                if (cache.TryGetValue(png, out t)) return t;
                if (cache.Count >= 64) cache.Clear();
                t = new Template { Img = Frame.FromBase64(png) };
                foreach (byte b in t.Img.Px) { t.Sum2 += b * b; int s = b - 128; t.Shift2 += s * s; }
                return cache[png] = t;
            }
        }

        public static Match Find(Frame frame, JObj spec)
        {
            double threshold = spec.Dbl("threshold", .9); var s = Py.Ints(spec["search"]);
            int x0 = 0, y0 = 0, x1 = frame.W, y1 = frame.H;
            if (s != null && s.Length == 4) { x0 = Math.Max(0, s[0]); y0 = Math.Max(0, s[1]); x1 = Math.Min(frame.W, s[2]); y1 = Math.Min(frame.H, s[3]); }
            var t = Load(spec.Str("png")); int w = t.Img.W, h = t.Img.H, sw = x1 - x0, sh = y1 - y0;
            if (h > sh || w > sw || h < 3 || w < 3) return new Match();
            int bx, by; double score = 1 - Best(frame, x0, y0, sw, sh, t, out bx, out by);
            return new Match { Box = new[] { x0 + bx, y0 + by, x0 + bx + w - 1, y0 + by + h - 1 }, Score = score, Found = score >= threshold };
        }

        static double Exact(Frame f, int x, int y, Template t)
        {
            long diff = 0, win = 0; int w = t.Img.W * 3;
            fixed (byte* fp = f.Px, tp = t.Img.Px)
                for (int j = 0; j < t.Img.H; j++)
                {
                    byte* a = fp + ((y + j) * f.W + x) * 3, b = tp + j * w; int d2 = 0, w2 = 0;
                    for (int i = 0; i < w; i++) { int v = a[i], d = v - b[i]; d2 += d * d; w2 += v * v; }
                    diff += d2; win += w2;
                }
            return Norm(diff, win, t.Sum2);
        }
        static double Norm(double diff, double win, double t2)
        {
            if (diff <= 0) return 0;
            double n = Math.Sqrt(win) * Math.Sqrt(t2);
            return diff < n ? diff / n : 1;
        }

        static double Best(Frame f, int x0, int y0, int sw, int sh, Template t, out int bx, out int by)
        {
            int w = t.Img.W, h = t.Img.H, ow = sw - w + 1, oh = sh - h + 1;
            var approx = new float[(long)ow * oh];
            Correlate(f, x0, y0, sw, sh, t, approx, ow, oh);
            // 창 안의 제곱합(원본 / 128을 뺀 값)을 세로 누적으로 구함
            var col = new long[sw]; var colS = new long[sw]; double best = double.MaxValue; int bi = 0;
            fixed (byte* px = f.Px)
                for (int y = 0; y < oh; y++)
                {
                    if (y == 0) for (int j = 0; j < h; j++) AddRow(px + ((y0 + j) * f.W + x0) * 3, col, colS, sw, 1);
                    else { AddRow(px + ((y0 + y - 1) * f.W + x0) * 3, col, colS, sw, -1); AddRow(px + ((y0 + y + h - 1) * f.W + x0) * 3, col, colS, sw, 1); }
                    long a = 0, b = 0; for (int i = 0; i < w - 1; i++) { a += col[i]; b += colS[i]; }
                    for (int x = 0; x < ow; x++)
                    {
                        a += col[x + w - 1]; b += colS[x + w - 1]; int i = y * ow + x;
                        double v = Norm(Math.Max(0.001, t.Shift2 + b - 2.0 * approx[i]), a, t.Sum2);
                        approx[i] = (float)v; if (v < best) { best = v; bi = i; }
                        a -= col[x]; b -= colS[x];
                    }
                }
            // 근삿값이 가장 좋은 후보들을 정수 계산으로 다시 확인(같은 점수면 왼쪽 위가 우선)
            bx = bi % ow; by = bi / ow; double exact = Exact(f, x0 + bx, y0 + by, t); int tried = 0;
            float lim = (float)(best + 3e-5);
            for (int i = 0; i < approx.Length && tried < 200; i++)
                if (approx[i] <= lim && i != bi)
                {
                    tried++; double e = Exact(f, x0 + i % ow, y0 + i / ow, t);
                    if (e < exact || (e == exact && i < by * ow + bx)) { exact = e; bx = i % ow; by = i / ow; }
                }
            return exact;
        }
        static void AddRow(byte* p, long[] col, long[] colS, int n, int sign)
        {
            for (int i = 0; i < n; i++, p += 3)
            {
                int r = p[0], g = p[1], b = p[2]; col[i] += sign * (r * r + g * g + b * b);
                r -= 128; g -= 128; b -= 128; colS[i] += sign * (r * r + g * g + b * b);
            }
        }

        // ── 조각별 푸리에 상관 ──
        static int Pick(int t, int total)
        {
            int best = 0; double cost = double.MaxValue;
            for (int n = 16; n <= 8192; n *= 2)
            {
                if (n < t + 7) continue;
                double tiles = Math.Ceiling((double)total / (n - t + 1)), c = tiles * n * (Math.Log(n, 2) + 3);
                if (n > 512) c *= 1.3; // 캐시를 벗어나는 큰 조각은 불리
                if (c < cost) { cost = c; best = n; }
            }
            return best;
        }
        static float[][] Spectrum(Template t, int nx, int ny, Fft fx, Fft fy)
        {
            long key = ((long)nx << 32) | (uint)ny; float[][] s;
            lock (t.Spectra)
            {
                if (t.Spectra.TryGetValue(key, out s)) return s;
                s = new float[6][];
                for (int c = 0; c < 3; c++)
                {
                    var re = new float[nx * ny]; var im = new float[nx * ny];
                    for (int y = 0; y < t.Img.H; y++) for (int x = 0; x < t.Img.W; x++) re[y * nx + x] = t.Img.Px[(y * t.Img.W + x) * 3 + c] - 128f;
                    fixed (float* r = re, i = im) Forward(r, i, nx, ny, fx, fy);
                    s[c * 2] = re; s[c * 2 + 1] = im;
                }
                t.Spectra[key] = s; return s;
            }
        }
        sealed class Work { public float[] Re, Im, SumRe, SumIm; }
        static void Correlate(Frame f, int x0, int y0, int sw, int sh, Template t, float[] result, int ow, int oh)
        {
            int w = t.Img.W, h = t.Img.H, nx = Pick(w, ow), ny = Pick(h, oh), sx = nx - w + 1, sy = ny - h + 1;
            var fx = Fft.Get(nx); var fy = Fft.Get(ny); var spec = Spectrum(t, nx, ny, fx, fy);
            int cols = (ow + sx - 1) / sx, rows = (oh + sy - 1) / sy, tiles = cols * rows, size = nx * ny; float inv = 1f / size;
            Parallel.For(0, (tiles + 1) / 2, () => new Work { Re = new float[size], Im = new float[size], SumRe = new float[size], SumIm = new float[size] }, (pair, state, k) =>
            {
                int a = pair * 2, b = a + 1 < tiles ? a + 1 : -1;
                Array.Clear(k.SumRe, 0, size); Array.Clear(k.SumIm, 0, size);
                fixed (float* re = k.Re, im = k.Im, or = k.SumRe, oi = k.SumIm)
                {
                    for (int c = 0; c < 3; c++)
                    {
                        // 실수 조각 두 개를 복소수 하나로 묶어 변환 횟수를 절반으로 줄임
                        Fill(f, x0 + a % cols * sx, y0 + a / cols * sy, x0 + sw, y0 + sh, c, re, nx, ny);
                        if (b >= 0) Fill(f, x0 + b % cols * sx, y0 + b / cols * sy, x0 + sw, y0 + sh, c, im, nx, ny); else Array.Clear(k.Im, 0, size);
                        Forward(re, im, nx, ny, fx, fy);
                        fixed (float* tr = spec[c * 2], ti = spec[c * 2 + 1])
                            for (int i = 0; i < size; i++) { or[i] += re[i] * tr[i] + im[i] * ti[i]; oi[i] += im[i] * tr[i] - re[i] * ti[i]; }
                    }
                    Inverse(or, oi, nx, ny, fx, fy);
                    fixed (float* o = result) { Store(or, a, cols, sx, sy, nx, ow, oh, inv, o); if (b >= 0) Store(oi, b, cols, sx, sy, nx, ow, oh, inv, o); }
                }
                return k;
            }, k => { });
        }
        static void Fill(Frame f, int x, int y, int xe, int ye, int c, float* d, int nx, int ny)
        {
            int cw = Math.Min(nx, xe - x), chh = Math.Min(ny, ye - y);
            fixed (byte* px = f.Px)
                for (int j = 0; j < ny; j++)
                {
                    float* o = d + j * nx; int i = 0;
                    if (j < chh) { byte* p = px + ((y + j) * f.W + x) * 3 + c; for (; i < cw; i++, p += 3) o[i] = *p - 128; }
                    for (; i < nx; i++) o[i] = 0;
                }
        }
        static void Store(float* v, int tile, int cols, int sx, int sy, int nx, int ow, int oh, float inv, float* o)
        {
            int x = tile % cols * sx, y = tile / cols * sy, cw = Math.Min(sx, ow - x), chh = Math.Min(sy, oh - y);
            for (int j = 0; j < chh; j++) { float* s = v + j * nx, d = o + (long)(y + j) * ow + x; for (int i = 0; i < cw; i++) d[i] = s[i] * inv; }
        }
        static void Forward(float* re, float* im, int nx, int ny, Fft fx, Fft fy)
        {
            for (int y = 0; y < ny; y++) fx.Rows(re + y * nx, im + y * nx, 1, true);
            fy.Rows(re, im, nx, true);
        }
        static void Inverse(float* re, float* im, int nx, int ny, Fft fx, Fft fy)
        {
            fy.Rows(re, im, nx, false);
            for (int y = 0; y < ny; y++) fx.Rows(re + y * nx, im + y * nx, 1, false);
        }

        /// <summary>정방향은 결과가 뒤섞인 순서, 역방향은 뒤섞인 순서를 입력으로 받아 재배열을 생략합니다.</summary>
        sealed class Fft
        {
            readonly int n; readonly float[] cos, sin; static readonly Dictionary<int, Fft> all = new Dictionary<int, Fft>();
            Fft(int n) { this.n = n; cos = new float[n / 2]; sin = new float[n / 2]; for (int i = 0; i < n / 2; i++) { cos[i] = (float)Math.Cos(2 * Math.PI * i / n); sin[i] = (float)-Math.Sin(2 * Math.PI * i / n); } }
            public static Fft Get(int n) { lock (all) { Fft f; if (!all.TryGetValue(n, out f)) all[n] = f = new Fft(n); return f; } }
            /// <summary>width개의 신호(간격 width로 배치)를 한꺼번에 변환.</summary>
            public void Rows(float* re, float* im, int width, bool forward)
            {
                fixed (float* c = cos, s = sin)
                {
                    if (forward)
                        for (int half = n / 2, step = 1; half >= 1; half /= 2, step *= 2)
                            for (int g = 0; g < n; g += half * 2)
                                for (int k = 0; k < half; k++)
                                {
                                    float wr = c[k * step], wi = s[k * step]; int a = (g + k) * width, b = a + half * width;
                                    float* ar = re + a, ai = im + a, br = re + b, bi = im + b;
                                    for (int i = 0; i < width; i++)
                                    {
                                        float dr = ar[i] - br[i], di = ai[i] - bi[i]; ar[i] += br[i]; ai[i] += bi[i];
                                        br[i] = dr * wr - di * wi; bi[i] = dr * wi + di * wr;
                                    }
                                }
                    else
                        for (int half = 1, step = n / 2; half < n; half *= 2, step /= 2)
                            for (int g = 0; g < n; g += half * 2)
                                for (int k = 0; k < half; k++)
                                {
                                    float wr = c[k * step], wi = -s[k * step]; int a = (g + k) * width, b = a + half * width;
                                    float* ar = re + a, ai = im + a, br = re + b, bi = im + b;
                                    for (int i = 0; i < width; i++)
                                    {
                                        float tr = br[i] * wr - bi[i] * wi, ti = br[i] * wi + bi[i] * wr;
                                        br[i] = ar[i] - tr; bi[i] = ai[i] - ti; ar[i] += tr; ai[i] += ti;
                                    }
                                }
                }
            }
        }
    }

    /// <summary>예전 쿠폰 매크로의 결과 팝업 판정(문구 + 버튼 그림이 모두 맞아야 함).</summary>
    public static class Coupon
    {
        static byte[] Patch(Frame f, int x, int y)
        {
            int dx = Math.Max(6, (int)Math.Round(f.W * .035)), dy = Math.Max(6, (int)Math.Round(f.H * .012));
            var c = f.Crop(x - dx, y - dy, Math.Min(f.W, x + dx) - 1, Math.Min(f.H, y + dy) - 1);
            return Resample.Run(c.Px, c.W, c.H, 3, 40, 24, Resample.Kind.Bicubic);
        }
        public static bool ButtonMatches(Frame f, int[] p, string png)
        {
            var a = Patch(f, p[0], p[1]); var b = Frame.FromBase64(png).Px; long d = 0;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) d += Math.Abs(a[i] - b[i]);
            return (double)d / a.Length <= 24;
        }
        static byte[] Message(Frame f, int x, int y)
        {
            int dx = (int)Math.Round(f.W * .265), dy = Math.Max(8, (int)Math.Round(f.H * .018)); var g = Resample.Gray(f);
            var c = new byte[4 * dx * dy]; // 화면 밖은 검정
            for (int j = 0; j < 2 * dy; j++) for (int i = 0; i < 2 * dx; i++) { int xx = x - dx + i, yy = y - dy + j; if (xx >= 0 && xx < f.W && yy >= 0 && yy < f.H) c[j * 2 * dx + i] = g[yy * f.W + xx]; }
            var r = Resample.Run(c, 2 * dx, 2 * dy, 1, 256, 32, Resample.Kind.Bilinear);
            for (int i = 0; i < r.Length; i++) r[i] = (byte)(r[i] >= 155 ? 255 : 0);
            return r;
        }
        public static double MessageScore(Frame f, int[] p, string png)
        {
            var reference = Frame.FromBase64(png); var r = Resample.Gray(reference); var cur = Message(f, p[0], p[1]); long sum = 0;
            foreach (byte v in r) sum += v;
            if (sum / 255.0 < 35 || reference.W != 256 || reference.H != 32) return 0;
            double best = 0;
            for (int dx = -2; dx <= 2; dx += 2) for (int dy = -1; dy <= 1; dy++)
            {
                long inter = 0, union = 0;
                for (int y = 0; y < 32; y++) for (int x = 0; x < 256; x++)
                {
                    int sx = x - dx, sy = y - dy, a = sx >= 0 && sx < 256 && sy >= 0 && sy < 32 ? cur[sy * 256 + sx] : 0, b = r[y * 256 + x];
                    inter += Math.Min(a, b); union += Math.Max(a, b);
                }
                if (union > 0) best = Math.Max(best, (double)inter / union);
            }
            return best;
        }
        public static JObj Classify(Frame f, List<object> cases)
        {
            JObj hit = null;
            foreach (JObj c in cases)
                if (MessageScore(f, Py.Ints(c["message_point"]), c.Str("message_png")) >= .78 && ButtonMatches(f, Py.Ints(c["button_point"]), c.Str("button_png")))
                { if (hit != null) return null; hit = c; }
            return hit;
        }

        /// <summary>v0.3/0.4 쿠폰 프로필을 지금 형식의 프로젝트로 바꿉니다.</summary>
        public static JObj ConvertProfile(JObj p, string codes)
        {
            var size = Py.Ints(p["size"]); var points = p.Obj("points"); var regions = p.Obj("click_regions") ?? new JObj(); var refs = p.Obj("references") ?? new JObj();
            if (size == null || size.Length != 2 || points == null) throw new UserError("쿠폰 프로필의 화면 크기와 좌표를 확인하세요.");
            if (!p.Bool("use_confirm")) throw new UserError("성공·중복·무효 판정이 설정된 v0.3/0.4 프로필을 사용하세요.");
            Func<string, int[]> pt = k => { var v = Py.Ints(points[k]); if (v == null || v.Length != 2 || v[0] < 0 || v[1] < 0 || v[0] >= size[0] || v[1] >= size[1]) throw new UserError(k + " 좌표를 확인하세요."); return v; };
            var steps = new List<object>();
            Action<string, object[]> add = (op, a) => steps.Add(JObj.Of("op", op, "args", JObj.Of(a)));
            Action<string> click = k => { var v = pt(k); var a = JObj.Of("x", v[0], "y", v[1], "delay", 0); if (regions.Has(k)) a["region"] = Json.Clone(regions[k]); steps.Add(JObj.Of("op", "click", "args", a)); };
            double focus = p.Dbl("focus_wait", .6);
            click("input"); add("wait", new object[] { "seconds", focus }); add("text", new object[] { "value", "$현재항목", "clear", p.Bool("clear", true) }); add("wait", new object[] { "seconds", p.Dbl("input_wait", .5) });
            if (p.Bool("use_input_confirm")) { click("input_confirm"); add("wait", new object[] { "seconds", focus }); }
            if (p.Bool("hide_keyboard")) { add("back", new object[0]); add("wait", new object[] { "seconds", focus }); }
            click("submit"); add("wait", new object[] { "seconds", p.Dbl("result_wait", 2) });
            var cases = new List<object>();
            foreach (var r in new[] { new[] { "success_msg", "confirm", "성공" }, new[] { "duplicate_msg", "duplicate_confirm", "중복" }, new[] { "invalid_msg", "invalid_confirm", "유효하지 않음" } })
            {
                if (refs.Str(r[0]) == "" || refs.Str(r[1]) == "") throw new UserError(r[2] + " 팝업의 문구와 확인 버튼 캡처가 없습니다.");
                cases.Add(JObj.Of("label", r[2], "message_point", pt(r[0]), "message_png", refs[r[0]], "button_point", pt(r[1]), "button_png", refs[r[1]], "region", Json.Clone(regions[r[1]])));
            }
            add("result", new object[] { "cases", cases, "timeout", Math.Max(.5, p.Int("result_retries", 5) * .5), "delay", p.Dbl("confirm_wait", .7) });
            var d = Spec.Blank(p.Str("name", "신궁 키우기") + " - 쿠폰 등록"); d["size"] = Py.List(size); d["steps"] = steps; d["list_mode"] = true; d["items"] = codes ?? "";
            double max = p.Dbl("max_seconds"); d["limit"] = max > 0 ? (object)max : 1800L; return d;
        }
    }
}
