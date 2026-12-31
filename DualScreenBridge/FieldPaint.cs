// Map Haacks 0.16.0: fills the marked spots of the field picture, on the player's own machine (tools/mapart/fill.py and fill_tiles.py in C#).
//
// cloudhaacker marked by hand which spots of the field are unfinished and what belongs there (grass, beach, water, rock). Those marks
// are built into the DLL; they are his own paint, no game art. Everything else comes from the player's own game: the photo of the
// field (FieldPhoto) and the game's painted map, which says where trees stand. Each spot is laid with small pieces of real ground
// of its kind from the same photo.
// No Unity in here: it runs on a background thread, and can be run and checked without the game (tools/mapart/fieldpaint_test).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace DualScreenBridge
{
    internal sealed class FieldPaint
    {
        private const int Patch = 128, Step = 88;           // ground pieces, and how far apart they are laid (they overlap by 40)
        private const int Tile = 512, Pad = 8;              // tiles for the 3D field, with a border so no seams show
        private const int Grass = 1, Sand = 2, Sea = 3, Rock = 4;

        // The photo: RGBA rows from the top, see-through where the sea is. Changed in place.
        public byte[] Photo;
        public int W, H;                                    // multiples of 4
        public double Left, Top, Ppu;                       // world x = Left - px / Ppu, world z = Top + py / Ppu
        // The game's painted map, RGB rows from the top, or null (then no trees are added).
        public byte[] Map;
        public int MapW, MapH;
        public double MapPpu, MapLeft, MapTop;              // map px = MapLeft - x * MapPpu, py = MapTop + z * MapPpu
        // A square photo of open sea (RGB), or null.
        public byte[] SeaPic;
        public int SeaSize;
        // The ground as it is without the sea over it, RGBA at half the photo's size, or null.
        public byte[] Bed;
        // The marks and where they lie.
        public byte[] Marks;
        public int MarksW, MarksH;
        public double MarksLeft = 272, MarksTop = -2176, MarksPpu = 2.4094118 / 4;

        // 0.18.0: how high the land is, a quarter of the photo's size, below Unknown where nothing was seen; or null (then all stays flat).
        public float[] Tall;
        public const float Unknown = -500f, Plain = 20f;

        public Action<string> Log = delegate { };
        public volatile int Percent;
        // The finished land small and with the sea, RGB rows from the top (SmallW x SmallH), once SmallReady is true.
        public byte[] Small;
        public int SmallW, SmallH;
        public volatile bool SmallReady;

        // The filled spots' height: one value every Mesh quarter-pixels, a row more than needed each way.
        internal const int Mesh = 4;
        internal float[] Drape;
        internal int DrapeW, DrapeH;

        private int qw, qh;                                 // a quarter of the photo's size: masks and rules work at this size
        private byte[] label;
        private float[] trees, relief;
        private Layer patches, cover;
        private readonly Random rng = new Random(8);

        // Only the parts that hold something take up memory.
        private sealed class Layer
        {
            private const int B = 256;
            private readonly int cols;
            private readonly byte[][] blocks;
            public readonly int W, H;
            public Layer(int w, int h) { W = w; H = h; cols = (w + B - 1) / B; blocks = new byte[cols * ((h + B - 1) / B)][]; }
            public byte[] At(int x, int y, bool make, out int i)
            {
                int b = y / B * cols + x / B;
                i = (y % B * B + x % B) * 4;
                if (blocks[b] == null && make) blocks[b] = new byte[B * B * 4];
                return blocks[b];
            }
        }

        public static byte[] ReadMarks(Stream s, out int w, out int h)
        {
            using (var gz = new GZipStream(s, CompressionMode.Decompress))
            using (var r = new BinaryReader(gz))
            {
                w = r.ReadInt32(); h = r.ReadInt32();
                byte[] m = r.ReadBytes(w * h);
                if (m.Length != w * h) throw new Exception("the marks are cut short");
                return m;
            }
        }

        // Fills the photo and writes the tiles and their list to dir.
        public void Run(string dir, string note)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            qw = W / 4; qh = H / 4;
            Labels();
            List<int>[] ground = Ground();
            Percent = 10;
            MapHints();
            Percent = 20;
            patches = new Layer(W, H); cover = new Layer(W, H);
            int[] spots = new int[5];
            foreach (int kind in new[] { Grass, Sand, Sea, Rock }) spots[kind] = Fill(kind, ground);
            Log("filled " + spots[Grass] + " grass, " + spots[Sand] + " beach, " + spots[Rock] + " rock spots, " + spots[Sea] + " cut out as sea" + (trees == null ? ", without trees" : ""));
            Percent = 45;
            int closed = Pinholes();
            Percent = 60;
            Cover();
            TrimBed();
            Shrink();
            try { Raise(); } catch (Exception e) { Drape = null; Log("the filled spots stay flat: " + e.Message); }
            double fillSeconds = clock.Elapsed.TotalSeconds;
            int tiles = Write(dir, note);
            Percent = 100;
            Log(string.Format(CultureInfo.InvariantCulture, "closed {0} pinhole pixels; {1} tiles written; fill {2:0.0} s, files {3:0.0} s", closed, tiles, fillSeconds, clock.Elapsed.TotalSeconds - fillSeconds));
        }

        private void Labels()
        {
            label = new byte[qw * qh];
            for (int y = 0; y < qh; y++)
            {
                int my = (int)Math.Floor((Top + (y + 0.5) * 4 / Ppu - MarksTop) * MarksPpu);
                if (my < 0 || my >= MarksH) continue;
                for (int x = 0; x < qw; x++)
                {
                    int mx = (int)Math.Floor((MarksLeft - (Left - (x + 0.5) * 4 / Ppu)) * MarksPpu);
                    if (mx >= 0 && mx < MarksW) label[y * qw + x] = Marks[my * MarksW + mx];
                }
            }
        }

        // ---- where the photo really shows each kind of ground: colour and detail rules, then whole pieces of it ----

        private List<int>[] Ground()
        {
            int n = qw * qh;
            var small = new byte[n * 3];
            var solid = new bool[n];
            var gray = new float[n];
            for (int y = 0; y < qh; y++)
                for (int x = 0; x < qw; x++)
                {
                    int r = 0, g = 0, b = 0, low = 255;
                    for (int j = 0; j < 4; j++)
                    {
                        int i = ((y * 4 + j) * W + x * 4) * 4;
                        for (int k = 0; k < 4; k++, i += 4) { r += Photo[i]; g += Photo[i + 1]; b += Photo[i + 2]; if (Photo[i + 3] < low) low = Photo[i + 3]; }
                    }
                    int q = y * qw + x;
                    small[q * 3] = (byte)((r + 8) / 16); small[q * 3 + 1] = (byte)((g + 8) / 16); small[q * 3 + 2] = (byte)((b + 8) / 16);
                    solid[q] = low > 250;
                    gray[q] = 0.299f * small[q * 3] + 0.587f * small[q * 3 + 1] + 0.114f * small[q * 3 + 2];
                }
            var detail = new float[n];
            for (int y = 0; y < qh; y++)
                for (int x = 0; x < qw; x++)
                {
                    int q = y * qw + x;
                    float up = gray[y > 0 ? q - qw : q + qw], down = gray[y < qh - 1 ? q + qw : q - qw], left = gray[x > 0 ? q - 1 : q + 1], right = gray[x < qw - 1 ? q + 1 : q - 1];
                    detail[q] = Math.Abs(up + down + left + right - 4f * gray[q]);
                }
            detail = Box(detail, 4, 4, true);
            var near = new float[n];
            for (int q = 0; q < n; q++) near[q] = label[q] != 0 ? 1f : 0f;
            near = Box(near, 4, 4, true);

            var fits = new float[5][];
            for (int k = 0; k < 5; k++) fits[k] = new float[n];       // 0 forest, else the kind's own number
            for (int q = 0; q < n; q++)
            {
                if (!solid[q] || near[q] > 1e-4f) continue;
                int r = small[q * 3], g = small[q * 3 + 1], b = small[q * 3 + 2];
                int v = Math.Max(r, Math.Max(g, b)), lo = Math.Min(r, Math.Min(g, b)), d = v - lo;
                double s = v > 0 ? 255.0 * d / v : 0, h = 0;                    // hue 0..180, the rest 0..255
                if (d > 0)
                {
                    if (v == r) h = 30.0 * (g - b) / d; else if (v == g) h = 60 + 30.0 * (b - r) / d; else h = 120 + 30.0 * (r - g) / d;
                    if (h < 0) h += 180;
                }
                h = Math.Round(h); s = Math.Round(s);
                if (h >= 38 && h <= 62 && s > 110 && v > 110 && detail[q] < 26) fits[Grass][q] = 1;
                if (h >= 38 && h <= 75 && s > 120 && v > 40 && v < 135 && detail[q] > 32) fits[0][q] = 1;
                if (h >= 15 && h <= 32 && s > 80 && s < 180 && v > 130 && detail[q] < 36) fits[Sand][q] = 1;
                if (s < 70 && v > 85 && v < 215) fits[Rock][q] = 1;
            }
            var found = new List<int>[5];
            string text = "";
            foreach (int k in new[] { Grass, 0, Sand, Rock })
            {
                float[] share = Box(fits[k], Patch / 8, Patch / 8 - 1, false);
                List<int> at = Over(share, 0.97f);
                if (at.Count == 0) at = Over(share, 0.85f);
                while (at.Count > 400) { int i = rng.Next(at.Count); at[i] = at[at.Count - 1]; at.RemoveAt(at.Count - 1); }
                for (int i = 0; i < at.Count; i++)                      // middle at a quarter size -> top left corner in the photo
                {
                    int x = Clamp(at[i] % qw * 4 - Patch / 2, 0, W - Patch), y = Clamp(at[i] / qw * 4 - Patch / 2, 0, H - Patch);
                    at[i] = y * W + x;
                }
                found[k] = at;
                text += (text.Length > 0 ? ", " : "") + at.Count + " " + (k == Grass ? "grass" : k == 0 ? "forest" : k == Sand ? "beach" : "rock");
            }
            Log("ground pieces found in the photo: " + text);
            return found;
        }

        private static List<int> Over(float[] a, float least)
        {
            var l = new List<int>();
            for (int i = 0; i < a.Length; i++) if (a[i] >= least) l.Add(i);
            return l;
        }

        // ---- the game's painted map: where trees are, and its light and shade ----

        private void MapHints()
        {
            if (Map == null) return;
            int n = qw * qh;
            var c = new[] { new float[n], new float[n], new float[n] };
            for (int y = 0; y < qh; y++)
                for (int x = 0; x < qw; x++)
                {
                    double wx = Left - (x + 0.5) * 4 / Ppu, wz = Top + (y + 0.5) * 4 / Ppu;
                    float mx = (float)(MapLeft - wx * MapPpu - 0.5), my = (float)(MapTop + wz * MapPpu - 0.5);
                    mx = Math.Max(0, Math.Min(MapW - 1.001f, mx)); my = Math.Max(0, Math.Min(MapH - 1.001f, my));
                    int ix = (int)mx, iy = (int)my; float fx = mx - ix, fy = my - iy;
                    int i = (iy * MapW + ix) * 3;
                    for (int k = 0; k < 3; k++)
                        c[k][y * qw + x] = (Map[i + k] * (1 - fx) + Map[i + 3 + k] * fx) * (1 - fy) + (Map[i + MapW * 3 + k] * (1 - fx) + Map[i + MapW * 3 + 3 + k] * fx) * fy;
                }
            var lum = new float[n];
            for (int q = 0; q < n; q++) lum[q] = 0.299f * c[0][q] + 0.587f * c[1][q] + 0.114f * c[2][q];
            float[] near = Blur(lum, 2), wide = Blur(lum, 12);
            relief = new float[n];
            for (int q = 0; q < n; q++) relief[q] = Math.Max(-40, Math.Min(40, near[q] - wide[q])) / 320f;
            // Trees are the olive green of the map (Lab colours: a below 126, b above 160, not too dark).
            for (int k = 0; k < 3; k++) c[k] = Blur(c[k], 1.5f);
            var t = new float[n];
            int count = 0;
            for (int q = 0; q < n; q++)
            {
                double r = Linear(c[0][q]), g = Linear(c[1][q]), b = Linear(c[2][q]);
                double fx = Cube((0.412453 * r + 0.357580 * g + 0.180423 * b) / 0.950456), fy = Cube(0.212671 * r + 0.715160 * g + 0.072169 * b), fz = Cube((0.019334 * r + 0.119193 * g + 0.950227 * b) / 1.088754);
                double L = (116 * fy - 16) * 2.55, A = 500 * (fx - fy) + 128, B = 200 * (fy - fz) + 128;
                if (Math.Round(A) < 126 && Math.Round(B) > 160 && Math.Round(L) > 60) t[q] = 1f;
            }
            t = Grow(Grow(t, 2, true), 2, false);          // close small gaps, then drop single specks
            t = Grow(Grow(t, 1, false), 1, true);
            foreach (float v in t) if (v > 0) count++;
            trees = Blur(t, 1.5f);
            Log(string.Format(CultureInfo.InvariantCulture, "trees on the game's painted map: {0:0.0}% of the picture", 100.0 * count / n));
        }

        private static double Linear(double v) { v /= 255; return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
        private static double Cube(double v) { return v > 0.008856 ? Math.Pow(v, 1 / 3.0) : 7.787 * v + 16 / 116.0; }

        // ---- the spots ----

        private int Fill(int kind, List<int>[] ground)
        {
            List<int> main = kind == Sea ? null : ground[kind].Count > 0 ? ground[kind] : ground[Grass].Count > 0 ? ground[Grass] : ground[0];
            if (main != null && main.Count == 0) { Log("no ground of kind " + kind + " in the photo; its spots stay as they are"); return 0; }
            tone = null;
            if (kind == Rock) Tones(main);
            var seen = new bool[qw * qh];
            var stack = new Stack<int>();
            int spots = 0;
            for (int start = 0; start < label.Length; start++)
            {
                if (label[start] != kind || seen[start]) continue;
                spots++;
                int x0 = qw, y0 = qh, x1 = 0, y1 = 0;
                var spot = new List<int>();
                seen[start] = true; stack.Push(start);
                while (stack.Count > 0)
                {
                    int q = stack.Pop(), x = q % qw, y = q / qw;
                    spot.Add(q);
                    x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                    for (int ny = Math.Max(0, y - 1); ny <= Math.Min(qh - 1, y + 1); ny++)
                        for (int nx = Math.Max(0, x - 1); nx <= Math.Min(qw - 1, x + 1); nx++)
                        {
                            int p = ny * qw + nx;
                            if (label[p] == kind && !seen[p]) { seen[p] = true; stack.Push(p); }
                        }
                }
                x0 = Math.Max(0, x0 - 6); y0 = Math.Max(0, y0 - 6); x1 = Math.Min(qw - 1, x1 + 6); y1 = Math.Min(qh - 1, y1 + 6);
                Lay(kind, spot, x0, y0, x1 - x0 + 1, y1 - y0 + 1, main, kind == Grass && trees != null ? ground[0] : null);
            }
            return spots;
        }

        // 0.18.3: rock pieces are taken from flat, light places, so beside a dark mountain side a filled spot stood out pale (seen by
        // cloudhaacker). How much darker or lighter the real rock near each place is than those pieces, one value per colour every
        // ToneStep quarter-pixels.
        private const int ToneStep = 4;
        private float[][] tone;
        private int tw, th;

        private void Tones(List<int> main)
        {
            tone = null;
            if (main == null || main.Count == 0) return;
            tw = qw / ToneStep; th = qh / ToneStep;
            var from = new double[3];
            int n = 0;
            for (int m = 0; m < main.Count; m += Math.Max(1, main.Count / 200))
                for (int v = 2; v < Patch; v += 8)
                    for (int u = 2; u < Patch; u += 8, n++)
                        for (int k = 0; k < 3; k++) from[k] += Photo[(main[m] + v * W + u) * 4 + k];
            var sum = new float[3][];
            for (int k = 0; k < 3; k++) { sum[k] = new float[tw * th]; from[k] = Math.Max(1.0, from[k] / n); }
            var rock = new float[tw * th];
            for (int y = 0; y < th; y++)
                for (int x = 0; x < tw; x++)
                    for (int j = 0; j < ToneStep; j++)
                        for (int i = 0; i < ToneStep; i++)
                        {
                            int q = (y * ToneStep + j) * qw + x * ToneStep + i, p = ((y * ToneStep + j) * 4 * W + (x * ToneStep + i) * 4 + 2 * W + 2) * 4;
                            if (label[q] != 0 || Photo[p + 3] < 250) continue;
                            int r = Photo[p], g = Photo[p + 1], b = Photo[p + 2], most = Math.Max(r, Math.Max(g, b)), least = Math.Min(r, Math.Min(g, b));
                            if (most - least > 30) continue;                 // grass, sand and wood have more colour than rock
                            rock[y * tw + x]++;
                            sum[0][y * tw + x] += r; sum[1][y * tw + x] += g; sum[2][y * tw + x] += b;
                        }
            rock = Blur(rock, 5f, tw, th);
            for (int k = 0; k < 3; k++)
            {
                sum[k] = Blur(sum[k], 5f, tw, th);
                for (int i = 0; i < rock.Length; i++)
                {
                    float sure = Math.Min(1f, rock[i] / 1.5f), ratio = rock[i] > 0.01f ? (float)(sum[k][i] / rock[i] / from[k]) : 1f;
                    sum[k][i] = 1f + (Math.Max(0.5f, Math.Min(1.3f, ratio)) - 1f) * sure;
                }
            }
            tone = sum;
        }

        private void Lay(int kind, List<int> spot, int qx, int qy, int bw, int bh, List<int> main, List<int> forest)
        {
            var soft = new float[bw * bh];
            foreach (int q in spot) soft[(q / qw - qy) * bw + q % qw - qx] = 1f;
            soft = Blur(soft, 1.75f, bw, bh);
            Cells a = main != null ? new Cells(this, main, bw * 4, bh * 4) : null;
            Cells f = forest != null && forest.Count > 0 ? new Cells(this, forest, bw * 4, bh * 4) : null;
            var c = new float[3];
            var d = new float[3];
            for (int y = 0; y < bh * 4; y++)
                for (int x = 0; x < bw * 4; x++)
                {
                    float m = Math.Min(1f, Sample(soft, bw, bh, x, y) * 1.15f);
                    if (m < 0.002f) continue;
                    int px = qx * 4 + x, py = qy * 4 + y, i = (py * W + px) * 4, j;
                    if (kind == Sea)                      // a hole: the game's own sea shows there
                    {
                        Photo[i + 3] = (byte)(Photo[i + 3] * (1 - m));
                        byte[] under = patches.At(px, py, false, out j);
                        if (under != null) under[j + 3] = (byte)(under[j + 3] * (1 - m));
                        continue;
                    }
                    a.Colour(x, y, c);
                    if (f != null)
                    {
                        float t = Sample(trees, qw, qh, px, py);
                        if (t > 0.004f) { f.Colour(x, y, d); for (int k = 0; k < 3; k++) c[k] += (d[k] - c[k]) * t; }
                    }
                    if (tone != null)
                    {
                        float u = (px + 0.5f) / (4 * ToneStep) - 0.5f, v = (py + 0.5f) / (4 * ToneStep) - 0.5f;
                        int tx = Math.Max(0, Math.Min(tw - 2, (int)u)), ty = Math.Max(0, Math.Min(th - 2, (int)v)), t0 = ty * tw + tx;
                        u = Math.Max(0f, Math.Min(1f, u - tx)); v = Math.Max(0f, Math.Min(1f, v - ty));
                        for (int k = 0; k < 3; k++)
                        {
                            float[] z = tone[k];
                            c[k] *= (z[t0] * (1 - u) + z[t0 + 1] * u) * (1 - v) + (z[t0 + tw] * (1 - u) + z[t0 + tw + 1] * u) * v;
                        }
                    }
                    if (relief != null) { float s = 1f + Sample(relief, qw, qh, px, py); for (int k = 0; k < 3; k++) c[k] *= s; }
                    // Laid over what is there; see-through ground adds no colour of its own to the edge.
                    float old = Photo[i + 3] / 255f * (1 - m), total = old + m;
                    byte[] p = patches.At(px, py, true, out j);
                    bool most = m * 255f > p[j + 3];
                    for (int k = 0; k < 3; k++)
                    {
                        if (most) p[j + k] = Byte(c[k]);
                        Photo[i + k] = Byte((Photo[i + k] * old + c[k] * m) / total);
                    }
                    if (most) p[j + 3] = Byte(m * 255f);
                    Photo[i + 3] = Byte(total * 255f);
                }
        }

        // One spot's ground: overlapping pieces of the photo, picked and mirrored at random, blended into each other.
        private sealed class Cells
        {
            private static readonly float[] Win = Window();
            private readonly FieldPaint o;
            private readonly int cols, rows;
            private readonly int[] from;
            private readonly byte[] flip;

            private static float[] Window()
            {
                var line = new double[Patch];
                for (int i = 0; i < Patch; i++) line[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * (i + 1) / (Patch + 1));
                var w = new float[Patch * Patch];
                for (int y = 0; y < Patch; y++) for (int x = 0; x < Patch; x++) w[y * Patch + x] = (float)(line[y] * line[x] + 0.02);
                return w;
            }

            public Cells(FieldPaint owner, List<int> places, int w, int h)
            {
                o = owner;
                cols = (w + Patch / 2) / Step + 1; rows = (h + Patch / 2) / Step + 1;
                from = new int[cols * rows]; flip = new byte[cols * rows];
                for (int i = 0; i < from.Length; i++) { from[i] = places[o.rng.Next(places.Count)]; flip[i] = (byte)o.rng.Next(4); }
            }

            public void Colour(int x, int y, float[] c)
            {
                x += Patch / 2; y += Patch / 2;
                float r = 0, g = 0, b = 0, sum = 0;
                for (int cy = y / Step; cy >= 0 && y - cy * Step < Patch; cy--)
                    for (int cx = x / Step; cx >= 0 && x - cx * Step < Patch; cx--)
                    {
                        int u = x - cx * Step, v = y - cy * Step, n = cy * cols + cx;
                        float w = Win[v * Patch + u];
                        if ((flip[n] & 1) != 0) u = Patch - 1 - u;
                        if ((flip[n] & 2) != 0) v = Patch - 1 - v;
                        int i = (from[n] + v * o.W + u) * 4;
                        r += o.Photo[i] * w; g += o.Photo[i + 1] * w; b += o.Photo[i + 2] * w; sum += w;
                    }
                c[0] = r / sum; c[1] = g / sum; c[2] = b / sum;
            }
        }

        // Tiny see-through spots enclosed by land (slivers between the game's pieces) are painted from what is round them; the open
        // sea, its coast and larger inlets stay as they are.
        private int Pinholes()
        {
            const int Biggest = 1500, Coast = 12;
            var state = new byte[W * H];                    // 1 seen, 2 open sea
            var queue = new int[1 << 16];
            var few = new List<int>();
            for (int start = 0; start < state.Length; start++)
            {
                if (state[start] != 0 || Photo[start * 4 + 3] >= 128) continue;
                int head = 0, count = 1, size = 0;
                queue[0] = start; state[start] = 1; few.Clear();
                while (count > 0)
                {
                    int p = queue[head], x = p % W, y = p / W;
                    head = (head + 1) & (queue.Length - 1); count--; size++;
                    if (size <= Biggest) few.Add(p); else state[p] = 2;
                    for (int ny = y > 0 ? y - 1 : 0; ny <= y + 1 && ny < H; ny++)
                        for (int nx = x > 0 ? x - 1 : 0; nx <= x + 1 && nx < W; nx++)
                        {
                            int n = ny * W + nx;
                            if (state[n] != 0 || Photo[n * 4 + 3] >= 128) continue;
                            state[n] = 1;
                            if (count == queue.Length)
                            {
                                var more = new int[queue.Length * 2];
                                for (int i = 0; i < count; i++) more[i] = queue[(head + i) & (queue.Length - 1)];
                                queue = more; head = 0;
                            }
                            queue[(head + count++) & (queue.Length - 1)] = n;
                        }
                }
                if (size > Biggest) foreach (int p in few) state[p] = 2;
            }
            // Within 12 pixels of the sea is coast: along the rows, then the columns.
            for (int y = 0; y < H; y++) Spread(state, y * W, 1, W, Coast, 2, 4);
            for (int x = 0; x < W; x++) Spread(state, x, W, H, Coast, 4, 8);
            var bad = new List<int>();
            for (int p = 0; p < state.Length; p++)
            {
                if ((state[p] & 8) != 0 || Photo[p * 4 + 3] == 255) continue;
                if (Photo[p * 4 + 3] < 235)
                {
                    int x = p % W, y = p / W;
                    for (int ny = Math.Max(0, y - 1); ny <= Math.Min(H - 1, y + 1); ny++)
                        for (int nx = Math.Max(0, x - 1); nx <= Math.Min(W - 1, x + 1); nx++)
                        {
                            int n = ny * W + nx;
                            if ((state[n] & 24) == 0) { state[n] |= 16; bad.Add(n); }
                        }
                }
                Photo[p * 4 + 3] = 255;
            }
            int closed = bad.Count;
            Inward(Photo, W, H, bad, state, 16, 100);
            return closed;
        }

        // Marks everything within reach of a from-pixel on one line.
        private static void Spread(byte[] s, int start, int step, int n, int reach, byte from, byte to)
        {
            int last = -1000000;
            for (int i = 0, p = start; i < n; i++, p += step) { if ((s[p] & from) != 0) last = i; if (i - last <= reach) s[p] |= to; }
            last = 1000000000;
            for (int i = n - 1, p = start + (n - 1) * step; i >= 0; i--, p -= step) { if ((s[p] & from) != 0) last = i; if (last - i <= reach) s[p] |= to; }
        }

        // Gives the listed pixels the colour of their known neighbours, ring by ring. mark is their bit in state.
        private static void Inward(byte[] pic, int w, int h, List<int> todo, byte[] state, byte mark, int rings)
        {
            var colours = new List<int>();
            for (; rings > 0 && todo.Count > 0; rings--)
            {
                var later = new List<int>();
                var now = new List<int>();
                colours.Clear();
                foreach (int p in todo)
                {
                    int x = p % w, y = p / w, r = 0, g = 0, b = 0, c = 0;
                    for (int ny = Math.Max(0, y - 1); ny <= Math.Min(h - 1, y + 1); ny++)
                        for (int nx = Math.Max(0, x - 1); nx <= Math.Min(w - 1, x + 1); nx++)
                        {
                            int n = ny * w + nx;
                            if ((state[n] & mark) != 0) continue;
                            r += pic[n * 4]; g += pic[n * 4 + 1]; b += pic[n * 4 + 2]; c++;
                        }
                    if (c == 0) { later.Add(p); continue; }
                    now.Add(p); colours.Add(r / c << 16 | g / c << 8 | b / c);
                }
                if (now.Count == 0) return;
                for (int i = 0; i < now.Count; i++)
                {
                    int p = now[i] * 4;
                    pic[p] = (byte)(colours[i] >> 16); pic[p + 1] = (byte)(colours[i] >> 8); pic[p + 2] = (byte)colours[i];
                    state[now[i]] &= (byte)~mark;
                }
                todo = later;
            }
        }

        // Still sea over the spots marked water: the game's own ground sticks out there and can't be cut.
        private void Cover()
        {
            if (SeaPic == null) return;
            var wet = new float[qw * qh];
            bool any = false;
            for (int q = 0; q < wet.Length; q++) if (label[q] == Sea) { wet[q] = 1f; any = true; }
            if (!any) return;
            wet = Blur(Grow(wet, 3, true), 1.25f);
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    if (wet[y / 4 * qw + x / 4] <= 0.002f) { x |= 3; continue; }
                    float a = Sample(wet, qw, qh, x, y) * (255 - Photo[(y * W + x) * 4 + 3]);
                    if (a < 1f) continue;
                    int u = x % (2 * SeaSize), v = y % (2 * SeaSize), j;      // mirrored at its edges, so it repeats without a line
                    if (u >= SeaSize) u = 2 * SeaSize - 1 - u;
                    if (v >= SeaSize) v = 2 * SeaSize - 1 - v;
                    byte[] c = cover.At(x, y, true, out j);
                    int s = (v * SeaSize + u) * 3;
                    c[j] = SeaPic[s]; c[j + 1] = SeaPic[s + 1]; c[j + 2] = SeaPic[s + 2]; c[j + 3] = Byte(a);
                }
        }

        // The seabed is only needed where the sea is, and a little way under the shore so no gap shows.
        private void TrimBed()
        {
            if (Bed == null) return;
            const int Reach = 8;
            int w = W / 2, h = H / 2, n = 0;
            var near = new byte[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = (y * 2 * W + x * 2) * 4 + 3;
                    if (Photo[i] < 250 || Photo[i + 4] < 250 || Photo[i + W * 4] < 250 || Photo[i + W * 4 + 4] < 250) near[y * w + x] = 1;
                }
            for (int y = 0; y < h; y++) Spread(near, y * w, 1, w, Reach, 1, 2);
            for (int x = 0; x < w; x++) Spread(near, x, w, h, Reach, 2, 4);
            for (int p = 0; p < near.Length; p++)
            {
                if ((near[p] & 4) == 0) Bed[p * 4 + 3] = 0;
                else if (Bed[p * 4 + 3] > 0 && near[p] == 7) n++;
            }
            Log("seabed: " + n + " spots under the sea");
        }

        private void Shrink()
        {
            double sr = 40, sg = 90, sb = 130;
            if (SeaPic != null)
            {
                sr = sg = sb = 0;
                for (int i = 0; i + 2 < SeaPic.Length; i += 3) { sr += SeaPic[i]; sg += SeaPic[i + 1]; sb += SeaPic[i + 2]; }
                int n = SeaPic.Length / 3; sr /= n; sg /= n; sb /= n;
            }
            var sea = new[] { sr, sg, sb };
            var pic = new byte[qw * qh * 3];
            for (int y = 0; y < qh; y++)
                for (int x = 0; x < qw; x++)
                {
                    int d = (y * qw + x) * 3, a = 0;
                    var c = new int[3];
                    for (int k = 0; k < 4; k++)
                    {
                        int i = ((y * 4 + 1 + (k >> 1) * 2) * W + x * 4 + 1 + (k & 1) * 2) * 4, o = Photo[i + 3];
                        a += o;
                        for (int m = 0; m < 3; m++) c[m] += Photo[i + m] * o;
                    }
                    for (int m = 0; m < 3; m++) pic[d + m] = Byte((float)((c[m] + sea[m] * (1020 - a)) / 1020));
                }
            Small = pic; SmallW = qw; SmallH = qh;
            SmallReady = true;
        }

        // 0.18.0 (cloudhaacker): the filled spots used to lie flat at the plain's height, which among mountains looks like a hole. Now
        // each is a sheet hung between the ground round it: the land's height at its edges, evenly in between, down to the water at a
        // shore. Never lower than the game's own flat filler, which it has to hide.
        private void Raise()
        {
            if (Tall == null) return;
            const int M = Mesh, Near = 5;
            const float Shore = 3f;
            int gw = qw / M + 1, gh = qh / M + 1;
            var h = new float[gw * gh];
            var floor = new float[gw * gh];
            var kind = new byte[gw * gh];                      // 0 nothing here, 1 known, 2 to work out
            var marked = new bool[gw * gh];
            var some = new List<float>();
            for (int y = 0; y < gh; y++)
                for (int x = 0; x < gw; x++)
                {
                    int g = y * gw + x, mark = 0, wet = 0;
                    some.Clear();
                    floor[g] = Unknown;
                    for (int j = Math.Max(0, y * M - Near); j <= Math.Min(qh - 1, y * M + Near); j++)
                        for (int i = Math.Max(0, x * M - Near); i <= Math.Min(qw - 1, x * M + Near); i++)
                        {
                            int q = j * qw + i;
                            float t = Tall[q];
                            bool inside = label[q] != 0 && label[q] != Sea;
                            if (Math.Abs(j - y * M) <= M / 2 && Math.Abs(i - x * M) <= M / 2)
                            {
                                if (inside) mark++;
                                if (label[q] == Sea) wet++;
                            }
                            if (t <= Unknown) continue;
                            if (inside) { if (Math.Abs(t - Plain) < 2.5f) floor[g] = Math.Max(floor[g], t + 0.5f); }
                            else if (label[q] != Sea) some.Add(t);
                        }
                    if (mark > 0) { kind[g] = 2; marked[g] = true; }
                    else if (some.Count >= 12)
                    {
                        some.Sort();
                        h[g] = Math.Max(Shore, some[some.Count / 4] + 0.5f);       // low in the range: the ground, not the trees on it
                        kind[g] = 1;
                    }
                }
            // Next to a spot with nothing there: the shore.
            for (int y = 0; y < gh; y++)
                for (int x = 0; x < gw; x++)
                {
                    int g = y * gw + x;
                    if (kind[g] != 0) continue;
                    bool by = x > 0 && marked[g - 1] || x < gw - 1 && marked[g + 1] || y > 0 && marked[g - gw] || y < gh - 1 && marked[g + gw];
                    if (by) { kind[g] = 1; h[g] = Shore; }
                }
            var free = new List<int>();
            for (int g = 0; g < kind.Length; g++) if (kind[g] == 2) { free.Add(g); h[g] = Math.Max(Plain + 0.5f, floor[g]); }
            for (int turn = 0; turn < 1500; turn++)
            {
                float most = 0f;
                foreach (int g in free)
                {
                    int x = g % gw, y = g / gw, n = 0;
                    float sum = 0f;
                    if (x > 0 && kind[g - 1] != 0) { sum += h[g - 1]; n++; }
                    if (x < gw - 1 && kind[g + 1] != 0) { sum += h[g + 1]; n++; }
                    if (y > 0 && kind[g - gw] != 0) { sum += h[g - gw]; n++; }
                    if (y < gh - 1 && kind[g + gw] != 0) { sum += h[g + gw]; n++; }
                    if (n == 0) continue;
                    float v = Math.Max(floor[g], h[g] + 1.7f * (sum / n - h[g]));
                    most = Math.Max(most, Math.Abs(v - h[g]));
                    h[g] = v;
                }
                if (most < 0.02f) break;
            }
            // A sheet's soft edge reaches a little past its spot: the values next to it go on outward.
            for (int ring = 0; ring < 3; ring++)
            {
                var more = new List<KeyValuePair<int, float>>();
                for (int y = 0; y < gh; y++)
                    for (int x = 0; x < gw; x++)
                    {
                        int g = y * gw + x, n = 0;
                        if (kind[g] != 0) continue;
                        float sum = 0f;
                        for (int j = Math.Max(0, y - 1); j <= Math.Min(gh - 1, y + 1); j++)
                            for (int i = Math.Max(0, x - 1); i <= Math.Min(gw - 1, x + 1); i++)
                                if (kind[j * gw + i] != 0) { sum += h[j * gw + i]; n++; }
                        if (n > 0) more.Add(new KeyValuePair<int, float>(g, sum / n));
                    }
                foreach (var p in more) { h[p.Key] = p.Value; kind[p.Key] = 1; }
            }
            float low = 999f, high = -999f;
            int up = 0;
            foreach (int g in free) { low = Math.Min(low, h[g]); high = Math.Max(high, h[g]); if (h[g] > Plain + 5f) up++; }
            for (int g = 0; g < kind.Length; g++) if (kind[g] == 0) h[g] = Plain + 0.5f;
            Drape = h; DrapeW = gw; DrapeH = gh;
            Log(string.Format(CultureInfo.InvariantCulture, "filled spots raised to meet the land: heights {0:0} to {1:0}, {2}% of them above the plain", low, high, free.Count > 0 ? up * 100 / free.Count : 0));
        }

        // ---- files ----

        private int Write(string dir, string note)
        {
            Directory.CreateDirectory(dir);
            CultureInfo inv = CultureInfo.InvariantCulture;
            var list = new StringBuilder();
            list.Append("# Map Haacks field picture, made by your own game (" + note + "): file, world x and z of left/top and right/bottom edge\r\n");
            list.Append("height 20\r\nborder " + Pad + " " + Tile + "\r\n");
            int step = Tile - 2 * Pad, n = 0, all = 4 * ((H + step - 1) / step) * ((W + step - 1) / step), done = 0;
            var t = new byte[Tile * Tile * 4];
            string[] kinds = { "under", "patch", "cover", "bed" };
            for (int layer = 0; layer < (Bed != null ? 4 : 3); layer++)
            {
                double ppu = layer == 3 ? Ppu / 2 : Ppu;
                for (int y = 0; y < (layer == 3 ? H / 2 : H); y += step)
                    for (int x = 0; x < (layer == 3 ? W / 2 : W); x += step)
                    {
                        Percent = 60 + 38 * done++ / all;
                        if (!Cut(layer, x - Pad, y - Pad, t)) continue;
                        string name = kinds[layer] + "_" + x / step + "_" + y / step + ".png";
                        WritePng(Path.Combine(dir, name), t, Tile, Tile);
                        list.AppendFormat(inv, "{0} {1} {2:0.0000} {3:0.0000} {4:0.0000} {5:0.0000}\r\n", kinds[layer], name, Left - x / ppu, Top + y / ppu, Left - (x + step) / ppu, Top + (y + step) / ppu);
                        n++;
                    }
            }
            // Small and in colour, 4 units a pixel: where land is, and how bright the picture is there.
            int lw = (int)Math.Round(W / Ppu / 4), lh = (int)Math.Round(H / Ppu / 4);
            var land = new byte[lw * lh * 4];
            for (int y = 0; y < lh; y++)
                for (int x = 0; x < lw; x++)
                {
                    int x0 = x * W / lw, x1 = (x + 1) * W / lw, y0 = y * H / lh, y1 = (y + 1) * H / lh, c = (x1 - x0) * (y1 - y0), i = (y * lw + x) * 4;
                    long r = 0, g = 0, b = 0, a = 0;
                    for (int py = y0; py < y1; py++)
                        for (int px = x0; px < x1; px++)
                        {
                            int p = (py * W + px) * 4, o = Photo[p + 3];
                            r += Photo[p] * o; g += Photo[p + 1] * o; b += Photo[p + 2] * o; a += o;
                        }
                    if (a == 0) continue;
                    land[i] = (byte)(r / a); land[i + 1] = (byte)(g / a); land[i + 2] = (byte)(b / a); land[i + 3] = (byte)(a / c);
                }
            WritePng(Path.Combine(dir, "land.png"), land, lw, lh);
            list.AppendFormat(inv, "land land.png {0:0.0000} {1:0.0000} 4\r\n", Left, Top);
            // Every spot's height, for the land round the towns: 16 bit, a tenth of a unit a step from -500, 0 = nothing seen.
            if (Tall != null)
            {
                var tops = new byte[Tall.Length * 2];
                for (int i = 0; i < Tall.Length; i++)
                {
                    int v = Tall[i] <= Unknown ? 0 : Math.Max(1, Math.Min(65535, (int)((Tall[i] + 500f) * 10f + 0.5f)));
                    tops[i * 2] = (byte)v; tops[i * 2 + 1] = (byte)(v >> 8);
                }
                File.WriteAllBytes(Path.Combine(dir, "heights.raw"), tops);
                list.AppendFormat(inv, "heights heights.raw {0:0.0000} {1:0.0000} {2:0.000000} {3} {4}\r\n", Left, Top, 4 / Ppu, qw, qh);
            }
            if (Drape != null)
            {
                var raw = new byte[Drape.Length * 4];
                Buffer.BlockCopy(Drape, 0, raw, 0, raw.Length);
                File.WriteAllBytes(Path.Combine(dir, "drape.raw"), raw);
                list.AppendFormat(inv, "drape drape.raw {0:0.0000} {1:0.0000} {2:0.000000} {3} {4}\r\n", Left, Top, Mesh * 4 / Ppu, DrapeW, DrapeH);
            }
            File.WriteAllText(Path.Combine(dir, "fieldfill.txt"), list.ToString());     // last: no list, no picture
            return n;
        }

        private bool Cut(int layer, int x0, int y0, byte[] t)
        {
            Array.Clear(t, 0, t.Length);
            bool any = false;
            int w = layer == 3 ? W / 2 : W, h = layer == 3 ? H / 2 : H;
            for (int y = 0; y < Tile; y++)
            {
                int py = y0 + y;
                if (py < 0 || py >= h) continue;
                for (int x = 0; x < Tile; x++)
                {
                    int px = x0 + x, i, d = (y * Tile + x) * 4;
                    if (px < 0 || px >= w) continue;
                    byte[] from = layer == 3 ? Bed : Photo;
                    if (layer == 0 || layer == 3) i = (py * w + px) * 4;
                    else { from = (layer == 1 ? patches : cover).At(px, py, false, out i); if (from == null) continue; }
                    if (from[i + 3] == 0) continue;
                    t[d] = from[i]; t[d + 1] = from[i + 1]; t[d + 2] = from[i + 2]; t[d + 3] = from[i + 3];
                    if (x >= Pad && y >= Pad && x < Tile - Pad && y < Tile - Pad) any = true;
                }
            }
            if (!any) return false;
            // Colour spread a little way under the see-through part, so soft edges don't turn dark.
            var state = new byte[Tile * Tile];
            for (int p = 0; p < state.Length; p++) if (t[p * 4 + 3] == 0) state[p] = 1;
            var edge = new List<int>();
            var known = new byte[Tile * Tile];
            for (int p = 0; p < known.Length; p++) if (state[p] == 0) known[p] = 1;
            for (int y = 0; y < Tile; y++) Spread(known, y * Tile, 1, Tile, 12, 1, 2);
            for (int x = 0; x < Tile; x++) Spread(known, x, Tile, Tile, 12, 2, 4);
            for (int p = 0; p < known.Length; p++) if (state[p] == 1 && (known[p] & 4) != 0) edge.Add(p);
            Inward(t, Tile, Tile, edge, state, 1, 12);
            return true;
        }

        internal static void WritePng(string path, byte[] rgba, int w, int h)
        {
            var raw = new MemoryStream();
            raw.WriteByte(0x78); raw.WriteByte(0x5E);
            uint a = 1, b = 0;
            using (var z = new DeflateStream(raw, CompressionMode.Compress, true))
            {
                var line = new byte[w * 4 + 1];
                for (int y = 0; y < h; y++)
                {
                    int s = y * w * 4;
                    line[0] = (byte)(y == 0 ? 0 : 2);        // each row as the difference from the one above
                    for (int i = 0; i < w * 4; i++) line[i + 1] = (byte)(rgba[s + i] - (y == 0 ? 0 : rgba[s + i - w * 4]));
                    z.Write(line, 0, line.Length);
                    for (int i = 0; i < line.Length; i++) { a += line[i]; b += a; if ((i & 2047) == 2047) { a %= 65521; b %= 65521; } }
                    a %= 65521; b %= 65521;
                }
            }
            uint sum = b << 16 | a;
            for (int k = 24; k >= 0; k -= 8) raw.WriteByte((byte)(sum >> k));
            using (var f = File.Create(path))
            {
                f.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
                Chunk(f, "IHDR", new byte[] { (byte)(w >> 24), (byte)(w >> 16), (byte)(w >> 8), (byte)w, (byte)(h >> 24), (byte)(h >> 16), (byte)(h >> 8), (byte)h, 8, 6, 0, 0, 0 });
                Chunk(f, "IDAT", raw.ToArray());
                Chunk(f, "IEND", new byte[0]);
            }
        }

        private static uint[] crcTable;
        private static void Chunk(Stream f, string type, byte[] data)
        {
            if (crcTable == null)
            {
                var t = new uint[256];
                for (uint i = 0; i < 256; i++) { uint c = i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; t[i] = c; }
                crcTable = t;
            }
            byte[] name = Encoding.ASCII.GetBytes(type);
            uint crc = 0xFFFFFFFFu;
            foreach (byte v in name) crc = crcTable[(crc ^ v) & 255] ^ (crc >> 8);
            foreach (byte v in data) crc = crcTable[(crc ^ v) & 255] ^ (crc >> 8);
            crc ^= 0xFFFFFFFFu;
            for (int k = 24; k >= 0; k -= 8) f.WriteByte((byte)(data.Length >> k));
            f.Write(name, 0, 4); f.Write(data, 0, data.Length);
            for (int k = 24; k >= 0; k -= 8) f.WriteByte((byte)(crc >> k));
        }

        // ---- small picture tools, all at a quarter of the photo's size ----

        private static int Clamp(int v, int lo, int hi) { return v < lo ? lo : v > hi ? hi : v; }
        private static byte Byte(float v) { return v <= 0f ? (byte)0 : v >= 254.5f ? (byte)255 : (byte)(v + 0.5f); }

        // The value of a quarter-size mask at a full-size pixel.
        private static float Sample(float[] a, int w, int h, int x, int y)
        {
            float fx = (x + 0.5f) / 4f - 0.5f, fy = (y + 0.5f) / 4f - 0.5f;
            if (fx < 0) fx = 0; if (fy < 0) fy = 0;
            int ix = (int)fx, iy = (int)fy;
            fx -= ix; fy -= iy;
            int jx = ix + 1 < w ? ix + 1 : w - 1, jy = iy + 1 < h ? iy + 1 : h - 1;
            if (ix >= w) ix = w - 1; if (iy >= h) iy = h - 1;
            float t = a[iy * w + ix] * (1 - fx) + a[iy * w + jx] * fx, b = a[jy * w + ix] * (1 - fx) + a[jy * w + jx] * fx;
            return t * (1 - fy) + b * fy;
        }

        // Average over before + 1 + after pixels each way. Past the edge: the edge pixel again, or nothing.
        private float[] Box(float[] a, int before, int after, bool repeat)
        {
            var t = new float[a.Length]; var o = new float[a.Length];
            for (int y = 0; y < qh; y++) BoxLine(a, t, y * qw, 1, qw, before, after, repeat);
            for (int x = 0; x < qw; x++) BoxLine(t, o, x, qw, qh, before, after, repeat);
            return o;
        }

        private static void BoxLine(float[] a, float[] o, int start, int step, int n, int before, int after, bool repeat)
        {
            double sum = 0;
            for (int i = -before; i <= after; i++) if (repeat || i >= 0 && i < n) sum += a[start + Clamp(i, 0, n - 1) * step];
            for (int i = 0; i < n; i++)
            {
                o[start + i * step] = (float)(sum / (before + after + 1));
                int add = i + after + 1, drop = i - before;
                if (repeat || add < n) sum += a[start + Clamp(add, 0, n - 1) * step];
                if (repeat || drop >= 0) sum -= a[start + Clamp(drop, 0, n - 1) * step];
            }
        }

        private float[] Blur(float[] a, float sigma) { return Blur(a, sigma, qw, qh); }

        private static float[] Blur(float[] a, float sigma, int w, int h)
        {
            int r = (int)Math.Ceiling(sigma * 3.5f);
            var k = new float[r + 1];
            float all = 0;
            for (int i = 0; i <= r; i++) { k[i] = (float)Math.Exp(-i * i / (2.0 * sigma * sigma)); all += i == 0 ? k[i] : 2 * k[i]; }
            for (int i = 0; i <= r; i++) k[i] /= all;
            var t = new float[a.Length]; var o = new float[a.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int p = y * w;
                    float s = a[p + x] * k[0];
                    for (int i = 1; i <= r; i++) s += (a[p + (x - i < 0 ? 0 : x - i)] + a[p + (x + i >= w ? w - 1 : x + i)]) * k[i];
                    t[p + x] = s;
                }
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float s = t[y * w + x] * k[0];
                    for (int i = 1; i <= r; i++) s += (t[(y - i < 0 ? 0 : y - i) * w + x] + t[(y + i >= h ? h - 1 : y + i) * w + x]) * k[i];
                    o[y * w + x] = s;
                }
            return o;
        }

        // Grows (or shrinks) the ones in a mask by r pixels, square.
        private float[] Grow(float[] a, int r, bool grow)
        {
            var t = new float[a.Length]; var o = new float[a.Length];
            for (int pass = 0; pass < 2; pass++)
            {
                float[] from = pass == 0 ? a : t, to = pass == 0 ? t : o;
                for (int y = 0; y < qh; y++)
                    for (int x = 0; x < qw; x++)
                    {
                        float v = from[y * qw + x];
                        for (int i = -r; i <= r; i++)
                        {
                            int nx = pass == 0 ? x + i : x, ny = pass == 0 ? y : y + i;
                            if (nx < 0 || ny < 0 || nx >= qw || ny >= qh) continue;
                            float n = from[ny * qw + nx];
                            if (grow ? n > v : n < v) v = n;
                        }
                        to[y * qw + x] = v;
                    }
            }
            return o;
        }
    }
}
