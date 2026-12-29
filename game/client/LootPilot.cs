using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks what else is found. "looter" forges from found metal, wears charms and lets one wake, flies with each engine, which must need no
/// corrections, and throws balls that it fetches again. "lootwatcher" stands beside it and must see all of that as it is.
/// </summary>
public sealed class LootPilot : IPilot
{
    private const float Away = 5f;
    private readonly ClientSession _session;
    private readonly string _role;
    private readonly List<string> _problems = [], _notes = [];
    private readonly IEnumerator<int> _work;
    private readonly HashSet<RemoteArrow> _balls = [];
    private int _wait = 60, _step, _woke;
    private float _yaw, _off;
    private bool _done, _flies;
    private Buttons _buttons;

    public LootPilot(ClientSession session, string role)
    {
        (_session, _role) = (session, role);
        session.CharmWoke += _ => _woke++;
        _work = (role == "looter" ? Try() : Watch()).GetEnumerator();
    }

    /// <summary>What to drag onto what in the pack.</summary>
    public (int From, int To, bool Right)? Drags { get; private set; }
    public string? Picture { get; private set; }
    public float? Pitch { get; private set; } = -0.1f;
    public bool? WantsPack { get; private set; } = false;

    private IEnumerable<int> Until(Func<bool> done, string what, int limit = 120)
    {
        while (!done() && limit-- > 0)
            yield return 1;
        if (limit <= 0)
            _problems.Add("waited in vain until " + what);
    }

    private ItemKind Item(string id) => _session.Data.Find(id)!;
    private int Slot(Func<ItemStack, bool> wanted) => _session.Pack.Slots.ToList().FindIndex(s => !s.Empty && wanted(s));

    private Find One(string id, Func<Find, bool> wanted, FindGrade grade = FindGrade.Relic)
    {
        for (uint i = 0; ; i++)
        {
            var dice = new Dice(i);
            if (Find.Roll(Item(id), grade, Craftwork.Any(i % 2 == 0, ref dice), ref dice) is var find && wanted(find))
                return find;
        }
    }

    private IEnumerable<int> Get(string id, Find find)
    {
        _session.GiveItem(Item(id).Index, 1, find: find);
        foreach (int w in Until(() => Slot(s => s.Find == find) >= 0, $"it has a {find.Sort}"))
            yield return w;
        if (Slot(s => s.Find == find) is >= 0 and < Pack.HandSlots and var slot)
            _session.Hold(slot);
        foreach (int w in Until(() => _session.InHand?.Find == find, $"it holds a {find.Sort}"))
            yield return w;
        yield return 15;
    }

    private IEnumerable<int> Drop()
    {
        for (int i = 0; i < _session.Pack.Slots.Count; i++)
            if (!_session.Pack.Slots[i].Empty)
                _session.DropItem(i, _session.Pack.Slots[i].Count);
        yield return 20;
    }

    private IEnumerable<int> Try()
    {
        var stand = BuildPilot.FindSpot(_session);
        _session.Teleport(stand.X, stand.Z);
        foreach (int w in Until(() => _session.Entities.Values.Any(e => NVector3.Distance(e.Sample(double.MaxValue).Position, stand) < Away + 3f), "the witness is there", 600))
            yield return w;

        // --- Forging
        var metal = One("found_metal", f => f.Stuff == Stuff.KingGlass, FindGrade.Wonder);
        foreach (var (id, count) in new[] { ("plank", 10), ("branch", 4), ("iron", 4) })
            _session.GiveItem(Item(id).Index, count);
        yield return 20;
        _session.Craft(_session.Data.Recipes.First(r => r.Makes.Id == "workbench"), 1);
        foreach (int w in Until(() => _session.Objects.Values.Any(o => o.Kind == ObjectKind.Bench), "there is a workbench", 400))
            yield return w;
        _session.GiveItem(Item("found_metal").Index, 1, find: metal);
        _session.GiveItem(Item("hide").Index, 1);
        yield return 20;
        _session.Craft(_session.Data.Recipes.First(r => r.Makes.Id == "found_spear"), 1);
        foreach (int w in Until(() => Slot(s => s.Item == Item("found_spear").Index) >= 0, "the spear is forged", 40 * 30))
            yield return w;
        if (Slot(s => s.Item == Item("found_spear").Index) is >= 0 and < Pack.HandSlots and var spear)
        {
            var made = _session.Pack.Slots[spear].Find;
            if (made.Stuff != metal.Stuff || made.Grade != metal.Grade)
                _problems.Add($"{metal.Sort} became {made.Sort}");
            _session.Hold(spear);
            _notes.Add($"forged {made.Name}, {_session.Data.KindOf(_session.Pack.Slots[spear]).Weapon!.Damage} damage");
        }
        yield return 30;
        Picture = "loot-forged";
        yield return 5;
        foreach (int w in Drop())
            yield return w;

        // --- Everything there is to wear
        foreach (var (id, find) in new[] { ("found_shield", One("found_shield", f => f.Form == BladeForm.Kite)), ("found_hat", One("found_hat", f => f.Form == BladeForm.ClosedHelm)), ("found_hat", One("found_hat", f => f.Form == BladeForm.WideHat)), ("found_top", One("found_top", f => f.Form == BladeForm.WrapCoat)), ("found_back", One("found_back", f => f.Form == BladeForm.Cape)), ("found_legs", One("found_legs", f => f.Form == BladeForm.Baggy)), ("found_boots", One("found_boots", f => f.Form == BladeForm.TallBoots)), ("found_gloves", One("found_gloves", f => f.Form == BladeForm.LongGloves)), ("found_charm", One("found_charm", f => (Moment)f.Deed == Moment.Fall && (CharmDeed)f.Twist == CharmDeed.Haste)), ("found_charm", One("found_charm", f => (Moment)f.Deed == Moment.Parry)), ("found_charm", One("found_charm", f => (Moment)f.Deed == Moment.Kill)) })
        {
            foreach (int w in Get(id, find))
                yield return w;
            _session.Wear(Slot(s => s.Find == find));
            foreach (int w in Until(() => _session.Pack.Worn.Any(s => s.Find == find), $"it wears a {find.Sort}"))
                yield return w;
        }
        foreach (var (id, some) in new[] { ("found_bow", FindGrade.Relic), ("found_staff", FindGrade.Wonder), ("found_club", FindGrade.Odd), ("found_engine", FindGrade.Relic), ("found_ball", FindGrade.Wonder) })
            foreach (int w in Get(id, One(id, _ => true, some)))
                yield return w;
        // --- Dyes, dragged onto the hat that it wears
        int head = _session.Pack.SlotFor(WornOn.Head);
        _session.GiveItem(Item("berries").Index, 2);
        _session.GiveItem(Item("sulfur").Index, 2);
        WantsPack = true;
        yield return 60;
        foreach (var (dye, right) in new[] { ("berries", false), ("sulfur", true) })
        {
            // Metal only takes the second.
            var before = _session.Pack.All[head].Find;
            int color = Item(dye).Dyes, from = Slot(s => s.Item == Item(dye).Index);
            bool takes = before.Takes(color, right);
            Drags = (from, head, right);
            yield return 1;
            Drags = null;
            yield return 40;
            var after = _session.Pack.All[head].Find;
            if (from < 0 || after != (takes ? before.Dye(color, right) : before))
                _problems.Add($"{dye} dyed {before} into {after}");
        }
        Picture = "loot-pack";
        yield return 5;
        WantsPack = false;
        yield return 5;
        foreach (int w in Drop())
            yield return w;

        // --- Engines
        _session.Teleport(stand.X, stand.Z);
        yield return 30;
        foreach (var form in new[] { BladeForm.Jet, BladeForm.Kicker, BladeForm.Lifter })
        {
            foreach (int w in Get("found_engine", One("found_engine", f => f.Form == form)))
                yield return w;
            var from = _session.Predicted.Position;
            Pitch = 0.6f;
            (_flies, _off) = (true, 0f);
            float high = 0f;
            for (int i = 0; i < 75; i++)
            {
                _buttons = form == BladeForm.Kicker && i % 14 > 2 ? Buttons.None : Buttons.Attack;
                high = MathF.Max(high, _session.Predicted.Position.Y - from.Y);
                if (i == 24)
                    Picture = "loot-" + form.ToString().ToLowerInvariant();
                yield return 1;
                // Whoever comes down hard is knocked over, which nobody can expect.
                if (i > 20 && _session.Predicted.Grounded)
                    break;
            }
            (_flies, _buttons, Pitch) = (false, Buttons.None, -0.1f);
            if (high < 2f)
                _problems.Add($"{form} only went {high:0.0} m up");
            if (_off > (DisplayServer.GetName() == "headless" ? 0.6f : 1.5f))
                _problems.Add($"{form} was corrected by {_off:0.00} m");
            _notes.Add($"{form} {high:0.0} m up, off by {_off:0.00}");
            foreach (int w in Until(() => _session.Predicted is { Grounded: true, Down: 0, EngineSpent: 0 }, "it is full again", 300))
                yield return w;
            foreach (int w in Drop())
                yield return w;
            _session.Teleport(stand.X, stand.Z);
            yield return 30;
        }
        if (_woke == 0)
            _problems.Add("no charm woke");
        else
            _notes.Add($"charms woke {_woke} times");

        // --- Balls
        foreach (var form in new[] { BladeForm.Smooth, BladeForm.Studded, BladeForm.Hollow, BladeForm.Faceted })
        {
            var ball = One("found_ball", f => f.Form == form && f.Deed is (byte)Spell.Quake or (byte)Spell.Pull);
            foreach (int w in Get("found_ball", ball))
                yield return w;
            _balls.Clear();
            Pitch = -0.15f;
            yield return 5;
            _buttons = Buttons.Attack;
            yield return 3;
            _buttons = Buttons.None;
            yield return 8;
            Picture = "loot-throws-" + form.ToString().ToLowerInvariant();
            RemoteObject? Lies() => _session.Objects.Values.FirstOrDefault(o => o.Items.Find == ball);
            foreach (int w in Until(() => Lies() != null, $"the {ball.Sort} lies there", 400))
                yield return w;
            int bounces = _balls.Count - 1;
            if (form == BladeForm.Smooth && bounces < 2 || form == BladeForm.Studded && bounces > 0)
                _problems.Add($"the {ball.Sort} bounced {bounces} times");
            _notes.Add($"{form} bounced {bounces}x");
            yield return 40;
            if (Lies() is { } it)
            {
                _session.Teleport(it.Latest.Position.X, it.Latest.Position.Z);
                yield return 30;
                _session.PickUp(it.Id);
                foreach (int w in Until(() => Slot(s => s.Find == ball) >= 0, "it has its ball back"))
                    yield return w;
            }
            foreach (int w in Drop())
                yield return w;
            _session.Teleport(stand.X, stand.Z);
            yield return 30;
        }
    }

    private IEnumerable<int> Watch()
    {
        var stand = BuildPilot.FindSpot(_session) + new NVector3(-Away, 0f, 0f);
        _yaw = -MathF.PI / 2f;
        _session.Teleport(stand.X, stand.Z);
        bool shield = false, hat = false, thrust = false, dressed = false;
        var held = new HashSet<FindSort>();
        foreach (int w in Until(() => _session.Entities.Count > 0, "someone is there", 900))
            yield return w;
        for (int gone = 0; gone < 90;)
        {
            // Whoever left lies there asleep.
            var awake = _session.Entities.Values.Where(e => e.Slumber == Slumber.Awake).ToList();
            gone = awake.Count == 0 ? gone + 1 : 0;
            foreach (var e in awake)
            {
                shield |= e.Shield is { Made: true, Family: FindSort.Shield };
                hat |= e.Hat is { Made: true, Family: FindSort.Hat };
                if (!dressed && e.Dress is { Body.Find.Family: FindSort.Top, Legs.Find.Family: FindSort.Bottom, Feet.Find.Family: FindSort.Boots, Hands.Find.Family: FindSort.Gloves, Back.Find.Family: FindSort.Back })
                {
                    dressed = true;
                    // It is sewn beside the game.
                    yield return 15;
                    Picture = "loot-sees-dressed";
                }
                if (e.Find.Made && held.Add(e.Find.Family) && e.Find.Family is FindSort.Bow or FindSort.Orb)
                    Picture = "loot-sees-" + e.Find.Family.ToString().ToLowerInvariant();
                if (e.Under == Spell.Thrust && !thrust)
                {
                    thrust = true;
                    yield return 6;
                    Picture = "loot-sees-thrust";
                }
            }
            yield return 1;
        }
        if (!shield || !hat || !dressed || !thrust || held.Count < 7 || _balls.Count < 5)
            _problems.Add($"it saw a shield: {shield}, a hat: {hat}, clothes: {dressed}, an engine run: {thrust}, {string.Join(", ", held)} in hand and {_balls.Count} flights of balls");
        _notes.Add($"saw {held.Count} sorts and {_balls.Count} flights");
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        Picture = null;
        if (!_done && ++_step > 30 * 170)
        {
            _problems.Add("took too long");
            _done = true;
        }
        _balls.UnionWith(_session.Arrows.Where(a => a.Look == ShotLook.Orb && a.Find.Made));
        if (_flies)
            _off = MathF.Max(_off, _session.VisualOffset.Length());
        if (!_done && --_wait <= 0)
        {
            if (_work.MoveNext())
                _wait = _work.Current;
            else
                _done = true;
        }
        return (Vector2.Zero, _yaw, _buttons);
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string problem in _problems)
            GD.Print($"[loot] PROBLEM: {problem}");
        GD.Print($"[loot] RESULT: {(_problems.Count == 0 ? "ok" : "failed")}, {_role}: {string.Join(", ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
