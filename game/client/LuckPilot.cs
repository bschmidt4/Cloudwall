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
/// Checks what decides by luck. "gambler" rolls dice, which must lie as they were counted, flips a coin, breaks a jar, winds up a music
/// box and draws cards. "punter" stands beside it and must see all of that as well.
/// </summary>
public sealed class LuckPilot : IPilot
{
    private const float Away = 4f;
    private readonly ClientSession _session;
    private readonly string _role;
    private readonly LuckField _luck;
    private readonly Func<string> _prompt;
    private readonly List<string> _problems = [], _notes = [];
    private readonly IEnumerator<int> _work;
    private readonly HashSet<uint> _toys = [];
    private int _wait = 60, _step, _rests = -1;
    private float _yaw;
    private int _pictured;
    private NVector3 _stand;
    private bool _done;
    private Buttons _buttons;

    public LuckPilot(ClientSession session, string role, LuckField luck, Func<string> prompt)
    {
        (_session, _role, _luck, _prompt) = (session, role, luck, prompt);
        session.LuckRests += seconds => _rests = seconds;
        _work = (role == "gambler" ? Try() : Watch()).GetEnumerator();
    }

    public string? Picture { get; private set; }
    public float? Pitch { get; private set; } = -0.45f;
    public bool? WantsPack { get; private set; } = false;

    private IEnumerable<int> Until(Func<bool> done, string what, int limit = 120)
    {
        while (!done() && limit-- > 0)
            yield return 1;
        if (limit <= 0)
            _problems.Add("waited in vain until " + what);
    }

    private IEnumerable<RemoteObject> Toys => _session.Objects.Values.Where(o => !o.Items.Empty && _session.Data.Items[o.Items.Item].Toy);
    private int Slot(Find find) => _session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Find == find);

    private Find One(BladeForm form, uint from = 0)
    {
        for (uint i = from; ; i++)
        {
            var dice = new Dice(i);
            if (Find.Roll(_session.Data.Find("found_luck")!, FindGrade.Relic, Craftwork.Any(i % 2 == 0, ref dice), ref dice) is var find && find.Form == form)
                return find;
        }
    }

    private IEnumerable<int> Get(Find find)
    {
        _session.GiveItem(_session.Data.Find("found_luck")!.Index, 1, find: find);
        foreach (int w in Until(() => Slot(find) >= 0, $"it has {find.Form}"))
            yield return w;
        if (Slot(find) is >= 0 and < Pack.HandSlots and var slot)
            _session.Hold(slot);
        foreach (int w in Until(() => _session.InHand?.Find == find, $"it holds {find.Form}"))
            yield return w;
        yield return 15;
        // Whatever lies close by has to be told as well.
        if (_prompt() is var says && !says.Contains("Click: ") && !says.StartsWith("E: "))
            _problems.Add($"nothing says what to do with {find.Form}, only \"{says}\"");
    }

    /// <summary>Behind it, where it is in nobody's way.</summary>
    private IEnumerable<int> Drop()
    {
        _session.Teleport(_stand.X, _stand.Z + 11f);
        yield return 30;
        for (int i = 0; i < _session.Pack.Slots.Count; i++)
            if (!_session.Pack.Slots[i].Empty)
                _session.DropItem(i, _session.Pack.Slots[i].Count);
        yield return 40;
        Picture = _pictured++ == 0 ? "luck-dropped" : null;
        _session.Teleport(_stand.X, _stand.Z);
        yield return 30;
    }

    private IEnumerable<int> Click()
    {
        _buttons = Buttons.Attack;
        if (!_luck.Click())
            _problems.Add("a click does nothing");
        yield return 2;
        _buttons = Buttons.None;
    }

    private IEnumerable<int> Try()
    {
        var stand = _stand = BuildPilot.FindSpot(_session);
        _session.Teleport(stand.X, stand.Z);
        foreach (int w in Until(() => _session.Entities.Values.Any(e => NVector3.Distance(e.Sample(double.MaxValue).Position, stand) < Away + 3f), "the witness is there", 600))
            yield return w;
        // Nothing hurts it now, so that it is still standing at the end, and its luck needs no rest.
        _session.SetGod(true);
        yield return 20;

        // --- Everything there is, in the pack
        foreach (var form in new[] { BladeForm.Dice, BladeForm.TwoFates, BladeForm.Deck, BladeForm.MusicBox, BladeForm.Jar })
            foreach (int w in Get(One(form, 500)))
                yield return w;
        WantsPack = true;
        yield return 60;
        Picture = "luck-pack";
        yield return 5;
        WantsPack = false;
        yield return 5;
        foreach (int w in Drop())
            yield return w;

        // --- What is thrown and comes to rest
        foreach (var (form, times) in new[] { (BladeForm.Dice, 5), (BladeForm.TwoFates, 3) })
        {
            var find = One(form);
            var rolled = new List<int>();
            foreach (int w in Get(find))
                yield return w;
            for (int i = 0; i < times; i++)
            {
                _session.Teleport(stand.X, stand.Z);
                yield return 30;
                var before = Toys.Select(o => o.Id).ToHashSet();
                int seen = _luck.Seen.Count;
                foreach (int w in Click())
                    yield return w;
                yield return 14;
                if (i == 0)
                    Picture = $"luck-{form}-flies".ToLowerInvariant();
                foreach (int w in Until(() => _luck.Seen.Skip(seen).Any(l => l.Find == find && l.By == _session.LocalId), $"{form} come to rest", 330))
                    yield return w;
                if (_luck.Seen.Skip(seen).FirstOrDefault(l => l.Find == find && l.By == _session.LocalId) is not { Find.Made: true } luck)
                    continue;
                // What everyone sees is a little behind what the server counted.
                yield return 12;
                if (i < 2)
                    Picture = $"luck-{form}-{i}".ToLowerInvariant();
                var lie = Toys.Where(o => o.Items.Find == find && !before.Contains(o.Id)).ToList();
                int count = form == BladeForm.Dice ? lie.Sum(o => Luck.FaceOf(o.Latest.Rotation)) : lie.Count == 1 && Luck.Heads(lie[0].Latest.Rotation) ? 1 : 0;
                if (luck.Roll != byte.MaxValue && (lie.Count != (form == BladeForm.Dice ? 2 : 1) || count != luck.Roll))
                    _problems.Add($"{lie.Count} of {form} show {count}, but {luck.Roll} was counted");
                if (form == BladeForm.Dice && luck.Roll != byte.MaxValue && Luck.OfThrow(find, luck.Roll) != luck.Fate)
                    _problems.Add($"{luck.Roll} brought {luck.Fate}");
                rolled.Add(luck.Roll);
                foreach (int w in Until(() => !Toys.Any(o => o.Items.Find == find), $"{form} are back in the hand", 200))
                    yield return w;
                if (Slot(find) < 0)
                    _problems.Add($"{form} are gone from the pack");
            }
            _notes.Add($"{form} {string.Join(" ", rolled)}");
            foreach (int w in Drop())
                yield return w;
        }

        // --- What is put down
        {
            const BladeForm form = BladeForm.MusicBox;
            _session.Teleport(stand.X, stand.Z);
            Pitch = -0.45f;
            yield return 30;
            var find = One(form);
            foreach (int w in Get(find))
                yield return w;
            int seen = _luck.Seen.Count;
            foreach (int w in Click())
                yield return w;
            foreach (int w in Until(() => _luck.Count > 0, $"a {form} stands there"))
                yield return w;
            yield return 25;
            Picture = $"luck-{form}".ToLowerInvariant();
            yield return 60;
            Picture = $"luck-{form}-later".ToLowerInvariant();
            if (_luck.Seen.Skip(seen).Count(l => l.By == _session.LocalId) != 1)
                _problems.Add($"it was told {_luck.Seen.Count - seen} times of its {form}");
            foreach (int w in Until(() => _luck.Count == 0, $"the {form} is gone again", 900))
                yield return w;
            foreach (int w in Drop())
                yield return w;
        }

        // --- A jar
        _session.Teleport(stand.X, stand.Z);
        Pitch = 0f;
        yield return 30;
        var jar = One(BladeForm.Jar);
        foreach (int w in Get(jar))
            yield return w;
        int broke = _luck.Seen.Count;
        foreach (int w in Click())
            yield return w;
        yield return 6;
        Picture = "luck-jar-flies";
        foreach (int w in Until(() => _luck.Seen.Count > broke, "the jar breaks", 330))
            yield return w;
        yield return 5;
        Picture = "luck-jar";
        yield return 30;
        _notes.Add($"jar {_luck.Seen[^1].Fate}");
        foreach (int w in Drop())
            yield return w;

        // --- Cards, one of which is gone for good
        _session.SetGod(false);
        _session.Teleport(stand.X, stand.Z);
        Pitch = 0f;
        yield return 40;
        var deck = One(BladeForm.Deck);
        foreach (int w in Get(deck))
            yield return w;
        int drawn = _luck.Seen.Count;
        foreach (int w in Click())
            yield return w;
        foreach (int w in Until(() => _luck.Seen.Count > drawn, "a card is drawn"))
            yield return w;
        yield return 32;
        Picture = "luck-card";
        yield return 5;
        if (Slot(deck) is var left && (left < 0 || Luck.CardsLeft(deck, _session.Pack.Slots[left].Wear).Count != Luck.OfDeck(deck).Length - 1))
            _problems.Add("the deck has not one card less");
        // Right afterwards nothing comes of it. If the card froze them, they cannot even try for a while.
        for (int tries = 0; tries < 12 && _rests <= 0; tries++)
        {
            _luck.Click();
            yield return 20;
        }
        if (_rests <= 0)
            _problems.Add("was never told to wait");
        if (_luck.Seen.Count > drawn)
            _notes.Add($"card {_luck.Seen[drawn].Fate}");
    }

    private IEnumerable<int> Watch()
    {
        var stand = BuildPilot.FindSpot(_session) + new NVector3(-Away, 0f, 0f);
        _yaw = -MathF.PI / 2f;
        Pitch = -0.2f;
        _session.Teleport(stand.X, stand.Z);
        foreach (int w in Until(() => _session.Entities.Count > 0, "someone is there", 900))
            yield return w;
        for (int gone = 0; gone < 90;)
        {
            // Whoever left lies there asleep.
            gone = _session.Entities.Values.Any(e => e.Slumber == Slumber.Awake) ? 0 : gone + 1;
            // Blasts and tunes may have thrown it far away.
            if (_step % 30 == 0 && NVector3.Distance(_session.Here, stand) > 3f)
                _session.Teleport(stand.X, stand.Z);
            if (_luck.Count > 0 && _step % 60 == 0)
                Picture = "luck-seen-" + _luck.Seen[^1].Find.Form.ToString().ToLowerInvariant();
            yield return 1;
        }
        int sorts = _luck.Seen.Select(l => l.Find.Form).Distinct().Count();
        if (sorts < 5 || _toys.Count < 14)
            _problems.Add($"it saw only {sorts} sorts of luck and {_toys.Count} things that were thrown");
        _notes.Add($"saw {sorts} sorts and {_toys.Count} things thrown");
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        Picture = null;
        if (!_done && ++_step > 30 * 170)
        {
            _problems.Add("took too long");
            _done = true;
        }
        _toys.UnionWith(Toys.Select(o => o.Id));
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
            GD.Print($"[luck] PROBLEM: {problem}");
        GD.Print($"[luck] RESULT: {(_problems.Count == 0 ? "ok" : "failed")}, {_role}: {string.Join(", ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
