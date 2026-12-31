// Tries the mod's LandShape.cs outside the game on made-up land: a plain at 20 with a hill, sea in one corner, and a round town whose own
// ground lies 10 below the field's numbers. Written by Claude. See run.sh.
using System;
using System.Collections.Generic;
namespace DualScreenBridge
{
    internal static class Test
    {
        private static int bad;
        private static void Check(bool ok, string what) { Console.WriteLine((ok ? "ok    " : "WRONG ") + what); if (!ok) bad++; }

        private static float Real(float x, float z)             // the made-up field, field units
        {
            float d = (float)Math.Sqrt((x + 1400) * (x + 1400) + (z + 1200) * (z + 1200));
            float hill = Math.Max(0f, 90f - d * 0.6f);
            if (x < -1900 && z < -1600) return 0f;
            return 20f + hill;
        }

        private static int Main()
        {
            var s = new LandShape { Left = -1000, Top = -1800, TopCell = 1.6667f, TopW = 720, TopH = 600, S = 1.0586f, R = 37.27f, Tx = -1590.14f, Tz = -1308.86f, N = 160, Size = 800 };
            s.Tops = new byte[s.TopW * s.TopH * 2];
            for (int j = 0; j < s.TopH; j++)
                for (int i = 0; i < s.TopW; i++)
                {
                    float x = s.Left - (i + 0.5f) * s.TopCell, z = s.Top + (j + 0.5f) * s.TopCell, h = Real(x, z), tx, tz;
                    if (h <= 0f) continue;
                    s.ToTown(x, z, out tx, out tz);
                    float r = (float)Math.Sqrt(tx * tx + tz * tz);
                    if (r < 53) h = 60;                              // the field's own model of the town: walls and roofs
                    int v = (int)((h + 500) * 10 + 0.5f), k = (j * s.TopW + i) * 2;
                    s.Tops[k] = (byte)v; s.Tops[k + 1] = (byte)(v >> 8);
                }
            s.MinX = -70; s.MinZ = -80; s.GW = 140; s.GH = 160;
            s.Out = new float[s.GW * s.GH]; s.Ground = new float[s.GW * s.GH];
            const float off = 10f;
            for (int j = 0; j < s.GH; j++)
                for (int i = 0; i < s.GW; i++)
                {
                    float x = s.MinX + i + 0.5f, z = s.MinZ + j + 0.5f, r = (float)Math.Sqrt(x * x + z * z);
                    s.Out[j * s.GW + i] = Math.Max(0f, r - 50f);
                    double c = Math.Cos(s.R * Math.PI / 180), n = Math.Sin(s.R * Math.PI / 180);
                    float fx = (float)(s.S * (x * c - z * n)) + s.Tx, fz = (float)(s.S * (x * n + z * c)) + s.Tz;
                    s.Ground[j * s.GW + i] = (Real(fx, fz) - off) / s.S + (x > 60 ? 4f : 0f);      // one side of the town's ground lies higher
                }
            s.X0 = s.Tx - 400; s.Z0 = s.Tz - 400;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            s.Run();
            Console.WriteLine("took " + watch.ElapsedMilliseconds + " ms, offset " + s.Off + " from " + s.Compared + " spots, heights " + s.Low + " to " + s.High);
            Check(Math.Abs(s.Off - off) < 1f, "offset between the two maps found");
            float worst = 0, under = -999, bump = 0; int m = s.N + 1;
            for (int j = 0; j < m; j++)
                for (int i = 0; i < m; i++)
                {
                    float fx = s.X0 + i * 5f, fz = s.Z0 + j * 5f, x, z;
                    s.ToTown(fx, fz, out x, out z);
                    float r = (float)Math.Sqrt(x * x + z * z), y = s.Y[j * m + i] * s.S + s.Off, real = Real(fx, fz);
                    if (r > 130 && real > 0) worst = Math.Max(worst, Math.Abs(y - real));
                    int gi = (int)Math.Floor(x - s.MinX), gj = (int)Math.Floor(z - s.MinZ);
                    if (r > 51 && gi >= 0 && gj >= 0 && gi < s.GW && gj < s.GH) under = Math.Max(under, s.Ground[gj * s.GW + gi] - s.Y[j * m + i]);
                    if (r > 51 && r < 58 && x < 50) bump = Math.Max(bump, y - real);
                }
            Check(worst < 6f, "far land keeps its height (off by at most " + worst + ")");
            Check(under < 0f, "never under the town's own ground (by " + under + ")");
            Check(bump < 8f, "the small model's walls left no bump (at most " + bump + ")");
            foreach (int[] c in new[] { new[] { 5, 3 }, new[] { -4, 200 }, new[] { 0, 12 }, new[] { 200, -7 } })
            {
                const int q = 12;
                var t = new int[q * q * 6];
                for (int i = 0; i < t.Length; i++) t[i] = -1;
                LandShape.Order(t, q, c[0], c[1]);
                var seen = new HashSet<int>(); bool right = true; int rowWas = int.MaxValue, colWas = int.MaxValue;
                for (int k = 0; k < t.Length; k += 6)              // never a square after one that lies nearer
                {
                    int i = t[k] % (q + 1), j = t[k] / (q + 1), side = j < c[1] ? 0 : 1;
                    if (!seen.Add(t[k])) right = false;
                    int dj = side == 0 ? c[1] - 1 - j : j - c[1], di = i < c[0] ? c[0] - 1 - i : i - c[0], left = i < c[0] ? 0 : 1;
                    int row = (1 - side) * 1000 + dj, col = (1 - left) * 1000 + di;
                    if (row > rowWas || row == rowWas && col > colWas) right = false;
                    rowWas = row; colWas = col;
                }
                Check(right && seen.Count == q * q, "every square once, camera at " + c[0] + "," + c[1]);
            }
            return bad;
        }
    }
}
