using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// "stormy" calls up the strong weather of five regions, and then goes to see each: fog that makes poison air swell, a sandstorm and a mask
/// against it, a blizzard, a storm with lightning, and an eruption, whose rocks they step away from.
/// </summary>
public sealed class StormPilot : IPilot
{
    private readonly ClientSession _session;
    private readonly Func<(int Seen, int Landed, (StrikeKind Kind, NVector3 At, double Lands)? Next)> _strikes;
    private readonly List<string> _problems = [], _notes = [];
    private readonly List<DeathCause> _hurt = [];
    private IEnumerator<(Vector2, float, Buttons)>? _script;
    private double _clock;
    private bool _done;

    public StormPilot(ClientSession session, Func<(int, int, (StrikeKind, NVector3, double)?)> strikes)
    {
        (_session, _strikes) = (session, strikes);
        session.Died += (cause, _) => _notes.Add($"died of {cause}");
        session.Hurt += (cause, amount, _) =>
        {
            _hurt.Add(cause);
            _notes.Add($"{amount} by {cause} at {Me.X:0},{Me.Y:0},{Me.Z:0} in {Region}");
        };
    }

    public string? Picture { get; private set; }

    private double Tick => _session.ServerTick(_clock);
    private NVector3 Me => _session.Predicted.Position;
    private LandMap Land => _session.Terrain!.Land;
    private Biome Region => Land.BiomeAt((int)MathF.Floor(Me.X), (int)MathF.Floor(Me.Z));
    private SkyState Now => _session.SkyOver(Region, Tick);

    private void Check(bool ok, string problem)
    {
        if (!ok)
            _problems.Add(problem);
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        (_clock, Picture) = (clock, null);
        _script ??= Tour().GetEnumerator();
        if (!_done && _script.MoveNext())
            return _script.Current;
        _done = true;
        return default;
    }

    private static IEnumerable<(Vector2, float, Buttons)> Wait(int ticks, float yaw = 0f)
    {
        for (int i = 0; i < ticks; i++)
            yield return (Vector2.Zero, yaw, Buttons.None);
    }

    private IEnumerable<(Vector2, float, Buttons)> Until(Func<bool> done, int seconds, string what)
    {
        for (int i = 0; i < seconds * 30; i++)
        {
            if (done())
                yield break;
            yield return (Vector2.Zero, 0f, Buttons.None);
        }
        _problems.Add($"waited in vain until {what}, at {Me} in {Region}, {Now}");
    }

    private IEnumerable<(Vector2, float, Buttons)> GoTo(float x, float z)
    {
        _session.Teleport(x, z);
        foreach (var w in Wait(40))
            yield return w;
    }

    private (float X, float Z) PlaceOf(string name) => Land.Places.First(p => p.Name == name) is var p ? (p.X, p.Z) : default;

    /// <summary>The most even place in that region not far away, so that stepping back is safe.</summary>
    private (float X, float Z) Flat((float X, float Z) near, Biome region)
    {
        float Uneven(float x, float z) => Enumerable.Range(0, 12).Max(i => MathF.Abs(Land.SurfaceAt(x + 14f * MathF.Cos(i * 0.52f), z + 14f * MathF.Sin(i * 0.52f)) - Land.SurfaceAt(x, z)));
        return (from i in Enumerable.Range(0, 400) let r = 100f + i * 2f let x = near.X + r * MathF.Cos(i * 2.4f) let z = near.Z + r * MathF.Sin(i * 2.4f)
            where Land.BiomeAt((int)x, (int)z) == region && !Land.HasWater((int)x, (int)z) select (x, z)).MinBy(p => Uneven(p.x, p.z) is var u && float.IsNaN(u) ? 99f : u);
    }

    private IEnumerable<(Vector2, float, Buttons)> Tour()
    {
        foreach (var w in Wait(60))
            yield return w;
        var start = Land.Starts[0];
        var hollow = _session.Terrain!.Flora.Air.Near(PlaceOf("Swamp 1").X, PlaceOf("Swamp 1").Z, 900f).First().Hollow;
        var beside = Enumerable.Range(0, 16).Select(i => hollow.At + new NVector3(MathF.Cos(i * 0.39f), 0f, MathF.Sin(i * 0.39f)) * hollow.Radius * 1.4f).First(p => !_session.Terrain.Flora.Air.Holds(p));
        var (volcano, height) = (Flat(PlaceOf("Volcanic 1"), Biome.Volcanic), Flat(PlaceOf("Mountains 1"), Biome.Mountains));
        (SkyKind Sky, float X, float Z)[] places =
        [
            (SkyKind.Eruption, volcano.X, volcano.Z), (SkyKind.Blizzard, height.X, height.Z),
            (SkyKind.Sandstorm, PlaceOf("Canyon 1").X, PlaceOf("Canyon 1").Z), (SkyKind.Fog, beside.X, beside.Z), (SkyKind.Storm, start.X + 180f, start.Z),
        ];
        foreach (var (sky, x, z) in places)
        {
            foreach (var w in GoTo(x, z))
                yield return w;
            _session.ChangeSky(sky);
            foreach (var w in Until(() => _session.SkyTurning(Region)?.To == sky, 3, $"{sky} begins"))
                yield return w;
            Check(_session.SkyTurning(Region)!.Value.IsComing(Tick) == (sky != SkyKind.Storm), $"{sky} is announced wrongly");
            foreach (var w in Wait(10))
                yield return w;
            Picture = $"announced-{sky}".ToLowerInvariant();
            yield return default;
        }

        // Lightning, with something made of iron
        _session.GiveItem(_session.Data.Find("iron_vest")!.Index, 1);
        foreach (var w in Wait(15))
            yield return w;
        _session.Wear(0);
        // The storm takes 20 s to build up, and then one comes every 12 s on average, but sometimes not for a minute.
        foreach (var w in Until(() => _strikes().Next != null, 200, "lightning is about to strike"))
            yield return w;
        foreach (var w in Wait(25, Towards()))
            yield return w;
        Picture = "lightning-soon";
        yield return default;
        int landed = _strikes().Landed;
        float yaw = Towards();
        for (int i = 0; i < 90 && _strikes().Landed == landed; i++)
            yield return (Vector2.Zero, yaw, Buttons.None);
        Picture = "lightning";
        yield return (Vector2.Zero, yaw, Buttons.None);
        Check(_strikes().Landed > 0, $"no lightning struck, {_strikes().Seen} seen");

        // Fog
        foreach (var w in GoTo(beside.X, beside.Z))
            yield return w;
        foreach (var w in Until(() => Now.Mist >= 1f && _session.Vitals?.Poison > 0f, 60, "the poison air reaches them in the fog"))
            yield return w;
        foreach (var w in Wait(60, MathF.Atan2(Me.X - hollow.At.X, Me.Z - hollow.At.Z)))
            yield return w;
        Picture = "fog";
        yield return default;

        // Sand, until they put on a mask
        foreach (var w in GoTo(places[2].X, places[2].Z))
            yield return w;
        foreach (var w in Until(() => _session.Trouble == Trouble.Sand, 40, "the sand hurts"))
            yield return w;
        foreach (var w in Wait(90))
            yield return w;
        Picture = "sandstorm";
        _session.GiveItem(_session.Data.Find("reed_mask")!.Index, 1);
        foreach (var w in Wait(15))
            yield return w;
        _session.Wear(_session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == _session.Data.Find("reed_mask")!.Index));
        foreach (var w in Until(() => _session.Trouble == Trouble.None, 4, "the mask keeps the sand out"))
            yield return w;

        // Cold
        foreach (var w in GoTo(places[1].X, places[1].Z))
            yield return w;
        foreach (var w in Until(() => Now.Frost >= 1f && _session.Weather.Feels < -1.8f, 40, "the blizzard freezes them"))
            yield return w;
        foreach (var w in Wait(240))
            yield return w;
        Picture = "blizzard";
        yield return default;

        // Fire. The mask is still on, so only the rocks matter.
        foreach (var w in GoTo(places[0].X, places[0].Z))
            yield return w;
        _hurt.Clear();
        foreach (var w in Until(() => Now.Fire >= 1f, 40, "the volcano erupts"))
            yield return w;
        landed = _strikes().Landed;
        bool falling = false, down = false;
        for (int i = 0; i < 30 * 40; i++)
        {
            var (_, now, next) = _strikes();
            if (now > landed && !down)
            {
                down = true;
                Picture = "rock-landed";
            }
            if (next is not { } rock)
            {
                yield return (Vector2.Zero, 0f, Buttons.None);
                continue;
            }
            var to = rock.At - Me;
            if (rock.Lands - Tick < 25 && !falling && to.Length() < 26f)
            {
                falling = true;
                Picture = "rock-falling";
            }
            // Away from it, as soon as it can be seen
            yield return (new NVector3(to.X, 0f, to.Z).Length() < 5f ? new Vector2(0, -1) : Vector2.Zero, MathF.Atan2(-to.X, -to.Z), Buttons.None);
        }
        Check(_strikes().Landed - landed >= 4, $"only {_strikes().Landed - landed} rocks fell");
        Check(_session.Trouble == Trouble.None, "the mask does not keep out ash");
        Check(!_hurt.Contains(DeathCause.Rock), "a rock hit them although they stepped away");
        _notes.Add($"strikes={_strikes().Landed}");
    }

    private float Towards() => _strikes().Next is { } next ? MathF.Atan2(Me.X - next.At.X, Me.Z - next.At.Z) : 0f;

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[storm] PROBLEM: {p}");
        GD.Print($"[storm] RESULT problems={_problems.Count} corrections={_session.Corrections} {string.Join("; ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
