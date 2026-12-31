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
        public byte[] Land; public float LandX, LandZ, LandCell; public int LandW, LandH;

        // The town on the field: field = S * turn(R) * town + (Tx, Tz).
        public float S = 1f, R, Tx, Tz;
        // The town: how far each spot is outside its walls (0 inside), and its own ground's height (None = no ground there).
        public float MinX, MinZ, Cell = 1f; public int GW, GH;
        public float[] Out, Ground;
        public float OffIfUnknown = 30.3f;                  // field height = S * town height + Off

        // The square, in field units.
        public float X0, Z0, Size; public int N;

        // Results: heights in the town's space, (N + 1) squared, rows by z.
        public float[] Y; public float Off; public int Compared; public float Low, High;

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

        // The town's own ground: the highest within reach, outside the walls only.
        private float GroundNear(float x, float z, float reach)
        {
            float best = None;
            int i0 = (int)Math.Floor((x - reach - MinX) / Cell), i1 = (int)Math.Floor((x + reach - MinX) / Cell);
            int j0 = (int)Math.Floor((z - reach - MinZ) / Cell), j1 = (int)Math.Floor((z + reach - MinZ) / Cell);
            for (int j = Math.Max(0, j0); j <= Math.Min(GH - 1, j1); j++)
                for (int i = Math.Max(0, i0); i <= Math.Min(GW - 1, i1); i++)
                    if (Out[j * GW + i] > 0f && Ground[j * GW + i] > best) best = Ground[j * GW + i];
            return best;
        }

        // The field's land: low in the range of what is measured round the spot, so the ground and not the trees on it.
        private float Field(float x, float z, List<int> some)
        {
            float d = Filled(x, z);
            if (d > None) return d;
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

        public void Run()
        {
            int n = N + 1;
            float step = Size / N;
            var h = new float[n * n];
            var away = new float[n * n];
            var own = new float[n * n];                         // the town's ground there, still in its own height
            var some = new List<int>();
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    int k = j * n + i;
                    float fx = X0 + i * step, fz = Z0 + j * step, x, z;
                    ToTown(fx, fz, out x, out z);
                    h[k] = Field(fx, fz, some);
                    away[k] = Outside(x, z);
                    own[k] = away[k] < 80f ? GroundNear(x, z, 0.6f * step / S + 1f) : None;
                }

            // The two maps don't share a height: the usual difference where both have ground, clear of the walls.
            var diffs = new List<float>();
            for (int k = 0; k < h.Length; k++)
                if (own[k] > None && away[k] > Free && away[k] < 40f && h[k] > SeaY + 1f) diffs.Add(h[k] - S * own[k]);
            Compared = diffs.Count;
            diffs.Sort();
            Off = diffs.Count >= 12 ? diffs[diffs.Count / 2] : OffIfUnknown;

            // Close to the walls: at the rim the town's ground, further out the field's, evenly in between and never under the town's ground.
            var floor = new float[n * n];
            var free = new List<int>();
            for (int k = 0; k < h.Length; k++)
            {
                floor[k] = own[k] > None ? S * own[k] + Off + Over : None;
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
            var up = new float[n * n];
            for (int k = 0; k < h.Length; k++) up[k] = floor[k] > None ? Math.Max(0f, floor[k] - h[k]) : 0f;
            float fall = 0.35f * step, slant = fall * 1.4142f;
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    int k = j * n + i;
                    if (i > 0) up[k] = Math.Max(up[k], up[k - 1] - fall);
                    if (j > 0) up[k] = Math.Max(up[k], up[k - n] - fall);
                    if (i > 0 && j > 0) up[k] = Math.Max(up[k], up[k - n - 1] - slant);
                    if (i < N && j > 0) up[k] = Math.Max(up[k], up[k - n + 1] - slant);
                }
            for (int j = N; j >= 0; j--)
                for (int i = N; i >= 0; i--)
                {
                    int k = j * n + i;
                    if (i < N) up[k] = Math.Max(up[k], up[k + 1] - fall);
                    if (j < N) up[k] = Math.Max(up[k], up[k + n] - fall);
                    if (i < N && j < N) up[k] = Math.Max(up[k], up[k + n + 1] - slant);
                    if (i > 0 && j < N) up[k] = Math.Max(up[k], up[k + n - 1] - slant);
                }

            Y = new float[n * n];
            Low = float.MaxValue; High = float.MinValue;
            for (int k = 0; k < h.Length; k++)
            {
                float v = h[k] + up[k];
                if (away[k] > 0f) { Low = Math.Min(Low, v); High = Math.Max(High, v); }
                Y[k] = (v - Off) / S;
            }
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
