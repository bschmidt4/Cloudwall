using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks guns and cannons, on a server where cannons load fast and stone is weak. "mark" builds a stone wall and stands beside it. "gunner" loads a
/// matchlock and hits them, and then pulls up a cannon and knocks the wall down.
/// </summary>
public sealed class GunPilot : IPilot
{
    private const float Away = 11f;

    private readonly ClientSession _session;
    private readonly string _role;
    private readonly Func<string> _prompt;
    private readonly GunField _guns;
    private readonly List<string> _problems = [];
    private readonly List<(NVector3 At, bool Cannon)> _heard = [];
    private readonly List<ShotLook> _seen = [];
    private readonly List<string> _ends = [];
    private readonly IEnumerator<int> _work;
    private int _wait, _step, _hits;
    private float _yaw, _lost;
    private bool _done, _back;
    private Buttons _buttons;

    public GunPilot(ClientSession session, string role, Func<string> prompt, GunField guns)
    {
        (_session, _role, _prompt, _guns) = (session, role, prompt, guns);
        session.Shot += (at, cannon) => _heard.Add((at, cannon));
        session.HitReceived += (_, _, _, result) => _hits += result == BlowResult.Hit ? 1 : 0;
        session.ArrowEnded += arrow => _ends.Add($"{arrow.Look} {arrow.End} at {arrow.Flight.At(arrow.EndsAt ?? 0)}");
        session.PieceStruck += (_, _, worn, _) => _ends.Add($"piece {worn:0.00} worn");
        session.Hurt += (_, amount, _) => _lost += amount;
        _work = (role == "mark" ? Stand() : Fire()).GetEnumerator();
    }

    public string? Picture { get; private set; }
    public float? Pitch { get; private set; } = -0.1f;

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        Picture = null;
        foreach (var arrow in _session.Arrows)
            if (!_seen.Contains(arrow.Look))
                _seen.Add(arrow.Look);
        if (!_done && ++_step > 30 * 90)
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
        return (_back ? new Vector2(0f, -1f) : default, _yaw, _buttons);
    }

    private IEnumerable<int> Until(Func<bool> done, string what, int limit = 450)
    {
        while (!done() && limit-- > 0)
            yield return 1;
        if (limit <= 0)
            _problems.Add($"waited in vain until {what}. The prompt was \"{_prompt()}\"");
    }

    private Piece? Wall => _session.Builds!.Buildings.Values.SelectMany(b => b.Pieces).FirstOrDefault(p => p.Shape == PieceShape.Wall);
    private RemoteObject? Cannon => _session.Objects.Values.FirstOrDefault(o => o.Kind == ObjectKind.Cannon);
    private void GoTo(NVector3 at) => _session.Teleport(at.X, at.Z);
    private void Give(string item, int count) => _session.GiveItem(_session.Data.Find(item)!.Index, count);

    private IEnumerable<int> Build(string item, Func<Site> site)
    {
        Give(item, 1);
        foreach (int w in Until(() => _session.Shoulder != null, $"it has a {item}"))
            yield return w;
        _session.Place(site());
        foreach (int w in Until(() => _session.Shoulder == null, $"the {item} stands"))
            yield return w;
        yield return 5;
    }

    private IEnumerable<int> Stand()
    {
        yield return 60;
        var spot = BuildPilot.FindSpot(_session);
        GoTo(spot + new NVector3(-4f, 0f, 0f));
        yield return 30;
        foreach (int w in Build("stone_foundation", () => _session.Builds!.Snap(_session.Data.PieceOf(_session.Data.Find("stone_foundation"))!, spot, 0f, 0, _session.Terrain!)!.Value))
            yield return w;
        uint house = _session.Builds!.Buildings.Keys.First();
        foreach (int w in Build("stone_wall", () => new Site(house, new Place(0, 0, 1))))
            yield return w;
        foreach (int w in Until(() => _heard.Count > 0, "someone shoots", 1500))
            yield return w;
        yield return 15;
        if (_heard[0].Cannon || NVector3.Distance(_heard[0].At, spot + new NVector3(0f, 1.4f, Away)) > 3f)
            _problems.Add($"heard the wrong shot, at {_heard[0].At - spot}");
        if (_lost != 60 || _hits != 1)
            _problems.Add($"{_hits} hits took {_lost} health");
        GoTo(spot + new NVector3(-6f, 0f, 9f));
        _yaw = -1.2f;
        foreach (int w in Until(() => Cannon != null, "there is a cannon"))
            yield return w;
        yield return 30;
        Picture = "cannon-side";
        foreach (int w in Until(() => _heard.Any(h => h.Cannon), "the cannon fires", 1200))
            yield return w;
        foreach (int w in Until(() => Wall == null, "the wall falls"))
            yield return w;
        if (!_seen.Contains(ShotLook.Ball) || !_seen.Contains(ShotLook.Cannonball))
            _problems.Add($"saw only {string.Join(", ", _seen)} fly");
        if (_lost != 60)
            _problems.Add("was hurt by the cannon as well");
    }

    private IEnumerable<int> Fire()
    {
        yield return 60;
        var spot = BuildPilot.FindSpot(_session);
        Give("matchlock", 1);
        yield return 5;
        Give("fire_powder", 5);
        yield return 5;
        Give("cannonball", 1);
        GoTo(spot + new NVector3(0f, 0f, Away));
        foreach (int w in Until(() => Wall != null, "the wall stands", 1200))
            yield return w;
        _session.Hold(0);
        foreach (int w in Until(() => _prompt().Contains("you need 1 stone shot"), "it says what is missing"))
            yield return w;
        Give("stone_shot", 1);
        foreach (int w in Until(() => _prompt().Contains("Click: load it"), "the gun can be loaded"))
            yield return w;
        _guns.Click();
        foreach (int w in Until(() => _prompt().Contains("Loading stone shot 5"), "it is half loaded"))
            yield return w;
        Picture = "gun-loading";
        foreach (int w in Until(() => _session.InHand?.Id == "loaded_matchlock", "the gun is loaded"))
            yield return w;
        _buttons = Buttons.Attack;
        for (int i = 0; i < 40; i++)
        {
            if (_session.Entities.Values.FirstOrDefault() is { } mark)
                (_yaw, Pitch) = Towards(mark.Sample(double.MaxValue).Position + new NVector3(0f, 1.1f, 0f));
            yield return 1;
        }
        // Taking a picture holds everything up, and whoever sends nothing for a while lowers their weapon.
        Picture = "gun-aiming";
        yield return 45;
        _buttons = Buttons.None;
        foreach (int w in Until(() => _heard.Count > 0, "it fires", 10))
            yield return w;
        yield return 2;
        Picture = "gun-fired";
        foreach (int w in Until(() => _hits > 0, "it hits"))
            yield return w;
        foreach (int w in Until(() => _session.InHand?.Id == "matchlock", "the gun is empty again"))
            yield return w;
        if (_heard.Count != 1)
            _problems.Add($"heard {_heard.Count} shots");

        (_yaw, Pitch) = (0f, -0.1f);
        yield return 60;
        _session.Hold(5);
        _session.MakeCart(ObjectKind.Cannon);
        foreach (int w in Until(() => Cannon is { Resting: true } && _prompt().Contains("E: pull the cannon"), "there is a cannon to pull"))
            yield return w;
        _session.Pull(Cannon!.Id);
        foreach (int w in Until(() => _prompt().Contains("E: let go of the cannon"), "it is pulled"))
            yield return w;
        Picture = "cannon-pulled";
        yield return 5;
        // Backwards until it points at the wall
        _back = true;
        foreach (int w in Until(() => MathF.Abs((_session.Predicted.Axle - _session.Predicted.Position).X) < 0.25f, "it has turned to the wall"))
            yield return w;
        _back = false;
        yield return 15;
        _session.PutDown();
        foreach (int w in Until(() => _prompt().Contains("R: load the cannon (4 fire powder and 1 cannonball)"), "it can be loaded"))
            yield return w;
        _guns.Use();
        foreach (int w in Until(() => _prompt().Contains("R: fire the cannon"), "it is loaded"))
            yield return w;
        // Further around than it can turn
        _yaw = 0.7f;
        foreach (int w in Until(() => _prompt().Contains("can't turn that far"), "it says that it can't turn that far"))
            yield return w;
        Pitch = 0.3f;
        yield return 10;
        Picture = "cannon-turned";
        yield return 5;
        (_yaw, Pitch) = (0f, 0f);
        for (int i = 0; i < 20; i++)
        {
            // From the camera, which is behind and above them
            var to = spot + new NVector3(0f, 1.8f, 1.5f) - _session.Predicted.Position - new NVector3(0f, 1.6f, 0f);
            (_yaw, Pitch) = (MathF.Atan2(-to.X, -to.Z), MathF.Atan2(to.Y, new Vector2(to.X, to.Z).Length()));
            yield return 1;
        }
        _guns.Use();
        foreach (int w in Until(() => _heard.Any(h => h.Cannon), "the cannon fires"))
            yield return w;
        yield return 2;
        Picture = "cannon-fired";
        foreach (int w in Until(() => Wall == null, "the wall falls"))
            yield return w;
        yield return 4;
        Picture = "cannon-hits";
        yield return 2;
        if (_heard.Count != 2)
            _problems.Add($"heard {_heard.Count} shots");
        foreach (int w in Until(() => _prompt().Contains("To load this cannon you need"), "it is empty again"))
            yield return w;
    }

    /// <summary>What to look at to hit something that stands still.</summary>
    private (float Yaw, float Pitch) Towards(NVector3 at)
    {
        float yaw = 0f, pitch = 0f;
        for (int i = 0; i < 4; i++)
        {
            var to = at - ArrowFlight.Shoulder(_session.Predicted.Position, yaw);
            (yaw, pitch) = (MathF.Atan2(-to.X, -to.Z), MathF.Atan2(to.Y, new Vector2(to.X, to.Z).Length()));
        }
        return (yaw, pitch);
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[guns] {_role} PROBLEM: {p}");
        GD.Print($"[guns] RESULT role={_role} hits={_hits} lost={_lost} shots={_heard.Count} ended: {string.Join("; ", _ends)} problems={_problems.Count} in {_step / 30} s");
        return _problems.Count == 0 ? 0 : 1;
    }
}
