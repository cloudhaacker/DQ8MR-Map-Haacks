// How the land round a town lies, worked out from the heights the field picture was measured with. Map Haacks 0.19.0. No Unity in here,
// so it runs on a background thread and can be tried outside the game (tools/mapart/landshape_test).
//
// The town and the field are two separate maps of the game. The field's land is brought into the town's own space (the inverse of the
// town's place on the field), as a square grid of heights. Close to the walls the field's measured heights are those of its own small
// model of the town, so they are left out there and worked out from both sides instead: the town's own ground at the walls, the field's
// land further out. Everywhere the town's own ground still reaches, the land stays a little above it, so it covers it.
using System;
using System.Collections.Generic;

namespace DualScreenBridge
{
    internal sealed class LandShape
    {
        public const float None = -9999f;

        // The field's heights: 16 bit, (value / 10) - 500, 0 = nothing seen; rows from Top (z growing), columns from Left (x falling).
        public byte[] Tops; public float Left, Top, TopCell; public int TopW, TopH;
        // The heights of the filled spots (FieldPaint.Raise); 20.5 where there are none.
        public float[] Drape; public float DrapeX, DrapeZ, DrapeCell; public int DrapeW, DrapeH;
        public float Plain = 20f, SeaY = 0.9f;
        // Where land is: 0 to 255, rows from LandZ.
        public byte[] Land, LandRgb; public float LandX, LandZ, LandCell; public int LandW, LandH;

        // The town on the field: field = S * turn(R) * town + (Tx, Tz).
        public float S = 1f, R, Tx, Tz;
        // The town: how far each spot is outside its walls (0 inside), and its own ground's height (None = no ground there).
        public float MinX, MinZ, Cell = 1f; public int GW, GH;
        public float[] Out, Ground;
        public float OffIfUnknown = 30.3f;                  // field height = S * town height + Off

        // The square, in field units.
        public float X0, Z0, Size; public int N;

        // Results: heights in the town's space, (N + 1) squared, rows by z.
        public float[] Y, Under; public float Off;             // Y: over the town's own ground (from above); Under: below it (while walking)
        public int Compared; public float Low, High;

        private const float Free = 9f, Rim = 3f, Over = 0.6f;

        public void ToTown(float fx, float fz, out float x, out float z)
        {
            double r = -R * Math.PI / 180, c = Math.Cos(r), s = Math.Sin(r), a = (fx - Tx) / S, b = (fz - Tz) / S;
            x = (float)(a * c - b * s); z = (float)(a * s + b * c);
        }

        // Town units outside the walls; past the measured part the way to it is added.
        private float Outside(float x, float z)
        {
            float u = (x - MinX) / Cell - 0.5f, v = (z - MinZ) / Cell - 0.5f;
            float cu = Math.Max(0f, Math.Min(GW - 1f, u)), cv = Math.Max(0f, Math.Min(GH - 1f, v));
            float past = (float)Math.Sqrt((u - cu) * (u - cu) + (v - cv) * (v - cv)) * Cell;
            return Out[(int)(cv + 0.5f) * GW + (int)(cu + 0.5f)] + past;
        }

        private bool[] walled;

        // The town's own ground: the highest (or lowest) within reach, outside the walls only.
        private float GroundNear(float x, float z, float reach, bool lowest)
        {
            float best = None;
            int i0 = (int)Math.Floor((x - reach - MinX) / Cell), i1 = (int)Math.Floor((x + reach - MinX) / Cell);
            int j0 = (int)Math.Floor((z - reach - MinZ) / Cell), j1 = (int)Math.Floor((z + reach - MinZ) / Cell);
            for (int j = Math.Max(0, j0); j <= Math.Min(GH - 1, j1); j++)
                for (int i = Math.Max(0, i0); i <= Math.Min(GW - 1, i1); i++)
                    {
                        float g = Ground[j * GW + i];
                        if (Out[j * GW + i] > 0f && g > None && (walled == null || !walled[j * GW + i]) && (best <= None || (lowest ? g < best : g > best))) best = g;
                    }
            return best;
        }

        // The field's land: low in the range of what is measured round the spot, so the ground and not the trees on it.
        private float Field(float x, float z, List<int> some)
        {
            some.Clear();
            int ci = (int)((Left - x) / TopCell), cj = (int)((z - Top) / TopCell), reach = Math.Max(1, (int)(5f / TopCell + 0.5f)), all = 0;
            for (int j = cj - reach; j <= cj + reach; j++)
                for (int i = ci - reach; i <= ci + reach; i++)
                {
                    all++;
                    if (i < 0 || j < 0 || i >= TopW || j >= TopH) continue;
                    int k = (j * TopW + i) * 2, v = Tops[k] | Tops[k + 1] << 8;
                    if (v > 0) some.Add(v);
                }
            if (some.Count * 4 >= all)
            {
                some.Sort();
                return Math.Max(SeaY, some[some.Count / 4] / 10f - 500f);
            }
            int li = (int)Math.Floor((LandX - x) / LandCell), lj = (int)Math.Floor((z - LandZ) / LandCell);
            bool land = Land != null && li >= 0 && lj >= 0 && li < LandW && lj < LandH && Land[lj * LandW + li] >= 128;
            return land ? Plain + 0.5f : SeaY;
        }

        private float Filled(float x, float z)
        {
            if (Drape == null) return None;
            float u = (DrapeX - x) / DrapeCell, v = (z - DrapeZ) / DrapeCell;
            int i = (int)Math.Floor(u), j = (int)Math.Floor(v);
            if (i < 0 || j < 0 || i + 1 >= DrapeW || j + 1 >= DrapeH) return None;
            int at = j * DrapeW + i;
            float a = Drape[at], b = Drape[at + 1], c = Drape[at + DrapeW], d = Drape[at + DrapeW + 1], none = Plain + 0.5f;
            if (Math.Abs(a - none) < 0.001f || Math.Abs(b - none) < 0.001f || Math.Abs(c - none) < 0.001f || Math.Abs(d - none) < 0.001f) return None;
            u -= i; v -= j;
            return (a + (b - a) * u) * (1f - v) + (c + (d - c) * u) * v;
        }

        // Trees off the land (0.20.0): seen from the town, each stood there as a little green hill. The lowest within reach, then the highest
        // of those within reach: whatever is narrower than twice the reach goes, hills and cliffs stay where they are.
        private void Clear(int reach)
        {
            var a = new int[TopW * TopH];
            for (int i = 0; i < a.Length; i++)
            {
                a[i] = Tops[i * 2] | Tops[i * 2 + 1] << 8;
                // Where the game has nothing or only its flat filler: the filled spot's own height (FieldPaint.Raise).
                float h = a[i] / 10f - 500f;
                if (a[i] != 0 && Math.Abs(h - Plain) >= 2.5f) continue;
                float d = Filled(Left - (i % TopW + 0.5f) * TopCell, Top + (i / TopW + 0.5f) * TopCell);
                if (d > None && (a[i] == 0 || d > h + 2.5f)) a[i] = (int)((d + 500f) * 10f + 0.5f);
            }
            for (int pass = 0; pass < 4; pass++)
            {
                bool low = pass < 2, across = pass % 2 == 0;
                int lines = across ? TopH : TopW, len = across ? TopW : TopH, step = across ? 1 : TopW;
                var line = new int[len];
                for (int n = 0; n < lines; n++)
                {
                    int at = across ? n * TopW : n;
                    for (int i = 0; i < len; i++) line[i] = a[at + i * step];
                    for (int i = 0; i < len; i++)
                    {
                        if (line[i] == 0) continue;                     // nothing was seen there
                        int v = line[i];
                        for (int k = Math.Max(0, i - reach); k <= Math.Min(len - 1, i + reach); k++)
                            if (line[k] != 0 && (low ? line[k] < v : line[k] > v)) v = line[k];
                        a[at + i * step] = v;
                    }
                }
            }
            for (int i = 0; i < a.Length; i++) { Tops[i * 2] = (byte)a[i]; Tops[i * 2 + 1] = (byte)(a[i] >> 8); }
        }

        public void Run()
        {
            walled = null;
            int n = N + 1;
            float step = Size / N;
            var h = new float[n * n];
            var away = new float[n * n];
            var plain = new float[n * n];                       // the field as measured, trees and all, for comparing the two maps
            var own = new float[n * n];                         // the town's ground there, still in its own height
            var deep = new float[n * n];                        // and its lowest nearby
            var some = new List<int>();
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    int k = j * n + i;
                    float fx = X0 + i * step, fz = Z0 + j * step, x, z;
                    ToTown(fx, fz, out x, out z);
                    away[k] = Outside(x, z);
                    plain[k] = away[k] < 40f ? Field(fx, fz, some) : 0f;
                    own[k] = away[k] < 80f ? GroundNear(x, z, 0.6f * step / S + 1f, false) : None;
                    deep[k] = own[k] > None ? GroundNear(x, z, step / S + 1f, true) : None;
                }

            // The two maps don't share a height: the usual difference where both have ground, clear of the walls.
            var diffs = new List<float>();
            for (int k = 0; k < h.Length; k++)
                if (own[k] > None && away[k] > Free && away[k] < 40f && plain[k] > SeaY + 1f) diffs.Add(plain[k] - S * own[k]);
            Compared = diffs.Count;
            diffs.Sort();
            Off = diffs.Count >= 12 ? diffs[diffs.Count / 2] : OffIfUnknown;

            // The trees go only now: without them the comparison above came out 3 too low, and all the land 3 too high (0.21.0).
            Clear((int)(14f / TopCell + 0.5f));
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++) h[j * n + i] = Field(X0 + i * step, Z0 + j * step, some);

            // Close to the walls: at the rim the town's ground, further out the field's, evenly in between and never under the town's ground.
            bool[] shut = Shut(some);
            walled = shut;                                      // from here on without the walls' tops and what they shut in
            var closed = new bool[n * n];
            var floor = new float[n * n];
            var free = new List<int>();
            for (int k = 0; k < h.Length; k++)
            {
                float tx, tz;
                ToTown(X0 + k % n * step, Z0 + k / n * step, out tx, out tz);
                int gi = (int)Math.Floor((tx - MinX) / Cell), gj = (int)Math.Floor((tz - MinZ) / Cell);
                closed[k] = away[k] <= 0f || gi >= 0 && gj >= 0 && gi < GW && gj < GH && shut[gj * GW + gi];
                if (own[k] > None && !closed[k]) own[k] = GroundNear(tx, tz, 0.6f * step / S + 1f, false);
                floor[k] = own[k] > None ? S * own[k] + Off + Over : None;
                if (closed[k]) floor[k] = None;
                if (away[k] >= Free) continue;
                if (away[k] > 0f && away[k] < Rim && floor[k] > None) { h[k] = floor[k]; continue; }
                free.Add(k);
            }
            for (int turn = 0; turn < 600; turn++)
            {
                float most = 0f;
                foreach (int k in free)
                {
                    int i = k % n, j = k / n, c = 0;
                    float sum = 0f;
                    if (i > 0) { sum += h[k - 1]; c++; }
                    if (i < N) { sum += h[k + 1]; c++; }
                    if (j > 0) { sum += h[k - n]; c++; }
                    if (j < N) { sum += h[k + n]; c++; }
                    float v = Math.Max(floor[k], h[k] + 1.6f * (sum / c - h[k]));
                    most = Math.Max(most, Math.Abs(v - h[k]));
                    h[k] = v;
                }
                if (most < 0.02f) break;
            }

            // Where the town's own ground lies above the field's land, the land comes up over it and falls off gently past its edge.
            // And the other way round for walking about: down under it, so the town's own ground shows as far as it goes.
            var up = new float[n * n];
            var down = new float[n * n];
            for (int k = 0; k < h.Length; k++)
            {
                up[k] = floor[k] > None ? Math.Max(0f, floor[k] - h[k]) : 0f;
                down[k] = deep[k] > None ? Math.Max(0f, h[k] - (S * deep[k] + Off - Over)) : 0f;
            }
            Ease(up, n, 0.35f * step);
            Ease(down, n, 0.35f * step);

            Y = new float[n * n];
            Under = new float[n * n];
            Low = float.MaxValue; High = float.MinValue;
            for (int k = 0; k < h.Length; k++)
            {
                float v = h[k] + up[k];
                if (away[k] > 0f) { Low = Math.Min(Low, v); High = Math.Max(High, v); }
                if (closed[k] && deep[k] > None) v = Math.Min(v, S * deep[k] + Off - 1.5f);      // under the paving inside the walls
                Y[k] = (v - Off) / S;
                Under[k] = (h[k] - down[k] - Off) / S;
            }
        }

        // Which of the town's ground, metre by metre, is a wall's top or shut in behind one (0.22.0). By Farebury's front gate the ramparts are
        // part of the ground's model and stand outside the outline of the streets: the land climbed over them. A top is ground
        // that steps up sheer, or lies far above the field's land; the shut-in part is what can't be reached from outside through gaps wider than a gate.
        private const float High2 = 6.5f;
        private bool[] Shut(List<int> some)
        {
            const int Gate = 5;
            var top = new bool[GW * GH];
            var near = new bool[GW * GH];
            for (int j = 0; j < GH; j++)
                for (int i = 0; i < GW; i++)
                {
                    int k = j * GW + i;
                    if (Out[k] <= 0f) { near[k] = true; continue; }
                    if (Out[k] > 25f || Ground[k] <= None) continue;
                    double r = R * Math.PI / 180, c = Math.Cos(r), s = Math.Sin(r), x = MinX + (i + 0.5) * Cell, z = MinZ + (j + 0.5) * Cell;
                    float fx = (float)(S * (x * c - z * s) + Tx), fz = (float)(S * (x * s + z * c) + Tz);
                    if (S * Ground[k] + Off <= SeaY + 2.5f) continue;
                    float low = Ground[k];
                    for (int b = Math.Max(0, j - 3); b <= Math.Min(GH - 1, j + 3); b++)
                        for (int a = Math.Max(0, i - 3); a <= Math.Min(GW - 1, i + 3); a++)
                            if (Ground[b * GW + a] > None && (a - i) * (a - i) + (b - j) * (b - j) <= 10) low = Math.Min(low, Ground[b * GW + a]);
                    // The highest close by: on a slope the numbers are the low side's.
                    float land = Math.Max(Math.Max(Field(fx - 5f, fz, some), Field(fx + 5f, fz, some)), Math.Max(Field(fx, fz - 5f, some), Field(fx, fz + 5f, some)));
                    if (S * Ground[k] + Off <= land + (Ground[k] - low > 4.5f ? -1f : High2)) continue;      // a sheer step up, or just far above
                    top[k] = true;
                    for (int b = Math.Max(0, j - Gate); b <= Math.Min(GH - 1, j + Gate); b++)
                        for (int a = Math.Max(0, i - Gate); a <= Math.Min(GW - 1, i + Gate); a++)
                            if ((a - i) * (a - i) + (b - j) * (b - j) <= Gate * Gate) near[b * GW + a] = true;
                }
            // From outside as far as it goes, then the last steps up to the walls.
            var steps = new int[GW * GH];
            var queue = new Queue<int>();
            for (int k = 0; k < near.Length; k++) if (!near[k] && Out[k] > 14f) { steps[k] = 1; queue.Enqueue(k); }
            while (queue.Count > 0)
            {
                int k = queue.Dequeue(), i = k % GW, j = k / GW;
                for (int q = 0; q < 4; q++)
                {
                    int a = i + (q == 0 ? 1 : q == 1 ? -1 : 0), b = j + (q == 2 ? 1 : q == 3 ? -1 : 0), t = b * GW + a;
                    if (a < 0 || b < 0 || a >= GW || b >= GH || steps[t] > 0 || near[t]) continue;
                    steps[t] = 1; queue.Enqueue(t);
                }
            }
            for (int k = 0; k < steps.Length; k++) if (steps[k] == 1) queue.Enqueue(k);
            while (queue.Count > 0)
            {
                int k = queue.Dequeue(), i = k % GW, j = k / GW;
                if (steps[k] > Gate + 1) continue;
                for (int q = 0; q < 4; q++)
                {
                    int a = i + (q == 0 ? 1 : q == 1 ? -1 : 0), b = j + (q == 2 ? 1 : q == 3 ? -1 : 0), t = b * GW + a;
                    if (a < 0 || b < 0 || a >= GW || b >= GH || steps[t] > 0 || top[t] || Out[t] <= 0f) continue;
                    steps[t] = steps[k] + 1; queue.Enqueue(t);
                }
            }
            // Only by walls: nothing is shut in where there are none.
            var shut = new bool[GW * GH];
            for (int k = 0; k < shut.Length; k++) shut[k] = Out[k] <= 0f || top[k] || near[k] && steps[k] == 0;
            return shut;
        }

        // Each value reaches its neighbours, less by fall for every step away.
        private static void Ease(float[] v, int n, float fall)
        {
            float slant = fall * 1.4142f;
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    int k = j * n + i;
                    if (i > 0) v[k] = Math.Max(v[k], v[k - 1] - fall);
                    if (j > 0) v[k] = Math.Max(v[k], v[k - n] - fall);
                    if (i > 0 && j > 0) v[k] = Math.Max(v[k], v[k - n - 1] - slant);
                    if (i < n - 1 && j > 0) v[k] = Math.Max(v[k], v[k - n + 1] - slant);
                }
            for (int j = n - 1; j >= 0; j--)
                for (int i = n - 1; i >= 0; i--)
                {
                    int k = j * n + i;
                    if (i < n - 1) v[k] = Math.Max(v[k], v[k + 1] - fall);
                    if (j < n - 1) v[k] = Math.Max(v[k], v[k + n] - fall);
                    if (i < n - 1 && j < n - 1) v[k] = Math.Max(v[k], v[k + n + 1] - slant);
                    if (i > 0 && j < n - 1) v[k] = Math.Max(v[k], v[k + n - 1] - slant);
                }
        }

        // The whole continent, coarse: heights in the town's space for a square of its own. After Run.
        public float[] Wide(float wx, float wz, float size, int cells)
        {
            int n = cells + 1;
            var y = new float[n * n];
            var some = new List<int>();
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++) y[j * n + i] = (Field(wx + i * size / cells, wz + j * size / cells, some) - Off) / S;
            return y;
        }

        // Its picture from land.png, open sea filled in: RGB rows by z, columns by x.
        public byte[] WidePicture(float wx, float wz, float size, int px, int seaR, int seaG, int seaB)
        {
            var o = new byte[px * px * 3];
            for (int y = 0; y < px; y++)
                for (int x = 0; x < px; x++)
                {
                    float u = (LandX - (wx + (x + 0.5f) * size / px)) / LandCell - 0.5f, v = (wz + (y + 0.5f) * size / px - LandZ) / LandCell - 0.5f;
                    int i = (int)Math.Floor(u), j = (int)Math.Floor(v), d = (y * px + x) * 3;
                    u -= i; v -= j;
                    float r = 0, g = 0, b = 0, a = 0;
                    for (int q = 0; q < 4; q++)
                    {
                        int li = i + (q & 1), lj = j + (q >> 1);
                        if (li < 0 || lj < 0 || li >= LandW || lj >= LandH) continue;
                        int k = lj * LandW + li;
                        float w = ((q & 1) == 0 ? 1f - u : u) * (q < 2 ? 1f - v : v) * Land[k] / 255f;
                        r += w * LandRgb[k * 3]; g += w * LandRgb[k * 3 + 1]; b += w * LandRgb[k * 3 + 2]; a += w;
                    }
                    o[d] = (byte)(r + seaR * (1f - a) + 0.5f); o[d + 1] = (byte)(g + seaG * (1f - a) + 0.5f); o[d + 2] = (byte)(b + seaB * (1f - a) + 0.5f);
                }
            return o;
        }

        // The grid's triangles from the furthest to the nearest as seen from above spot (ci, cj) of the grid. The land is drawn without
        // writing depth, so a nearer hill has to come after the land behind it: rows toward the camera's row, in each row toward its column.
        public static void Order(int[] tri, int n, int ci, int cj)
        {
            int at = 0;
            for (int row = 0; row < 2; row++)
                for (int j = row == 0 ? 0 : n - 1; row == 0 ? j < Math.Min(n, cj) : j >= Math.Max(0, cj); j += row == 0 ? 1 : -1)
                    for (int col = 0; col < 2; col++)
                        for (int i = col == 0 ? 0 : n - 1; col == 0 ? i < Math.Min(n, ci) : i >= Math.Max(0, ci); i += col == 0 ? 1 : -1)
                        {
                            int a = j * (n + 1) + i, b = a + n + 1;
                            tri[at++] = a; tri[at++] = b; tri[at++] = b + 1;
                            tri[at++] = a; tri[at++] = b + 1; tri[at++] = a + 1;
                        }
        }
    }
}
