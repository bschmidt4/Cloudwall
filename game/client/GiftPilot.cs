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
/// Checks strange fruits. "eater" eats a few, and then uses every power once that changes or moves whoever has it, which must need no corrections.
/// "fruitwatcher" stands in front of it, must be thrown around, and must see it turn to stone. "doer" does the same with everything that happens to
/// others or at a place, and "sufferer" must feel it.
/// </summary>
public sealed class GiftPilot : IPilot
{
    private const float Away = 4f;
    private readonly ClientSession _session;
    private readonly string _role;
    private readonly List<string> _problems = [], _notes = [];
    private readonly IEnumerator<int> _work;
    private readonly HashSet<Spell> _seen = [];
    private readonly Dictionary<Spell, DeedInfo> _acts = [];
    private DeedInfo _lastAct;
    private int _wait = 60, _step;
    private float _yaw, _off;
    private bool _done, _uses;
    private Vector2 _move;
    private Buttons _buttons;

    public GiftPilot(ClientSession session, string role)
    {
        (_session, _role) = (session, role);
        session.SpellCast += (_, spell, _, _, _) => _seen.Add(spell);
        session.DeedSeen += info => (_acts[info.Deed.Does], _lastAct) = (info, info);
        _work = (role is "eater" or "doer" ? Eat() : Watch()).GetEnumerator();
    }

    public string? Picture { get; private set; }
    public float? Pitch { get; private set; } = -0.1f;

    private IEnumerable<int> Until(Func<bool> done, string what, int limit = 90)
    {
        while (!done() && limit-- > 0)
            yield return 1;
        if (limit <= 0)
            _problems.Add("waited in vain until " + what);
    }

    private void GoTo(NVector3 at) => _session.Teleport(at.X, at.Z);

    /// <summary>Somewhere near with deep water all around, or null.</summary>
    private NVector3? Lake()
    {
        var land = _session.Terrain!.Land;
        for (int ring = 1; ring < 200; ring++)
            for (int i = 0; i < 48; i++)
            {
                var at = new NVector3(MathF.Cos(i * MathF.Tau / 48f), 0f, MathF.Sin(i * MathF.Tau / 48f)) * ring * 6f;
                if (Enumerable.Range(0, 9).All(k => land.WaterAt(at.X + (k % 3 - 1) * 4f, at.Z + (k / 3 - 1) * 4f, out _) - land.SurfaceAt(at.X + (k % 3 - 1) * 4f, at.Z + (k / 3 - 1) * 4f) > 1.8f))
                    return at;
            }
        return null;
    }

    private IEnumerable<int> Eat()
    {
        var fruit = _session.Data.Items.First(i => i.Fruit);
        var stand = BuildPilot.FindSpot(_session);
        var had = new HashSet<Spell>();
        bool others = _role == "doer";
        // Those that there were first are the only ones that no act tells of. LegendPilot does the two of which there is only one.
        var every = _session.Data.Gifts!.Deeds.Select(d => Deed.Of(d.Does)!).Where(d => !Deed.Legendary(d.Does) && (d.Tells != "" && d.Shape is not (DeedShape.Self or DeedShape.Move)) == others).Select(d => d.Does).ToList();
        int eaten = 0;
        GoTo(stand);
        foreach (int w in Until(() => _session.Entities.Values.Any(e => NVector3.Distance(e.Sample(double.MaxValue).Position, stand) < Away + 2f), "the witness is there", 600))
            yield return w;
        // For the pictures: some lie on the ground, and one is in the hand.
        if (DisplayServer.GetName() != "headless")
        {
            for (int i = 0; i < 4; i++)
            {
                _session.GiveItem(fruit.Index, 1);
                yield return 12;
                if (i < 3)
                    _session.DropItem(_session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == fruit.Index), 1);
                yield return 12;
            }
            _session.Hold(_session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == fruit.Index));
            Pitch = -0.5f;
            yield return 60;
            Picture = "gift-fruit";
            yield return 10;
            Pitch = -0.1f;
        }
        for (; !others && eaten < 3; eaten++)
        {
            var before = _session.Powers.Gift;
            _session.GiveItem(fruit.Index, 1);
            foreach (int w in Until(() => _session.Pack.Slots.Any(s => !s.Empty && s.Item == fruit.Index), "it has a fruit"))
                yield return w;
            _session.Absorb(_session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == fruit.Index));
            foreach (int w in Until(() => _session.Powers.Gift != before && _session.Predicted.Gift == _session.Powers.Gift.Deed, "it learns something"))
                yield return w;
            if (_session.Powers.Gift.Same == before.Same)
                _problems.Add("it learned the same again");
            // The next one can be eaten half a second later.
            yield return 12;
        }
        // Or most of the time would go by getting its breath back.
        _session.SetGod(true);
        foreach (var deed in every)
        {
            var kind = Deed.Of(deed)!;
            _session.LearnGift(new Gift(deed, Way.Quick, Price.Breath, Flaw.Noise, 128, 128, 0, 0));
            foreach (int w in Until(() => _session.Predicted.Gift == deed && _session.Powers.Gift.Deed == deed, $"it knows how to {deed}"))
                yield return w;
            had.Add(deed);
            // Walking on water means nothing on land.
            var lake = deed == Spell.Tread ? Lake() : null;
            var begin = stand;
            _yaw = 0f;
            if (lake is { } wet)
            {
                var land = _session.Terrain!.Land;
                for (begin = wet; land.WaterAt(begin.X, begin.Z, out _) > land.SurfaceAt(begin.X, begin.Z) - 0.3f; begin.X += 0.5f) { }
                _yaw = MathF.PI / 2f;
            }
            Pitch = kind.Shape is DeedShape.Aimed or DeedShape.Far ? -0.42f : -0.1f;
            if (NVector3.Distance(_session.Predicted.Position, begin) > 0.4f)
            {
                GoTo(begin);
                yield return 25;
            }
            if (others)
                foreach (int w in Until(() => _session.Entities.Values.Any(e => NVector3.Distance(e.Sample(double.MaxValue).Position, stand + new NVector3(0f, 0f, -Away)) < 0.8f), "the sufferer is back", 150))
                    yield return w;
            foreach (int w in Until(() => _session.Predicted is { GiftReady: true, Grounded: true }, $"it can {deed}", 200))
                yield return w;
            if (deed == Spell.Stone)
                Pitch = -0.25f;
            var from = _session.Predicted.Position;
            GD.Print($"[gifts] {_step / 30} s: {deed}");
            _acts.Remove(deed);
            if (deed is Spell.Airstep or Spell.Slam)
            {
                _buttons = Buttons.Jump;
                yield return 4;
                _buttons = Buttons.None;
                yield return 7;
            }
            _seen.Remove(deed);
            (_uses, _off) = (!others, 0f);
            _buttons = Buttons.Gift;
            yield return 3;
            _buttons = Buttons.None;
            if (!_seen.Contains(deed))
                _problems.Add($"{_session.Powers.Gift} did nothing");
            if (deed is Spell.Stone or Spell.Blink or Spell.Gust)
                Picture = "gift-" + deed.ToString().ToLowerInvariant();
            float highest = 0f;
            int shows = 11 + (int)(30f * (_session.GiftKind?.Warns ?? 0f)), lasts = Math.Max(others ? 26 : deed is Spell.Leap or Spell.Slam or Spell.Zip or Spell.Backflip or Spell.Airstep ? 45 : 30, shows + 4);
            for (int i = 0; i < lasts; i++)
            {
                if (i == shows && deed > Spell.Mend)
                    Picture = "power-" + deed.ToString().ToLowerInvariant();
                _move = !others && deed is not (Spell.Blink or Spell.Leap or Spell.Mend or Spell.Ward) && i < 25 ? new Vector2(0, 1) : Vector2.Zero;
                highest = MathF.Max(highest, _session.Predicted.Position.Y - from.Y);
                if (deed == Spell.Stone && i == 24 && NVector3.Distance(from, _session.Predicted.Position) > 0.3f)
                    _problems.Add("stone walks");
                yield return 1;
            }
            _uses = false;
            _move = Vector2.Zero;
            if (others && kind.Shape != DeedShape.Trick && !_acts.ContainsKey(deed))
                _problems.Add($"nothing was seen of {deed}");
            float far = (_session.Predicted.Position - from) is var moved ? new Vector2(moved.X, moved.Z).Length() : 0f;
            // The way may be blocked, but not that much on an open field.
            if (deed == Spell.Blink && far < 3f || deed == Spell.Leap && highest < 2f)
                _problems.Add($"{deed} went {far:0.0} m far and {highest:0.0} m high");
            // A leap goes half a meter each tick, and a busy computer may cost it two of them, or more while it draws two windows. See GiftTests for how exact it is otherwise.
            if (!others && _off > (kind.Shape != DeedShape.Move ? 0.35f : DisplayServer.GetName() == "headless" ? 1.2f : 3f))
                _problems.Add($"{deed} was corrected by {_off:0.00} m");
            if (lake is { } deep)
            {
                _move = new Vector2(0, 1f);
                foreach (int w in Until(() => _session.Predicted.Position.X < deep.X + 1f, "it is over deep water", 400))
                    yield return w;
                _move = Vector2.Zero;
                yield return 5;
                if (_session.Predicted.Swimming || !_session.Predicted.Grounded)
                    _problems.Add($"it sank into the water at {_session.Predicted.Position}");
                else
                    _notes.Add("walked on water");
                Picture = "gift-on-water";
                yield return 10;
            }
        }
        _notes.Add($"did {had.Count} things, ate {eaten} fruits in {_step / 30} s");
    }

    private IEnumerable<int> Watch()
    {
        var stand = BuildPilot.FindSpot(_session) + new NVector3(0f, 0f, -Away);
        _yaw = MathF.PI;
        bool stone = false, felt = _role == "sufferer";
        var hexes = new HashSet<Hex>();
        float lost = 0f, health = 0f;
        float thrown = 0f;
        GoTo(stand);
        foreach (int w in Until(() => _session.Entities.Count > 0, "someone eats", 900))
            yield return w;
        if (DisplayServer.GetName() != "headless")
        {
            foreach (int w in Until(() => _session.Entities.Values.Any(e => e.Find.Made), "the other has a fruit in hand", 300))
                yield return w;
            Pitch = -0.35f;
            yield return 45;
            GD.Print($"[gifts] fruits lie at {string.Join(", ", _session.Objects.Values.Where(o => o.Items.Find.Made).Select(o => $"{o.Latest.Position} over {_session.Terrain!.Land.SurfaceAt(o.Latest.Position.X, o.Latest.Position.Z)} resting {o.Resting}"))}");
            Picture = "gift-sees-fruit";
            yield return 5;
            Pitch = -0.1f;
        }
        // Until it has seen everything, or the other is gone for longer than a walk to the lake takes
        for (int gone = 0, lies = 0; gone < (felt ? 60 : 900) && (felt || !(stone && thrown >= 1.5f));)
        {
            if (_session.Predicted.HexFor > 0)
                hexes.Add(_session.Predicted.Hex);
            lost += MathF.Max(0f, health - (_session.Vitals?.Health ?? 0f));
            health = _session.Vitals?.Health ?? 0f;
            // The other stays there asleep, but this is the last one.
            gone = _session.Entities.Count == 0 || _acts.ContainsKey(Spell.Moonwell) ? gone + 1 : 0;
            if (_session.Entities.Values.Any(e => e.Under == Spell.Stone) && !stone)
            {
                stone = true;
                yield return 8;
                Picture = "gift-sees-stone";
            }
            var at = _session.Predicted.Position;
            float off = new Vector2(at.X - stand.X, at.Z - stand.Z).Length();
            thrown = MathF.Max(thrown, _session.Predicted.Down > 0 ? off : 0f);
            lies = off > 1f && _session.Predicted.Down == 0 ? lies + 1 : 0;
            if (lies > 20)
            {
                lies = 0;
                GoTo(stand);
            }
            yield return 1;
        }
        if (felt)
        {
            _notes.Add($"felt {string.Join(", ", hexes.Order())}, lost {lost:0} health");
            // Nothing holds someone twice in a row, so some of them come to nothing.
            if (hexes.Count < 8)
                _problems.Add("it felt too few hexes");
            if (lost < 100f)
                _problems.Add("hardly anything hurt it");
        }
        else if (!stone)
            _problems.Add("it never saw stone");
        if (thrown < 1.5f)
            _problems.Add($"it was thrown only {thrown:0.0} m");
        _notes.Add($"thrown {thrown:0.0} m, saw {_seen.Count} deeds");
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        Picture = null;
        if (!_done && ++_step > 30 * 170)
        {
            _problems.Add("took too long");
            _done = true;
        }
        if (_uses)
        {
            if (_session.VisualOffset.Length() > MathF.Max(0.2f, _off))
            {
                var (thought, was) = _session.LastCorrection;
                GD.Print($"[gifts] {_session.Powers.Gift} corrected by {_session.VisualOffset.Length():0.00} m: {thought.Position} {thought.Velocity} {thought.Flags} {thought.Stamina} wait {thought.GiftWait} for {thought.GiftFor}, really {was.Position} {was.Velocity} {was.Flags} {was.Stamina} wait {was.GiftWait} for {was.GiftFor}");
            }
            _off = MathF.Max(_off, _session.VisualOffset.Length());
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

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string problem in _problems)
            GD.Print($"[gifts] PROBLEM: {problem}");
        GD.Print($"[gifts] RESULT: {(_problems.Count == 0 ? "ok" : "failed")}, {_role}: {string.Join(", ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
