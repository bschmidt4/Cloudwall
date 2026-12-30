using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>For films: someone in good clothes gets on a horse, and rides along the nearest road, at a walk first and then at a gallop, seen from all sides.</summary>
/// <param name="where">Where whoever plays is drawn.</param>
/// <param name="outfit">Which clothes, by number.</param>
/// <param name="side">On which side of them the camera is.</param>
public sealed class RideOutPilot(ClientSession session, Func<Vector3> where, int seconds, int outfit, float side) : IPilot
{
    private IEnumerator<(Vector2, float, Buttons)>? _script;
    private double _tick, _clock, _since = -1, _drawn = -1;
    private bool _done;
    private Vector3 _from, _at;
    private float _way;

    private NVector3 Me => session.Predicted.Position;
    private LandMap Land => session.Terrain!.Land;
    private RemoteObject? Horse => session.Objects.Values.Where(o => o.Kind == ObjectKind.Horse).MinBy(o => NVector3.Distance(o.Latest.Position, Me));

    public (Vector3 From, Vector3 At)? Camera
    {
        get
        {
            if (_since < 0)
                return null;
            double now = Time.GetTicksUsec() / 1e6;
            float delta = _drawn < 0 ? 0f : (float)Math.Min(0.1, now - _drawn), t = (float)(_clock - _since);
            bool cut = _drawn < 0;
            _drawn = now;
            var me = where() + Vector3.Up * 1.55f;
            _way = cut ? session.Predicted.Facing : Mathf.LerpAngle(_way, session.Predicted.Facing, 1f - Mathf.Exp(-2.5f * delta));
            // Beside them, then slowly around their front to the other side, and in the end behind
            float around = _way + side * (1.35f + 1.1f * Mathf.Sin(t * 0.28f)), far = 4.3f + 0.7f * Mathf.Sin(t * 0.4f);
            var wants = me + new Vector3(Mathf.Sin(around) * far, 0.35f + 0.35f * Mathf.Sin(t * 0.33f), Mathf.Cos(around) * far);
            wants.Y = MathF.Max(wants.Y, session.Terrain!.StandingHeightAt(wants.X, wants.Z) + 0.7f);
            // It keeps up with them exactly in the plane, and only smooths the bumps.
            float height = cut ? wants.Y : Mathf.Lerp(_from.Y, wants.Y, 1f - Mathf.Exp(-4f * delta)), looks = cut ? me.Y : Mathf.Lerp(_at.Y, me.Y, 1f - Mathf.Exp(-6f * delta));
            (_from, _at) = (wants with { Y = height }, me with { Y = looks });
            return (_from, _at);
        }
    }

    private float Toward(NVector3 at) => MathF.Atan2(Me.X - at.X, Me.Z - at.Z);

    private IEnumerable<(Vector2, float, Buttons)> Until(Func<bool> so, float seconds, Action? ask = null)
    {
        for (int i = 0; i < seconds * 30 && !so(); i++)
        {
            if (i % 15 == 0)
                ask?.Invoke();
            yield return (Vector2.Zero, 0f, Buttons.None);
        }
    }

    private int Slot(Func<ItemKind, bool> what) => session.Pack.Slots.ToList().FindIndex(s => !s.Empty && what(session.Data.Items[s.Item]));

    private IEnumerable<(Vector2, float, Buttons)> Script()
    {
        foreach (var s in Until(() => false, 1f)) yield return s;
        var dice = new Dice((uint)outfit);
        var style = Craftwork.Any(outfit % 2 == 1, ref dice);
        foreach (var sort in new[] { FindSort.Top, FindSort.Bottom, FindSort.Boots, FindSort.Gloves, FindSort.Back })
        {
            var kind = session.Data.Items.First(k => k.Found && k.Family == sort);
            session.GiveItem(kind.Index, 1, find: Find.Roll(kind, FindGrade.Relic, style, ref dice));
            foreach (var s in Until(() => Slot(k => k.Index == kind.Index) >= 0, 4f)) yield return s;
            session.Wear(Slot(k => k.Index == kind.Index));
            foreach (var s in Until(() => false, 0.3f)) yield return s;
        }
        if (NearestRoad() is { } road)
            session.Teleport(road.X, road.Z);
        foreach (var s in Until(() => false, 1.5f)) yield return s;
        // Somebody may stand in the way on the road. Then it tries again further along.
        for (int tries = 0; tries < 5 && session.Predicted.Burden != Burden.Horse; tries++)
        {
            if (tries > 0)
            {
                session.Teleport(Me.X + 35f, Me.Z + 20f);
                foreach (var s in Until(() => false, 1.5f)) yield return s;
            }
            session.MakeCart(ObjectKind.Horse);
            foreach (var s in Until(() => Horse is { Resting: true } h && NVector3.Distance(h.Latest.Position, Me) < 12f, 2.5f)) yield return s;
            for (int i = 0; i < 90 && Horse is { } horse && session.Predicted.Burden != Burden.Horse; i++)
            {
                float left = NVector3.Distance(horse.Latest.Position, Me);
                if (left < 2.4f && i % 15 == 0)
                    session.Mount(horse.Id);
                yield return (new Vector2(0, left > 1.6f ? 1 : 0), Toward(horse.Latest.Position), Buttons.None);
            }
        }
        if (session.Predicted.Burden != Burden.Horse)
            yield break;
        session.Hold(8);
        float heading = session.Predicted.Facing, looks = heading;
        for (int i = 0; ; i++)
        {
            if (i == 30)
            {
                _since = _clock;
                GD.Print($"[rideout] BEGINS on {HorseCoat(Horse)}");
            }
            heading = Along(heading);
            looks = Mathf.LerpAngle(looks, heading, 0.12f);
            yield return (new Vector2(0, 1), looks, i > 30 * 7 ? Buttons.Sprint | (i % 160 == 0 ? Buttons.Jump : 0) : Buttons.None);
        }
    }

    private static string HorseCoat(RemoteObject? horse) => horse == null ? "a horse" : Scenery.HorseCoat.Of(horse.Form.Variant).Name;

    private NVector3? NearestRoad()
    {
        for (int r = 2; r < 400; r += 2)
            for (int i = 0; i < r * 3; i++)
            {
                (float sin, float cos) = MathF.SinCos(i * MathF.Tau / (r * 3));
                if (Land.IsRoad((int)(Me.X + r * cos), (int)(Me.Z + r * sin)))
                    return new NVector3(Me.X + r * cos, 0f, Me.Z + r * sin);
            }
        return null;
    }

    /// <summary>The way along the road that turns the least.</summary>
    private float Along(float heading)
    {
        for (float turn = 0f; turn < 2.4f; turn += 0.08f)
            foreach (float way in new[] { heading - turn, heading + turn })
            {
                (float sin, float cos) = MathF.SinCos(way);
                if (Land.IsRoad((int)MathF.Round(Me.X - sin * 7f), (int)MathF.Round(Me.Z - cos * 7f)))
                    return way;
            }
        return heading;
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _clock = clock;
        _script ??= Script().GetEnumerator();
        if (!_done && _script.MoveNext())
            return _script.Current;
        _done = true;
        return default;
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        _tick = tick;
        return _done || _since >= 0 && _clock - _since > seconds;
    }

    public int Report()
    {
        GD.Print(_since < 0 ? "[rideout] PROBLEM: never got on a horse" : "[rideout] RESULT rode out");
        return _since < 0 ? 1 : 0;
    }
}
