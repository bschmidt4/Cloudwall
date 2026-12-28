using System;
using System.Collections.Generic;
using Cloudwall.Shared.Items;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// The body of a strange fruit, which can have any shape at all: rings, knots, coils, cages, hands. Each is described by how far any point is from its
/// surface, so that pieces can grow into each other, twist, bend and have holes. A mesh is then laid around that.
/// </summary>
public static class FruitBody
{
    /// <summary>Everything happens within this far from the middle.</summary>
    private const float Room = 2.1f;
    /// <summary>How finely the mesh is laid, and how many of those cells are looked at together at first.</summary>
    private const int Cells = 60, Block = 4;

    /// <summary>Numbers that are always the same for the same fruit.</summary>
    private struct Chance(uint state)
    {
        public float Next()
        {
            state = state * 747796405u + 2891336453u;
            uint word = ((state >> (int)((state >> 28) + 4)) ^ state) * 277803737u;
            return ((word >> 22) ^ word) / 4294967296f;
        }
        public float Between(float least, float most) => least + (most - least) * Next();
        public int Of(int many) => Math.Min(many - 1, (int)(Next() * many));
        public Vector3 Way()
        {
            float y = Between(-1f, 1f), turn = Next() * MathF.Tau, flat = MathF.Sqrt(1f - y * y);
            return new Vector3(MathF.Cos(turn) * flat, y, MathF.Sin(turn) * flat);
        }
    }

    // --- Pieces -------------------------------------------------------------------------------

    /// <summary>Whichever is closer, with the seam between them filled in.</summary>
    private static float Join(float a, float b, float soft)
    {
        float h = MathF.Max(soft - MathF.Abs(a - b), 0f) / soft;
        return MathF.Min(a, b) - h * h * soft * 0.25f;
    }

    private static float Cut(float a, float hole, float soft) => -Join(-a, hole, soft);

    /// <summary>A tube through points, each with its own thickness.</summary>
    private static float Tube(Vector3 p, List<(Vector3 At, float Thick)> way)
    {
        float least = float.MaxValue;
        for (int i = 1; i < way.Count; i++)
        {
            var (a, thick) = way[i - 1];
            var (b, next) = way[i];
            Vector3 along = b - a;
            float t = Math.Clamp((p - a).Dot(along) / MathF.Max(along.LengthSquared(), 1e-6f), 0f, 1f);
            least = MathF.Min(least, (p - a - along * t).Length() - Mathf.Lerp(thick, next, t));
        }
        return least;
    }

    private static float Block3(Vector3 p, Vector3 half, float round)
    {
        Vector3 q = p.Abs() - half + Vector3.One * round;
        return q.Max(Vector3.Zero).Length() + MathF.Min(MathF.Max(q.X, MathF.Max(q.Y, q.Z)), 0f) - round;
    }

    /// <summary>A ring that stands upright.</summary>
    private static float Ring(Vector3 p, float wide, float thick) => new Vector2(new Vector2(p.X, p.Y).Length() - wide, p.Z).Length() - thick;

    private static float Egg(Vector3 p, Vector3 half)
    {
        float k = (p / half).Length(), g = (p / (half * half)).Length();
        return g < 1e-4f ? -MathF.Min(half.X, MathF.Min(half.Y, half.Z)) : k * (k - 1f) / g;
    }

    private static Vector3 Turned(Vector3 p, float angle)
    {
        var (sin, cos) = MathF.SinCos(angle);
        return new Vector3(p.X * cos - p.Z * sin, p.Y, p.X * sin + p.Z * cos);
    }

    // --- Bodies -------------------------------------------------------------------------------

    /// <summary>Only ever add to the end, and raise <see cref="Find.Bodies"/>, or old fruits change.</summary>
    private static Func<Vector3, float> Shape(int body, float length, float width, float bend, ref Chance luck)
    {
        float turn = luck.Next() * MathF.Tau;
        switch (body)
        {
            case 0:
            {
                // Anything from a ball to a block
                var half = new Vector3(0.6f + 0.35f * width, 0.6f + 0.4f * length, 0.6f + 0.35f * luck.Next());
                float round = MathF.Min(half.X, MathF.Min(half.Y, half.Z)) * (0.25f + 0.7f * bend);
                return p => Block3(p, half, round);
            }
            case 1:
            {
                // Balls that grew on top of each other
                var balls = new List<(Vector3 At, float Far)>();
                float y = -0.7f;
                for (int i = 0, many = 2 + luck.Of(3); i < many; i++)
                {
                    float far = (0.62f - 0.12f * i) * luck.Between(0.7f, 1.15f);
                    balls.Add((new Vector3(luck.Between(-0.25f, 0.25f) * bend, y, luck.Between(-0.25f, 0.25f) * bend), far));
                    y += far * 1.15f;
                }
                return p =>
                {
                    float d = float.MaxValue;
                    foreach (var (at, far) in balls)
                        d = Join(d, (p - at).Length() - far, 0.18f);
                    return d;
                };
            }
            case 2:
            {
                // A lantern with ribs
                int ribs = 4 + luck.Of(6);
                float deep = 0.08f + 0.16f * bend, flat = 0.6f + 0.7f * length;
                return p => (new Vector3(p.X, p.Y / flat, p.Z).Length() - 0.9f - deep * MathF.Cos(MathF.Atan2(p.Z, p.X) * ribs) * Math.Clamp(new Vector2(p.X, p.Z).Length() * 1.6f, 0f, 1f)) * 0.7f;
            }
            case 3:
            {
                // A star that stands on its points
                int points = 5 + luck.Of(4);
                float thick = 0.24f + 0.16f * width, far = 0.8f + 0.4f * length;
                var arms = new List<List<(Vector3, float)>>();
                for (int i = 0; i < points; i++)
                {
                    float angle = MathF.PI / 2f + i * MathF.Tau / points;
                    arms.Add([(Vector3.Zero, thick), (new Vector3(MathF.Cos(angle), MathF.Sin(angle), 0f) * far, 0.05f)]);
                }
                return p =>
                {
                    float d = float.MaxValue;
                    foreach (var arm in arms)
                        d = Join(d, Tube(p, arm), 0.12f);
                    return d;
                };
            }
            case 4:
            {
                float thick = 0.2f + 0.2f * width, tall = 0.9f + 0.4f * length;
                return p => Ring(new Vector3(p.X, p.Y / tall, p.Z), 0.75f, thick) * 0.85f;
            }
            case 5:
            {
                // A knot
                int around = 2 + luck.Of(2), through = around == 2 ? 3 + 2 * luck.Of(2) : 4;
                var way = new List<(Vector3, float)>();
                float thick = 0.15f + 0.09f * width;
                for (int i = 0; i <= 90; i++)
                {
                    float t = i / 90f * MathF.Tau, far = 0.72f + 0.32f * MathF.Cos(through * t);
                    way.Add((new Vector3(far * MathF.Cos(around * t), far * MathF.Sin(around * t), 0.38f * MathF.Sin(through * t)), thick));
                }
                return p => Tube(p, way);
            }
            case 6:
            {
                // A coil, thicker towards the bottom
                float turns = 2f + 2f * length, wide = 0.45f + 0.3f * width;
                var way = new List<(Vector3, float)>();
                for (int i = 0; i <= 80; i++)
                {
                    float t = i / 80f, angle = turn + t * turns * MathF.Tau, far = wide * (1.15f - (0.6f + 0.55f * bend) * t);
                    way.Add((new Vector3(MathF.Cos(angle) * far, -0.8f + 1.7f * t, MathF.Sin(angle) * far), 0.24f - 0.12f * t));
                }
                return p => Tube(p, way);
            }
            case 7:
            {
                // Many together, fewer towards the bottom
                var balls = new List<(Vector3 At, float Far)>();
                for (int i = 0, many = 12 + luck.Of(12); i < many; i++)
                {
                    float t = (i + 0.5f) / many, angle = i * 2.4f + turn, wide = 0.62f * MathF.Sqrt(t) * MathF.Sqrt(MathF.Min(1f, (1.12f - t) * 4f));
                    balls.Add((new Vector3(MathF.Cos(angle) * wide, -0.95f + 1.75f * t, MathF.Sin(angle) * wide), luck.Between(0.24f, 0.3f + 0.12f * width)));
                }
                return p =>
                {
                    float d = float.MaxValue;
                    foreach (var (at, far) in balls)
                        d = Join(d, (p - at).Length() - far, 0.05f);
                    return d;
                };
            }
            case 8:
            {
                // Spikes all over
                int many = 16 + luck.Of(20);
                float middle = 0.5f + 0.2f * width, far = 0.95f + 0.4f * length;
                var spikes = new List<List<(Vector3, float)>>();
                for (int i = 0; i < many; i++)
                {
                    float y = 1f - 2f * (i + 0.5f) / many, flat = MathF.Sqrt(1f - y * y), angle = i * 2.39996f;
                    var way = new Vector3(MathF.Cos(angle) * flat, y, MathF.Sin(angle) * flat);
                    spikes.Add([(way * middle * 0.7f, 0.19f), (way * far, 0.03f)]);
                }
                return p =>
                {
                    float d = p.Length() - middle;
                    foreach (var spike in spikes)
                        d = Join(d, Tube(p, spike), 0.08f);
                    return d;
                };
            }
            case 9:
            {
                // A hand that hangs down, with too many fingers
                int fingers = 5 + luck.Of(6);
                var all = new List<List<(Vector3, float)>>();
                for (int i = 0; i < fingers; i++)
                {
                    float angle = turn + i * MathF.Tau / fingers, far = luck.Between(0.35f, 0.75f), down = luck.Between(1f, 1.5f), curl = luck.Between(-0.5f, 0.7f) * (0.4f + bend);
                    var finger = new List<(Vector3, float)>();
                    for (int k = 0; k <= 8; k++)
                    {
                        float t = k / 8f, wide = far * MathF.Sin(t * 2.2f) * (1f - curl * t * t);
                        finger.Add((new Vector3(MathF.Cos(angle + curl * t) * wide, 0.6f - down * t, MathF.Sin(angle + curl * t) * wide), 0.2f - 0.1f * t));
                    }
                    all.Add(finger);
                }
                return p =>
                {
                    float d = Egg(p - new Vector3(0f, 0.55f, 0f), new Vector3(0.42f, 0.36f, 0.42f));
                    foreach (var finger in all)
                        d = Join(d, Tube(p, finger), 0.1f);
                    return d;
                };
            }
            case 10:
            {
                // A screw with three to six sides
                int sides = 3 + luck.Of(4);
                float wound = (1f + 2.5f * bend) * (luck.Next() < 0.5f ? 1f : -1f), wide = 0.5f + 0.25f * width;
                return p =>
                {
                    var q = Turned(p, p.Y * wound);
                    float angle = MathF.Atan2(q.Z, q.X), step = MathF.Tau / sides, near = angle - step * MathF.Round(angle / step);
                    float flat = new Vector2(q.X, q.Z).Length() * MathF.Cos(near) - wide * (1f - 0.35f * p.Y);
                    var edge = new Vector2(flat + 0.12f, MathF.Abs(p.Y) - 0.95f + 0.12f);
                    return (edge.Max(Vector2.Zero).Length() + MathF.Min(MathF.Max(edge.X, edge.Y), 0f) - 0.12f) * 0.65f;
                };
            }
            case 11:
            {
                // A sickle, thick in its middle
                float open = 1.7f + 1.9f * bend, thick = 0.22f + 0.2f * width;
                var way = new List<(Vector3, float)>();
                for (int i = 0; i <= 28; i++)
                {
                    float t = i / 28f, angle = MathF.PI / 2f + 0.5f + open * t;
                    way.Add((new Vector3(MathF.Cos(angle) * 0.95f + 0.45f, MathF.Sin(angle) * 0.95f, 0f), 0.06f + thick * MathF.Pow(MathF.Sin(MathF.PI * Math.Clamp(t * 0.9f + 0.05f, 0f, 1f)), 0.8f)));
                }
                return p => Tube(p, way);
            }
            case 12:
            {
                // Rings that hang in each other, which nothing that grows should be able to do
                int many = 2 + luck.Of(2);
                float thick = 0.12f + 0.08f * width, wide = many == 2 ? 0.55f : 0.42f, apart = many == 2 ? 0.62f : 0.52f;
                return p =>
                {
                    float d = float.MaxValue;
                    for (int i = 0; i < many; i++)
                    {
                        var q = p - new Vector3(0f, (i - (many - 1) / 2f) * apart * 1.25f, 0f);
                        d = MathF.Min(d, Ring(i % 2 == 0 ? q : new Vector3(q.Z, q.Y, q.X), wide, thick));
                    }
                    return d;
                };
            }
            case 13:
            {
                // A cage with something in it
                float half = 0.8f, bar = 0.1f + 0.07f * width, core = 0.3f + 0.25f * length;
                bool round = luck.Next() < 0.5f;
                return p =>
                {
                    var q = Turned(p, turn).Abs();
                    // The bars run along the edges of a block, or as three rings around a ball.
                    float d = round
                        ? MathF.Min(Ring(p, 0.88f, bar), MathF.Min(Ring(new Vector3(p.Z, p.Y, p.X), 0.88f, bar), Ring(new Vector3(p.X, p.Z, p.Y), 0.88f, bar)))
                        : MathF.Min(Bar(q.X, q.Y, q.Z), MathF.Min(Bar(q.Y, q.X, q.Z), Bar(q.Z, q.X, q.Y)));
                    return MathF.Min(d, p.Length() - core);
                    float Bar(float along, float a, float b) => new Vector3(MathF.Max(along - half, 0f), a - half, b - half).Length() - bar;
                };
            }
            case 14:
            {
                // Holes that wind all the way through it
                float fine = 3.6f + 2.4f * bend, thick = 0.35f + 0.3f * width;
                var half = new Vector3(0.95f, 0.8f + 0.45f * length, 0.95f);
                return p =>
                {
                    var q = p * fine + Vector3.One * turn;
                    float web = (MathF.Abs(MathF.Sin(q.X) * MathF.Cos(q.Y) + MathF.Sin(q.Y) * MathF.Cos(q.Z) + MathF.Sin(q.Z) * MathF.Cos(q.X)) - thick) / fine * 0.7f;
                    return -Join(-Egg(p, half), -web, 0.06f);
                };
            }
            case 15:
            {
                // A heart
                float fat = 0.38f + 0.12f * width;
                List<(Vector3, float)> left = [(new Vector3(-0.42f, 0.42f, 0f), fat), (new Vector3(0f, -0.85f, 0f), 0.08f)], right = [(new Vector3(0.42f, 0.42f, 0f), fat), (new Vector3(0f, -0.85f, 0f), 0.08f)];
                return p => Join(Tube(p, left), Tube(p, right), 0.1f);
            }
            case 16:
            {
                // Branches like a coral
                var all = new List<List<(Vector3, float)>>();
                void Grow(Vector3 from, Vector3 way, float thick, float far, int left, ref Chance c)
                {
                    var to = from + way * far;
                    all.Add([(from, thick), (to, thick * 0.78f)]);
                    for (int i = 0; left > 0 && i < 2 + (left == 3 ? 1 : 0); i++)
                        Grow(to, (way + c.Way() * 0.95f).Normalized(), thick * 0.75f, far * 0.78f, left - 1, ref c);
                }
                Grow(new Vector3(0f, -0.9f, 0f), Vector3.Up, 0.22f + 0.08f * width, 0.62f, 3, ref luck);
                return p =>
                {
                    float d = float.MaxValue;
                    foreach (var branch in all)
                        d = Join(d, Tube(p, branch), 0.06f);
                    return d;
                };
            }
            case 17:
            {
                // Plates on top of each other, like a tower
                int many = 3 + luck.Of(3);
                float[] wide = new float[many];
                for (int i = 0; i < many; i++)
                    wide[i] = luck.Between(0.5f, 1f);
                return p =>
                {
                    float d = new Vector2(MathF.Max(MathF.Abs(p.Y) - 0.8f, 0f), new Vector2(p.X, p.Z).Length()).Length() - 0.2f;
                    for (int i = 0; i < many; i++)
                        d = Join(d, Egg(p - new Vector3(0f, -0.8f + 1.6f * i / (many - 1), 0f), new Vector3(wide[i], 0.6f / many, wide[i])), 0.08f);
                    return d;
                };
            }
            case 18:
            {
                // Petals around a heart, half open
                int petals = 4 + luck.Of(5);
                float lean = 0.3f + 0.7f * bend, wide = MathF.Min(0.36f, 1.5f / petals);
                return p =>
                {
                    float d = Egg(p + new Vector3(0f, 0.1f, 0f), new Vector3(0.36f, 0.75f, 0.36f));
                    for (int i = 0; i < petals; i++)
                    {
                        var q = Turned(p + new Vector3(0f, 0.75f, 0f), i * MathF.Tau / petals);
                        var (sin, cos) = MathF.SinCos(lean);
                        q = new Vector3(q.X * cos - q.Y * sin, q.X * sin + q.Y * cos, q.Z);
                        d = MathF.Min(d, Egg(q - new Vector3(0.1f, 0.7f, 0f), new Vector3(0.12f, 0.75f, wide)));
                    }
                    return d;
                };
            }
            default:
            {
                // A cut stone, with flat sides wherever they fell
                var sides = new List<(Vector3 Way, float Far)>();
                for (int i = 0, many = 7 + luck.Of(8); i < many; i++)
                {
                    float y = 1f - 2f * (i + 0.5f) / many, flat = MathF.Sqrt(1f - y * y), angle = i * 2.39996f + turn;
                    sides.Add((new Vector3(MathF.Cos(angle) * flat, y, MathF.Sin(angle) * flat), luck.Between(0.6f, 0.95f)));
                }
                float tall = 0.9f + 0.4f * length;
                return p =>
                {
                    var q = new Vector3(p.X, p.Y / tall, p.Z);
                    float d = q.Length() - 1.15f;
                    foreach (var (way, far) in sides)
                        d = -Join(-d, far - q.Dot(way), 0.05f);
                    return d * 0.85f;
                };
            }
        }
    }

    /// <summary>What grows on it or was taken out of it.</summary>
    private static Func<Vector3, float> Dress(Func<Vector3, float> shape, int extra, ref Chance luck)
    {
        if (extra == 0)
            return shape;
        if (extra == 5)
        {
            float fine = luck.Between(9f, 18f), deep = luck.Between(0.02f, 0.05f);
            return p => (shape(p) + deep * MathF.Sin(p.Y * fine)) * 0.8f;
        }
        var spots = new List<(Vector3 At, Vector3 Way, float Far)>();
        for (int i = 0, many = extra switch { 1 => 3 + luck.Of(5), 4 => 1 + luck.Of(2), _ => 6 + luck.Of(10) }; i < many; i++)
        {
            // From far away straight in until something is in the way
            Vector3 way = luck.Way(), at = way * Room;
            float d = shape(at), far = luck.Next();
            for (int k = 0; k < 60 && d > 0.01f && at.Dot(way) > -Room; k++)
                d = shape(at -= way * MathF.Max(d * 0.6f, 0.01f));
            if (d <= 0.01f)
                spots.Add((at, way, far));
        }
        return p =>
        {
            float d = shape(p);
            foreach (var (at, way, far) in spots)
                switch (extra)
                {
                    // Horns, warts, dents, and small ones that sprout from it
                    case 1:
                        d = Join(d, Tube(p, at - way * 0.1f, 0.16f, at + (way + Vector3.Up * 0.5f) * (0.3f + 0.25f * far), 0.03f), 0.08f);
                        break;
                    case 2:
                        d = Join(d, (p - at).Length() - 0.08f - 0.1f * far, 0.05f);
                        break;
                    case 3:
                        d = Cut(d, (p - at - way * 0.05f).Length() - 0.13f - 0.12f * far, 0.05f);
                        break;
                    default:
                        d = Join(d, (p - at - way * 0.2f).Length() - 0.22f - 0.14f * far, 0.08f);
                        break;
                }
            return d;
        };
    }

    private static float Tube(Vector3 p, Vector3 a, float thick, Vector3 b, float next)
    {
        Vector3 along = b - a;
        float t = Math.Clamp((p - a).Dot(along) / along.LengthSquared(), 0f, 1f);
        return (p - a - along * t).Length() - Mathf.Lerp(thick, next, t);
    }

    private static Func<Vector3, float> Distort(Func<Vector3, float> shape, int how, ref Chance luck)
    {
        float much = luck.Between(0.4f, 1f) * (luck.Next() < 0.5f ? 1f : -1f);
        return how switch
        {
            // Wound up, bent, thinner towards one end, or leaning
            1 => p => shape(Turned(p, p.Y * much * 1.6f)) * 0.75f,
            2 => p => shape(new Vector3(p.X + much * 0.45f * (p.Y * p.Y - 0.4f), p.Y, p.Z)) * 0.8f,
            3 => p => { float thin = 1f + 0.35f * much * Math.Clamp(p.Y, -1.2f, 1.2f); return shape(new Vector3(p.X * thin, p.Y, p.Z * thin)) * 0.7f; },
            4 => p => shape(new Vector3(p.X + 0.4f * much * p.Y, p.Y, p.Z)) * 0.8f,
            _ => shape,
        };
    }

    // --- The mesh -----------------------------------------------------------------------------

    /// <param name="Top">Where its stem belongs.</param>
    /// <param name="High">How far it goes up from its middle, and as far down.</param>
    public sealed record Grown(Vector3[] Points, Vector3[] Normals, int[] Order, Vector3 Top, float High)
    {
        public ArrayMesh Mesh()
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Godot.Mesh.ArrayType.Max);
            arrays[(int)Godot.Mesh.ArrayType.Vertex] = Points;
            arrays[(int)Godot.Mesh.ArrayType.Normal] = Normals;
            arrays[(int)Godot.Mesh.ArrayType.Index] = Order;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
            return mesh;
        }
    }

    /// <summary>Can be called from any thread.</summary>
    /// <param name="size">How many meters it measures at its longest.</param>
    public static Grown Grow(in Find f, float size)
    {
        var luck = new Chance((uint)(f.First * 131071 + f.Second * 8191 + f.Bend * 977 + f.Length * 31 + f.Width));
        var shape = Shape(f.Might, f.Length / 255f, f.Width / 255f, f.Bend / 255f, ref luck);
        shape = Distort(Dress(shape, f.Guard, ref luck), f.First % 6, ref luck);

        const int side = Cells + 1;
        const float step = 2f * Room / Cells;
        static Vector3 Place(int x, int y, int z) => new Vector3(x, y, z) * step - Vector3.One * Room;
        static int At(int x, int y, int z) => (x * side + y) * side + z;
        var far = new float[side * side * side];
        // Most of the room is empty, so look at large blocks first, and more closely only where the surface may be.
        const float reach = Block * step * 0.8660254f * 2f;
        for (int bx = 0; bx < side; bx += Block)
            for (int by = 0; by < side; by += Block)
                for (int bz = 0; bz < side; bz += Block)
                {
                    float middle = shape(Place(bx, by, bz) + Vector3.One * (Block * step / 2f));
                    for (int x = bx; x < Math.Min(bx + Block, side); x++)
                        for (int y = by; y < Math.Min(by + Block, side); y++)
                            for (int z = bz; z < Math.Min(bz + Block, side); z++)
                                // Closed at the edges, whatever happens
                                far[At(x, y, z)] = x is 0 or Cells || y is 0 or Cells || z is 0 or Cells ? 1f : MathF.Abs(middle) > reach ? middle : shape(Place(x, y, z));
                }

        // One corner in each cell the surface goes through
        var corner = new int[side * side * side];
        var points = new List<Vector3>();
        for (int x = 0; x < Cells; x++)
            for (int y = 0; y < Cells; y++)
                for (int z = 0; z < Cells; z++)
                {
                    var sum = Vector3.Zero;
                    int crossed = 0;
                    for (int e = 0; e < 12; e++)
                    {
                        // Edges along x, y and z, four of each
                        int axis = e / 4, u = e & 1, v = e >> 1 & 1;
                        var (ax, ay, az) = axis switch { 0 => (0, u, v), 1 => (u, 0, v), _ => (u, v, 0) };
                        float a = far[At(x + ax, y + ay, z + az)], b = far[At(x + ax + (axis == 0 ? 1 : 0), y + ay + (axis == 1 ? 1 : 0), z + az + (axis == 2 ? 1 : 0))];
                        if (a < 0f == b < 0f)
                            continue;
                        float t = a / (a - b);
                        sum += new Vector3(ax + (axis == 0 ? t : 0f), ay + (axis == 1 ? t : 0f), az + (axis == 2 ? t : 0f));
                        crossed++;
                    }
                    corner[At(x, y, z)] = crossed == 0 ? -1 : points.Count;
                    if (crossed > 0)
                        points.Add(Place(x, y, z) + sum / crossed * step);
                }
        // And four of them around each edge that goes through the surface
        var order = new List<int>();
        for (int x = 1; x < Cells; x++)
            for (int y = 1; y < Cells; y++)
                for (int z = 1; z < Cells; z++)
                {
                    bool inside = far[At(x, y, z)] < 0f;
                    void Side(bool next, int a, int b, int c, int d)
                    {
                        if (inside == next)
                            return;
                        order.AddRange(inside ? [a, c, b, a, d, c] : [a, b, c, a, c, d]);
                    }
                    Side(far[At(x + 1, y, z)] < 0f, corner[At(x, y - 1, z - 1)], corner[At(x, y, z - 1)], corner[At(x, y, z)], corner[At(x, y - 1, z)]);
                    Side(far[At(x, y + 1, z)] < 0f, corner[At(x - 1, y, z - 1)], corner[At(x - 1, y, z)], corner[At(x, y, z)], corner[At(x, y, z - 1)]);
                    Side(far[At(x, y, z + 1)] < 0f, corner[At(x - 1, y - 1, z)], corner[At(x, y - 1, z)], corner[At(x, y, z)], corner[At(x - 1, y, z)]);
                }

        var normals = new Vector3[points.Count];
        const float little = step * 0.5f;
        Vector3 least = Vector3.One * float.MaxValue, most = -least;
        for (int i = 0; i < points.Count; i++)
        {
            var p = points[i];
            normals[i] = new Vector3(shape(p + Vector3.Right * little) - shape(p - Vector3.Right * little), shape(p + Vector3.Up * little) - shape(p - Vector3.Up * little),
                shape(p + Vector3.Back * little) - shape(p - Vector3.Back * little)).Normalized();
            (least, most) = (least.Min(p), most.Max(p));
        }
        Vector3 around = most - least, center = (most + least) / 2f;
        float scale = size / MathF.Max(around.X, MathF.Max(around.Y, around.Z));
        Vector3 top = Vector3.Zero;
        float best = float.MinValue;
        for (int i = 0; i < points.Count; i++)
        {
            var p = points[i] = (points[i] - center) * scale;
            // As high up as can be, and rather in the middle
            if (p.Y - 0.3f * new Vector2(p.X, p.Z).Length() is var good && good > best)
                (best, top) = (good, p);
        }
        return new Grown([.. points], normals, [.. order], top, around.Y * scale / 2f);
    }
}
