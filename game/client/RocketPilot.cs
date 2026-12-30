using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>"igniter" lights rockets of all colors, one after the other. "beholder" stands some way off, looks up and checks that it sees all of them burst.</summary>
public sealed class RocketPilot(ClientSession session, string role, RocketField rockets) : IPilot
{
    private const int Rockets = 8;
    private static readonly string[] Kinds = ["rocket_red", "rocket_gold", "rocket_green", "rocket_blue"];
    private readonly List<string> _problems = [];
    private double _start = -1, _clock;
    private int _lit, _shown;
    private double _seen = -1;

    public string? Picture { get; private set; }
    public float? Pitch => role == "beholder" ? 0.3f : 0.05f;

    private NVector3? Them => session.Entities.Values.FirstOrDefault()?.Sample(session.ViewTick(_clock)) is { } pose ? pose.Position : null;

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _clock = clock;
        if (Them is not { } them)
            return default;
        var way = them - session.Predicted.Position;
        float yaw = MathF.Atan2(-way.X, -way.Z), far = new Vector2(way.X, way.Z).Length();
        if (role == "beholder")
        {
            if (_start < 0 && far < 75f)
                return (new Vector2(0f, 1f), yaw + MathF.PI, Buttons.Sprint);
            if (_start < 0)
                _start = clock;
            return (Vector2.Zero, yaw, Buttons.None);
        }
        if (_start < 0)
        {
            if (far < 74f)
                return (Vector2.Zero, yaw, Buttons.None);
            _start = clock;
            for (int i = 0; i < Kinds.Length; i++)
                session.GiveItem(session.Data.Find(Kinds[i])!.Index, 5);
        }
        if (_lit < Rockets && clock - _start > 2 + _lit * 2.2)
        {
            int slot = -1;
            for (int i = 0; i < session.Pack.Slots.Count; i++)
                if (session.Pack.Slots[i] is { Empty: false } stack && session.Data.Items[stack.Item].Id == Kinds[_lit % Kinds.Length])
                    slot = i;
            if (slot < 0)
                _problems.Add("has no rockets");
            else
                session.LightRocket(slot);
            _lit++;
        }
        return (Vector2.Zero, yaw, Buttons.None);
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        Picture = null;
        if (_start < 0)
            return false;
        if (rockets.Burst > _shown)
            (_shown, _seen) = (_shown + 1, _clock);
        // When it is widest
        if (_seen >= 0 && _clock - _seen > 0.7)
            (Picture, _seen) = ($"rocket-{role}-{_shown}", -1);
        return _clock - _start > 2 + Rockets * 2.2 + 8;
    }

    public int Report()
    {
        if (rockets.Burst != Rockets)
            _problems.Add($"saw {rockets.Burst} of {Rockets} rockets burst");
        foreach (string problem in _problems)
            GD.Print("PROBLEM: " + problem);
        GD.Print($"[rocket] {role}: {(_problems.Count == 0 ? "PASS" : "FAIL")}, {rockets.Burst} burst");
        return _problems.Count == 0 ? 0 : 1;
    }
}
