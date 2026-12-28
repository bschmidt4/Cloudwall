using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks relics and powers. "blessed" gets some, takes in essences with right-clicks in the pack, wears a relic, and runs to see
/// how much faster that is. "reborn" comes back after the server was killed and must be just as strong, also after falling to their death.
/// </summary>
public sealed class RelicPilot : IPilot
{
    private const int Each = 4;
    private readonly ClientSession _session;
    private readonly string _role;
    private readonly List<string> _problems = [], _notes = [];
    private readonly IEnumerator<int> _work;
    private int _wait = 45, _step;
    private Buttons _buttons;
    private bool _done, _died;
    private DeathCause? _cause;

    public RelicPilot(ClientSession session, string role)
    {
        (_session, _role) = (session, role);
        session.Died += (cause, _) => (_died, _cause) = (true, cause);
        _work = (role == "blessed" ? Bless() : Return()).GetEnumerator();
    }

    public string? Picture { get; private set; }
    public bool? WantsPack { get; private set; } = false;
    /// <summary>A slot to right-click in this frame.</summary>
    public int? RightClick { get; private set; }
    private int? _click;

    private static readonly Power[] All = Enum.GetValues<Power>();
    private ushort Item(string id) => _session.Data.Find(id)!.Index;
    private int Slot(ushort item) => _session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == item);

    private void Expect(bool ok, string problem)
    {
        if (!ok)
            _problems.Add(problem);
    }

    private IEnumerable<int> Until(Func<bool> done, string what, int limit = 90)
    {
        while (!done() && limit-- > 0)
            yield return 1;
        if (limit <= 0)
            _problems.Add("waited in vain until " + what);
    }

    private IEnumerable<int> Bless()
    {
        _session.GiveItem(Item("stone_sword"), 1, Trait.Sharp | Trait.Quick);
        _session.GiveItem(Item("scale_vest"), 1, Trait.Tough | Trait.Light);
        _session.GiveItem(Item("silk_glider"), 1, Trait.Soaring | Trait.Lasting);
        // One that nobody has seen before. It must be the same after the restart.
        _session.GiveItem(Item("found_blade"), 1);
        foreach (var kind in _session.Data.Items.Where(i => i.Grants != null))
            _session.GiveItem(kind.Index, Each + 1);
        _session.GiveItem(Item("strange_fruit"), 1);
        yield return 30;
        _session.Absorb(Slot(Item("strange_fruit")));
        foreach (int w in Until(() => _session.Powers.Gift.Fine, "the fruit teaches it something"))
            yield return w;
        foreach (int w in Run())
            yield return w;
        float before = _speed;
        WantsPack = true;
        yield return 20;
        foreach (var kind in _session.Data.Items.Where(i => i.Grants != null))
            for (int i = 1; i <= Each; i++)
            {
                _click = Slot(kind.Index);
                foreach (int w in Until(() => _session.Powers[kind.Grants!.Value] == i, $"essence {i} for {kind.Grants} is taken in"))
                    yield return w;
                // Taking one in is a little like eating.
                yield return (int)Vitals.EatTicks + 4;
            }
        _click = Slot(Item("scale_vest"));
        foreach (int w in Until(() => _session.Pack.Worn.Any(s => s.Traits == (Trait.Tough | Trait.Light)), "they wear the relic"))
            yield return w;
        yield return 10;
        Picture = "relics";
        yield return 5;
        WantsPack = false;
        Check();
        Expect(_session.Predicted.SwingTicks == 18, $"the sword takes {_session.Predicted.SwingTicks} ticks");
        Expect(_session.Predicted.Glider == Math.Round(100f * (1f + _session.Data.Powers!.After(Each))), $"glides {_session.Predicted.Glider / 10f}");
        foreach (int w in Run())
            yield return w;
        float expected = 1f + _session.Data.Powers.After(Each);
        Expect(Math.Abs(_speed / before - expected) < 0.03f, $"ran {before:0.00} and then {_speed:0.00} m/s");
        _notes.Add($"ran {before:0.0} and then {_speed:0.0} m/s");
        Tell();
    }

    private IEnumerable<int> Return()
    {
        Check();
        Tell();
        Expect(_session.Pack.Slots.Concat(_session.Pack.Worn).Count(s => s.Traits != Trait.None) == 3, "relics are missing");
        // Over the edge, which leaves nothing else of them
        _session.Teleport(_session.Terrain!.Land.EdgeRadius(1f, 0f) - 2f, 0f);
        yield return 20;
        _yaw = -MathF.PI / 2f;
        _walks = true;
        foreach (int w in Until(() => _died, "they fall into the void", 30 * 40))
            yield return w;
        _walks = false;
        yield return 30;
        Check();
        Expect(_session.Pack.Empty, "the void left something in the pack");
        _notes.Add($"lost to {_cause}");
    }

    /// <summary>One line that must be the same after a restart.</summary>
    private void Tell() => GD.Print($"[same] {_session.Powers} {string.Join(", ", _session.Pack.All.Where(s => !s.Empty).Select(s => $"{s.Count} {_session.Data.NameOf(s)}{(s.Find.Made ? " " + s.Find.ToText() : "")}"))}");

    private void Check()
    {
        float more = 1f + (int)Math.Round(100f * _session.Data.Powers!.After(Each)) / 100f;
        Expect(All.All(p => _session.Powers[p] == Each), $"powers are {_session.Powers}");
        Expect(_session.Vitals is { } v && Math.Abs(v.Most - 100f * more) < 0.5f && v.Health > v.Most - 1f, $"health is {_session.Vitals?.Health} of {_session.Vitals?.Most}");
        Expect(Math.Abs(_session.Predicted.MostStamina - Locomotion.MaxStamina * more) < 1f, $"stamina goes up to {_session.Predicted.MostStamina}");
        Expect(Math.Abs(_session.Pack.MaxGrams - _session.Data.Pack.MaxGrams * more) < 10f, $"they can carry {_session.Pack.MaxGrams}");
    }

    private float _speed, _yaw;
    private bool _walks;

    /// <summary>Finds out how fast they run, on the open field where they start.</summary>
    private IEnumerable<int> Run()
    {
        _yaw += MathF.PI;
        (_walks, _buttons) = (true, Buttons.Sprint);
        yield return 20;
        _speed = 0f;
        for (int i = 0; i < 45; i++)
        {
            var v = _session.Predicted.Velocity;
            _speed = MathF.Max(_speed, new NVector3(v.X, 0f, v.Z).Length());
            yield return 1;
        }
        (_walks, _buttons) = (false, Buttons.None);
        yield return 20;
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        if (!_done && ++_step > 30 * 80)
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
        return (_walks ? new Vector2(0, 1) : Vector2.Zero, _yaw, _buttons);
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        if (_session.Corrections != _corrections && _session.VisualOffset.Length() > 0.1f)
        {
            var (thought, was) = _session.LastCorrection;
            GD.Print($"[relics]   corrected by {_session.VisualOffset.Length():0.00} m after {_step / 30f:0.0} s: {thought.Position} {thought.Velocity} {thought.Flags} {thought.Stamina}, really {was.Position} {was.Velocity} {was.Flags} {was.Stamina}");
        }
        _corrections = _session.Corrections;
        if (_shown)
            Picture = null;
        _shown = Picture != null;
        (RightClick, _click) = (_click, null);
        return _done && Picture == null;
    }

    private bool _shown;
    private int _corrections;

    public int Report()
    {
        if (_session.LargestCorrection > 1f && _role == "blessed")
            _problems.Add($"corrected by {_session.LargestCorrection:0.00} m");
        foreach (string problem in _problems)
            GD.Print($"[relics] PROBLEM: {problem}");
        GD.Print($"[relics] RESULT: {(_problems.Count == 0 ? "ok" : "failed")}, {_role}: {string.Join(", ", _notes)}, corrections {_session.Corrections} up to {_session.LargestCorrection:0.00} m");
        return _problems.Count == 0 ? 0 : 1;
    }
}
