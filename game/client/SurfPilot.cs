using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// "surfer" jumps onto a shield at the top of a long slope, slides down in curves with a jump on the way, and steps off. "spotter" waits half way down and checks that it
/// sees all of that, and that no arm or leg jumps.
/// </summary>
public sealed class SurfPilot(ClientSession session, string role, Func<CharacterView?> other) : IPilot
{
    private const double Settles = 9;
    private readonly List<string> _problems = [];
    private NVector3 _top, _way;
    private double _start = -1, _clock, _on = -1, _off = -1;
    private float _fastest, _swiftest, _far;
    private int _shot, _air, _flights, _corrections;
    private bool _seen, _ended;
    private NVector3 _began;
    private (Vector3 Left, Vector3 Right, Vector3 Head, double When)? _was;

    public string? Picture { get; private set; }
    public float? Pitch => -0.2f;
    private double Since => _start < 0 ? -1 : _clock - _start - Settles;

    /// <summary>The longest way down without water, trees or rocks on it. Both find the same one.</summary>
    private bool Find()
    {
        if (_way != default)
            return true;
        if (session.Terrain is not { } map)
            return false;
        const int length = 70;
        float best = 0f;
        for (int x = -240; x <= 240; x += 12)
            for (int z = -240; z <= 240; z += 12)
                for (int turn = 0; turn < 12; turn++)
                {
                    var way = new NVector3(MathF.Sin(turn * MathF.Tau / 12f), 0f, MathF.Cos(turn * MathF.Tau / 12f));
                    float before = map.StandingHeightAt(x, z), top = before;
                    bool good = !float.IsNaN(before);
                    for (int i = 2; i <= length && good; i += 2)
                    {
                        float px = x + way.X * i, pz = z + way.Z * i, height = map.StandingHeightAt(px, pz);
                        good = !float.IsNaN(height) && height < before + 0.15f && height > before - 1.3f && float.IsNaN(map.Land.WaterAt(px, pz, out _)) && map.Land.BiomeAt((int)px, (int)pz) != Shared.World.Biome.Void
                            && (i % 4 != 0 || !map.Flora.StandingNear(px, pz, 3f).Any(p => p.Prop.Kind is not (Shared.World.PropKind.Branch or Shared.World.PropKind.Stone)));
                        before = height;
                    }
                    if (good && top - before > best)
                        (best, _top, _way) = (top - before, new NVector3(x, top, z), way);
                }
        GD.Print(FormattableString.Invariant($"[surf] {role}: {best:0} m down from {_top}"));
        if (_way == default)
            _problems.Add("there is no slope");
        return true;
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _clock = clock;
        if (!Find() || _way == default)
            return default;
        float yaw = MathF.Atan2(-_way.X, -_way.Z);
        if (_start < 0)
        {
            _start = clock;
            var side = new NVector3(-_way.Z, 0f, _way.X);
            var to = role == "surfer" ? _top : _top + _way * 32f + side * 7f;
            session.Teleport(to.X, to.Z);
            if (role == "surfer")
                session.GiveItem(session.Data.Find("wooden_shield")!.Index, 1);
        }
        if (role != "surfer")
            return (Vector2.Zero, yaw + 1.6f, Buttons.None);
        if (session.Pack.All[session.Pack.SlotFor(WornOn.Arm)].Empty && session.Pack.Slots.ToList().FindIndex(i => !i.Empty && session.Data.Items[i.Item].Worn == WornOn.Arm) is >= 0 and var slot && Since < -3)
            session.Wear(slot);
        var me = session.Predicted;
        if (Since < 0)
            return (Vector2.Zero, yaw, Buttons.None);
        if (_on < 0)
            return (new Vector2(0f, 1f), yaw, Since < 0.7 ? Buttons.None : Buttons.Guard | (Since > 1.1 ? Buttons.Jump : 0));
        double rides = clock - _on;
        if (!me.Surfing)
            return default;
        // To the left, to the right, a jump, and off after a while
        float lean = rides is > 1.4 and < 2.2 ? -1f : rides is > 2.2 and < 3.4 ? 1f : rides is > 3.4 and < 4f ? -1f : 0f;
        return (new Vector2(lean, 0f), yaw, rides is > 4.2 and < 4.4 ? Buttons.Jump : rides > 7.5 ? Buttons.Drop : Buttons.None);
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        Picture = null;
        if (_start < 0)
            return _way == default && _problems.Count > 0;
        if (role == "surfer")
        {
            var me = session.Predicted;
            if (me.Surfing && _on < 0)
                (_on, _began, _corrections, session.LargestCorrection) = (_clock, me.Position, session.Corrections, 0f);
            if (_on >= 0 && _off < 0)
            {
                _swiftest = Math.Max(_swiftest, new NVector3(me.Velocity.X, 0f, me.Velocity.Z).Length());
                _air = me.Grounded ? 0 : _air + 1;
                if (_air == 8)
                    _flights++;
                _far = (me.Position - _began).Length();
                if (!me.Surfing)
                    _off = _clock;
            }
            // Its own pictures are from behind, as every player sees it.
            double[] moments = [0.12, 0.6, 1.8, 3, 4.5, 6];
            if (_on >= 0 && _shot < moments.Length && _clock - _on > moments[_shot])
                Picture = $"surf-own-{++_shot}";
        }
        else if (other() is { } view && session.Entities.Values.FirstOrDefault() is { } them)
        {
            bool surfs = (MoveState.FromSeen(them.Sample(session.ViewTick(_clock)).Flags) & MoveFlags.Surfing) != 0;
            _ended |= _seen && !surfs;
            if (surfs && !_seen)
                (_seen, _on) = (true, _clock);
            Close(view);
            var (left, right, head) = view.Ends;
            if (_was is { } was && _clock - was.When is > 0.004 and < 0.1 and var passed && _seen)
                _fastest = Math.Max(_fastest, new[] { left - was.Left, right - was.Right, head - was.Head }.Max(d => d.Length()) / (float)passed);
            _was = _was is { } last && _clock <= last.When ? _was : (left, right, head, _clock);
            double[] moments = [0.02, 0.1, 0.18, 0.26, 0.4, 1.2, 1.9, 2.6, 3.3, 4.3, 4.5, 5.5];
            if (_seen && _shot < moments.Length && _clock - _on > moments[_shot])
                (Picture, _was) = ($"surf-{++_shot}", null);
        }
        return Since > 14;
    }

    private Camera3D? _camera;

    /// <summary>Goes along with the surfer.</summary>
    private void Close(CharacterView view)
    {
        if (_camera == null)
        {
            _camera = new Camera3D { Fov = 45f, Near = 0.05f, Far = 2000f };
            view.GetParent().AddChild(_camera);
            _camera.MakeCurrent();
        }
        var middle = view.GlobalPosition + Vector3.Up * 0.9f;
        var side = new Vector3(-_way.Z, 0f, _way.X);
        _camera.GlobalPosition = middle + side * 4f + new Vector3(_way.X, 0.35f, _way.Z) * 2f;
        _camera.LookAt(middle);
    }

    public int Report()
    {
        if (role == "surfer")
        {
            int corrected = session.Corrections - _corrections;
            GD.Print(FormattableString.Invariant($"[surf] {_far:0} m in {_off - _on:0.0} s, at most {_swiftest:0.0} m/s, {_flights} flights, corrected {corrected} times by up to {session.LargestCorrection:0.00} m"));
            if (_on < 0)
                _problems.Add("never got onto the shield");
            else if (_far < 25f || _swiftest < 8f)
                _problems.Add("hardly got anywhere");
            if (_on >= 0 && _off < 0)
                _problems.Add("never got off");
            if (corrected > 6)
                _problems.Add("the server sees it differently");
        }
        else
        {
            GD.Print(FormattableString.Invariant($"[surf] hands and head at most {_fastest:0.0} m/s"));
            if (!_seen || !_ended)
                _problems.Add(_seen ? "they surf for ever" : "never saw anybody surf");
            if (_fastest > 13f)
                _problems.Add("something jumps");
        }
        foreach (string problem in _problems.Distinct())
            GD.Print("PROBLEM: " + problem);
        GD.Print($"[surf] {role}: {(_problems.Count == 0 ? "PASS" : "FAIL")}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
