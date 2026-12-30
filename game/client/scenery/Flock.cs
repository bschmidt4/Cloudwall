using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Where a bird could sit.</summary>
/// <param name="Perch">Whether that is a tree or a roof, where nobody hops around.</param>
/// <param name="Wet">Whether it is water.</param>
public readonly record struct Roost(Vector3 At, bool Perch, bool Wet);

/// <summary>
/// Birds that stay together. They follow one that nobody sees, keep apart from each other and turn as their neighbors do. Now and then all of them come
/// down, look for food, and fly up again: after a while, or at once when somebody comes too close. Everything is measured from the island they
/// live on, which carries them along.
/// </summary>
public sealed class Flock
{
    public enum Aim { Roams, Passes, Lands, Circles, Leaves }
    private enum Now { Flies, Swoops, Sits }

    private sealed class Bird
    {
        public Vector3 At, Speed, Slot;
        public Now Does;
        /// <summary>For how long it still waits before it comes down, or before it flies up.</summary>
        public float Waits = -1f;
        /// <summary>The ground below it as it flies, and when it looks again.</summary>
        public float Under = float.NaN, UntilLooks;
        public float Phase, Beats = 1f, Fold, Nod, Facing, Pitch, Bank, Own;
        // Coming down: from where, how fast, to where, for how long already, and how long it takes
        public Vector3 From, FromSpeed;
        public Roost To;
        public bool HasSpot;
        public float Since, Takes;
        // On the ground: until it does the next thing, how far through pecking or a hop it is
        public float Next, Pecks, Hops, TurnTo;
        public Vector3 HopFrom, HopTo;
        public Color Shade;
    }

    private readonly BirdKind _kind;
    private readonly Bird[] _birds;
    private readonly Random _dice;
    private Vector3 _lead, _way, _goal, _spot;
    private float _untilGoal, _untilNext, _under, _untilUnder, _age, _swirl, _untilDives;
    private float _startled;

    public BirdKind Kind => _kind;
    public Aim Aims { get; private set; }
    public int Count => _birds.Length;
    public Vector3 Middle { get; private set; }
    /// <summary>Where they sit or are about to, if they do.</summary>
    public Vector3? Spot => Aims == Aim.Lands ? _spot : _search?.At;
    public int Sitting => _birds.Count(b => b.Does == Now.Sits);
    /// <summary>For how long they have been around, in seconds.</summary>
    public float Age => _age;
    /// <summary>From 0 to 1 while they come into view.</summary>
    public float Shown { get; private set; }
    /// <summary>How far from the middle of where they live they fly, and where that is.</summary>
    public (Vector3 At, float Radius)? Home { get; set; }
    /// <summary>Finds the highest thing at a place, or nothing over the void.</summary>
    public required Func<Vector3, Roost?> Ground { get; init; }
    /// <summary>Raised with where it is once they fly up, and whether something startled them.</summary>
    public event Action<Vector3, bool>? Rose;

    private float Any(float from, float to) => from + (to - from) * _dice.NextSingle();

    public Flock(BirdKind kind, int count, Vector3 at, Vector3 way, Aim aims, int seed)
    {
        (_kind, _dice, Aims) = (kind, new Random(seed), aims);
        way = way.LengthSquared() > 1e-4f ? way.Normalized() : Vector3.Forward;
        (_lead, _way, _goal, Middle, _under) = (at, way * kind.Speed, at + way * 60f, at, float.NaN);
        _untilNext = Any(12f, 40f);
        _birds = new Bird[count];
        Vector3 aside = way.Cross(Vector3.Up).Normalized();
        for (int i = 0; i < count; i++)
        {
            float spread = kind.Apart * MathF.Cbrt(count) * 0.8f;
            // Geese one after the other on both sides, the arms never quite as long
            int row = (i + 1) / 2, side = i % 2 == 0 ? 1 : -1;
            var slot = kind.Wedge ? new Vector3(side * row * kind.Apart * 0.85f + Any(-0.2f, 0.2f), Any(-0.25f, 0.25f), row * kind.Apart + Any(-0.25f, 0.25f)) : new Vector3(Any(-1f, 1f), Any(-0.5f, 0.5f), Any(-1f, 1f)) * spread;
            _birds[i] = new Bird
            {
                At = at + aside * slot.X + Vector3.Up * slot.Y - way * slot.Z, Speed = _way, Slot = slot, Phase = Any(0f, MathF.Tau), Own = Any(0f, 100f), Facing = MathF.Atan2(-way.X, -way.Z), Shade = kind.Shades[_dice.Next(kind.Shades.Length)] * Any(0.9f, 1.1f),
            };
        }
    }

    /// <summary>Puts them down where they are looking for food already, as if they had been there all along. Whether there was room for them.</summary>
    public bool Settle(Vector3 at)
    {
        if (!Look(at) || Spots(int.MaxValue) != true)
            return false;
        foreach (var bird in _birds)
        {
            if (!bird.HasSpot)
                bird.To = _birds.First(b => b.HasSpot).To;
            (bird.At, bird.Does, bird.Fold, bird.Facing, bird.Beats, bird.Next) = (Standing(bird.To), Now.Sits, 1f, Any(0f, MathF.Tau), 0f, Any(0f, 3f));
            bird.TurnTo = bird.Facing;
        }
        (Aims, _spot, _untilNext, Shown) = (Aim.Lands, at, Any(15f, 60f), 1f);
        return true;
    }

    /// <summary>Has them come down there, once they have found that they can all sit there. Whether it looks as if they could.</summary>
    public bool Land(Vector3 at)
    {
        if (Aims != Aim.Roams || !_kind.Lands || !Look(at))
            return false;
        _untilNext = Any(3f, 7f);
        return true;
    }

    /// <summary>Goes on looking for places to sit, a few in each frame, so that a large flock takes no longer than a small one.</summary>
    private void Search()
    {
        if (Aims != Aim.Roams)
            _search = null;
        else if (Spots(8) == true)
        {
            (Aims, _untilNext) = (Aim.Lands, Any(25f, 70f));
            foreach (var bird in _birds)
                bird.Waits = Any(0.5f, 4f);
        }
    }

    /// <summary>Has them circle over something that lies there, or go away again.</summary>
    public void Circle(Vector3? over)
    {
        if (over is { } at)
        {
            if (Aims != Aim.Circles)
                (Aims, _untilDives) = (Aim.Circles, Any(9f, 14f));
            _spot = at;
        }
        else if (Aims == Aim.Circles)
            Leave();
    }

    /// <summary>They fly away and don't come back.</summary>
    public void Leave()
    {
        if (Aims == Aim.Leaves)
            return;
        Aims = Aim.Leaves;
        Rise(null);
        var way = (_way with { Y = 0f }).Normalized();
        _goal = Middle + way * 600f + Vector3.Up * 70f;
    }

    /// <summary>Something loud or close frightens them.</summary>
    public void Startle(Vector3 by, float reach)
    {
        if (_birds.Any(b => b.Does != Now.Flies && b.At.DistanceTo(by) < reach))
            Rise(by);
    }

    private Vector3 Standing(in Roost spot) => spot.At + Vector3.Up * _kind.Legs * _kind.Size;

    private sealed record Places(Vector3 At, Roost Middle, float Wide, List<Roost> Found) { public int Tries; }
    private Places? _search;

    /// <summary>Begins to look for places to sit around there.</summary>
    private bool Look(Vector3 at)
    {
        if (Ground(at) is not { Wet: false } middle)
            return false;
        float wide = MathF.Max(1.2f, _kind.Size * 2.4f * MathF.Sqrt(_birds.Length));
        _search = new Places(at, middle, middle.Perch ? MathF.Min(wide, 2.6f) : wide, []);
        return true;
    }

    /// <summary>Tries that many places. Null while it is not known yet whether there is room for enough of them.</summary>
    private bool? Spots(int tries)
    {
        if (_search is not { } search)
            return false;
        var (at, middle, wide, found) = search;
        for (; tries > 0 && search.Tries < _birds.Length * 3 && found.Count < _birds.Length; tries--, search.Tries++)
        {
            float turn = Any(0f, MathF.Tau), far = wide * MathF.Sqrt(_dice.NextSingle());
            var there = new Vector3(at.X + MathF.Cos(turn) * far, middle.At.Y + 3f, at.Z + MathF.Sin(turn) * far);
            if (Ground(there) is { Wet: false } spot && MathF.Abs(spot.At.Y - middle.At.Y) < (middle.Perch ? 2.2f : 0.4f * far + 0.4f) && found.All(f => f.At.DistanceTo(spot.At) > _kind.Size * (middle.Perch ? 0.9f : 1.6f)))
                found.Add(spot);
        }
        if (search.Tries < _birds.Length * 3 && found.Count < _birds.Length)
            return null;
        _search = null;
        if (found.Count < _birds.Length * (middle.Perch ? 0.4f : 0.6f))
            return false;
        _spot = at;
        // Whoever finds no room stays in the air until it is time to go on.
        for (int i = 0; i < _birds.Length; i++)
        {
            _birds[i].HasSpot = i < found.Count;
            if (_birds[i].HasSpot)
                _birds[i].To = found[i];
        }
        return true;
    }

    /// <summary>Those that sit fly up, one after the other from wherever the fright came.</summary>
    private void Rise(Vector3? from)
    {
        bool any = false;
        foreach (var bird in _birds)
            if (bird.Does != Now.Flies && bird.Waits < 0f)
            {
                bird.Waits = from is { } by ? bird.At.DistanceTo(by) * 0.03f + Any(0f, 0.2f) : Any(0f, 1.2f);
                any = true;
            }
            else if (bird.Does == Now.Flies)
                bird.Waits = -1f;
        if (Aims == Aim.Lands)
        {
            Aims = Aim.Roams;
            _untilNext = Any(18f, 45f);
        }
        if (!any)
            return;
        _startled = from != null ? 3f : 0f;
        var mean = Middle;
        var away = from is { } f ? (mean - f) with { Y = 0f } : new Vector3(Any(-1f, 1f), 0f, Any(-1f, 1f));
        away = away.LengthSquared() > 0.01f ? away.Normalized() : Vector3.Forward;
        if (Aims == Aim.Roams)
        {
            _lead = mean + Vector3.Up * 3f + away * 3f;
            _way = (away + Vector3.Up * 0.6f).Normalized() * _kind.Speed;
            _goal = mean + away * Any(35f, 60f) + Vector3.Up * _kind.High;
            _untilGoal = Any(4f, 7f);
        }
        if (from != null && Aims == Aim.Circles)
            _untilDives = Any(8f, 12f);
        Rose?.Invoke(mean, from != null);
    }

    /// <param name="dangers">Who is around, and how close they may come to birds that sit.</param>
    public void Step(float delta, IReadOnlyList<(Vector3 At, float Reach)> dangers)
    {
        if (_search != null)
            Search();
        delta = MathF.Min(delta, 0.1f);
        _age += delta;
        _startled = MathF.Max(0f, _startled - delta);
        Shown = MathF.Min(1f, Shown + delta / 1.5f);
        Lead(delta);
        foreach (var (at, reach) in dangers)
            if (at.DistanceTo(Middle) < 60f)
                Startle(at, reach);
        var middle = Vector3.Zero;
        for (int i = 0; i < _birds.Length; i++)
        {
            var bird = _birds[i];
            switch (bird.Does)
            {
                case Now.Flies: Fly(i, bird, delta); break;
                case Now.Swoops: Swoop(bird, delta); break;
                default: Sit(bird, delta); break;
            }
            middle += bird.At;
        }
        Middle = middle / _birds.Length;
    }

    /// <summary>Moves the one that all others follow.</summary>
    private void Lead(float delta)
    {
        if ((_untilUnder -= delta) <= 0f)
        {
            _untilUnder = 0.25f;
            // Whatever is ahead of them, too, so that they rise before a hill
            float here = Ground(_lead)?.At.Y ?? float.NaN, ahead = Ground(_lead + _way * 1.6f)?.At.Y ?? float.NaN;
            _under = float.IsNaN(here) ? ahead : float.IsNaN(ahead) ? here : MathF.Max(here, ahead);
        }
        float quick = _kind.Speed * (_startled > 0f ? 1.25f : 1f), turns = _kind.Wedge ? 0.25f : 1.5f;
        switch (Aims)
        {
            case Aim.Roams:
                if ((_untilGoal -= delta) <= 0f || _lead.DistanceTo(_goal) < 8f)
                {
                    _untilGoal = Any(4f, 9f);
                    var (at, radius) = Home ?? (_lead, 70f);
                    float turn = Any(0f, MathF.Tau), far = radius * MathF.Sqrt(_dice.NextSingle());
                    _goal = at + new Vector3(MathF.Cos(turn) * far, 0f, MathF.Sin(turn) * far);
                    _goal.Y = (float.IsNaN(_under) ? at.Y : _under) + _kind.High * Any(0.6f, 1.5f);
                }
                break;
            case Aim.Lands:
                // Around the place, until all of them sat down
                _swirl += delta * 0.9f;
                _goal = _spot + new Vector3(MathF.Cos(_swirl) * 6f, 4.5f, MathF.Sin(_swirl) * 6f);
                if ((_untilNext -= delta) <= 0f)
                    Rise(null);
                break;
            case Aim.Circles:
                Dive(delta);
                return;
        }
        if (Aims == Aim.Roams)
            _untilNext -= delta;
        var wants = (_goal - _lead).Normalized() * quick;
        if (!float.IsNaN(_under) && _lead.Y < _under + (Aims == Aim.Lands ? 3f : MathF.Min(_kind.High * 0.4f, 7f)))
            wants.Y = MathF.Max(wants.Y, quick * 0.5f);
        wants.Y = Mathf.Clamp(wants.Y, -quick * 0.45f, quick * 0.5f);
        // It turns in a bend, and never on the spot.
        _way += (wants - _way).LimitLength(quick * turns * delta);
        if (_way.Length() < quick * 0.7f)
            _way = _way.Normalized() * quick * 0.7f;
        _lead += _way * delta;
    }

    /// <summary>Whether they flew around for long enough to come down somewhere.</summary>
    public bool Tired => Aims == Aim.Roams && _kind.Lands && _untilNext <= 0f;
    /// <summary>They found no place to sit, and look again later.</summary>
    public void Wait() => _untilNext = Any(3f, 7f);

    /// <summary>One after the other comes down to what lies there, as long as nobody is near it.</summary>
    private void Dive(float delta)
    {
        if ((_untilDives -= delta) > 0f)
            return;
        _untilDives = Any(1.5f, 4.5f);
        int down = _birds.Count(b => b.Does != Now.Flies);
        // Some always stay up there.
        if (down >= _birds.Length - 3)
            return;
        var bird = _birds.Where(b => b.Does == Now.Flies).MinBy(b => b.At.DistanceSquaredTo(_spot))!;
        float turn = Any(0f, MathF.Tau), far = Any(1.05f, 1.9f);
        if (Ground(_spot + new Vector3(MathF.Cos(turn) * far, 1.5f, MathF.Sin(turn) * far)) is { Wet: false } spot && _birds.All(b => b.Does == Now.Flies || b.To.At.DistanceTo(spot.At) > _kind.Size))
        {
            (bird.To, bird.HasSpot) = (spot, true);
            Down(bird);
        }
    }

    private static void Down(Bird bird)
    {
        (bird.Does, bird.From, bird.FromSpeed, bird.Since, bird.Waits) = (Now.Swoops, bird.At, bird.Speed, 0f, -1f);
        // It slows down evenly, so it takes twice as long as it would at full speed.
        bird.Takes = MathF.Max(0.7f, 1.8f * bird.At.DistanceTo(bird.To.At) / MathF.Max(3f, bird.Speed.Length()));
    }

    private void Fly(int index, Bird bird, float delta)
    {
        float quick = _kind.Speed * (_startled > 0f ? 1.2f : 1f), time = _age + bird.Own;
        Vector3 wants;
        if (Aims == Aim.Circles)
        {
            // Wide rings, each at its own height, all the same way round
            var off = bird.At - _spot;
            float ring = 7f + bird.Own % 5f + 1.5f * MathF.Sin(time * 0.23f), far = MathF.Max(0.1f, new Vector2(off.X, off.Z).Length()), high = 9f + bird.Own % 7f + MathF.Sin(time * 0.31f);
            var outward = new Vector3(off.X, 0f, off.Z) / far;
            float comes = Mathf.Clamp((ring - far) / 6f, -1f, 1f);
            wants = (new Vector3(-outward.Z, 0f, outward.X) * (1.05f - MathF.Abs(comes)) + outward * comes).Normalized() * quick * 0.72f + Vector3.Up * Mathf.Clamp((high - off.Y) * 0.4f, -2.2f, 2.2f);
        }
        else if (_kind.Wedge)
        {
            var ahead = (_way with { Y = 0f }).Normalized();
            var slot = _lead + new Vector3(-ahead.Z, 0f, ahead.X) * bird.Slot.X + Vector3.Up * bird.Slot.Y - ahead * bird.Slot.Z;
            wants = _way + (slot - bird.At) * 0.9f + new Vector3(0f, 0.25f * MathF.Sin(time * 0.7f), 0f);
        }
        else
        {
            Vector3 apart = default, along = default;
            int near = 0;
            for (int i = 0; i < _birds.Length; i++)
            {
                if (i == index || _birds[i].Does == Now.Sits)
                    continue;
                var off = bird.At - _birds[i].At;
                float far = off.LengthSquared(), reach = _kind.Apart * 2.6f;
                if (far > reach * reach)
                    continue;
                near++;
                along += _birds[i].Speed;
                if (far < _kind.Apart * _kind.Apart * 1.7f)
                    apart += off / MathF.Max(0.05f, far) * _kind.Apart;
            }
            float loose = _kind.Apart * MathF.Cbrt(_birds.Length) * 0.75f;
            var to = _lead - bird.At;
            wants = _way + to * Mathf.Clamp(to.Length() / loose - 0.4f, 0f, 1.6f) + apart * 1.6f;
            if (near > 0)
                wants = wants.Lerp(along / near, 0.35f);
            // Each has a will of its own.
            wants += new Vector3(MathF.Sin(time * 1.1f), 0.6f * MathF.Sin(time * 1.7f + 2f), MathF.Cos(time * 0.9f + 1f)) * quick * 0.13f;
        }
        if (!float.IsNaN(_under) && bird.At.Y < _under + 1.5f && Aims != Aim.Circles)
            wants.Y = MathF.Max(wants.Y, 2.5f);
        wants = wants.LimitLength(quick * 1.35f);
        var pull = (wants - bird.Speed).LimitLength(quick * 2.6f * delta);
        var before = bird.Speed;
        bird.Speed += pull;
        // A slope may be steeper than the flock knows.
        if (!_kind.Wedge && (bird.UntilLooks -= delta) <= 0f)
        {
            bird.UntilLooks = Any(0.2f, 0.3f);
            bool low = float.IsNaN(_under) || bird.At.Y < _under + 5f;
            bird.Under = low && Ground(bird.At + bird.Speed * 0.3f) is { Perch: false } below ? below.At.Y : float.NaN;
        }
        if (bird.At.Y < bird.Under + 1f)
            bird.Speed.Y = MathF.Max(bird.Speed.Y, MathF.Min((bird.Under + 1f - bird.At.Y) * 4f, quick * 0.8f));
        float flat = new Vector2(bird.Speed.X, bird.Speed.Z).Length();
        bird.At += bird.Speed * delta;
        // Small birds beat their wings, close them for a moment, and beat them again. Large ones glide, but not while they climb.
        float climbs = bird.Speed.Y / quick, still = MathF.Sin(time * (_kind.Size < 0.4f ? 5.5f : 0.9f)) * 0.5f + 0.5f;
        float effort = still < _kind.Glides + (Aims == Aim.Circles ? 0.35f : 0f) && climbs < 0.18f && _startled <= 0f ? 0f : 1f + MathF.Max(0f, climbs);
        Flap(bird, effort, delta);
        bird.Fold = MathF.Max(0f, bird.Fold - delta * 6f);
        bird.Nod = MathF.Max(0f, bird.Nod - delta * 6f);
        if (flat > 0.3f)
        {
            float faces = MathF.Atan2(-bird.Speed.X, -bird.Speed.Z), turned = Mathf.AngleDifference(bird.Facing, faces);
            float most = 7f * delta;
            turned = Mathf.Clamp(turned, -most, most);
            bird.Facing += turned;
            // It leans into the bend.
            bird.Bank = Mathf.Lerp(bird.Bank, Mathf.Clamp(turned / MathF.Max(delta, 1e-4f) * 0.45f * MathF.Min(1f, quick / 8f), -0.95f, 0.95f), 1f - MathF.Exp(-6f * delta));
        }
        bird.Pitch = Mathf.Lerp(bird.Pitch, Mathf.Clamp(MathF.Atan2(bird.Speed.Y, MathF.Max(flat, 1f)) * 0.7f, -0.7f, 0.8f), 1f - MathF.Exp(-7f * delta));
        if (Aims == Aim.Lands && bird.HasSpot && bird.Waits >= 0f && (bird.Waits -= delta) < 0f)
        {
            if (bird.At.DistanceTo(bird.To.At) < 13f + _kind.Speed * 0.5f)
                Down(bird);
            else
                bird.Waits = 0.15f;
        }
    }

    private void Swoop(Bird bird, float delta)
    {
        if (bird.Waits >= 0f && (bird.Waits -= delta) < 0f)
        {
            Up(bird);
            return;
        }
        bird.Since += delta;
        float t = MathF.Min(1f, bird.Since / bird.Takes), t2 = t * t, t3 = t2 * t;
        Vector3 to = Standing(bird.To), way = (to - bird.From) with { Y = 0f };
        way = way.LengthSquared() > 0.01f ? way.Normalized() : Vector3.Forward;
        // From above, and almost still in the end
        var slows = way * 0.5f + Vector3.Down * 1.1f;
        var at = (2f * t3 - 3f * t2 + 1f) * bird.From + (t3 - 2f * t2 + t) * bird.Takes * bird.FromSpeed + (3f * t2 - 2f * t3) * to + (t3 - t2) * bird.Takes * slows;
        // Whoever comes from below rises to it.
        at.Y = MathF.Max(at.Y, MathF.Min(to.Y, bird.From.Y + (to.Y - bird.From.Y) * MathF.Min(1f, t * 1.6f)));
        if (delta > 0f)
            bird.Speed = (at - bird.At) / delta;
        bird.At = at;
        var flat = bird.Speed with { Y = 0f };
        float ends = Mathf.SmoothStep(0.62f, 0.97f, t);
        if (flat.Length() > 0.8f)
            bird.Facing += Mathf.Clamp(Mathf.AngleDifference(bird.Facing, MathF.Atan2(-flat.X, -flat.Z)), -6f * delta, 6f * delta);
        // It glides down, then rears up and beats its wings against the air to stop.
        Flap(bird, t < 0.45f ? 0.15f : 1.35f * (1f - 0.6f * ends), delta);
        bird.Bank = Mathf.Lerp(bird.Bank, 0f, 1f - MathF.Exp(-5f * delta));
        bird.Pitch = Mathf.Lerp(bird.Pitch, t < 0.5f ? -0.25f : 0.75f * (1f - ends), 1f - MathF.Exp(-9f * delta));
        if (t < 1f)
            return;
        (bird.Does, bird.At, bird.Speed, bird.Next, bird.TurnTo, bird.Pecks, bird.Hops) = (Now.Sits, to, default, Any(0.4f, 2f), bird.Facing, 0f, 0f);
    }

    private void Up(Bird bird)
    {
        bird.Does = Now.Flies;
        (bird.Waits, bird.Under, bird.UntilLooks) = (-1f, float.NaN, 0.3f);
        var way = Aims == Aim.Circles ? new Vector3(Any(-1f, 1f), 0f, Any(-1f, 1f)) : (_way with { Y = 0f }).Normalized() + new Vector3(Any(-0.5f, 0.5f), 0f, Any(-0.5f, 0.5f));
        // It jumps off, and its wings do the rest.
        bird.Speed = way.Normalized() * Any(1.2f, 2.2f) + Vector3.Up * Any(2.2f, 3.2f);
        bird.HasSpot = false;
    }

    /// <summary>On the ground they look around, pick something up, turn, or hop a little further.</summary>
    private void Sit(Bird bird, float delta)
    {
        if (bird.Waits >= 0f && (bird.Waits -= delta) < 0f)
        {
            Up(bird);
            return;
        }
        bird.Fold = MathF.Min(1f, bird.Fold + delta * 4.5f);
        Flap(bird, 0f, delta);
        bird.Bank = Mathf.Lerp(bird.Bank, 0f, 1f - MathF.Exp(-8f * delta));
        bool eats = Aims == Aim.Circles;
        if (bird.Hops > 0f)
        {
            // Small ones and crows hop, all others walk.
            bool walks = _kind.Size > 0.4f && _kind != BirdKind.Crow;
            float hop = walks ? 0.5f + 0.5f * _kind.Size : 0.14f + 0.12f * _kind.Size;
            bird.Hops = MathF.Max(0f, bird.Hops - delta / hop);
            float t = 1f - bird.Hops;
            bird.At = bird.HopFrom.Lerp(bird.HopTo, walks ? Mathf.SmoothStep(0f, 1f, t) : t) + Vector3.Up * _kind.Size * (walks ? 0.03f * MathF.Abs(MathF.Sin(t * MathF.Tau)) : 1.2f * t * (1f - t));
        }
        else if (bird.Pecks > 0f)
            bird.Pecks = MathF.Max(0f, bird.Pecks - delta);
        else if (bird.Waits < 0f && (bird.Next -= delta) <= 0f)
        {
            float what = _dice.NextSingle();
            bird.Next = Any(0.5f, bird.To.Perch ? 7f : 3f);
            if (bird.To.Perch || what < 0.3f)
                bird.TurnTo = bird.Facing + Any(-1.2f, 1.2f);
            else if (what < (eats ? 0.92f : 0.75f))
            {
                bird.Pecks = 0.32f * _dice.Next(1, eats ? 6 : 4);
                if (eats)
                    bird.TurnTo = MathF.Atan2(-(_spot.X - bird.At.X), -(_spot.Z - bird.At.Z));
            }
            else
            {
                var way = new Vector3(-MathF.Sin(bird.TurnTo), 0f, -MathF.Cos(bird.TurnTo)) * _kind.Size * Any(0.7f, 1.5f);
                if (Ground(bird.To.At + way + Vector3.Up * 0.8f) is { Wet: false, Perch: false } next && MathF.Abs(next.At.Y - bird.To.At.Y) < 0.3f && _birds.All(b => b == bird || b.Does != Now.Sits || b.To.At.DistanceTo(next.At) > _kind.Size))
                {
                    bird.To = next;
                    (bird.HopFrom, bird.HopTo, bird.Hops) = (bird.At, Standing(next), 1f);
                }
            }
        }
        bird.Facing += Mathf.Clamp(Mathf.AngleDifference(bird.Facing, bird.TurnTo), -9f * delta, 9f * delta);
        // Twice down and up again, quickly
        float down = bird.Pecks > 0f ? MathF.Pow(MathF.Sin(bird.Pecks / 0.32f * MathF.PI), 2f) : 0f;
        bird.Nod = Mathf.Lerp(bird.Nod, down, 1f - MathF.Exp(-30f * delta));
        bird.Pitch = Mathf.Lerp(bird.Pitch, _kind.Neck > 1.2f ? 0.35f : 0.28f, 1f - MathF.Exp(-10f * delta));
    }

    private void Flap(Bird bird, float effort, float delta)
    {
        bird.Beats = Mathf.Lerp(bird.Beats, effort, 1f - MathF.Exp(-10f * delta));
        bird.Phase = (bird.Phase + delta * MathF.Tau * _kind.Beats * (0.75f + 0.25f * MathF.Min(1.6f, bird.Beats))) % MathF.Tau;
    }

    /// <summary>What a MultiMesh needs of each: three rows of where it is, its color, and how its wings are.</summary>
    /// <param name="from">Where the node that draws them is.</param>
    public void Write(float[] to, Vector3 from)
    {
        int k = 0;
        foreach (var bird in _birds)
        {
            float beats = MathF.Min(1f, bird.Beats), size = _kind.Size * (Shown < 1f ? Mathf.SmoothStep(0f, 1f, Shown) : 1f);
            // Down faster than up, with the outer half a little late. Without a beat they are held out, tips up.
            float swing = MathF.Sin(bird.Phase + 0.35f * MathF.Sin(bird.Phase)), late = MathF.Sin(bird.Phase - 0.9f), most = _kind.Size < 0.48f ? 1.05f : 0.72f;
            float up = 0.13f + beats * swing * most, tip = -0.1f + beats * late * 0.6f * most + (1f - beats) * 0.12f;
            // While it pecks, its whole body tips over its legs.
            float tips = bird.Nod * (_kind.Neck > 0.5f ? 0.5f : 0.85f);
            var turn = new Basis(Vector3.Up, bird.Facing) * new Basis(Vector3.Right, bird.Pitch - tips) * new Basis(Vector3.Back, bird.Bank);
            // It beats itself up and down a little, too.
            var at = bird.At - from + Vector3.Up * (-swing * beats * 0.05f * size * (1f - bird.Fold));
            var b = turn.Scaled(Vector3.One * size);
            to[k++] = b.X.X; to[k++] = b.Y.X; to[k++] = b.Z.X; to[k++] = at.X;
            to[k++] = b.X.Y; to[k++] = b.Y.Y; to[k++] = b.Z.Y; to[k++] = at.Y;
            to[k++] = b.X.Z; to[k++] = b.Y.Z; to[k++] = b.Z.Z; to[k++] = at.Z;
            to[k++] = bird.Shade.R; to[k++] = bird.Shade.G; to[k++] = bird.Shade.B; to[k++] = 1f;
            to[k++] = up; to[k++] = tip; to[k++] = bird.Fold; to[k++] = bird.Nod * (_kind.Neck > 0.5f ? 1.5f : 0.8f);
        }
    }

    /// <summary>For checks: where each one is, and whether it sits.</summary>
    public IEnumerable<(Vector3 At, bool Sits)> Each => _birds.Select(b => (b.At, b.Does == Now.Sits));

    /// <summary>Someone of them, to hear them from there.</summary>
    public Vector3 Anyone => _birds[_dice.Next(_birds.Length)].At;
}

/// <summary>Draws a flock in one go.</summary>
public partial class FlockView : MultiMeshInstance3D
{
    private readonly float[] _buffer = [];
    public Flock Flock { get; } = null!;
    /// <summary>The island they live on, or 0.</summary>
    public ushort Frame { get; init; }
    public float UntilCall { get; set; } = 4f;
    /// <summary>After how many seconds they have seen enough of the place.</summary>
    public float Stays { get; } = 90f + 150f * GD.Randf();
    /// <summary>What they circle over, seen from there.</summary>
    public Vector3? Meal { get; set; }

    public FlockView() { }

    public FlockView(Flock flock)
    {
        Flock = flock;
        _buffer = new float[flock.Count * 20];
        Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true, Mesh = flock.Kind.Mesh, InstanceCount = flock.Count };
        CustomAabb = new Aabb(Vector3.One * -45f, Vector3.One * 90f);
        CastShadow = flock.Kind.Wedge ? ShadowCastingSetting.Off : ShadowCastingSetting.On;
        AddToGroup(RayScene.Bends);
    }

    public void Draw()
    {
        Flock.Write(_buffer, Flock.Middle);
        Multimesh.Buffer = _buffer;
    }
}
