using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// For looking at water and fire: "diver" swims in a lake while the camera goes under, and "spark" waits for lightning in a storm, sees the
/// ground burn where it struck, and lets the hot air above that and above a campfire carry a glider up. "wings" flies every kind of glider.
/// </summary>
public sealed class ElementsPilot(ClientSession session, string role, Func<(StrikeKind Kind, NVector3 At, double Lands)?> next, Func<bool> under) : IPilot
{
    private readonly List<string> _problems = [];
    private IEnumerator<int>? _work;
    private int _wait, _step;
    private float _yaw;
    private double _clock;
    private bool _done;
    private Vector2 _move;
    private Buttons _buttons;
    private string _notes = "";

    public (Vector3 From, Vector3 At)? Camera { get; private set; }
    public string? Picture { get; private set; }
    public float? Pitch => -0.15f;

    private NVector3 Me => session.Predicted.Position;
    private double Now => session.ServerTick(_clock);

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        (Picture, _clock) = (null, clock);
        _work ??= (role switch { "diver" => Dive(), "spark" => Spark(), _ => Wings() }).GetEnumerator();
        if (!_done && ++_step > 30 * 100)
        {
            _problems.Add("took too long");
            _done = true;
        }
        if (!_done && --_wait <= 0)
        {
            if (_work.MoveNext())
                _wait = _work.Current;
            else
                _done = true;
        }
        return (_move, _yaw, _buttons);
    }

    private IEnumerable<int> Until(Func<bool> done, string what, int seconds)
    {
        for (int i = seconds * 30; i > 0 && !done(); i--)
            yield return 1;
        if (!done())
            _problems.Add($"waited in vain until {what}");
    }

    private IEnumerable<int> Dive()
    {
        foreach (int w in Until(() => session.Terrain != null, "there is land", 30))
            yield return w;
        yield return 45;
        var land = session.Terrain!.Land;
        float Depth(float x, float z) => land.WaterAt(x, z, out _) - land.SurfaceAt(x, z) is var d && d > 0f ? d : 0f;
        var lake = (from i in Enumerable.Range(0, 6000) let r = 6f * MathF.Sqrt(i) let x = Me.X + r * MathF.Cos(i * 2.4f) let z = Me.Z + r * MathF.Sin(i * 2.4f)
            where Depth(x, z) is > 2.6f and < 6f && Enumerable.Range(0, 8).All(k => Depth(x + 7f * MathF.Cos(k * 0.785f), z + 7f * MathF.Sin(k * 0.785f)) > 1.2f) select new Vector2(x, z)).FirstOrDefault();
        if (lake == default)
        {
            _problems.Add("found no lake");
            yield break;
        }
        session.Teleport(lake.X, lake.Y);
        foreach (int w in Until(() => session.Predicted.Swimming, "they swim", 10))
            yield return w;
        yield return 60;
        float top = land.WaterAt(lake.X, lake.Y, out _);
        var at = new Vector3(Me.X, top, Me.Z);
        _move = new Vector2(0f, 0.35f);
        for (int i = 0; i < 300; i++)
        {
            float t = i / 300f, turn = 0.5f + t * 2.2f;
            // Down through the surface, a look around, a look up, and out again
            float high = i < 60 ? 0.7f - i / 60f * 0.7f : i < 110 ? -(i - 60) / 50f * 1.1f : i < 240 ? -1.1f : -1.1f + (i - 240) / 60f * 1.8f;
            at = at.Lerp(new Vector3(Me.X, top, Me.Z), 0.2f);
            _yaw += 0.012f;
            Camera = (at + new Vector3(Mathf.Cos(turn) * 3.4f, high, Mathf.Sin(turn) * 3.4f), at + new Vector3(0f, i is > 170 and < 240 ? 1.6f : -0.5f, 0f));
            if (i == 100 && !under())
                _problems.Add("the camera is under water, but nothing shows it");
            Picture = i switch { 20 => "above", 58 => "edge", 130 => "under", 215 => "up", 295 => "out", _ => null };
            yield return 1;
        }
        if (under())
            _problems.Add("it still looks as if under water");
    }

    private IEnumerable<int> Spark()
    {
        foreach (int w in Until(() => session.Terrain != null, "there is land", 30))
            yield return w;
        yield return 45;
        var (x, z) = BowPilot.Range(session.Terrain!);
        session.Teleport(x, z);
        foreach (string item in new[] { "glider", "stone", "branch" })
        {
            session.GiveItem(session.Data.Find(item)!.Index, item == "glider" ? 1 : 5);
            yield return 4;
        }
        yield return 20;
        session.Craft(session.Data.RecipeFor(session.Data.Find("campfire")!)!, 1);
        foreach (int w in Until(() => session.Objects.Values.Any(o => o.Kind == ObjectKind.Campfire), "there is a campfire", 25))
            yield return w;
        foreach (int w in Until(() => next() == null, "no lightning is on its way", 5))
            yield return w;
        // Nothing burns on bare rock, so it looks for one that comes down on grass, of which everyone hears before it does.
        bool Lights() => next() is { Kind: StrikeKind.Lightning, At: var on } && session.Frames.Fires.Squares.Any(q => q.Value.Sudden && q.Value.From > Now && System.Numerics.Vector2.Distance(Wildfire.MiddleOf(q.Key), new(on.X, on.Z)) < 5f);
        foreach (int w in Until(Lights, "lightning is about to strike", 70))
            yield return w;
        if (next() is not { } coming)
            yield break;
        var strike = coming.At;
        var from = (Me - strike) with { Y = 0f };
        var aside = (from.Length() > 1f ? from / from.Length() : NVector3.UnitX).ToGodot();
        var foot = strike.ToGodot();
        for (int i = 0; next() != null && i < 90; i++)
        {
            Camera = (foot + aside * 4.5f + Vector3.Up * 1.7f, foot + Vector3.Up * 0.3f);
            if (i is 8 or 14 or 20)
                Picture = $"crackles-{i:00}";
            yield return 1;
        }
        Camera = (foot + aside * 7f + Vector3.Up * 3f, foot + Vector3.Up * 0.8f);
        yield return 1;
        if (session.Frames.Fires.Squares.Values.Count(b => Wildfire.Burning(b, Now) > 0.9f) == 0)
            _problems.Add("the flames come after the lightning");
        yield return 6;
        Picture = "struck";
        yield return 50;
        var burning = session.Frames.Fires.Squares.Values.Count(b => Wildfire.Burning(b, Now) > 0.3f);
        _notes += $" squares={burning}";
        if (burning == 0)
            _problems.Add("nothing burns where it struck");
        Picture = "burns";
        yield return 25;
        // Up on the hot air
        foreach (int w in Fly(foot, "lightning", 5f, aside))
            yield return w;
        session.ChangeSky(SkyKind.Clear);
        if (session.Objects.Values.FirstOrDefault(o => o.Kind == ObjectKind.Campfire) is not { } fire)
        {
            _problems.Add("there is no campfire");
            yield break;
        }
        foreach (int w in Fly(fire.Latest.Position.ToGodot() + aside * 0.9f, "campfire", 4f, aside))
            yield return w;
    }

    private IEnumerable<int> Wings()
    {
        foreach (int w in Until(() => session.Terrain != null, "there is land", 30))
            yield return w;
        yield return 45;
        var (x, z) = BowPilot.Range(session.Terrain!);
        session.Teleport(x, z);
        var kinds = session.Data.Items.Where(i => i.Glide > 0f && !i.Found).ToList();
        foreach (var kind in kinds)
        {
            session.GiveItem(kind.Index, 1);
            yield return 4;
        }
        foreach (string item in new[] { "stone", "branch" })
        {
            session.GiveItem(session.Data.Find(item)!.Index, 5);
            yield return 4;
        }
        yield return 20;
        session.Craft(session.Data.RecipeFor(session.Data.Find("campfire")!)!, 1);
        foreach (int w in Until(() => session.Objects.Values.Any(o => o.Kind == ObjectKind.Campfire), "there is a campfire", 25))
            yield return w;
        var fire = session.Objects.Values.FirstOrDefault(o => o.Kind == ObjectKind.Campfire)?.Latest.Position.ToGodot() ?? Vector3.Zero;
        foreach (var kind in kinds)
        {
            session.Hold(session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == kind.Index));
            (_move, _buttons, _yaw) = (default, Buttons.None, 0f);
            session.Teleport(fire.X + 0.9f, fire.Z);
            Vector3 seen = Vector3.Zero;
            // Where the camera is against where they fly: from the side, from behind, and from ahead
            void Look(float around, float high, float far)
            {
                var me = Me.ToGodot() + Vector3.Up * 1.4f;
                seen = seen == Vector3.Zero ? me : seen.Lerp(me, 0.6f);
                Camera = (seen + new Vector3(Mathf.Sin(_yaw + around) * far, high, Mathf.Cos(_yaw + around) * far), seen + Vector3.Up * 0.3f);
            }
            for (int i = 0; i < 24; i++)
            {
                Look(0.4f, 0.2f, 3f);
                yield return 1;
            }
            int flew = 0;
            for (int i = 0; i < 190; i++)
            {
                _buttons = i is < 3 or >= 8 and < 11 ? Buttons.Jump : Buttons.None;
                _move = i > 60 ? new Vector2(0f, 1f) : default;
                _yaw += i is > 85 and < 125 ? 0.035f : i is >= 125 and < 165 ? -0.035f : 0f;
                Look(0.4f + i * 0.0135f, 0.2f + 1.5f * Mathf.Sin(i * 0.0166f), 3f);
                if (session.Predicted.Gliding)
                    flew++;
                if (i is 13 or 50 or 105)
                    Picture = $"{kind.Id}-{(i == 13 ? "opens" : i == 50 ? "rises" : "turns")}";
                yield return 1;
            }
            _notes += $" {kind.Id}={flew / 30f:0.0}s";
            if (flew < 60)
                _problems.Add($"{kind.Id} flew for only {flew / 30f:0.0} s");
            foreach (int w in Until(() => session.Predicted.Has(MoveFlags.Grounded), "they are down again", 12))
            {
                Look(3f, 0.2f, 3f);
                yield return w;
            }
        }
    }

    private IEnumerable<int> Fly(Vector3 at, string what, float least, Vector3 aside)
    {
        session.Hold(session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == session.Data.Find("glider")!.Index));
        (_move, _buttons) = (default, Buttons.None);
        session.Teleport(at.X, at.Z);
        yield return 12;
        float ground = Me.Y, top = 0f;
        _buttons = Buttons.Jump;
        yield return 3;
        _buttons = Buttons.None;
        yield return 5;
        _buttons = Buttons.Jump;
        yield return 3;
        _buttons = Buttons.None;
        for (int i = 0; i < 120; i++)
        {
            top = MathF.Max(top, Me.Y - ground);
            // From behind and a little below on the way up, and then from in front
            var me = Me.ToGodot();
            float around = 0.6f + i * 0.02f;
            Camera = (me + new Vector3(Mathf.Sin(around) * 4.2f, 0.6f + i * 0.012f, Mathf.Cos(around) * 4.2f), me + Vector3.Up * 1.5f);
            _move = i > 70 ? new Vector2(0f, 0.6f) : default;
            if (i == 60)
                Picture = $"rises-{what}";
            yield return 1;
        }
        _notes += $" {what}={top:0.0}m";
        if (top < least)
            _problems.Add($"the air above the {what} carried it only {top:0.0} m up (glides {session.Predicted.Glider / 10f:0.0}, holds {session.InHand?.Id ?? "nothing"}, health {session.Vitals?.Health}, has {string.Join(" ", session.Pack.Slots.Where(s => !s.Empty).Select(s => session.Data.Items[s.Item].Id))})");
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[elements] PROBLEM: {p}");
        GD.Print($"[elements] RESULT problems={_problems.Count}{_notes} in {_step / 30} s");
        return _problems.Count == 0 ? 0 : 1;
    }
}
