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

/// <summary>
/// For pictures of clothes and swords in the game. "poser" puts on everything from one place, by its number, takes a sword of it in hand and stands in a row with others.
/// With --wear FullPlate,Tassets it wears only these shapes. "painter" does the same in front of them and takes the pictures.
/// </summary>
public sealed class PosePilot : IPilot
{
    private const int Posers = 3;
    private readonly ClientSession _session;
    private readonly bool _paints;
    private readonly int _outfit, _place;
    private readonly string[] _forms;
    private readonly IEnumerator<int> _work;
    private readonly List<string> _problems = [];
    private int _wait, _step;
    private float _yaw;
    private bool _done, _posed, _walks;

    public PosePilot(ClientSession session, string role, int outfit, int place, string forms = "")
    {
        (_session, _paints, _outfit, _place) = (session, role == "painter", outfit, place);
        _forms = forms.Split(',', StringSplitOptions.RemoveEmptyEntries);
        _work = Work().GetEnumerator();
    }

    public string? Picture { get; private set; }
    public float? Pitch { get; private set; } = 0f;

    private int Others => _session.Entities.Count;

    private IEnumerable<int> Until(Func<bool> done, string what, int ticks = 300)
    {
        while (!done() && ticks-- > 0)
            yield return 1;
        if (ticks <= 0)
            _problems.Add($"waited in vain until {what}");
    }

    private IEnumerable<int> Work()
    {
        var spot = BuildPilot.FindSpot(_session);
        // The row looks at the painter, who looks along -Z.
        var at = spot + (_paints ? new NVector3(-1.1f, 0f, 3.4f) : new NVector3((_place - 1) * 1.5f, 0f, -1.2f));
        _yaw = _paints ? 0f : MathF.PI;
        _session.Teleport(at.X, at.Z);
        yield return 30;

        var dice = new Dice((uint)_outfit);
        var style = Craftwork.Any(_outfit % 2 == 1, ref dice);
        foreach (var sort in new[] { FindSort.Hat, FindSort.Top, FindSort.Bottom, FindSort.Boots, FindSort.Gloves, FindSort.Back, FindSort.Blade })
        {
            var kind = _session.Data.Items.First(k => k.Found && k.Family == sort);
            var wanted = _forms.Select(Enum.Parse<BladeForm>).Where(b => (default(Find) with { Form = b }).Shape.Family == sort).ToList();
            if (_forms.Length > 0 && wanted.Count == 0 && sort != FindSort.Blade)
                continue;
            var find = Find.Roll(kind, FindGrade.Relic, style, ref dice);
            for (int i = 0; i < 2000 && wanted.Count > 0 && find.Form != wanted[0]; i++)
                find = Find.Roll(kind, FindGrade.Relic, style, ref dice);
            int Slot() => _session.Pack.Slots.ToList().FindIndex(s => s.Find == find);
            _session.GiveItem(kind.Index, 1, find: find);
            foreach (int w in Until(() => Slot() >= 0, $"it has a {sort}"))
                yield return w;
            if (Slot() is var slot && slot < 0)
                continue;
            if (sort == FindSort.Blade)
                _session.Hold(slot);
            else
                _session.Wear(slot);
            yield return 10;
        }
        if (!_paints)
        {
            // Someone who only stands turns nothing but the head, so a step or two towards the painter
            _walks = true;
            yield return 9;
            _walks = false;
        }
        _posed = true;
        foreach (int w in Until(() => Others >= Posers, "all are there", 1500))
            yield return w;
        if (!_paints)
        {
            foreach (int w in Until(() => Others < Posers, "the painter is done", 1500))
                yield return w;
            yield break;
        }
        // Everything is sewn beside the game.
        yield return 120;
        foreach (var (name, x, z, pitch) in new[] { ("front", -0.75f, -1.7f, -0.1f), ("closer", 0.75f, -0.4f, -0.1f), ("own", 0.4f, 6f, -0.15f) })
        {
            _session.Teleport(spot.X + x, spot.Z + z);
            Pitch = pitch;
            yield return 50;
            Picture = name;
            yield return 4;
        }
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        Picture = null;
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
        return (_walks ? new Vector2(0f, 1f) : Vector2.Zero, _yaw, _posed && _place > 0 ? Buttons.Guard : Buttons.None);
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string problem in _problems)
            GD.Print($"PROBLEM: {problem}");
        GD.Print($"RESULT: dressed {_posed}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
