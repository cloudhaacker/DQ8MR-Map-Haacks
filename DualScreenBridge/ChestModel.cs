// The live map's chest: the flat marker of the painted map (ChestArt) as a solid thing, seen a little from above and from the side. Map Haacks 0.31.0.
// Design wishes: cloudhaacker; art and code: Claude (AI).
//
// Our own chest, described by a few rounded shapes below and drawn once at the start, in the background. Nothing in it is taken or traced from
// the game or from Masterpiece Reborn. Plain C# (no Unity), so it can be looked at on a PC.
using System;

namespace DualScreenBridge
{
    internal static class ChestModel
    {
        public const int Size = 192;
        private const int Samples = 3;

        private struct V
        {
            public float X, Y, Z;
            public V(float x, float y, float z) { X = x; Y = y; Z = z; }
            public static V operator +(V a, V b) { return new V(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
            public static V operator -(V a, V b) { return new V(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
            public static V operator *(V a, float k) { return new V(a.X * k, a.Y * k, a.Z * k); }
            public float Dot(V b) { return X * b.X + Y * b.Y + Z * b.Z; }
            public V Unit() { float l = (float)Math.Sqrt(Dot(this)); return l > 1e-9f ? this * (1f / l) : this; }
        }

        private enum Of { Wood, Lid, Gold, Lock, Dark }
        private static readonly float[][] colours = { new[] { 0.60f, 0.33f, 0.14f }, new[] { 0.70f, 0.40f, 0.17f }, new[] { 0.95f, 0.74f, 0.25f }, new[] { 1f, 0.86f, 0.42f }, new[] { 0.10f, 0.06f, 0.04f } };

        // Half sizes: 1 across, 0.62 deep; the lower part 0.72 high, the lid half a barrel on it.
        private const float HalfX = 1f, HalfZ = 0.62f, Rim = 0.72f, Band = 0.11f, BandAt = 0.60f;
        private static readonly float tipC = (float)Math.Cos(1.15), tipS = (float)Math.Sin(1.15);

        private static float Max(float a, float b) { return a > b ? a : b; }
        private static float Abs(float a) { return a < 0f ? -a : a; }
        private static float Length(float a, float b) { return (float)Math.Sqrt(a * a + b * b); }

        private static float Box(float x, float y, float z, float hx, float hy, float hz, float round)
        {
            float a = Abs(x) - hx + round, b = Abs(y) - hy + round, c = Abs(z) - hz + round;
            float ox = Max(a, 0f), oy = Max(b, 0f), oz = Max(c, 0f);
            return (float)Math.Sqrt(ox * ox + oy * oy + oz * oz) + Math.Min(Max(a, Max(b, c)), 0f) - round;
        }

        // Half a barrel lying along X on the height 0: an arch 0.5 high.
        private static float Arch(float x, float y, float z, float hx, float grow)
        {
            float ky = HalfZ / 0.52f, r = Length(z, y * ky) - (HalfZ + grow);
            float d = Max(r * 0.85f, Max(-y, Abs(x) - hx));
            return d;
        }

        private static float Scene(V p, bool open, out Of what)
        {
            what = Of.Wood;
            float best = Box(p.X, p.Y - Rim / 2f, p.Z, HalfX, Rim / 2f, HalfZ, 0.05f), d;
            if (open)
            {
                float hollow = Box(p.X, p.Y - Rim, p.Z, HalfX - 0.12f, Rim - 0.12f, HalfZ - 0.12f, 0.03f);
                if (-hollow > best) { best = -hollow; what = Of.Dark; }
            }
            // The lid: shut, or tipped back about its rear edge.
            V q = new V(p.X, p.Y - Rim - 0.03f, p.Z);
            if (open) { float y = q.Y, z = q.Z - HalfZ; q.Y = y * tipC + z * tipS; q.Z = -y * tipS + z * tipC + HalfZ; }
            d = Arch(q.X, q.Y, q.Z, HalfX, 0f);
            bool inside = false;
            if (open) { float hole = Arch(q.X, q.Y + 0.02f, q.Z, HalfX - 0.1f, -0.11f); if (-hole > d) { d = -hole; inside = true; } }
            if (d < best) { best = d; what = inside ? Of.Dark : Of.Lid; }
            // Gold: two bands over everything, a rim on each part, corners below.
            float side = Abs(p.X) - BandAt;
            d = Box(side, p.Y - Rim / 2f, p.Z, Band, Rim / 2f + 0.02f, HalfZ + 0.045f, 0.03f);
            if (open) d = Max(d, -Box(p.X, p.Y - Rim, p.Z, HalfX - 0.12f, Rim - 0.12f, HalfZ - 0.12f, 0.03f));
            if (d < best) { best = d; what = Of.Gold; }
            d = Max(Arch(q.X, q.Y, q.Z, HalfX, 0.045f), Abs(Abs(q.X) - BandAt) - Band);
            if (open) d = Max(d, -Arch(q.X, q.Y + 0.02f, q.Z, HalfX - 0.1f, -0.11f));
            if (d < best) { best = d; what = Of.Gold; }
            d = Box(p.X, p.Y - Rim + 0.05f, p.Z, HalfX + 0.045f, 0.065f, HalfZ + 0.045f, 0.03f);
            if (open) d = Max(d, -Box(p.X, p.Y - Rim, p.Z, HalfX - 0.12f, Rim, HalfZ - 0.12f, 0.03f));
            if (d < best) { best = d; what = Of.Gold; }
            d = Box(Abs(p.X) - HalfX + 0.1f, p.Y - 0.08f, Abs(p.Z) - HalfZ + 0.1f, 0.15f, 0.12f, 0.15f, 0.04f);
            if (d < best) { best = d; what = Of.Gold; }
            // The lock: a round plate with a keyhole.
            if (!open)
            {
                float plate = Max(Length(p.X, p.Y - 0.62f) - 0.21f, Abs(p.Z + HalfZ + 0.05f) - 0.07f);
                if (plate < best) { best = plate; what = Of.Lock; }
                float key = Math.Min(Length(p.X, p.Y - 0.66f) - 0.06f, Max(Abs(p.X) - 0.03f, Abs(p.Y - 0.58f) - 0.09f));
                if (what == Of.Lock && key < 0f) what = Of.Dark;
            }
            return best;
        }

        // Size x Size, rows from the top, RGBA. The opened one is grey and lets the map through a little.
        public static byte[] Rgba(bool open)
        {
            const float turn = 0.50f, tip = 0.42f, half = 1.62f, far = 6f;
            V ahead = new V((float)(Math.Sin(turn) * Math.Cos(tip)), -(float)Math.Sin(tip), (float)(Math.Cos(turn) * Math.Cos(tip)));
            V right = new V((float)Math.Cos(turn), 0f, -(float)Math.Sin(turn));
            V up = new V(ahead.Y * right.Z - ahead.Z * right.Y, ahead.Z * right.X - ahead.X * right.Z, ahead.X * right.Y - ahead.Y * right.X);
            if (up.Y < 0f) up = up * -1f;
            V sun = (right * -0.45f + up * 0.75f - ahead * 0.95f).Unit(), middle = new V(0f, open ? 0.72f : 0.6f, open ? 0.15f : 0f);
            V shine = (sun - ahead).Unit();
            int n = Size * Samples;
            var tone = new float[n * n * 4];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    float sx = ((i + 0.5f) / n * 2f - 1f) * half, sy = (1f - (j + 0.5f) / n * 2f) * half, t = 0f, near = 9f;
                    V from = middle + right * sx + up * sy - ahead * (far / 2f);
                    Of what = Of.Wood;
                    bool hit = false;
                    for (int s = 0; s < 70 && t < far; s++)
                    {
                        float d = Scene(from + ahead * t, open, out what);
                        if (d < near) near = d;
                        if (d < 0.004f) { hit = true; break; }
                        t += d * 0.9f;
                    }
                    int o = (j * n + i) * 4;
                    if (!hit)
                    {
                        // A dark line round it, so it stands out on grass and rock alike.
                        if (near < 0.065f) { tone[o] = 0.14f; tone[o + 1] = 0.08f; tone[o + 2] = 0.05f; tone[o + 3] = 1f; }
                        continue;
                    }
                    V p = from + ahead * t;
                    Of w;
                    const float e = 0.006f;
                    V normal = new V(Scene(new V(p.X + e, p.Y, p.Z), open, out w) - Scene(new V(p.X - e, p.Y, p.Z), open, out w),
                        Scene(new V(p.X, p.Y + e, p.Z), open, out w) - Scene(new V(p.X, p.Y - e, p.Z), open, out w),
                        Scene(new V(p.X, p.Y, p.Z + e), open, out w) - Scene(new V(p.X, p.Y, p.Z - e), open, out w)).Unit();
                    float[] c = colours[(int)what];
                    float light = 0.52f + 0.62f * Max(normal.Dot(sun), 0f), glint = 0f, board = 1f;
                    if (what == Of.Gold || what == Of.Lock) glint = 0.55f * (float)Math.Pow(Max(normal.Dot(shine), 0f), 22.0);
                    else if (what != Of.Dark)
                    {
                        // Boards: a dark joint every quarter of the height, and round the lid.
                        float along = what == Of.Wood ? p.Y / 0.24f : (float)Math.Atan2(p.Y - Rim, p.Z) / 0.45f, joint = along - (float)Math.Floor(along);
                        if (joint < 0.1f) board = 0.68f;
                    }
                    // Corners and the places under the bands are darker.
                    float shade = Scene(p + normal * 0.12f, open, out w) / 0.12f;
                    light *= 0.6f + 0.4f * Math.Min(1f, Max(shade, 0f));
                    for (int k = 0; k < 3; k++) tone[o + k] = Math.Min(1f, c[k] * light * board + glint);
                    tone[o + 3] = 1f;
                }
            var rgba = new byte[Size * Size * 4];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    float r = 0f, g = 0f, b = 0f, a = 0f;
                    for (int j = 0; j < Samples; j++)
                        for (int i = 0; i < Samples; i++)
                        {
                            int o = ((y * Samples + j) * n + x * Samples + i) * 4;
                            r += tone[o]; g += tone[o + 1]; b += tone[o + 2]; a += tone[o + 3];
                        }
                    int to = (y * Size + x) * 4;
                    if (a <= 0f) { rgba[to] = 36; rgba[to + 1] = 20; rgba[to + 2] = 13; continue; }
                    r /= a; g /= a; b /= a; a /= Samples * Samples;
                    if (open) { float grey = 0.3f * r + 0.59f * g + 0.11f * b; r = grey * 0.96f + r * 0.1f; g = grey * 0.96f + g * 0.1f; b = grey * 0.96f + b * 0.1f; a *= 0.8f; }
                    rgba[to] = (byte)(255f * Math.Min(1f, r)); rgba[to + 1] = (byte)(255f * Math.Min(1f, g)); rgba[to + 2] = (byte)(255f * Math.Min(1f, b)); rgba[to + 3] = (byte)(255f * a);
                }
            return rgba;
        }
    }
}
