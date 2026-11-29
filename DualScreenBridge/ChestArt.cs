using System;
using System.Collections.Generic;

namespace DualScreenBridge
{
    // The live map's chest markers, drawn here so the app and the viewer only show the pictures they get (the game's menu art has
    // no chest). Same design the app used to draw (ChestIcon.kt): closed, a wooden chest with gold bands and a lock; opened, the
    // lid up in grey, faded. The badge style puts the chest in a navy, gold-rimmed tile like the town map's shop icons.
    // Each picture is Size x Size pixels and stands for 32 dp on screen; the plain chest's 32-unit design box fills 26 dp of it,
    // the badge 24 dp, as before. Plain C# (no Unity) so it can be checked on a PC.
    internal static class ChestArt
    {
        public const int Size = 160;
        private const int Samples = 4;

        // Kinds as sent to the app (type 11 marks): 5 closed, 6 opened, 7 closed badge, 8 opened badge.
        public static byte[] Rgba(bool opened, bool badge)
        {
            var ops = new List<Op>();
            float k = Size / 32f * (badge ? 24f : 26f) / 32f;
            var t = new Xf(Size / 2f, Size / 2f, k);
            if (badge)
            {
                ops.Add(Op.Round(t, -16, -16, 16, 16, 4, opened ? GreyTile : Navy, -1f));
                ops.Add(Op.Round(t, -16, -16, 16, 16, 4, opened ? GreyBody : Gold, 2.2f));
                t = new Xf(t.X, t.Y + 1.5f * t.K, t.K * 0.66f);
            }
            if (opened)
            {
                ops.AddRange(Shape(t, Lid(-14, -2, -12, -15, -20, 12, 14), GreyLid, GreyDark, 1.2f));
                ops.Add(Op.Poly(t, Lid(-12, -3, -10.5f, -12, -16, 10.5f, 12), GreyDark, -1f));
                ops.AddRange(Box(t, -14, -2, 14, 12, GreyBody, GreyDark, 1.2f));
                ops.AddRange(Box(t, -14, -2, 14, 1, GreyBand, GreyDark, 0.6f));
                ops.AddRange(Box(t, -10, -2, -7, 12, GreyBand, GreyDark, 0.5f));
                ops.AddRange(Box(t, 7, -2, 10, 12, GreyBand, GreyDark, 0.5f));
            }
            else
            {
                ops.AddRange(Shape(t, Lid(-14, -2, -14, -8, -17, 14, 14), LidWood, Outline, 1.2f));
                ops.AddRange(Box(t, -14, -2, 14, 12, Wood, Outline, 1.2f));
                ops.AddRange(Box(t, -14, -3.5f, 14, -0.5f, Gold, Outline, 0.6f));
                ops.AddRange(Box(t, -10, -12, -7, 12, Gold, Outline, 0.5f));
                ops.AddRange(Box(t, 7, -12, 10, 12, Gold, Outline, 0.5f));
                ops.AddRange(Box(t, -3, -5, 3, 2, Lock, Outline, 0.8f));
            }
            return Render(ops, opened ? 150f / 255f : 1f);
        }

        private static readonly int[] Wood = { 138, 90, 43 }, LidWood = { 160, 105, 47 }, Outline = { 59, 36, 16 }, Gold = { 217, 174, 66 },
            Lock = { 240, 207, 99 }, GreyBody = { 136, 135, 128 }, GreyLid = { 92, 90, 85 }, GreyBand = { 180, 178, 169 },
            GreyDark = { 44, 44, 42 }, Navy = { 31, 42, 92 }, GreyTile = { 68, 68, 63 };

        // Units to pixels: pixel = (X, Y) + K * unit.
        private struct Xf
        {
            public float X, Y, K;
            public Xf(float x, float y, float k) { X = x; Y = y; K = k; }
        }

        private class Op
        {
            public Xf T;
            public int Kind; // 0 rect, 1 rounded rect, 2 polygon
            public float L, Tp, R, B, Radius;
            public float[] Pts;
            public int[] Color;
            public float Stroke; // < 0: fill

            public static Op Rect(Xf t, float l, float tp, float r, float b, int[] c, float stroke) { return new Op { T = t, Kind = 0, L = l, Tp = tp, R = r, B = b, Color = c, Stroke = stroke }; }
            public static Op Round(Xf t, float l, float tp, float r, float b, float radius, int[] c, float stroke) { return new Op { T = t, Kind = 1, L = l, Tp = tp, R = r, B = b, Radius = radius, Color = c, Stroke = stroke }; }
            public static Op Poly(Xf t, float[] pts, int[] c, float stroke) { return new Op { T = t, Kind = 2, Pts = pts, Color = c, Stroke = stroke }; }

            public bool Hit(float px, float py)
            {
                float x = (px - T.X) / T.K, y = (py - T.Y) / T.K;
                float h = Stroke / 2f;
                switch (Kind)
                {
                    case 0:
                        if (Stroke < 0f) return x >= L && x <= R && y >= Tp && y <= B;
                        return x >= L - h && x <= R + h && y >= Tp - h && y <= B + h && !(x > L + h && x < R - h && y > Tp + h && y < B - h);
                    case 1:
                        float d = RoundDistance(x, y);
                        return Stroke < 0f ? d <= 0f : Math.Abs(d) <= h;
                    default:
                        if (Stroke < 0f) return Inside(Pts, x, y);
                        return EdgeDistance(Pts, x, y) <= h;
                }
            }

            // Signed distance to the rounded rectangle's edge (negative inside).
            private float RoundDistance(float x, float y)
            {
                float cx = (L + R) / 2f, cy = (Tp + B) / 2f, hx = (R - L) / 2f - Radius, hy = (B - Tp) / 2f - Radius;
                float qx = Math.Abs(x - cx) - hx, qy = Math.Abs(y - cy) - hy;
                float ox = Math.Max(qx, 0f), oy = Math.Max(qy, 0f);
                return (float)Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(qx, qy), 0f) - Radius;
            }
        }

        // A filled rectangle with its outline, centred on the edge as Android strokes it.
        private static IEnumerable<Op> Box(Xf t, float l, float tp, float r, float b, int[] fill, int[] edge, float width)
        {
            yield return Op.Rect(t, l, tp, r, b, fill, -1f);
            yield return Op.Rect(t, l, tp, r, b, edge, width);
        }

        private static IEnumerable<Op> Shape(Xf t, float[] pts, int[] fill, int[] edge, float width)
        {
            yield return Op.Poly(t, pts, fill, -1f);
            yield return Op.Poly(t, pts, edge, width);
        }

        // The lid outline: (x0, y0) up to (x1, y1), a curve through control (0, cy) to (x2, y1), down to (x3, y0), closed.
        private static float[] Lid(float x0, float y0, float x1, float y1, float cy, float x2, float x3)
        {
            var p = new List<float> { x0, y0, x1, y1 };
            const int steps = 24;
            for (int i = 1; i < steps; i++)
            {
                float s = i / (float)steps, a = (1 - s) * (1 - s), m = 2 * (1 - s) * s, c = s * s;
                p.Add(a * x1 + c * x2);
                p.Add(a * y1 + m * cy + c * y1);
            }
            p.Add(x2); p.Add(y1);
            p.Add(x3); p.Add(y0);
            return p.ToArray();
        }

        private static bool Inside(float[] p, float x, float y)
        {
            bool inside = false;
            int n = p.Length / 2;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                float xi = p[2 * i], yi = p[2 * i + 1], xj = p[2 * j], yj = p[2 * j + 1];
                if ((yi > y) != (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi) inside = !inside;
            }
            return inside;
        }

        private static float EdgeDistance(float[] p, float x, float y)
        {
            float best = float.MaxValue;
            int n = p.Length / 2;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                float ax = p[2 * j], ay = p[2 * j + 1], bx = p[2 * i], by = p[2 * i + 1];
                float dx = bx - ax, dy = by - ay, len = dx * dx + dy * dy;
                float s = len > 0f ? Math.Max(0f, Math.Min(1f, ((x - ax) * dx + (y - ay) * dy) / len)) : 0f;
                float ex = ax + s * dx - x, ey = ay + s * dy - y;
                best = Math.Min(best, ex * ex + ey * ey);
            }
            return (float)Math.Sqrt(best);
        }

        // Each pixel takes Samples x Samples points; each point gets the colour of the last shape covering it (all shapes are solid).
        // Rows go top down, RGBA, straight (not premultiplied) alpha.
        private static byte[] Render(List<Op> ops, float alpha)
        {
            var result = new byte[Size * Size * 4];
            const float n = Samples * Samples;
            for (int py = 0; py < Size; py++)
                for (int px = 0; px < Size; px++)
                {
                    float r = 0, g = 0, b = 0, cover = 0;
                    for (int sy = 0; sy < Samples; sy++)
                        for (int sx = 0; sx < Samples; sx++)
                        {
                            float x = px + (sx + 0.5f) / Samples, y = py + (sy + 0.5f) / Samples;
                            int[] c = null;
                            for (int i = ops.Count - 1; i >= 0 && c == null; i--)
                                if (ops[i].Hit(x, y)) c = ops[i].Color;
                            if (c == null) continue;
                            r += c[0]; g += c[1]; b += c[2]; cover++;
                        }
                    if (cover == 0) continue;
                    int o = (py * Size + px) * 4;
                    result[o] = (byte)Math.Round(r / cover);
                    result[o + 1] = (byte)Math.Round(g / cover);
                    result[o + 2] = (byte)Math.Round(b / cover);
                    result[o + 3] = (byte)Math.Round(255f * alpha * cover / n);
                }
            return result;
        }
    }
}
