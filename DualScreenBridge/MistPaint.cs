// Paints the purple cloud bank for CastleMist: puffs seen from above, no Unity in here so it can be tried outside the game.
// Map Haacks 0.18.5. Idea: cloudhaacker; code: Claude (AI).
using System;

namespace DualScreenBridge
{
    internal static class MistPaint
    {
        // One round layer, RGBA, n x n. r, g, b: the middle colour of the game's own sheets. Each seed gives another cloud.
        internal static byte[] Layer(int n, int seed, float r, float g, float b, float thick)
        {
            var h = new float[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = x / (float)n, v = y / (float)n;
                    // Bent a little first, so the puffs don't stand in rows.
                    float bu = u + (Soft(u * 4f, v * 4f, seed + 11) - 0.5f) * 0.16f, bv = v + (Soft(u * 4f, v * 4f, seed + 12) - 0.5f) * 0.16f;
                    h[y * n + x] = 0.6f * Puff(bu * 4.2f, bv * 4.2f, seed) + 0.26f * Puff(bu * 9f, bv * 9f, seed + 1) + 0.14f * Puff(bu * 18f, bv * 18f, seed + 2);
                }
            var pic = new byte[n * n * 4];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f, far = (float)Math.Sqrt(u * u + v * v);
                    float ragged = Soft(u * 1.7f + 9f, v * 1.7f + 9f, seed + 5) * 0.55f + Soft(u * 4f + 9f, v * 4f + 9f, seed + 6) * 0.3f + Soft(u * 9f + 9f, v * 9f + 9f, seed + 7) * 0.15f;
                    float here = h[y * n + x], rim = Step((1.1f - far - (1f - ragged) * 0.75f) / 0.55f) * Step((0.99f - far) / 0.2f);
                    float full = rim * (0.35f * rim + 0.65f * Step((here - 0.3f + rim * 0.2f) / 0.4f));
                    // Lit from the upper left, as the game's hills are on the map.
                    int x0 = Math.Max(0, x - 4), x1 = Math.Min(n - 1, x + 4), y0 = Math.Max(0, y - 4), y1 = Math.Min(n - 1, y + 4);
                    float lit = ((h[y * n + x1] - h[y * n + x0]) - (h[y1 * n + x] - h[y0 * n + x])) * n / 130f;
                    float tone = Math.Max(0f, Math.Min(1f, here * 0.95f - 0.12f + lit * 0.34f));
                    // Dark blue in the folds and at the rim, the sheets' purple between, pale pink-white on the puffs.
                    float low = Step(tone / 0.5f), high = Step((tone - 0.5f) / 0.5f) * 0.55f;
                    int d = (y * n + x) * 4;
                    pic[d] = Mix(r * 0.36f, r, 236f, low, high); pic[d + 1] = Mix(g * 0.55f, g, 170f, low, high); pic[d + 2] = Mix(b * 0.5f, b * 1.05f, 246f, low, high);
                    pic[d + 3] = (byte)(255f * Math.Min(1f, full * thick));
                }
            return pic;
        }

        private static byte Mix(float dark, float mid, float pale, float low, float high)
        {
            float c = dark + (mid - dark) * low;
            return (byte)Math.Max(0f, Math.Min(255f, c + (pale - c) * high));
        }

        private static float Step(float t) { t = Math.Max(0f, Math.Min(1f, t)); return t * t * (3f - 2f * t); }

        private static float Dice(int x, int y, int seed)
        {
            unchecked
            {
                uint k = (uint)(x * 374761393 + y * 668265263 + seed * 1274126177);
                k = (k ^ (k >> 13)) * 1274126177u;
                return ((k ^ (k >> 16)) & 0xffff) / 65535f;
            }
        }

        private static float Soft(float x, float y, int seed)
        {
            int i = (int)Math.Floor(x), j = (int)Math.Floor(y);
            float u = Step(x - i), v = Step(y - j);
            float a = Dice(i, j, seed), b = Dice(i + 1, j, seed), c = Dice(i, j + 1, seed), d = Dice(i + 1, j + 1, seed);
            return (a + (b - a) * u) * (1f - v) + (c + (d - c) * u) * v;
        }

        // 1 in the middle of a round puff, 0 between them.
        private static float Puff(float x, float y, int seed)
        {
            int i = (int)Math.Floor(x), j = (int)Math.Floor(y);
            double all = 0;                                 // the nearest ones flow into each other, so no hard creases
            for (int b = j - 1; b <= j + 1; b++)
                for (int a = i - 1; a <= i + 1; a++)
                {
                    float dx = a + 0.1f + 0.8f * Dice(a, b, seed) - x, dy = b + 0.1f + 0.8f * Dice(a, b, seed + 77) - y;
                    all += Math.Exp(-9.0 * (dx * dx + dy * dy));
                }
            float best = (float)(-Math.Log(all + 1e-6) / 9.0);
            return Math.Max(0f, Math.Min(1f, 1f - best * 1.5f));
        }
    }
}
