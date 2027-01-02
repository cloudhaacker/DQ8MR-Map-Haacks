// A white line with a soft edge round an emblem of the live map, so it stands out on grass and rock. Map Haacks 0.35.0.
// Design wish: cloudhaacker; code: Claude (AI). Plain C# (no Unity), so it can be looked at on a PC.
using System;

namespace DualScreenBridge
{
    internal static class Halo
    {
        // The picture gets this much more room on each side, for its 192 pixels.
        public const int Room = 16;
        private const float Solid = 5f, Soft = 9f;

        // n x n RGBA in, (n + 2 * Room) squared out. strength: how white, 0 to 1.
        public static byte[] Add(byte[] from, int n, float strength)
        {
            int size = n + 2 * Room, reach = (int)Math.Ceiling(Solid + Soft);
            var to = new byte[size * size * 4];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int sx = x - Room, sy = y - Room, o = (y * size + x) * 4;
                    float a = 0f, r = 0f, g = 0f, b = 0f;
                    if (sx >= 0 && sy >= 0 && sx < n && sy < n) { int i = (sy * n + sx) * 4; r = from[i]; g = from[i + 1]; b = from[i + 2]; a = from[i + 3] / 255f; }
                    float glow = 0f;
                    if (a < 0.999f)
                    {
                        int best = reach * reach + 1;
                        for (int j = Math.Max(0, sy - reach); j <= Math.Min(n - 1, sy + reach); j++)
                            for (int i = Math.Max(0, sx - reach); i <= Math.Min(n - 1, sx + reach); i++)
                            {
                                int d = (i - sx) * (i - sx) + (j - sy) * (j - sy);
                                if (d < best && from[(j * n + i) * 4 + 3] > 127) best = d;
                            }
                        if (best <= reach * reach)
                        {
                            float d = (float)Math.Sqrt(best), k = d <= Solid ? 1f : Math.Max(0f, 1f - (d - Solid) / Soft);
                            glow = strength * (d <= Solid ? 1f : 0.75f * k * k);
                        }
                    }
                    // The emblem over the white.
                    float all = a + glow * (1f - a);
                    if (all <= 0f) { to[o] = to[o + 1] = to[o + 2] = 255; continue; }
                    float w = 255f * glow * (1f - a);
                    to[o] = (byte)((r * a + w) / all); to[o + 1] = (byte)((g * a + w) / all); to[o + 2] = (byte)((b * a + w) / all); to[o + 3] = (byte)(255f * all);
                }
            return to;
        }
    }
}
