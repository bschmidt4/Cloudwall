using System.Numerics;
using Cloudwall.Shared.Building;

namespace Cloudwall.Shared.World.Towns;

/// <summary>What something is made of. Which picture that is, only the client knows.</summary>
public enum Stuff : byte { Stone, Carved, Plaster, Adobe, Timber, Planks, Thatch, Shingles, Slate, Tiles, Canvas, Iron, Cobbles, Soil, Straw, Crop, Water, Glow, Glass, Hedge, Gem }

/// <summary>Box: as it is. Gable: a triangle that is widest at the bottom. Hip: a roof that slopes on all four sides. Drum: with eight sides. Cone: the same, up to a point. Sheet: an upright picture with holes in it. Model: one of those from Blender. Drape: something flat that follows the ground, as far above it as half its height.</summary>
public enum Form : byte { Box, Gable, Hip, Drum, Cone, Sheet, Model, Drape }

/// <summary>Something to draw. What is solid is listed on its own, because the two are not always the same.</summary>
/// <param name="Ridge">For a hip: how long its upper edge is. For a drape: 1 if it is round, or less for a ring, whose hole is that much of its width.</param>
/// <param name="Fine">Too small to be seen from far away, or indoors.</param>
/// <param name="Kit">For a model: which one. Its size is then how much larger it is than in Blender.</param>
/// <param name="Style">For a model: whose colors it gets.</param>
public readonly record struct Part(Form Form, Vector3 Center, Vector3 Size, Quaternion Turn, Stuff Stuff, Vector3 Tint, float Ridge = 0f, bool Fine = false, Kit Kit = Kit.None, Style? Style = null);

/// <summary>What has been built so far on one island.</summary>
public sealed class Yard
{
    public readonly List<Part> Parts = [];
    public readonly List<SolidBox> Solids = [];
    /// <summary>Where a chest could stand. Room is left for one.</summary>
    public readonly List<ChestSpot> Nooks = [];
    /// <summary>Floors above the ground that stairs lead to: their middle, and how far around it someone is surely still on them.</summary>
    public readonly List<(Vector3 At, float Reach)> Levels = [];
    /// <summary>The sails of mills: their middle, which way they face, how long they are, and what color.</summary>
    public readonly List<(Vector3 At, float Yaw, float Reach, Vector3 Tint)> Sails = [];
    /// <summary>Free places at the walls of houses, on the ground outside: which way they look, how much room there is on both sides, and whether there is a window above.</summary>
    public readonly List<(Vector3 At, float Yaw, float Room, bool Window)> Sides = [];
    /// <summary>Fires that light up what is around them, and how far that reaches.</summary>
    public readonly List<(Vector3 At, float Reach)> Fires = [];
}

/// <summary>
/// Puts simple shapes in place for one building, measured from the middle of its ground floor with its front toward +Z. Time gnaws at
/// whatever goes through here, if it is told to, so every kind of building can also be a ruin.
/// </summary>
public sealed class Mason
{
    /// <summary>What everyone who works on the same building shares.</summary>
    public sealed class Job(Dice dice, Noise noise)
    {
        public Dice Dice = dice;
        public readonly Noise Noise = noise;
        /// <summary>From 0, as new, to 1, hardly anything left.</summary>
        public float Decay;
        /// <summary>Whether it has all the details that newer houses have, inside and outside.</summary>
        public bool Rich;
        /// <summary>How high it once was, and how far it reaches from its middle. Corners last longest.</summary>
        public float Tall = 6f;
        public Vector2 Half = new(1000f);
        public Vector3 Middle;
        public Quaternion Turn = Quaternion.Identity;
    }

    private static readonly Vector3 White = Vector3.One;

    public readonly Yard Yard;
    public readonly Job Its;
    private readonly Vector3 _at;
    private readonly float _yaw;
    private readonly Quaternion _turn;
    /// <summary>Whether what it builds is only there to bump into, because a model already shows it.</summary>
    private readonly bool _unseen;

    public Mason(Yard yard, Job job, Vector3 at, float yaw, bool unseen = false)
    {
        (Yard, Its, _at, _yaw, _unseen) = (yard, job, at, yaw, unseen);
        _turn = Yaw(yaw);
    }

    public static Quaternion Yaw(float yaw) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
    private static Quaternion Tilt(float angle) => Quaternion.CreateFromAxisAngle(Vector3.UnitX, angle);

    /// <summary>The same building, measured from another place in it.</summary>
    public Mason Within(float x, float y, float z, float yaw = 0f) => new(Yard, Its, Place(new Vector3(x, y, z)), _yaw + yaw, _unseen);

    public Vector3 Place(Vector3 local) => _at + Vector3.Transform(local, _turn);
    public float Facing => _yaw;

    private static Vector3 Snap(Vector3 v) => new(MathF.Round(v.X * 256f) / 256f, MathF.Round(v.Y * 256f) / 256f, MathF.Round(v.Z * 256f) / 256f);

    // --- Decay ----------------------------------------------------------------------------------

    public bool Decays => Its.Decay > 0f;

    /// <summary>Up to which height something still stands at a place, above the ground of the building.</summary>
    private float LeftAt(Vector3 place)
    {
        Vector3 local = Vector3.Transform(place - Its.Middle, Quaternion.Conjugate(Its.Turn));
        float wild = Its.Noise.Fractal(place.X * 0.23f + 200f, place.Z * 0.23f, 2);
        float corner = MathF.Min(1f, MathF.Abs(local.X) / Its.Half.X) * MathF.Min(1f, MathF.Abs(local.Z) / Its.Half.Y);
        return MathF.Max(0.35f, Its.Tall * ((1f - Its.Decay) * (1.05f + 1.1f * wild) + 0.35f * corner * (1f - 0.5f * Its.Decay)));
    }

    // --- Shapes ---------------------------------------------------------------------------------

    private void Put(Form form, Vector3 center, Vector3 size, Quaternion turn, Stuff stuff, Vector3? tint, bool solid, bool fine, bool drawn, float ridge = 0f)
    {
        Vector3 at = Snap(Place(center));
        var turned = Quaternion.Normalize(_turn * turn);
        if (drawn && !_unseen)
            Yard.Parts.Add(new Part(form, at, size, turned, stuff, tint ?? White, ridge, fine));
        if (solid)
            Yard.Solids.Add(new SolidBox(at, size, turned));
    }

    /// <summary>
    /// Puts a model there. Whoever this returns builds the same out of simple shapes, which are then only there to bump into. Of what fell into
    /// ruin there is no model, so then those shapes are what is seen.
    /// </summary>
    /// <param name="tall">How much must still stand for it to be as good as new.</param>
    public Mason Show(Kit kit, Style? style, float x = 0f, float y = 0f, float z = 0f, float yaw = 0f, Vector3? size = null, bool fine = false, float tall = 0f, float roll = 0f)
    {
        if (_unseen)
            return this;
        Vector3 at = Place(new Vector3(x, y, z));
        if (Decays && (tall == 0f || LeftAt(at) - (at.Y - Its.Middle.Y) < tall))
            return this;
        Yard.Parts.Add(new Part(Form.Model, Snap(at), size ?? White, Quaternion.Normalize(_turn * Yaw(yaw) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, roll)), Stuff.Stone, White, 0f, fine, kit, style));
        return new Mason(Yard, Its, _at, _yaw, unseen: true);
    }

    /// <summary>An upright box that stands at a height.</summary>
    /// <param name="y">Its lower side.</param>
    public void Box(float x, float y, float z, float wide, float tall, float deep, Stuff stuff, Vector3? tint = null, float yaw = 0f, bool solid = true, bool fine = false, bool drawn = true)
    {
        if (wide < 0.01f || tall < 0.01f || deep < 0.01f)
            return;
        if (Decays)
        {
            const float most = 2.2f;
            // In slices, as time doesn't leave a wall equally high everywhere.
            if (MathF.Max(wide, deep) > most)
            {
                bool along = wide >= deep;
                int count = (int)MathF.Ceiling(MathF.Max(wide, deep) / 1.6f);
                float each = MathF.Max(wide, deep) / count;
                // Those next to each other that are equally high stay one piece.
                float Left(int i)
                {
                    Vector3 foot = Place(new Vector3(x, y, z) + Off((i + 0.5f) * each));
                    float left = LeftAt(foot) - (foot.Y - Its.Middle.Y);
                    return left < 0.15f ? 0f : MathF.Min(tall, MathF.Ceiling(left * 3f) / 3f);
                }
                Vector3 Off(float from) => Vector3.Transform((along ? Vector3.UnitX : Vector3.UnitZ) * (from - MathF.Max(wide, deep) / 2f), Yaw(yaw));
                for (int i = 0, next; i < count; i = next)
                {
                    float high = Left(i);
                    for (next = i + 1; next < count && Left(next) == high; next++) { }
                    if (high < 0.01f)
                        continue;
                    float length = (next - i) * each;
                    var by = Off((i + next) / 2f * each);
                    Put(Form.Box, new Vector3(x + by.X, y + high / 2f, z + by.Z), along ? new Vector3(length, high, deep) : new Vector3(wide, high, length), Yaw(yaw), stuff, tint, solid, fine, drawn);
                }
                return;
            }
            Vector3 foot = Place(new Vector3(x, y, z));
            float left = LeftAt(foot) - (foot.Y - Its.Middle.Y);
            if (left < 0.15f)
                return;
            tall = MathF.Min(tall, MathF.Ceiling(left * 3f) / 3f);
        }
        Put(Form.Box, new Vector3(x, y + tall / 2f, z), new Vector3(wide, tall, deep), Yaw(yaw), stuff, tint, solid, fine, drawn);
    }

    /// <summary>The same between two corners.</summary>
    public void Fill(float x0, float x1, float y0, float y1, float z0, float z1, Stuff stuff, Vector3? tint = null, bool solid = true, bool fine = false, bool drawn = true) =>
        Box((x0 + x1) / 2f, y0, (z0 + z1) / 2f, x1 - x0, y1 - y0, z1 - z0, stuff, tint, 0f, solid, fine, drawn);

    /// <summary>A flat board that slopes toward +Z, or toward -Z with a negative angle.</summary>
    public void Slope(Vector3 center, float wide, float thick, float length, float angle, Stuff stuff, Vector3? tint = null, bool solid = true, bool drawn = true, bool fine = false)
    {
        if (!Decays)
        {
            Put(Form.Box, center, new Vector3(wide, thick, length), Tilt(angle), stuff, tint, solid, fine, drawn);
            return;
        }
        int across = Math.Max(1, (int)MathF.Round(wide / 1.3f)), along = Math.Max(1, (int)MathF.Round(length / 1.3f));
        Vector3 Piece(float i, int k) => center + Vector3.Transform(new Vector3((i / across - 0.5f) * wide, 0f, ((k + 0.5f) / along - 0.5f) * length), Tilt(angle));
        bool Left(int i, int k) => i < across && Place(Piece(i + 0.5f, k)) is var at && at.Y - Its.Middle.Y < LeftAt(at) - 0.2f;
        for (int k = 0; k < along; k++)
            for (int i = 0, next; i < across; i = next + 1)
            {
                for (next = i; Left(next, k); next++) { }
                if (next > i)
                    Put(Form.Box, Piece((i + next) / 2f, k), new Vector3(wide * (next - i) / across, thick, length / along), Tilt(angle), stuff, tint, solid, fine, drawn);
            }
    }

    /// <summary>A board turned within the plane of a wall, such as the braces of a timber frame. Never solid.</summary>
    public void Brace(Vector3 center, float length, float wide, float thick, float angle, Stuff stuff, Vector3? tint = null)
    {
        if (!Decays)
            Put(Form.Box, center, new Vector3(length, wide, thick), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle), stuff, tint, false, false, true);
    }

    /// <summary>The triangle below a roof, across X.</summary>
    public void Gable(float x, float y, float z, float wide, float tall, float thick, Stuff stuff, Vector3? tint = null, float yaw = 0f)
    {
        const int steps = 4;
        var here = Within(x, y, z, yaw);
        if (!Decays)
            here.Put(Form.Gable, new Vector3(0f, tall / 2f, 0f), new Vector3(wide, tall, thick), Quaternion.Identity, stuff, tint, false, false, true);
        for (int i = 0; i < steps - 1; i++)
            here.Box(0f, tall * i / steps, 0f, wide * (1f - (i + 1f) / steps), tall / steps, thick, stuff, tint, drawn: Decays);
    }

    /// <summary>A roof that slopes on all sides and is solid throughout.</summary>
    public void Hip(float y, float wide, float tall, float deep, Stuff stuff, Vector3? tint = null)
    {
        if (Decays)
            return;
        float ridge = MathF.Max(0f, wide - deep);
        Put(Form.Hip, new Vector3(0f, y + tall / 2f, 0f), new Vector3(wide, tall, deep), Quaternion.Identity, stuff, tint, false, false, true, ridge);
        for (int i = 0; i < 3; i++)
            if (1f - (i + 0.8f) / 3f is var part)
                Box(0f, y + tall * i / 3f, 0f, ridge + (wide - ridge) * part, tall / 3f, deep * part, stuff, drawn: false);
    }

    /// <summary>Something round.</summary>
    /// <param name="wide">From side to side.</param>
    public void Drum(float x, float y, float z, float wide, float tall, Stuff stuff, Vector3? tint = null, bool solid = true, bool fine = false, bool cone = false)
    {
        if (Decays)
        {
            Vector3 foot = Place(new Vector3(x, y, z));
            float left = LeftAt(foot) - (foot.Y - Its.Middle.Y);
            if (left < 0.15f || cone)
                return;
            tall = MathF.Min(tall, MathF.Ceiling(left * 3f) / 3f);
        }
        Vector3 center = new(x, y + tall / 2f, z);
        Put(cone ? Form.Cone : Form.Drum, center, new Vector3(wide, tall, wide), Quaternion.Identity, stuff, tint, false, fine, true);
        if (solid && !cone)
            Put(Form.Drum, center, new Vector3(wide * 0.88f, tall, wide * 0.88f), Quaternion.Identity, stuff, null, true, fine, false);
        else if (solid)
            for (int i = 0; i < 3; i++)
                if (0.88f * (1f - (i + 0.7f) / 3f) is var part)
                    Box(x, y + tall * i / 3f, z, wide * part, tall / 3f, wide * part, stuff, drawn: false);
    }

    /// <summary>An upright picture of something that grows. Nobody is stopped by it.</summary>
    public void Sheet(float x, float y, float z, float wide, float tall, Vector3? tint = null, float yaw = 0f) =>
        Put(Form.Sheet, new Vector3(x, y + tall / 2f, z), new Vector3(wide, tall, 0f), Yaw(yaw), Stuff.Crop, tint, false, true, true);

    // --- Walls ----------------------------------------------------------------------------------

    /// <summary>A hole in a wall, measured along it from its middle.</summary>
    public readonly record struct Gap(float At, float Wide, float From, float To);

    /// <summary>Someone who works on a wall between two points: X goes along it, and Z outward. Goes to the right, as seen from outside.</summary>
    public (Mason On, float Length) Along(float x0, float z0, float x1, float z1)
    {
        float dx = x1 - x0, dz = z1 - z0;
        return (Within((x0 + x1) / 2f, 0f, (z0 + z1) / 2f, MathF.Atan2(-dz, dx)), MathF.Sqrt(dx * dx + dz * dz));
    }

    /// <summary>A wall that is as long as it says, with holes in it. They must not overlap.</summary>
    /// <param name="glazed">Whether nothing gets through its windows. That also takes far fewer solid parts.</param>
    public void Wall(float length, float y, float tall, float thick, Stuff stuff, Vector3 tint, IReadOnlyList<Gap> gaps, bool glazed = false)
    {
        glazed &= !Decays;
        if (glazed)
            Pieces([.. gaps.Where(g => g.From <= 0f)], solid: true, drawn: false);
        Pieces(gaps, solid: !glazed, drawn: true);
        void Pieces(IReadOnlyList<Gap> gaps, bool solid, bool drawn)
        {
            float from = -length / 2f;
            foreach (var gap in gaps.OrderBy(g => g.At))
            {
                float a = gap.At - gap.Wide / 2f, b = gap.At + gap.Wide / 2f;
                Fill(from, a, y, y + tall, -thick / 2f, thick / 2f, stuff, tint, solid, drawn: drawn);
                Fill(a, b, y, y + gap.From, -thick / 2f, thick / 2f, stuff, tint, solid, drawn: drawn);
                Fill(a, b, y + gap.To, y + tall, -thick / 2f, thick / 2f, stuff, tint, solid, drawn: drawn);
                from = b;
            }
            Fill(from, length / 2f, y, y + tall, -thick / 2f, thick / 2f, stuff, tint, solid, drawn: drawn);
        }
    }
}
