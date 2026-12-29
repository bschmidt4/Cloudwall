using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// What seemed to be a chest. Shut and on the ground it is the very same chest, piece by piece. Its lid is a jaw full of teeth. A small one hops and snaps, and
/// a large one unfolds long arms and legs, bends forward, and goes on all fours. It looks along -Z.
/// </summary>
public partial class MimicModel : Node3D
{
    /// <summary>An arm or a leg of two bones, that reaches for a point.</summary>
    private sealed class Limb
    {
        public required Node3D Upper, Lower, End;
        public required float Long, Short;
        /// <summary>Where it begins on the chest, and where its end is and rests, seen from the ground below the animal.</summary>
        public Vector3 Root, At, Rest;
        /// <summary>Which way its joint bends.</summary>
        public Vector3 Bends;
        /// <summary>When it steps, in parts of a full step.</summary>
        public float Beat;
        public bool Arm;
        public float Side;

        public void Reach(Vector3 root, float share)
        {
            Vector3 to = At - root;
            float far = Mathf.Clamp(to.Length(), (Long + Short) * 0.2f * share, (Long + Short) * 0.995f * share);
            Vector3 way = to.LengthSquared() > 1e-6f ? to.Normalized() : Vector3.Down;
            float a = Long * share, b = Short * share, along = Mathf.Clamp((a * a - b * b + far * far) / (2f * far), -a, a), out1 = Mathf.Sqrt(Mathf.Max(0f, a * a - along * along));
            Vector3 aside = (Bends - way * Bends.Dot(way)).Normalized(), joint = root + way * along + aside * out1, end = root + way * far;
            Upper.Transform = Bone(root, joint, aside, share);
            Lower.Transform = Bone(joint, end, aside, share);
            End.Position = end;
        }

        private static Transform3D Bone(Vector3 from, Vector3 to, Vector3 front, float size)
        {
            Vector3 y = (to - from).Normalized(), x = y.Cross(front).Normalized();
            return new Transform3D(new Basis(x, y, x.Cross(y)).Scaled(Vector3.One * size), from);
        }
    }

    private readonly ChestParts _made;
    private readonly bool _small;
    private readonly Node3D _box = new(), _limbs = new();
    private readonly List<Node3D> _hidden = [], _tongue = [];
    private readonly List<GeometryInstance3D> _drawn = [];
    private readonly List<Limb> _all = [];
    private readonly float _middle;
    private readonly OmniLight3D _glare;

    private float _out, _open, _pitch, _twist, _roll, _rise, _ahead, _squash = 1f, _licks, _step, _paces, _hop, _age;
    private bool _awake, _begun;
    private float _flash;

    public MimicModel() : this(default, false) { }

    public MimicModel(ChestLook look, bool small)
    {
        if (look.Shape == ChestShape.Old)
            look = new ChestLook(small ? ChestShape.Trunk : ChestShape.Coffer, ChestPlace.Common, ChestLight.Good, 77);
        _small = small;
        _made = ChestMaker.Make(look);
        _middle = _made.Size.Y * 0.42f;
        AddChild(_box);
        _box.AddChild(_made.Body);
        AddChild(_limbs);
        Teeth(look);
        if (!small)
            Limbs();
        _glare = new OmniLight3D { LightColor = new Color(1f, 0.55f, 0.25f), LightEnergy = 0f, OmniRange = 1.6f, Position = _made.Mouth + new Vector3(0f, 0.12f, 0.05f) };
        _box.AddChild(_glare);
        void Gather(Node of)
        {
            if (of is GeometryInstance3D one)
                _drawn.Add(one);
            foreach (var child in of.GetChildren())
                Gather(child);
        }
        Gather(this);
        Settle();
    }

    private static MeshInstance3D Of(Joiner made) => new() { Mesh = made.Done() };

    private static readonly Material Ivory = Painted.Cloth(new Color("d9cda6")), Gums = Painted.Cloth(new Color("5a3236")), Tongue = Painted.Cloth(new Color("8a4a52")), Skin = Painted.Cloth(new Color("a48a7a")), Claw = Painted.Metal(new Color("4a4038")),
        Eye = Painted.Metal(new Color("f0c44c"), 2.6f), Slit = Painted.Cloth(new Color("1c1010"));

    // --- What it is made of ---------------------------------------------------------------------

    /// <summary>Everything that only shows once it opens. All of it fits below the lid.</summary>
    private void Teeth(ChestLook look)
    {
        var (mouth, room, lid) = (_made.Mouth, _made.Room, _made.Movers[0].Node);
        var dice = new Dice(look.Seed * 31u + 7u);
        Joiner low = new(), high = new();
        var up = _made.Movers[0].Way(0f).AffineInverse();
        float w = room.X / 2f - 0.02f, d = room.Y / 2f - 0.015f;
        bool skull = look.Shape == ChestShape.Skull;
        void Tooth(Vector3 at, Vector3 lean, float large, bool below)
        {
            // Two pieces, so that each is a little curved
            Vector3 way = new Vector3(0f, below ? 1f : -1f, 0f), half = at + way * large * 0.55f, tip = at + way * large + lean * large * 0.4f;
            var to = below ? low : high;
            to.At = below ? Transform3D.Identity : up;
            to.Rod(Gums, at - way * 0.02f, at + way * large * 0.16f, 0.026f, 0.019f, 7);
            to.Rod(Ivory, at, half, 0.018f, 0.0135f, 7);
            to.Rod(Ivory, half, tip, 0.0135f, 0.001f, 7);
        }
        if (!skull)
            for (int side = 0; side < 2; side++)
            {
                bool below = side == 0;
                int front = Mathf.Max(5, Mathf.RoundToInt(w * 2f / 0.085f));
                for (int i = 0; i <= front; i++)
                {
                    float x = Mathf.Lerp(-w, w, (i + (below ? 0f : 0.5f)) / front);
                    if (x > w + 0.01f)
                        continue;
                    bool fang = i == 1 || i == front - (below ? 1 : 2);
                    Tooth(new Vector3(mouth.X + x, mouth.Y, mouth.Z + d), new Vector3(0f, 0f, -0.5f), (fang ? 0.115f : 0.062f) * dice.Between(0.8f, 1.15f), below);
                }
                for (int i = 1; i < 5; i++)
                    foreach (float x in new[] { -1f, 1f })
                        Tooth(new Vector3(mouth.X + x * w, mouth.Y, mouth.Z + d - i * d * 0.36f), new Vector3(-x * 0.5f, 0f, 0f), 0.056f * dice.Between(0.8f, 1.15f), below);
            }
        // Its throat, and eyes that look out from below the lid
        low.At = Transform3D.Identity;
        low.Ball(Gums, new Vector3(mouth.X, mouth.Y - 0.1f, mouth.Z - 0.02f), new Vector3(w * 0.96f, 0.07f, d * 0.94f), 14);
        high.At = up;
        foreach (float x in skull ? [] : new[] { -1f, 1f })
        {
            var at = new Vector3(mouth.X + x * w * 0.42f, mouth.Y + 0.035f, mouth.Z - d * 0.1f);
            high.Ball(Gums, at, new Vector3(0.062f, 0.05f, 0.055f), 10);
            high.Ball(Eye, at + new Vector3(0f, -0.018f, 0.022f), Vector3.One * 0.04f, 10);
            high.Ball(Slit, at + new Vector3(0f, -0.034f, 0.054f), new Vector3(0.007f, 0.024f, 0.01f), 6);
        }
        foreach (var (made, on) in new[] { (low, (Node3D)_made.Body), (high, lid) })
        {
            var one = Of(made);
            on.AddChild(one);
            _hidden.Add(one);
        }
        // A long tongue of several pieces, each of which turns on the last
        Node3D before = _made.Body;
        const int pieces = 7;
        for (int i = 0; i < pieces; i++)
        {
            float a = 1f - i / (float)pieces * 0.55f, b = 1f - (i + 1f) / pieces * 0.55f;
            var piece = new Joiner();
            Vector3[] Ring(float z, float share) => [.. Enumerable.Range(0, 10).Select(k => k * Mathf.Tau / 10f).Select(t => new Vector3(Mathf.Cos(t) * 0.085f * share, Mathf.Sin(t) * 0.024f * share - (Mathf.Abs(Mathf.Cos(t)) < 0.4f && Mathf.Sin(t) > 0f ? 0.008f : 0f), z))];
            piece.Loft(Tongue, [Ring(0f, a), Ring(0.115f, b)], i == 0, i == pieces - 1);
            piece.Ball(Tongue, new Vector3(0f, 0f, 0.115f), new Vector3(0.085f, 0.024f, i == pieces - 1 ? 0.07f : 0.03f) * b, 10);
            var node = new Node3D { Position = i == 0 ? mouth + new Vector3(0f, -0.05f, -d * 0.35f) : new Vector3(0f, 0f, 0.115f) };
            node.AddChild(Of(piece));
            before.AddChild(node);
            _tongue.Add(node);
            before = node;
        }
        _hidden.Add(_tongue[0]);
    }

    private void Limbs()
    {
        var size = _made.Size;
        foreach (bool arm in new[] { true, false })
            foreach (float side in new[] { -1f, 1f })
            {
                float a = arm ? 0.62f : 0.52f, b = arm ? 0.68f : 0.56f, thick = arm ? 0.052f : 0.07f;
                Node3D Bone(float length, float from, float to, float knot)
                {
                    var bone = new Joiner();
                    // Thin at the joints, with sinews along it
                    bone.Turned(Skin, [(from * 0.8f, 0f), (from * 1.12f, length * 0.22f), (from * 0.8f, length * 0.55f), (to, length)], 9, true, true, shape: (t, _) => 1f + 0.1f * Mathf.Cos(t * 3f));
                    bone.Ball(Skin, Vector3.Zero, Vector3.One * knot, 9);
                    return Of(bone);
                }
                var end = new Joiner();
                if (arm)
                {
                    // A broad hand on its knuckles, with four claws
                    end.Ball(Skin, new Vector3(0f, 0.02f, -0.01f), new Vector3(0.07f, 0.045f, 0.075f), 9);
                    for (int i = 0; i < 4; i++)
                    {
                        float x = (i - 1.5f) * 0.038f;
                        Vector3 knuckle = new(x, 0.035f, -0.075f), mid = new(x * 1.35f, 0.03f, -0.155f), tip = new(x * 1.5f, -0.035f, -0.235f);
                        end.Rod(Skin, new Vector3(x * 0.8f, 0.025f, -0.02f), knuckle, 0.021f, 0.02f, 7);
                        end.Ball(Skin, knuckle, Vector3.One * 0.022f, 7);
                        end.Rod(Skin, knuckle, mid, 0.019f, 0.015f, 7);
                        end.Rod(Claw, mid, tip, 0.016f, 0.001f, 6);
                    }
                    end.Rod(Skin, new Vector3(-side * 0.05f, 0.02f, 0f), new Vector3(-side * 0.11f, 0.015f, -0.06f), 0.02f, 0.015f, 7);
                    end.Rod(Claw, new Vector3(-side * 0.11f, 0.015f, -0.06f), new Vector3(-side * 0.1f, -0.03f, -0.13f), 0.014f, 0.001f, 6);
                }
                else
                {
                    end.Ball(Skin, new Vector3(0f, 0.03f, -0.03f), new Vector3(0.062f, 0.045f, 0.1f), 9);
                    for (int i = -1; i <= 1; i++)
                    {
                        end.Rod(Skin, new Vector3(i * 0.03f, 0.03f, -0.08f), new Vector3(i * 0.05f, 0.022f, -0.155f), 0.022f, 0.017f, 7);
                        end.Rod(Claw, new Vector3(i * 0.05f, 0.022f, -0.155f), new Vector3(i * 0.055f, 0f, -0.215f), 0.016f, 0.001f, 6);
                    }
                }
                var limb = new Limb
                {
                    Upper = Bone(a, thick, thick * 0.72f, thick * 0.95f), Lower = Bone(b, thick * 0.8f, thick * 0.55f, thick * 0.82f), End = Of(end), Long = a, Short = b, Arm = arm, Side = side,
                    // On the chest, whose front looks the other way
                    Root = arm ? new Vector3(-side * size.X * 0.47f, size.Y * 0.42f, 0.02f) : new Vector3(-side * size.X * 0.3f, 0.04f, size.Z * 0.12f),
                    Rest = arm ? new Vector3(side * (size.X * 0.5f + 0.16f), 0.02f, -0.58f) : new Vector3(side * (size.X * 0.36f + 0.06f), 0f, 0.3f),
                    Bends = arm ? new Vector3(side * 0.75f, 0.35f, 0.75f) : new Vector3(side * 0.55f, 0.3f, -1f), Beat = arm == side > 0f ? 0.5f : 0f,
                };
                limb.At = Inside();
                foreach (var part in new[] { limb.Upper, limb.Lower, limb.End })
                    _limbs.AddChild(part);
                _all.Add(limb);
            }
    }

    private Vector3 Inside() => new(0f, _made.Mouth.Y * 0.6f, 0f);

    // --- How it moves ---------------------------------------------------------------------------

    /// <summary>What it does in this picture.</summary>
    /// <param name="since">For how many seconds it has been doing that.</param>
    /// <param name="speed">How fast it goes, in meters a second.</param>
    /// <param name="gone">How far it came since the last picture.</param>
    /// <param name="ready">How long it takes to get ready for a blow. It begins just before that is over, as a blow lands in the first moment of what follows.</param>
    public void Act(Stance stance, Strike strike, float since, float speed, float gone, float delta, float ready = 100f)
    {
        if (!_small && _awake && stance == Stance.Strikes)
            since += Early;
        else if (!_small && _awake && stance == Stance.Readies && since > ready - Early)
            (stance, since) = (Stance.Strikes, since - ready + Early);
        _age += delta;
        // In its first moment it is where the chest was, and still on the ground.
        if (stance == Stance.Lurks)
            _awake = false;
        else if (stance is not (Stance.Strikes or Stance.Stunned) || _begun && _awake || !_begun && since > 1f)
            _awake = true;
        if (!_begun)
            (_begun, _out) = (true, _awake && since > 0.5f ? 1f : 0f);
        if (_small)
            Hop(stance, since, speed, gone, delta);
        else
            Stalk(stance, strike, since, speed, gone, delta);
        Lick(delta);
        Settle();
    }

    private const float Early = 0.2f;

    private static float Damp(float from, float to, float fast, float delta) => Mathf.Lerp(from, to, 1f - Mathf.Exp(-fast * delta));

    private void Hop(Stance stance, float since, float speed, float gone, float delta)
    {
        float open = 0f, pitch = 0f, roll = 0f, squash = 1f, licks = 0f, fast = 12f;
        bool leaps = stance == Stance.Strikes && speed > 0f;
        if (stance == Stance.Strikes && !_awake)
            // The first bite: it is thrown open, lurches ahead and slams shut.
            (open, pitch, squash, licks, fast) = since < 0.13f ? (1.05f, 0.1f, 1.12f, 0.7f, 30f) : since < 0.42f ? (0.1f, 0.42f, 0.95f, 0.2f, 34f) : (0.35f, 0.05f, 1f, 0.4f, 10f);
        else if (leaps)
            (open, pitch, squash, licks, fast) = since < 0.13f ? (1.05f, 0.1f, 1.15f, 0.4f, 24f) : (0.05f, 0.4f, 1.05f, 0f, 34f);
        else
            (open, pitch, squash, licks) = stance switch
            {
                Stance.Lurks => (0f, 0f, 1f, 0f),
                Stance.Warns => (0.65f + 0.3f * Mathf.Sin(since * 21f), -0.12f, 1.05f, 0.8f),
                Stance.Readies => (0.8f, -0.42f, 0.8f, 0.3f),
                Stance.Strikes => (0.12f, 0.25f, 0.97f, 0f),
                Stance.Rests => (0.42f + 0.12f * Mathf.Sin(since * 9f), 0.06f, 0.95f, 1f),
                Stance.Stunned => (0.3f + 0.25f * Mathf.Abs(Mathf.Sin(since * 11f)), 0f, 0.95f, 1f),
                _ => (0.22f, 0f, 1f, 0.4f),
            };
        if (stance == Stance.Stunned)
            roll = Mathf.Sin(since * 9f) * 0.16f;
        if (stance == Stance.Readies)
            roll = Mathf.Sin(since * 52f) * 0.02f;
        // Hop after hop, each about as long as it is wide. It opens on its way up and snaps when it comes down.
        const float hops = 1.15f;
        float rise = 0f;
        if (speed > 0f && !leaps)
        {
            _hop = (_hop + gone / hops) % 1f;
            rise = 4f * _hop * (1f - _hop) * (0.18f + 0.035f * speed);
            open = Mathf.Max(0.05f, Mathf.Sin(Mathf.Min(1f, _hop * 1.25f) * Mathf.Pi) * 0.75f);
            pitch = Mathf.Lerp(-0.24f, 0.26f, _hop);
            squash = 1f + 0.1f * Mathf.Sin(_hop * Mathf.Pi) - 0.16f * Mathf.Max(0f, 1f - Mathf.Min(_hop, 1f - _hop) * 8f);
            fast = 26f;
        }
        else
        {
            _hop = 0f;
            if (leaps)
                rise = 0.42f * Mathf.Sin(Mathf.Clamp(since / 0.3f, 0f, 1f) * Mathf.Pi);
        }
        _open = Damp(_open, open, fast, delta);
        _pitch = Damp(_pitch, pitch, fast * 0.8f, delta);
        _roll = Damp(_roll, roll, 24f, delta);
        _squash = Damp(_squash, squash, fast, delta);
        _rise = Damp(_rise, rise, 30f, delta);
        _licks = Damp(_licks, licks, 9f, delta);
        _ahead = Damp(_ahead, !_awake && stance == Stance.Strikes && since is > 0.1f and < 0.45f ? -0.3f : 0f, 20f, delta);
    }

    private void Stalk(Stance stance, Strike strike, float since, float speed, float gone, float delta)
    {
        // Up on its legs with its mouth ahead, at 1
        _out = Mathf.MoveToward(_out, _awake ? 1f : 0f, delta / (_awake ? 0.55f : 0.9f));
        float up = Mathf.SmoothStep(0f, 1f, _out);
        float open = 0.6f + 0.06f * Mathf.Sin(_age * 2.1f), lean = 0.34f, twist = 0f, roll = 0f, rise = 0.5f + 0.02f * Mathf.Sin(_age * 2.1f), ahead = 0f, licks = 0.25f, fast = 9f;
        // Where its hands go besides walking: aside, up and ahead from where they rest. Null leaves them on the ground.
        Vector3? left = null, right = null;
        float hands = 11f;
        switch (stance)
        {
            case Stance.Strikes when !_awake:
                (open, lean, ahead, licks, fast) = since < 0.13f ? (1.1f, 0.15f, 0f, 0.8f, 30f) : since < 0.45f ? (0.08f, 0.62f, -0.38f, 0f, 32f) : (0.45f, 0.2f, 0f, 0.6f, 9f);
                break;
            case Stance.Stunned when !_awake:
                (open, lean) = (0.25f + 0.2f * Mathf.Abs(Mathf.Sin(since * 13f)), 0f);
                roll = 0.09f * Mathf.Sin(since * 17f) * Mathf.Exp(-since * 2.5f);
                break;
            case Stance.Lurks:
                (open, lean, rise) = (0f, 0f, 0f);
                break;
            case Stance.Warns:
                // Tall, with its arms spread and all of its teeth bared
                (open, lean, rise, licks) = (1.3f + 0.08f * Mathf.Sin(since * 26f), 0.12f, 0.74f, 1f);
                (left, right) = (new Vector3(-0.98f, 1.25f, -0.3f), new Vector3(0.98f, 1.25f, -0.3f));
                break;
            case Stance.Readies when strike == Strike.Overhead:
                // It rears up and opens as wide as it can.
                (open, lean, rise, ahead, licks, fast) = (1.65f, -0.22f, 0.86f, 0.22f, 0.7f, 6.5f);
                (left, right, hands) = (new Vector3(-0.72f, 1.72f, 0.05f), new Vector3(0.72f, 1.72f, 0.05f), 7f);
                break;
            case Stance.Readies:
                // One arm far back
                (open, lean, rise, twist, ahead, fast) = (0.8f, 0.3f, 0.56f, -0.62f, 0.12f, 6.5f);
                (right, hands) = (new Vector3(1.12f, 1.2f, 0.42f), 7f);
                break;
            case Stance.Strikes when strike == Strike.Overhead && since < 0.5f:
                (open, lean, rise, ahead, licks, fast) = since < 0.07f ? (1.7f, 0.45f, 0.62f, -0.4f, 0f, 24f) : (0.02f, 1.05f, 0.16f, -0.72f, 0f, 30f);
                (left, right, hands) = (new Vector3(-0.55f, 0.03f, -1.05f), new Vector3(0.55f, 0.03f, -1.05f), 26f);
                break;
            case Stance.Strikes when since < 0.5f:
                (open, lean, rise, twist, ahead, fast) = (1.0f, 0.42f, 0.46f, 0.68f, -0.32f, 22f);
                float across = Mathf.SmoothStep(0f, 0.2f, since);
                (right, hands) = (new Vector3(Mathf.Lerp(1.15f, -0.62f, across), Mathf.Lerp(1.05f, 0.55f, across), Mathf.Lerp(-0.35f, -0.95f, Mathf.Sin(across * Mathf.Pi) * 0.5f + across * 0.5f)), 30f);
                break;
            case Stance.Rests or Stance.Strikes:
                (open, lean, rise, ahead, licks, fast) = (0.75f + 0.16f * Mathf.Sin(since * 7f), 0.62f, 0.26f, -0.14f, 1f, 6f);
                break;
            case Stance.Stunned:
                (open, lean, rise, licks) = (0.9f, 0.3f + 0.12f * Mathf.Sin(since * 5f), 0.36f, 1f);
                (roll, twist) = (0.2f * Mathf.Sin(since * 6f), 0.15f * Mathf.Cos(since * 5f));
                break;
        }
        if (stance == Stance.Readies)
            roll += Mathf.Sin(since * 50f) * 0.012f;
        const float stride = 1.7f;
        bool goes = speed > 0f && _awake;
        _step = (_step + gone / stride) % 1f;
        _paces = Damp(_paces, goes ? 1f : 0f, 9f, delta);
        if (goes)
        {
            rise += 0.045f * Mathf.Sin(_step * Mathf.Tau * 2f);
            roll += 0.05f * Mathf.Sin(_step * Mathf.Tau);
            open = Mathf.Max(open, 0.6f + 0.16f * Mathf.Sin(_step * Mathf.Tau * 2f));
        }
        _open = Damp(_open, open, fast * 1.3f, delta);
        _pitch = Damp(_pitch, _awake ? lean * up : lean, fast, delta);
        _twist = Damp(_twist, twist, fast, delta);
        _roll = Damp(_roll, roll, 20f, delta);
        _rise = Damp(_rise, _awake ? rise * up : 0f, fast, delta);
        _ahead = Damp(_ahead, ahead, fast, delta);
        _licks = Damp(_licks, licks, 7f, delta);

        foreach (var limb in _all)
        {
            var to = limb.Rest + new Vector3(0f, 0f, limb.Arm ? _ahead * 0.5f : 0f);
            float k = (_step + limb.Beat) % 1f, long1 = Mathf.Min(speed * 0.3f, stride * 0.27f);
            // On the ground in the first half, where it stays while the body goes on, and through the air in the second
            var pace = k < 0.5f ? new Vector3(0f, 0f, Mathf.Lerp(-long1, long1, k * 2f)) : new Vector3(0f, 0.2f * Mathf.Sin((k - 0.5f) * Mathf.Tau), Mathf.Lerp(long1, -long1, Mathf.SmoothStep(0f, 1f, k * 2f - 1f)));
            to += pace * _paces;
            float follows = goes ? 34f : 13f;
            if (limb.Arm && (limb.Side < 0f ? left : right) is { } hand)
                (to, follows) = (hand, hands);
            // It comes out of its mouth and over the edge first.
            if (_out < 1f)
                to = (_out < 0.4f ? Inside().Lerp(new Vector3(limb.Side * 0.5f, _made.Mouth.Y + 0.35f, -0.35f), _out / 0.4f) : new Vector3(limb.Side * 0.5f, _made.Mouth.Y + 0.35f, -0.35f).Lerp(to, Mathf.SmoothStep(0.4f, 1f, _out)));
            limb.At = limb.At.Lerp(to, 1f - Mathf.Exp(-(_out < 1f ? 22f : follows) * delta));
        }
    }

    /// <summary>Puts everything where it belongs.</summary>
    private void Settle()
    {
        var basis = new Basis(Vector3.Up, _twist) * new Basis(Vector3.Right, -_pitch) * new Basis(Vector3.Back, _roll) * new Basis(Vector3.Up, Mathf.Pi);
        float middle = _middle;
        if (_small)
        {
            // On whichever edge is down, so that nothing sinks into the ground
            float lifts = Mathf.Sin(Mathf.Abs(_pitch)) * _made.Size.Z * 0.5f + Mathf.Sin(Mathf.Abs(_roll)) * _made.Size.X * 0.5f;
            float wide = 1f / Mathf.Sqrt(_squash);
            _box.Transform = new Transform3D(basis * Basis.FromScale(new Vector3(wide, _squash, wide)), new Vector3(0f, _rise + lifts, _ahead));
        }
        else
        {
            float low = Mathf.Sin(Mathf.Min(1.5f, Mathf.Abs(_pitch))) * _made.Size.Z * 0.5f * (1f - _out) + Mathf.Sin(Mathf.Abs(_roll)) * _made.Size.X * 0.5f * (1f - _out);
            _box.Transform = new Transform3D(basis, new Vector3(0f, middle + _rise + low, _ahead)) * new Transform3D(Basis.Identity, new Vector3(0f, -middle, 0f));
        }
        float open = Mathf.Max(0f, _open);
        // Its jaw goes less far back than the lid of a chest.
        _made.Open(open * 0.62f);
        bool shows = open > 0.012f || _out > 0.02f;
        foreach (var one in _hidden)
            one.Visible = shows;
        _glare.LightEnergy = 0.5f * Mathf.Min(1f, open * 2f);
        _limbs.Visible = _out > 0.02f;
        if (!_small && _limbs.Visible)
            foreach (var limb in _all)
                limb.Reach(_box.Transform * limb.Root, Mathf.Clamp(_out * 2.2f, 0.05f, 1f));
    }

    private void Lick(float delta)
    {
        for (int i = 0; i < _tongue.Count; i++)
        {
            // Drawn back into its throat, or out over the teeth and down
            float wave = Mathf.Sin(_age * 5f - i * 0.8f), outside = i switch { 0 => -0.35f, 1 => -0.12f, 2 => 0.18f, 3 => 0.4f, 4 => 0.34f, _ => 0.1f };
            _tongue[i].Rotation = new Vector3((outside + wave * 0.1f) * _licks, Mathf.Sin(_age * 2.3f - i * 0.6f) * 0.13f * _licks, 0f);
            if (i > 0)
                _tongue[i].Scale = Vector3.One;
        }
        _tongue[0].Scale = Vector3.One * Mathf.Lerp(0.28f, 1f, _licks);
    }

    /// <summary>Falls apart where it stands: its limbs give way, and its lid falls open for good.</summary>
    public void Perish(float delta)
    {
        _age += delta;
        _open = Damp(_open, 1.35f, 7f, delta);
        _pitch = Damp(_pitch, 0f, 6f, delta);
        (_twist, _roll) = (Damp(_twist, 0.25f, 5f, delta), Damp(_roll, 0f, 6f, delta));
        _rise = Damp(_rise, 0f, 8f, delta);
        (_squash, _licks) = (Damp(_squash, 1f, 10f, delta), Damp(_licks, 1f, 5f, delta));
        foreach (var limb in _all)
            limb.At = limb.At.Lerp(new Vector3(limb.Side * (limb.Arm ? 1.05f : 0.8f), 0.02f, limb.Arm ? -0.45f : 0.45f), 1f - Mathf.Exp(-7f * delta));
        Settle();
        Flash(0f);
    }

    /// <param name="red">How strongly it shows that it was hurt, from 0 to 1.</param>
    public void Flash(float red)
    {
        if (red == _flash)
            return;
        _flash = red;
        foreach (var one in _drawn)
            one.SetInstanceShaderParameter("tint", new Color(1f + red, 1f - 0.7f * red, 1f - 0.7f * red));
    }

    /// <summary>For how far its jaw stands open, so that whoever listens hears it snap.</summary>
    public float Gapes => _open;
}
