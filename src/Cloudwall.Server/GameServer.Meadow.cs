using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>For trying things out: chests with one sort of loot each, which fill up again by themselves. See <see cref="TestMeadow"/>.</summary>
public sealed partial class GameServer
{
    private sealed class MeadowChest
    {
        public required TestMeadow.Spot What;
        public required uint Id { get; set; }
        /// <summary>How often it was filled, and when it will be again.</summary>
        public int Times;
        public uint FillsAt;
    }

    private readonly List<MeadowChest> _meadow = [];
    /// <summary>What the fruits from there teach. Those from elsewhere decide only when someone eats them.</summary>
    private readonly Dictionary<Find, Spell> _lessons = [];

    private void SetUpMeadow()
    {
        if (!_options.TestMeadow || Objects == null || _terrain?.Map is not { } map)
            return;
        var (rows, arrive) = TestMeadow.Plan(map.Land, _options.Data);
        foreach (var (id, _) in map.Flora.StandingNear(arrive.X, arrive.Y + 25f, TestMeadow.Wide + 10f).ToList())
            map.Flora.Remove(id);
        foreach (var spot in rows.SelectMany(r => r.Spots))
        {
            var chest = new MeadowChest { What = spot, Id = 0 };
            var pose = new ObjectPose(new Vector3(spot.At.X, map.Land.SurfaceAt(spot.At.X, spot.At.Y), spot.At.Y), Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI));
            chest.Id = Objects.AddProp(pose, ObjectForm.Cache, [Loot(chest)]);
            _meadow.Add(chest);
        }
        // It is another one for everyone as soon as something was taken out.
        Objects.Became += (old, now) =>
        {
            if (_meadow.Find(c => c.Id == old) is { } chest)
                chest.Id = now;
        };
    }

    private void TendMeadow()
    {
        if (CurrentTick % 10 != 0)
            return;
        foreach (var chest in _meadow)
            if (Objects!.ContentsOf(chest.Id) is not { Count: 0 })
                chest.FillsAt = 0;
            else if (chest.FillsAt == 0)
                chest.FillsAt = CurrentTick + 2 * SimConfig.TickRate;
            else if (CurrentTick >= chest.FillsAt)
                Objects.SetContents(chest.Id, [Loot(chest)]);
    }

    /// <summary>One more of what belongs in there, always the best and never quite the same.</summary>
    private ItemStack Loot(MeadowChest chest)
    {
        var what = chest.What;
        var item = _options.Data.Find(what.Item)!;
        if (!item.Found)
            return GameData.New(item, Math.Min(what.Count, item.Stack));
        var dice = new Dice((uint)Random.Shared.Next());
        var find = Find.Roll(item, FindGrade.Wonder, Craftwork.Any(true, ref dice), ref dice);
        int time = chest.Times++;
        switch (item.Family)
        {
            case FindSort.Fruit:
                _lessons[find] = (Spell)what.Kind;
                break;
            case FindSort.Staff:
                var ways = Enum.GetValues<Way>().Where(w => w != Way.None && Find.StaffSuits((Spell)what.Kind, w)).ToList();
                find = find with { Deed = (byte)what.Kind, Twist = (byte)ways[time % ways.Count] };
                break;
            case FindSort.Charm:
                var charms = CharmKind.All.Where(c => c.Does == (CharmDeed)what.Kind).ToList();
                var charm = charms[time % charms.Count];
                find = find with { Deed = (byte)charm.When, Twist = (byte)charm.Does, Cost = (byte)charm.Price };
                break;
            case FindSort.Orb:
                find = find with { Deed = (byte)what.Kind };
                break;
            case FindSort.Metal:
                find = find with { Stuff = (Stuff)what.Kind };
                break;
            case FindSort.Luck or FindSort.Engine:
                find = find with { Form = (BladeForm)what.Kind };
                break;
        }
        return find.Fine ? new ItemStack(item.Index, 1, Find: find) : throw new InvalidOperationException($"{what.Label} makes no sense as {item.Id}: {find}");
    }

    /// <summary>What a fruit from the meadow teaches: the plain sort first, and with each further one another way to do it.</summary>
    private bool Lesson(ServerPlayer p, Find fruit)
    {
        if (!_lessons.TryGetValue(fruit, out var does) || Deed.Of(does) is not { } deed)
            return false;
        var before = p.Powers.Gift;
        var kinds = Gift.Kinds[does];
        Gift gift;
        if (deed.Nature == Shared.Items.Nature.Legend)
            gift = Gift.Legends.First(g => g.Deed == does);
        else
        {
            // Those with a button come first.
            var ways = kinds.OrderBy(k => k.Cue != Cue.Press).ThenBy(k => k.Way != Way.None).ToList();
            int at = before.Deed == does ? ways.IndexOf((before.Way, before.Cue)) + 1 : 0;
            var (way, cue) = ways[at % ways.Count];
            var price = Enum.GetValues<Price>().First(c => c != Price.None && Gift.Suits(does, way, c, cue));
            gift = new Gift(does, way, price, Flaw.Noise, 128, 128, (byte)Random.Shared.Next(20), (byte)Random.Shared.Next(20), cue);
        }
        Teach(p, gift);
        return true;
    }
}
