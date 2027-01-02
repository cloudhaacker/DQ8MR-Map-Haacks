// The live map's shop emblems, in the same style as its chest (ChestModel). Map Haacks 0.34.0.
// Design wishes: cloudhaacker; art and code: Claude (AI).
//
// Eight little things of our own, each described by a few rounded shapes below and drawn once at the start, in the background: a bed for the
// inn, coins for the bank, a shield for armour, crossed swords for weapons, a mug for the bar, a wing for items, a chapel with a trident, a well. Nothing in
// them is taken or traced from the game's icons. Plain C# (no Unity), so they can be looked at on a PC.
using System;

namespace DualScreenBridge
{
    internal static class ShopModel
    {
        public const int Size = 192, Kinds = 8;
        // In the order of the game's own list of marks.
        public static readonly string[] Names = { "inn", "bank", "armour", "weapons", "bar", "items", "church", "well" };
        private const int Samples = 2;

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

        private enum Of { Wood, Gold, Steel, Red, White, Blue, Stone, Glass, Dark, Leather }
        private static readonly float[][] colours =
        {
            new[] { 0.62f, 0.35f, 0.15f }, new[] { 0.95f, 0.74f, 0.25f }, new[] { 0.76f, 0.80f, 0.86f }, new[] { 0.78f, 0.18f, 0.14f }, new[] { 0.96f, 0.94f, 0.88f },
            new[] { 0.20f, 0.36f, 0.72f }, new[] { 0.62f, 0.60f, 0.56f }, new[] { 0.22f, 0.70f, 0.38f }, new[] { 0.10f, 0.06f, 0.04f }, new[] { 0.40f, 0.20f, 0.10f },
        };

        private static float Max(float a, float b) { return a > b ? a : b; }
        private static float Min(float a, float b) { return a < b ? a : b; }
        private static float Abs(float a) { return a < 0f ? -a : a; }
        private static float Len(float a, float b) { return (float)Math.Sqrt(a * a + b * b); }

        private static float Box(float x, float y, float z, float hx, float hy, float hz, float round)
        {
            float a = Abs(x) - hx + round, b = Abs(y) - hy + round, c = Abs(z) - hz + round;
            float ox = Max(a, 0f), oy = Max(b, 0f), oz = Max(c, 0f);
            return (float)Math.Sqrt(ox * ox + oy * oy + oz * oz) + Min(Max(a, Max(b, c)), 0f) - round;
        }

        // Standing on its end: radius r, half its height h.
        private static float Tube(float x, float y, float z, float r, float h, float round)
        {
            float a = Len(x, z) - r + round, b = Abs(y) - h + round, oa = Max(a, 0f), ob = Max(b, 0f);
            return (float)Math.Sqrt(oa * oa + ob * ob) + Min(Max(a, b), 0f) - round;
        }

        private static float Ball(float x, float y, float z, float r) { return (float)Math.Sqrt(x * x + y * y + z * z) - r; }

        // A roof along Z: its ridge at the height 0, falling by slope to both sides, deep below.
        private static float Gable(float x, float y, float z, float half, float slope, float hz, float thick)
        {
            float n = 1f / (float)Math.Sqrt(1f + slope * slope), top = (y + Abs(x) * slope) * n;
            return Max(Max(top, -top - thick), Max(Abs(x) - half, Abs(z) - hz));
        }

        [ThreadStatic] private static float near;
        [ThreadStatic] private static Of got;
        private static void Add(float d, Of what) { if (d < near) { near = d; got = what; } }

        private static float Scene(int kind, V p, out Of what)
        {
            near = 99f; got = Of.Wood;
            switch (kind)
            {
                case 0: Bed(p); break;
                case 1: Coins(p); break;
                case 2: Shield(p); break;
                case 3: Swords(p); break;
                case 4: Mug(p); break;
                case 5: Wing(p); break;
                case 6: Chapel(p); break;
                default: Well(p); break;
            }
            what = got;
            return near;
        }

        private static void Bed(V p)
        {
            Add(Box(p.X + 1.05f, p.Y - 0.62f, p.Z, 0.09f, 0.62f, 0.66f, 0.05f), Of.Wood);
            Add(Box(p.X - 1.05f, p.Y - 0.40f, p.Z, 0.09f, 0.40f, 0.66f, 0.05f), Of.Wood);
            Add(Box(p.X + 1.05f, p.Y - 1.25f, Abs(p.Z) - 0.6f, 0.13f, 0.11f, 0.13f, 0.08f), Of.Gold);
            Add(Box(p.X - 1.05f, p.Y - 0.82f, Abs(p.Z) - 0.6f, 0.13f, 0.11f, 0.13f, 0.08f), Of.Gold);
            Add(Box(p.X, p.Y - 0.26f, p.Z, 1f, 0.11f, 0.62f, 0.03f), Of.Wood);
            Add(Box(p.X, p.Y - 0.48f, p.Z, 0.97f, 0.16f, 0.58f, 0.08f), Of.White);
            Add(Box(p.X - 0.30f, p.Y - 0.50f, p.Z, 0.68f, 0.21f, 0.65f, 0.09f), Of.Red);
            Add(Box(p.X + 0.34f, p.Y - 0.53f, p.Z, 0.10f, 0.20f, 0.66f, 0.07f), Of.White);
            Add(Box(p.X + 0.72f, p.Y - 0.72f, p.Z, 0.20f, 0.13f, 0.44f, 0.12f), Of.White);
        }

        private static void Pile(V p, float x, float z, int coins)
        {
            const float thick = 0.17f;
            float h = coins * thick, y = Max(0f, Min(h - 0.001f, p.Y)), c = (float)Math.Floor(y / thick);
            float slip = 0.05f * (float)Math.Sin(c * 2.3f + x * 7f);
            float mid = (c + 0.5f) * thick;
            Add(Tube(p.X - x - slip, p.Y - mid, p.Z - z, 0.50f, thick / 2f - 0.004f, 0.035f), Of.Gold);
            if (c > 0f) Add(Tube(p.X - x, p.Y - mid + thick, p.Z - z, 0.50f, thick / 2f - 0.004f, 0.035f), Of.Gold);
        }
        private static void Coins(V p)
        {
            Pile(p, -0.55f, 0.30f, 8);
            Pile(p, 0.55f, 0.25f, 5);
            Pile(p, -0.02f, -0.55f, 3);
            // One leaning in front, with a stud in its middle.
            float s = 0.5f, c = 0.866f, y = p.Y - 0.44f, z = p.Z + 1.0f;
            float a = y * c + z * s, b = -y * s + z * c;
            Add(Tube(p.X - 0.62f, b, a, 0.48f, 0.075f, 0.035f), Of.Gold);
            Add(Tube(p.X - 0.62f, b + 0.05f, a, 0.24f, 0.075f, 0.03f), Of.Steel);
        }

        private static float ShieldEdge(float x, float y)
        {
            // Straight sides down to 0.85, then two arcs that meet in the point.
            float ax = Abs(x);
            if (y > 0.85f) return Max(ax - 0.86f, y - 1.66f);
            return Max(Len(ax + 0.52f, y - 0.85f) - 1.38f, -ax - 9f);
        }
        private static void Shield(V p)
        {
            float z = p.Z + 0.10f - 0.20f * p.X * p.X, e = ShieldEdge(p.X, p.Y - 0.05f);
            Add(Max(e * 0.9f, Abs(z) - 0.09f) * 0.85f, Of.Blue);
            Add(Max(Abs(e + 0.07f) - 0.085f, Abs(z) - 0.15f) * 0.85f, Of.Steel);
            Add(Max(Max(e, Abs(p.X) - 0.13f), Abs(z) - 0.13f) * 0.85f, Of.Gold);
            Add(Max(Max(e, Abs(p.Y - 1.05f) - 0.13f), Abs(z) - 0.13f) * 0.85f, Of.Gold);
            Add(Ball(p.X, p.Y - 1.05f, (p.Z + 0.16f) * 1.3f, 0.27f) * 0.8f, Of.Steel);
        }

        private static void Sword(V p, float lean, float front)
        {
            float c = (float)Math.Cos(lean), s = (float)Math.Sin(lean), x0 = p.X, y0 = p.Y - 0.85f;
            float x = x0 * c - y0 * s, y = x0 * s + y0 * c, z = p.Z - front;
            // Point up: blade from -0.35 to 1.25, a ridge along its middle.
            float wide = y > 0.95f ? 0.19f * (1.28f - y) / 0.33f : 0.19f;
            float edge = Max(Abs(x) - Max(wide, 0f), Max(-y - 0.38f, y - 1.28f));
            Add(Max(edge, Abs(z) + Abs(x) * 0.35f - 0.10f) * 0.75f, Of.Steel);
            Add(Box(x, y + 0.42f, z, 0.44f, 0.085f, 0.13f, 0.05f), Of.Gold);
            Add(Tube(x, y + 0.70f, z, 0.085f, 0.24f, 0.03f), Of.Leather);
            Add(Ball(x, y + 0.99f, z, 0.15f), Of.Gold);
        }
        private static void Swords(V p) { Sword(p, 0.72f, 0.12f); Sword(p, -0.72f, -0.14f); }

        private static void Mug(V p)
        {
            float around = (float)Math.Atan2(p.Z, p.X) / 0.52f, joint = Abs(around - (float)Math.Floor(around) - 0.5f);
            float r = Len(p.X, p.Z);
            Add(Tube(p.X, p.Y - 0.62f, p.Z, 0.68f - (joint > 0.44f ? 0.03f : 0f), 0.62f, 0.05f), Of.Wood);
            Add(Tube(p.X, p.Y - 0.26f, p.Z, 0.73f, 0.10f, 0.03f), Of.Gold);
            Add(Tube(p.X, p.Y - 0.98f, p.Z, 0.73f, 0.10f, 0.03f), Of.Gold);
            // The handle, towards the right.
            float hx = p.X - 0.72f, hy = p.Y - 0.62f, ring = Len(hx, hy) - 0.40f;
            Add(Max(Len(ring, p.Z) - 0.12f, -hx - 0.05f), Of.Wood);
            // Foam.
            Add(Tube(p.X, p.Y - 1.28f, p.Z, 0.70f, 0.13f, 0.12f), Of.White);
            for (int i = 0; i < 6; i++)
            {
                float a = i * 1.0472f + 0.3f;
                Add(Ball(p.X - 0.44f * (float)Math.Cos(a), p.Y - 1.38f, p.Z - 0.44f * (float)Math.Sin(a), 0.27f), Of.White);
            }
            Add(Ball(p.X, p.Y - 1.45f, p.Z, 0.34f), Of.White);
            Add(Ball(p.X + 0.42f, p.Y - 1.12f, p.Z + 0.52f, 0.17f), Of.White);
        }

        // 0.37.0 (cloudhaacker: a wing says more than a bottle). Three rows of feathers fanned out from a folded arm.
        private static void Feather(V p, float x, float y, float turn, float len, float wide, float z, Of what, Of end)
        {
            float c = (float)Math.Cos(turn), s = (float)Math.Sin(turn), a = (p.X - x) * c + (p.Y - y) * s, b = -(p.X - x) * s + (p.Y - y) * c;
            float k = Max(0f, Min(1f, a / len)), w = wide * (0.55f + 0.45f * (float)Math.Sin(Math.PI * (0.15f + 0.62f * k)));
            b += 0.13f * len * k * k;                                             // bent a little, the tip downwards
            float d = Len(Max(0f, Max(-a, a - len + w * 0.6f)), b) - w;
            Add(Max(d, Abs(p.Z - z + 0.10f * b * b / (w * w)) - 0.055f) * 0.72f, k > 0.74f ? end : what);
        }
        private static void Row(V p, int count, float along, float longest, float shortest, float wide, float z, Of what, Of end)
        {
            // From the wing's tip back to the shoulder: first nearly level and long, then hanging down and short.
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)(count - 1), back = t * t * 0.35f + t * 0.65f;
                float x = -0.42f - 0.62f * back, y = 1.62f - 0.95f * back * back;
                Feather(p, x + along * (1f - back), y, 0.30f - 1.55f * (0.25f * t + 0.75f * t * t) - 0.25f * t, longest + (shortest - longest) * (0.55f * t + 0.45f * t * t), wide, z - 0.022f * i, what, end);
            }
        }
        private static void Wing(V p)
        {
            Row(p, 7, 0.10f, 1.86f, 0.98f, 0.20f, 0.14f, Of.White, Of.Blue);
            Row(p, 6, 0.06f, 1.16f, 0.66f, 0.18f, -0.04f, Of.White, Of.White);
            Row(p, 5, 0.02f, 0.62f, 0.42f, 0.17f, -0.20f, Of.White, Of.White);
            // The arm along the front edge.
            for (int i = 0; i <= 16; i++) { float t = i / 16f, k = t * t * 0.35f + t * 0.65f; Add(Ball(p.X + 0.44f + 0.62f * k, p.Y - 1.62f + 0.95f * k * k, p.Z + 0.26f, 0.17f - 0.02f * t), Of.Gold); }
        }

        // On the steeple instead of a cross (0.37.0, cloudhaacker). Foot at the height 0; turned to the front, and big, so it reads when small.
        private static void Trident(V q)
        {
            const float turn = 0.62f;                                             // as the whole chapel is turned
            float c = (float)Math.Cos(turn), s = (float)Math.Sin(turn), x = q.X * c - q.Z * s, z = q.X * s + q.Z * c, y = q.Y;
            const float r = 0.105f;
            Add(Tube(x, y - 0.45f, z, r, 0.75f, 0.03f), Of.Gold);
            float bow = Len(x, y - 0.78f) - 0.42f;                                // the arms: half a ring, open upwards
            Add(Max(Len(bow, z) - r, y - 0.80f), Of.Gold);
            Add(Tube(Abs(x) - 0.42f, y - 0.90f, z, r, 0.14f, 0.03f), Of.Gold);
            Point(Abs(x) - 0.42f, y - 1.00f, z, 0.30f); Point(x, y - 1.16f, z, 0.42f);
            Add(Ball(x, y - 0.36f, z, 0.15f), Of.Gold);
        }
        private static void Point(float x, float y, float z, float high)
        {
            float w = 0.23f * (1f - y / high);
            Add(Max(Max(Len(x, z) - w, -y), y - high) * 0.7f, Of.Gold);
        }

        private static void Chapel(V p)
        {
            // Nave behind, steeple in front.
            Add(Box(p.X, p.Y - 0.40f, p.Z - 0.35f, 0.62f, 0.40f, 0.78f, 0.02f), Of.White);
            Add(Gable(p.X, p.Y - 1.28f, p.Z - 0.35f, 0.76f, 0.72f, 0.86f, 0.14f) * 0.9f, Of.Blue);
            Add(Max(Gable(p.X, p.Y - 1.20f, p.Z - 0.35f, 0.62f, 0.72f, 0.78f, 3f), 0.5f - p.Y), Of.White);
            Add(Box(p.X, p.Y - 0.68f, p.Z + 0.62f, 0.34f, 0.68f, 0.34f, 0.02f), Of.White);
            Add(Box(p.X, p.Y - 1.34f, p.Z + 0.62f, 0.40f, 0.05f, 0.40f, 0.02f), Of.Stone);
            // Its pointed roof: four sides.
            float ry = p.Y - 1.38f, side = Max(Abs(p.X), Abs(p.Z + 0.62f));
            Add(Max((side - 0.42f + ry * 0.70f) * 0.82f, -ry), Of.Blue);
            Trident(new V(p.X, p.Y - 1.66f, p.Z + 0.62f));
            // Door and window.
            Add(Max(Max(Abs(p.X) - 0.16f, Abs(p.Z + 0.95f) - 0.05f), Max(p.Y - 0.42f, -p.Y)), Of.Wood);
            Add(Max(Len(p.X, p.Y - 0.42f) - 0.16f, Abs(p.Z + 0.95f) - 0.05f), Of.Wood);
            Add(Max(Len(p.X, p.Y - 0.98f) - 0.14f, Abs(p.Z + 0.95f) - 0.05f), Of.Dark);
            Add(Max(Max(Abs(p.Z - 0.35f) % 0.56f - 0.10f, Abs(Abs(p.X) - 0.62f) - 0.03f), Max(Abs(p.Y - 0.42f) - 0.20f, Abs(p.Z - 0.35f) - 0.68f)), Of.Dark);
        }

        private static void Well(V p)
        {
            float r = Len(p.X, p.Z), row = p.Y / 0.24f, at = (float)Math.Atan2(p.Z, p.X) / 0.6283f + ((int)Math.Floor(row) % 2) * 0.5f;
            bool joint = row - (float)Math.Floor(row) < 0.12f || at - (float)Math.Floor(at) < 0.07f;
            float wall = Max(Tube(p.X, p.Y - 0.36f, p.Z, joint ? 0.79f : 0.82f, 0.36f, 0.03f), -(r - 0.58f));
            Add(wall, Of.Stone);
            Add(Max(Tube(p.X, p.Y - 0.74f, p.Z, 0.88f, 0.07f, 0.03f), -(r - 0.56f)), Of.Stone);
            Add(Tube(p.X, p.Y - 0.30f, p.Z, 0.60f, 0.05f, 0f), Of.Blue);
            Add(Box(Abs(p.X) - 0.72f, p.Y - 1.05f, p.Z, 0.075f, 0.62f, 0.075f, 0.02f), Of.Wood);
            Add(Box(p.X, p.Y - 1.28f, p.Z, 0.72f, 0.06f, 0.06f, 0.03f), Of.Wood);
            Add(Box(p.X, p.Y - 1.12f, p.Z, 0.025f, 0.20f, 0.025f, 0f), Of.Leather);
            Add(Tube(p.X, p.Y - 0.86f, p.Z, 0.17f, 0.13f, 0.02f), Of.Wood);
            // The roof's ridge runs from post to post.
            Add(Gable(p.Z, p.Y - 2.02f, p.X, 0.66f, 0.78f, 1.0f, 0.13f) * 0.9f, Of.Red);
        }

        // Size x Size, rows from the top, RGBA. Seen like the chest: a little from above and from the side.
        public static byte[] Rgba(int kind)
        {
            float turn = kind == 5 ? 0.16f : kind == 2 || kind == 3 ? 0.22f : kind == 1 ? 0.35f : kind == 6 ? 0.62f : kind == 7 ? 0.42f : 0.50f, tip = kind == 2 || kind == 3 || kind == 5 ? 0.20f : 0.42f;
            const float far = 7f;
            float half = kind == 6 ? 1.72f : kind == 7 ? 1.50f : kind == 2 ? 1.34f : kind == 5 ? 1.50f : kind == 3 ? 1.36f : kind == 4 ? 1.32f : 1.50f;
            float high = kind == 6 ? 1.30f : kind == 7 ? 0.98f : kind == 2 ? 0.78f : kind == 5 ? 0.92f : kind == 3 ? 0.88f : kind == 4 ? 0.80f : kind == 1 ? 0.60f : 0.58f;
            V ahead = new V((float)(Math.Sin(turn) * Math.Cos(tip)), -(float)Math.Sin(tip), (float)(Math.Cos(turn) * Math.Cos(tip)));
            V right = new V((float)Math.Cos(turn), 0f, -(float)Math.Sin(turn));
            V up = new V(ahead.Y * right.Z - ahead.Z * right.Y, ahead.Z * right.X - ahead.X * right.Z, ahead.X * right.Y - ahead.Y * right.X);
            if (up.Y < 0f) up = up * -1f;
            float aside = kind == 4 ? 0.14f : kind == 5 ? 0.18f : 0f;
            V sun = (right * -0.45f + up * 0.75f - ahead * 0.95f).Unit(), middle = new V(aside, high, 0f);
            V shine = (sun - ahead).Unit();
            int n = Size * Samples;
            float line = 0.040f * half;
            var tone = new float[n * n * 4];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    float sx = ((i + 0.5f) / n * 2f - 1f) * half, sy = (1f - (j + 0.5f) / n * 2f) * half, t = 0f, closest = 9f;
                    V from = middle + right * sx + up * sy - ahead * (far / 2f);
                    Of what = Of.Wood;
                    bool hit = false;
                    for (int s = 0; s < 110 && t < far; s++)
                    {
                        float d = Scene(kind, from + ahead * t, out what);
                        if (d < closest) closest = d;
                        if (d < 0.004f) { hit = true; break; }
                        t += d * 0.8f;
                    }
                    int o = (j * n + i) * 4;
                    if (!hit)
                    {
                        // The chest's dark line round it.
                        if (closest < line) { tone[o] = 0.14f; tone[o + 1] = 0.08f; tone[o + 2] = 0.05f; tone[o + 3] = 1f; }
                        continue;
                    }
                    V p = from + ahead * t;
                    Of w;
                    const float e = 0.006f;
                    V normal = new V(Scene(kind, new V(p.X + e, p.Y, p.Z), out w) - Scene(kind, new V(p.X - e, p.Y, p.Z), out w),
                        Scene(kind, new V(p.X, p.Y + e, p.Z), out w) - Scene(kind, new V(p.X, p.Y - e, p.Z), out w),
                        Scene(kind, new V(p.X, p.Y, p.Z + e), out w) - Scene(kind, new V(p.X, p.Y, p.Z - e), out w)).Unit();
                    float[] c = colours[(int)what];
                    float light = 0.52f + 0.62f * Max(normal.Dot(sun), 0f), glint = 0f;
                    float spark = (float)Math.Pow(Max(normal.Dot(shine), 0f), 22.0);
                    if (what == Of.Gold || what == Of.Steel) glint = 0.55f * spark;
                    else if (what == Of.Glass) { glint = 0.9f * (float)Math.Pow(Max(normal.Dot(shine), 0f), 40.0); light += 0.30f * (1f - Max(-normal.Dot(ahead), 0f)); }
                    float shade = Scene(kind, p + normal * 0.12f, out w) / 0.12f;
                    light *= 0.6f + 0.4f * Min(1f, Max(shade, 0f));
                    for (int k = 0; k < 3; k++) tone[o + k] = Min(1f, c[k] * light + glint);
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
                    rgba[to] = (byte)(255f * Min(1f, r / a)); rgba[to + 1] = (byte)(255f * Min(1f, g / a)); rgba[to + 2] = (byte)(255f * Min(1f, b / a));
                    rgba[to + 3] = (byte)(255f * a / (Samples * Samples));
                }
            return rgba;
        }
    }
}
