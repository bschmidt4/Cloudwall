using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks hauling. "hauler" carries logs to a cart on their shoulder, pulls it along a winding path, and takes one log out
/// again. "onlooker" watches how smoothly the cart goes by. "later" looks at it all once the server was killed and restarted.
/// </summary>
public sealed class HaulPilot(ClientSession session, string role) : IPilot
{
    private const int LastStep = 1500, Logs = 3;

    private readonly List<string> _problems = [], _stages = [];
    private int _step, _stage, _since, _loaded, _corrections, _jerks, _frames;
    private float _yaw, _largestSlip, _pulled, _worstJerk;
    private NVector3 _from;
    private NVector3? _lastAxle, _lastSpeed;
    private double _lastTick;
    private bool _finished;

    /// <summary>A moment worth a picture, or null.</summary>
    public string? Picture { get; private set; }

    private RemoteObject? Cart => session.Objects.Values.FirstOrDefault(o => o.Kind == ObjectKind.Cart);
    private int Inside => Cart?.Cargo.Sum(c => c.Count) ?? 0;

    private void Next(string done)
    {
        _stages.Add($"{done} {(_step - _since) / 30f:0.0}s");
        _stage++;
        _since = _step;
    }

    private (Vector2, float, Buttons) WalkTo(NVector3 at)
    {
        var me = session.Predicted.Position;
        _yaw = MathF.Atan2(me.X - at.X, me.Z - at.Z);
        return (new Vector2(0, 1), _yaw, Buttons.Sprint);
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        Picture = null;
        _finished = role == "later" ? _step > 200 : _step >= LastStep;
        var start = session.Terrain!.Land.Starts[0];
        if (_step == 30)
            session.Teleport(start.X + (role == "hauler" ? 0 : 9f), start.Z);
        if (role != "hauler" || _step < 60)
            return default;
        if (_stage < 5 && _step - _since > 800)
        {
            _problems.Add($"stuck at stage {_stage}");
            _stage = 5;
        }
        var me = session.Predicted;
        int waited = _step - _since;
        switch (_stage)
        {
            case 0:
                if (_step == 60)
                    session.MakeCart();
                if (_step is 75 or 90 or 105)
                    session.DropLog(me.Position + new NVector3((_step - 90) / 5f, 0.5f, 4f));
                if (_step > 180 && Cart is { Resting: true } && session.Objects.Values.All(o => o.Resting))
                    Next("cart and logs settled");
                break;
            case 1:
                if (_loaded == Logs)
                {
                    // To the end of the shafts, around the cart
                    var end = CartShape.ShaftsEnd(Cart!.Latest);
                    session.Teleport(end.X, end.Z);
                    Next($"loaded {Inside} logs");
                    break;
                }
                if (me.Burden == Burden.Shoulder)
                {
                    if (Inside == _loaded && CartShape.DistanceTo(Cart!.Latest, me.Position + new NVector3(0, 0.9f, 0)) < 1.2f)
                    {
                        if (_step % 10 == 0)
                            session.LoadCart(Cart.Id);
                        Picture = _loaded == 1 ? "shoulder" : null;
                        return (Vector2.Zero, _yaw, Buttons.None);
                    }
                    return WalkTo(Cart!.Latest.Position);
                }
                if (Inside > _loaded)
                    _loaded = Inside;
                if (session.Objects.Values.Where(o => o.Kind == ObjectKind.Log).MinBy(o => NVector3.Distance(o.Latest.Position, me.Position)) is not { } log)
                    break;
                if (log.Form.DistanceTo(log.Latest, me.Position + new NVector3(0, 0.9f, 0)) > 1.5f)
                    return WalkTo(log.Latest.Position);
                if (_step % 10 == 0)
                    session.Lift(log.Id);
                break;
            case 2:
                if (me.Burden == Burden.Cart)
                {
                    _from = me.Axle;
                    _corrections = session.Corrections;
                    Next("took the cart");
                }
                else if (waited > 20 && waited % 10 == 0)
                    session.Pull(Cart!.Id);
                break;
            case 3:
                if (me.Burden != Burden.Cart)
                {
                    _problems.Add($"lost the cart after {waited / 30f:0.0} s");
                    _stage = 5;
                    break;
                }
                if (waited == 200)
                    Picture = "cart";
                // Ignore the first moment, while the news travels.
                if (waited == 15)
                    _corrections = session.Corrections;
                if (waited > 15)
                    _largestSlip = MathF.Max(_largestSlip, session.VisualOffset.Length());
                if (waited == 600)
                {
                    _pulled = NVector3.Distance(_from, me.Axle);
                    _corrections = session.Corrections - _corrections;
                    session.PutDown();
                    Next("pulled it");
                    break;
                }
                return (new Vector2(0, 1), _yaw = MathF.Sin(waited / 60f) * 1.2f, Buttons.None);
            case 4:
                if (waited == 30)
                    session.Teleport(Cart!.Latest.Position.X + 1.6f, Cart.Latest.Position.Z);
                // Leaves time for messages that get lost and are sent again.
                if (waited == 90)
                    session.UnloadCart(Cart!.Id, session.Data.Find("log")!.Index);
                if (waited == 150 && me.Burden != Burden.Shoulder)
                    _problems.Add("could not take a log out");
                if (waited == 150)
                {
                    session.PutDown();
                    Next("took one out");
                }
                break;
        }
        return (Vector2.Zero, _yaw, Buttons.None);
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        // What the onlooker sees of the cart from one picture to the next
        if (role != "later" && Cart is { } cart && _step > 200)
        {
            bool mine = session.Predicted.Burden == Burden.Cart;
            double view = mine ? tick : tick - Shared.SimConfig.InterpolationTicks;
            // Its own cart is drawn from what is predicted, which the corrections already tell about.
            var at = cart.Sample(view).Position;
            if (!mine && _lastAxle is { } last && view - _lastTick > 0.05)
            {
                var speed = (at - last) / (float)((view - _lastTick) * Shared.SimConfig.TickDelta);
                if (_lastSpeed is { } before && (speed.Length() > 0.5f || before.Length() > 0.5f))
                {
                    _frames++;
                    float jerk = NVector3.Distance(speed, before);
                    _worstJerk = MathF.Max(_worstJerk, jerk);
                    _jerks += jerk > 3f ? 1 : 0;
                }
                _lastSpeed = speed;
            }
            if (view - _lastTick > 0.05 || _lastAxle == null)
                (_lastAxle, _lastTick) = (at, view);
        }
        return _finished;
    }

    public int Report()
    {
        ulong print = 14695981039346656037;
        void Mix(uint v) => print = (print ^ v) * 1099511628211;
        foreach (var o in session.Objects.Values.OrderBy(o => o.Kind).ThenBy(o => o.Latest.Position.X).ThenBy(o => o.Latest.Position.Z))
            foreach (uint v in (uint[])[(uint)o.Kind, (uint)o.Cargo.Sum(c => c.Count), BitConverter.SingleToUInt32Bits(o.Latest.Position.X), BitConverter.SingleToUInt32Bits(o.Latest.Position.Y),
                BitConverter.SingleToUInt32Bits(o.Latest.Position.Z), PackedRotation.Pack(o.Latest.Rotation)])
                Mix(v);
        void Expect(bool ok, string problem)
        {
            if (!ok)
                _problems.Add(problem);
        }
        int loose = session.Objects.Values.Count(o => o.Kind == ObjectKind.Log);
        Expect(Inside == Logs - 1 && loose == 1, $"{Inside} logs in the cart and {loose} on the ground");
        Expect(session.Objects.Values.All(o => o.Resting), "something never came to rest");
        if (role == "hauler")
        {
            Expect(_stage == 5, $"ran out of time at stage {_stage}");
            Expect(_pulled > 15f, $"only pulled the cart {_pulled:0.0} m");
            // One step of walking is 0.13 m. The server takes one by itself if a busy computer sends its input too late.
            Expect(_corrections <= 1 ? _largestSlip < 0.16f : _largestSlip < 0.1f, $"slipped {_largestSlip:0.00} m while pulling");
        }
        if (role == "onlooker")
            Expect(_frames > 300 && _jerks < _frames * 0.01f, $"the cart jerked in {_jerks} of {_frames} pictures");
        foreach (string p in _problems)
            GD.Print($"[haul] {role} PROBLEM: {p}");
        GD.Print($"[haul] RESULT role={role} problems={_problems.Count} world={print:x16} things={session.Objects.Count} pulled={_pulled:0.0}m corrections-while-pulling={_corrections} " +
                 $"largest-slip={_largestSlip:0.000}m jerks={_jerks} of {_frames} (worst {_worstJerk:0.0} m/s) {string.Join("; ", _stages)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
