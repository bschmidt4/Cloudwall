using System;
using System.IO;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// Saves a picture of baked models side by side, to see whether they came out right. Run with:
/// -- --show folder --ids axe-stone,man:walk:0.4,@woman/run/iron_cap/hide_vest/wooden_shield/iron_axe,@man/walk////7+Relic+far [--across 6] [--turn 30]
/// </summary>
public partial class ArtShow(string folder, string ids, int across, float turn) : Node3D
{
    /// <summary>How far to look down on things, in degrees.</summary>
    public float Tilt;
    /// <summary>Only heads and shoulders.</summary>
    public bool Close;
    /// <summary>People from head to foot, side by side and larger: this many points high. 0 for the usual size.</summary>
    public int Whole;
    private int _frame;
    private float _age;
    private readonly System.Collections.Generic.List<Action<float, float>> _acts = [];
    private static Shared.Items.GameData? _known;
    private static Shared.Items.GameData _data => _known ??= Shared.Items.GameData.Parse(Read("items.json"), Read("rules.json"), Read("recipes.json"), Read("pieces.json"));
    private static string Read(string name) => Godot.FileAccess.GetFileAsString("res://data/" + name);

    /// <summary>An animal or a thing: #wolf/run/0.4 with its head up, #horse/2/walk, #flyer/123/air, #tree/Pine/1, #find/7/Relic/far or #find/7/Relic/far/icon or #find/7/Relic/far/plain/shield, something as it lies on the ground: #lies/plank/4 or #lies/7+Relic+far+shield, or #cart and others.</summary>
    private Node3D Thing(string words)
    {
        string[] w = words.Split('=')[0].Split('/');
        string Of(int i) => w.Length > i ? w[i] : "0";
        var node = new Node3D();
        switch (w[0])
        {
            case "horse" or "mule":
                var horse = new HorseModel(Of(1).ToInt(), mule: w[0] == "mule", tame: Of(3) == "tame");
                node.AddChild(horse);
                _acts.Add((age, delta) => horse.Position = new Vector3(0, 0, Of(2) switch { "walk" => -2f, "run" => -9f, _ => 0f } * age));
                _acts.Add((_, delta) => { horse.Step(delta, false); node.Position = -(node.Basis * horse.Position); });
                break;
            case "flyer":
                var flyer = new FlyerModel(new FlyerKind((uint)Of(1).ToInt()), saddle: Of(3) == "saddle");
                node.AddChild(flyer);
                _acts.Add((_, delta) => flyer.Step(delta, stands: Of(2) != "air"));
                break;
            case "find":
                var found = Found(Of(1), Of(2), Of(3), Of(5) == "0" ? "blade" : Of(5));
                var icon = new Sprite3D { PixelSize = 0.013f, Position = new Vector3(0, 0.9f, 0), RotationDegrees = new Vector3(0, 180 - turn, 0) };
                if (Of(4) == "icon")
                {
                    icon.Texture = FindPictures.Of(found, p => icon.Texture = p);
                    node.AddChild(icon);
                }
                else
                    node.AddChild(found.ShipPart ? new MeshInstance3D { Mesh = Fittings.Of(found, Pose.Whole), Position = new Vector3(0, 0.1f, 0), Scale = Vector3.One * (found.Family switch { Shared.Items.FindSort.Sail => 0.36f, Shared.Items.FindSort.ShipEngine => 0.72f, Shared.Items.FindSort.ShipCannon => 0.8f, Shared.Items.FindSort.Helm => 1.15f, Shared.Items.FindSort.Figurehead => 0.74f, _ => 1f }) } : found.Family is Shared.Items.FindSort.Shield ? new MeshInstance3D { Mesh = Blades.Of(found), Position = new Vector3(0, 0.6f, 0), Scale = Vector3.One * 1.6f } : found.Family is Shared.Items.FindSort.Fruit or Shared.Items.FindSort.Charm or Shared.Items.FindSort.Metal or Shared.Items.FindSort.Engine or Shared.Items.FindSort.Orb or Shared.Items.FindSort.Luck ? new MeshInstance3D { Mesh = Blades.Of(found), Position = new Vector3(0, 0.6f, 0), Scale = Vector3.One * (found.Family switch { Shared.Items.FindSort.Charm => 6f, Shared.Items.FindSort.Luck => 5f, Shared.Items.FindSort.Engine => 2.6f, _ => 5f }) } : new MeshInstance3D { Mesh = Blades.Of(found), Rotation = new Vector3(Mathf.Pi / 2f, Mathf.Pi / 2f, 0), Position = new Vector3(0, 0.35f, 0), Scale = Vector3.One * 1.5f });
                break;
            case "lies":
                var made = Of(1).Split('+') is { Length: > 2 } f ? Found(f[0], f[1], f[2], f.Length > 3 ? f[3] : "blade") : default;
                var kind = made.Made ? _data.Items.First(k => k.Found && k.Family == made.Family) : _data.Find(Of(1))!;
                var pile = Things.Pile(new Shared.Items.ItemStack(kind.Index, (ushort)Math.Max(1, Of(2).ToInt()), Find: made), _data, 7);
                var room = Things.RoomOf(pile).Size;
                // As large as fits, on a board
                pile.Scale = Vector3.One * 1.7f / Mathf.Max(room.Length(), 0.1f);
                pile.Position = new Vector3(0, 0.75f, 0);
                node.AddChild(pile);
                break;
            case "folk":
                // Someone from an island, such as folk/123/60/Villager/5, all of them to the same scale
                var island = Shared.World.IslandShape.Of((uint)Of(1).ToInt(), Of(2).ToInt() + Shared.World.IslandShape.Themed);
                var (who, number) = (Enum.Parse<CreatureKind>(Of(3)), (uint)Of(4).ToInt());
                if (number <= 1)
                    GD.Print($"[folk] {island.Name}: {island.About} {island.People.Size:0.00} large, {island.People.Villagers(island.Radius)} villagers, {string.Join(", ", island.People.Worn.Select(o => $"{o.Top.Form} {o.Legs.Form} {o.Hat.Form}"))}");
                var one = new CharacterView(island.People.GuiseOf(who, number), "") { Scale = Vector3.One * island.People.SizeOf(who, number) * 0.56f };
                CreatureField.Clothe(one, island.People, who, number, _data);
                node.AddChild(one);
                _acts.Add((_, delta) => one.Pose(0f, MoveFlags.Grounded, swings: false));
                break;
            case "caravan":
                // Someone who walks the roads, such as caravan/123/Trader/0. The last four bits of the number are the region.
                var caravan = new Shared.World.Caravan((uint)Of(1).ToInt());
                var (part, which) = (Enum.Parse<CreatureKind>(Of(2)), (uint)Of(3).ToInt());
                if (part == CreatureKind.Trader)
                    GD.Print($"[caravan] {Of(1)}: {caravan.Theme} from {caravan.From}, wealth {caravan.Wealth}, {caravan.Guards} guards, {caravan.Mules} mules");
                var walker = new CharacterView(caravan.GuiseOf(part, which), "") { Scale = Vector3.One * caravan.SizeOf(part, which) * 0.56f };
                if (part == CreatureKind.Trader || which < caravan.Guards)
                    node.AddChild(walker);
                CreatureField.Clothe(walker, caravan, part, which, _data);
                if (part == CreatureKind.Trader && caravan.Mules == 0)
                    walker.Shoulder((caravan.Main, caravan.Second));
                _acts.Add((_, delta) => walker.Pose(0f, MoveFlags.Grounded, swings: false));
                break;
            case "bench": node.AddChild(new BenchModel()); break;
            case "cart": node.AddChild(new CartModel()); break;
            case "cannon": node.AddChild(new CannonModel()); break;
            case "boat": node.AddChild(new BoatModel((BoatKind)Of(1).ToInt())); break;
            // Such as chest/Full, or one that opens, so many seconds after someone touched it: chest/Opening/Relic/1.2, or chest/Opening/Wonder/1.4/123/5 with a strange fruit and five other things
            case "chest":
                var strange = Of(4) == "0" ? null : _data.Items.First(k => k.Fruit) is var any ? _data.KindOf(new Shared.Items.ItemStack(any.Index, 1, Find: Found(Of(4), "Fruit", "far"))) : null;
                var chest = new ChestModel(Enum.Parse<CacheState>(Of(1)), Of(2) == "0" ? default : Enum.Parse<Shared.Items.ChestLight>(Of(2)), strange == null ? null : Things.Of(strange, _data), strange == null ? null : Blades.ColorOf(strange.Color));
                node.AddChild(chest);
                if (Of(5).ToInt() is > 0 and var many)
                {
                    Shared.Items.ItemStack[] all = [.. new[] { "feather", "coin", "arrow", "stone", "branch", "water_flask", "iron_sword" }[^Mathf.Min(many, 7)..].Select(id => new Shared.Items.ItemStack(_data.Find(id)!.Index, 1))];
                    chest.Fill([.. all.Select(s => (new ItemPlate(_data.KindOf(s), _data.ColorOf(s)), Things.Pile(s, _data, 1), new Color(1f, 0.93f, 0.75f)))], 1f);
                }
                float since = Of(3).ToFloat();
                _acts.Add((age, _) => chest.Show(since, age));
                break;
            // Any chest: look/Shape/Place/grade/seed/Full, or .../Opening/1.2 for a moment of it, or .../Swing/0.5
            case "look":
                node.Scale = Vector3.One * 1.55f;
                var known = new Shared.World.ChestLook(Enum.Parse<Shared.World.ChestShape>(Of(1)), Enum.Parse<Shared.World.ChestPlace>(Of(2)), (Shared.Items.ChestLight)Of(3).ToInt(), (ushort)Of(4).ToInt());
                if (Of(5) == "Swing")
                {
                    var parts = ChestMaker.Make(known);
                    parts.Open(Of(6).ToFloat());
                    node.AddChild(parts.Body);
                    break;
                }
                var shut = new ChestModel(Of(5) == "0" ? CacheState.Full : Enum.Parse<CacheState>(Of(5)), known.Grade, look: known);
                node.AddChild(shut);
                float at = Of(6).ToFloat();
                _acts.Add((age, _) => shut.Show(at, age));
                break;
            // One that seemed to be a chest: mimic/Shape/Place/grade/seed/Stance/seconds/Strike/speed, large unless its look is a small one
            case "mimic":
                node.Scale = Vector3.One * 1.1f;
                var seemed = new Shared.World.ChestLook(Enum.Parse<Shared.World.ChestShape>(Of(1)), Enum.Parse<Shared.World.ChestPlace>(Of(2)), (Shared.Items.ChestLight)Of(3).ToInt(), (ushort)Of(4).ToInt());
                var bites = new MimicModel(seemed, seemed.Small) { RotationDegrees = new Vector3(0, 180, 0) };
                node.AddChild(bites);
                var (stance, until, by, goes) = (Enum.Parse<Stance>(Of(5)), Of(6).ToFloat(), Of(7) == "0" ? Strike.Slash : Enum.Parse<Strike>(Of(7)), Of(8).ToFloat());
                // As if it had been awake for a while before that
                if (Of(9) != "first")
                    for (int i = 0; i < 60; i++)
                        bites.Act(stance == Stance.Strikes ? Stance.Readies : Stance.Free, by, i / 60f, 0f, 0f, 1f / 60f);
                for (float t = 0f; t < until; t += 1f / 60f)
                    bites.Act(stance, by, t, goes, goes / 60f, 1f / 60f);
                break;
            // A trader behind their stand, by the same number: stall/123
            case "stall":
                var owner = new Shared.World.Caravan((uint)Of(1).ToInt());
                var seller = new CharacterView(owner.GuiseOf(CreatureKind.Trader, 0), "") { Scale = Vector3.One * owner.SizeOf(CreatureKind.Trader, 0), Position = new Vector3(0f, 0f, -0.85f), Rotation = new Vector3(0f, Mathf.Pi, 0f) };
                var both = new Node3D { Scale = Vector3.One * 0.5f };
                node.AddChild(both);
                both.AddChild(seller);
                CreatureField.Clothe(seller, owner, CreatureKind.Trader, 0, _data);
                _acts.Add((_, delta) => seller.Pose(Mathf.Pi, MoveFlags.Grounded, swings: false));
                both.AddChild(new StandModel(owner.Main, owner.Second));
                break;
            // The stand of a trader, so many seconds after they began to put it up: stand/2.5/3/9
            case "stand":
                var stand = new StandModel(Of(2).ToInt(), Of(3).ToInt());
                stand.Pose(Of(1).ToFloat());
                node.AddChild(stand);
                break;
            case "camp": node.AddChild(new CampModel(ObjectForm.TradeOf(Enum.Parse<CampThing>(Of(1)), Of(2).ToInt(), Of(3).ToInt()))); break;
            case "fire":
                var fire = new FireModel();
                node.AddChild(fire);
                fire.Burn(100f);
                break;
            // What an item is built as: built/strongbox
            case "built":
                node.AddChild(new MeshInstance3D { Mesh = BuildingField.MeshOf(_data.PieceOf(_data.Find(Of(1)))!) });
                break;
            case "piece":
                node.AddChild(new MeshInstance3D { Mesh = BuildingField.MeshOf(Enum.Parse<Shared.Building.PieceShape>(Of(1)), Enum.Parse<Shared.Building.PieceMaterial>(Of(2) == "0" ? "Wood" : Of(2)), open: Of(3) == "open") });
                break;
            case "prop":
                var (plant, region) = (Enum.Parse<Shared.World.PropKind>(Of(1)), Of(3) == "0" ? Shared.World.Biome.Meadow : Enum.Parse<Shared.World.Biome>(Of(3)));
                var grown = new MeshInstance3D { Mesh = Of(4) == "far" ? Props.Simple(plant, Of(2).ToInt(), region) : Props.Detailed(plant, Of(2).ToInt(), region) };
                grown.SetInstanceShaderParameter("rides", true);
                node.AddChild(grown);
                break;
            default:
                // The third says which color: #wolf/walk/0/17, or #wolf/walk/0/kind3
                var beast = new BeastModel(Enum.Parse<CreatureKind>(w[0], true), Of(3).StartsWith("kind") ? 0u : (uint)Of(3).ToInt());
                if (Of(3).StartsWith("kind"))
                    beast.Wear(BeastCoat.Sort(Enum.Parse<CreatureKind>(w[0], true), Of(3)[4..].ToInt(), (uint)Of(3)[4..].ToInt() + 1));
                node.AddChild(beast);
                _acts.Add((_, delta) => beast.Step(delta, Of(1) switch { "walk" => 1.2f, "run" => 5f, _ => 0f }, Of(2).ToFloat()));
                break;
        }
        // "=0.3" at the end makes it smaller.
        if (words.Split('=') is { Length: 2 } sized)
            node.Scale = Vector3.One * sized[1].ToFloat();
        return node;
    }

    /// <summary>A find by its number, such as 7, Relic and far.</summary>
    private static Shared.Items.Find Found(string seed, string grade, string where, string sort = "blade")
    {
        var dice = new Shared.World.Dice((uint)seed.ToInt());
        if (grade == "Fruit")
            return Shared.Items.Find.RollFruit(ref dice);
        // "hat:Crown" is the next one of that form.
        string[] what = sort.Split(':');
        while (true)
        {
            var find = Shared.Items.Find.Roll(_data.Items.First(k => k.Found && k.Family == Enum.Parse<Shared.Items.FindSort>(what[0], true)), Enum.Parse<Shared.Items.FindGrade>(grade), Shared.Items.Craftwork.Any(where == "far", ref dice), ref dice);
            if (what.Length < 2 || find.Form == Enum.Parse<Shared.Items.BladeForm>(what[1]))
                return find;
        }
    }

    /// <summary>Someone who does something, with what they wear and hold.</summary>
    private Node3D Person(string words)
    {
        string[] w = words.Split('/');
        ushort? Of(int i) => w.Length > i && w[i] != "" && !w[i].Contains('+') ? _data.Find(w[i])!.Index : null;
        // "man+Fat=1+Hair=Bun" is someone in particular.
        var person = w[0].Contains('+') ? new CharacterView(FaceShow.Read(w[0].Replace('+', '/')), "") : new CharacterView(w[0], "");
        // Such as 7+Relic+far+shield
        static string[]? Parts(string[] w, int i) => w.Length > i && w[i].Split('+') is { Length: > 2 } parts ? parts : null;
        static Shared.Items.Find Made(string[] p) => Found(p[0], p[1], p[2], p.Length > 3 ? p[3] : "blade");
        static ushort Kind(string[] p) => _data.Items.First(k => k.Found && k.Family == Made(p).Family).Index;
        string[]? arm = Parts(w, 4), hat = Parts(w, 2);
        // Below the head, "401+Relic+far+set" is something of everything from one place, and "trousers" are 401+Relic+far+bottom after a comma each.
        Shared.Items.Garb Garment(string sort, int i)
        {
            foreach (string one in w.Length > 3 ? w[3].Split(';') : [])
                if (one.Split('+') is { Length: > 3 } p && (p[3] == "set" || p[3].Split(':')[0] == sort))
                {
                    if (p[3] != "set")
                        return new(Kind(p), Made(p));
                    var dice = new Shared.World.Dice((uint)p[0].ToInt());
                    var style = Shared.Items.Craftwork.Any(p[2] == "far", ref dice);
                    for (int k = 0; k <= i; k++)
                        dice.Next(1000);
                    var item = _data.Items.First(k => k.Found && k.Family == Enum.Parse<Shared.Items.FindSort>(sort, true));
                    return new(item.Index, Shared.Items.Find.Roll(item, Enum.Parse<Shared.Items.FindGrade>(p[1]), style, ref dice));
                }
            return default;
        }
        var body = Garment("top", 0);
        var dress = new Shared.Items.Dress(body.Item != null ? body : _data.Items.FirstOrDefault(k => w.Length > 3 && k.Id == w[3] && k.Worn == Shared.Items.WornOn.Body) is { } vest ? new(vest.Index, default) : default, Garment("bottom", 1), Garment("boots", 2), Garment("gloves", 3),
            _data.Items.FirstOrDefault(k => w.Length > 3 && w[3].Split(';').Contains(k.Id) && k.Worn == Shared.Items.WornOn.Back) is { } cloak ? new(cloak.Index, default) : Garment("back", 4));
        if (w.Length > 3 && w[3].Contains("+set") && w[2] == "")
            hat = [.. w[3].Split(';')[0].Split('+')[..3], "hat"];
        person.Wear(hat != null ? Kind(hat) : Of(2), dress, arm != null ? Kind(arm) : Of(4), _data, arm != null ? Made(arm) : default, hat != null ? Made(hat) : default);
        if (Parts(w, 5) is { } f)
            person.Hold(Kind(f), _data, Made(f));
        else
            person.Hold(Of(5), _data);
        string does = w.Length > 1 ? w[1] : "";
        // "glide-Bat" hangs from that kind of wing.
        if (does.StartsWith("glide-"))
            {
                (person.Wing, does) = (Enum.Parse<Scenery.GliderForm>(does[6..]), "glide");
                // The wings are wider than the usual picture.
                person.Scale = Vector3.One * 0.8f;
            }
        if (w.Length > 6)
            person.Under(Enum.Parse<Shared.Sim.Spell>(w[6]));
        if (does == "ride")
            person.Ride(new Ridden(new ObjectForm(ObjectKind.Horse)));
        person.Sits = does == "sit";
        // "vault+0.9" pulls themselves up over a ledge that is 0.9 m above their feet by now.
        if (does.StartsWith("vault"))
        {
            person.Below = does.Split('+')[1].ToFloat();
            does = "vault";
            person.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.9f, 0.5f, 0.6f) }, Position = new Vector3(0, person.Below.Value - 0.25f, -Locomotion.CapsuleRadius - 0.3f) });
        }
        person.Does = does switch { "dance" => Shared.Sim.Stance.Dances, "work" => Shared.Sim.Stance.Works, "kneel" => Shared.Sim.Stance.Kneels, "stone" => Shared.Sim.Stance.Stone, _ => Shared.Sim.Stance.Free };
        bool struck = false;
        _acts.Add((age, delta) =>
        {
            var flags = does switch
            {
                "wind" or "aim" => MoveFlags.Winding, "guard" => MoveFlags.Guarding, "swim" => MoveFlags.Swimming, "climb" or "vault" => MoveFlags.Climbing, "glide" => MoveFlags.Gliding, "sleep" => MoveFlags.Down, "stun" => MoveFlags.Staggered, "surf" or "surfdown" => MoveFlags.Surfing,
                "crouch" or "sneak" or "sneakguard" => MoveFlags.Crouching | (does == "sneakguard" ? MoveFlags.Guarding : 0), "sneakaim" => MoveFlags.Crouching | MoveFlags.Winding,
                _ => MoveFlags.None,
            } | (does is "swim" or "climb" or "vault" or "glide" or "jump" or "fall" ? 0 : MoveFlags.Grounded);
            var way = does switch { "walk" => new Vector3(0, 0, -1.7f), "sneak" => new Vector3(0, 0, -2.2f), "run" => new Vector3(0, 0, -5.5f), "swim" => new Vector3(0, 0, -2f), "climb" or "vault" => new Vector3(0, 1.4f, 0), "fall" => new Vector3(0, -12f, 0), "surf" => new Vector3(0, 0, -8f), "surfdown" => new Vector3(0, -5f, -12f), _ => default };
            person.Tread(way * age, 0f, 0, delta);
            person.Pose(0f, flags, swings: false);
            // "slash-1.5" shows a strike that far along its way.
            if (does.Split('-') is ["slash" or "backslash" or "thrust" or "overhead" or "sweep" or "lunge" or "leap" or "guard", var far] && System.Enum.TryParse<Shared.Sim.Strike>(does.Split('-')[0], true, out var strike))
                person.Halt(strike, far.ToFloat());
            if (does == "swing" && !struck && _frame > 22)
            {
                struck = true;
                person.Swing();
            }
        });
        return person;
    }
    private readonly Atmosphere _air = new();

    public ArtShow() : this("", "", 1, 0f) { }

    public override void _Ready()
    {
        AddChild(_air);
        _air.SetTime(0.3f);
        var all = ids.Split(',');
        int rows = (all.Length + across - 1) / across;
        if (Hand > 0f)
        {
            Hands(all, rows);
            return;
        }
        float cell = Close ? 0.6f : 2f, slim = Whole > 0 ? 0.56f : 1f;
        if (Whole > 0)
            AddChild(new MeshInstance3D { Mesh = new QuadMesh { Size = Vector2.One * 60f }, Position = new Vector3(0, 0, -8f), MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color("9fd0f5") } });
        for (int i = 0; i < all.Length; i++)
        {
            // Whatever comes after "~" is only written below it.
            string said = all[i][(all[i].IndexOf('~') + 1)..], id = all[i].Split('~')[0];
            string[] words = id.Split(':');
            var spot = new Node3D { Position = new Vector3((i % across - (across - 1) / 2f) * cell * slim, ((rows - 1) / 2f - i / across) * cell, Close ? i / across * 2f : 0f) };
            AddChild(spot);
            Node3D model;
            if (words[0][0] is '@' or '#')
            {
                var stand = new Node3D { RotationDegrees = new Vector3(Tilt, 180 + turn, 0), Scale = Vector3.One * 0.85f, Position = new Vector3(0, Close ? -1.42f : -0.8f, 0) };
                spot.AddChild(stand);
                var shown = words[0][0] == '@' ? Person(id[1..]) : Thing(id[1..]);
                stand.AddChild(shown);
                // Every head at the same height
                if (Close && shown is CharacterView { Like: { } like })
                    stand.Position = new Vector3(0, -1.5f * like.Guise.Tall / 1.8f, 0);
                // Hides the legs of whoever is in the row above.
                if (Close)
                    spot.AddChild(new MeshInstance3D { Mesh = new QuadMesh { Size = Vector2.One * cell }, Position = new Vector3(0, 0, -1f), MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color("9fd0f5") } });
                spot.AddChild(new Label3D { Text = said, Position = new Vector3(0, -cell * 0.47f, 1f), PixelSize = 0.00175f * cell, FontSize = 26 });
                continue;
            }
            if (words[0].StartsWith("icon-"))
            {
                var picture = Arts.Picture(words[0]);
                spot.AddChild(new Sprite3D { Texture = picture, PixelSize = 1.7f / picture.GetWidth(), TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest });
                continue;
            }
            string scene = $"res://assets/models/{words[0]}.scn";
            if (ResourceLoader.Exists(scene))
            {
                model = GD.Load<PackedScene>(scene).Instantiate<Node3D>();
                if (words.Length > 2)
                {
                    var player = new AnimationPlayer();
                    Find<Skeleton3D>(model)!.GetParent().AddChild(player);
                    var holder = new Node3D { RotationDegrees = new Vector3(Tilt, 180 + turn, 0) };
                    spot.AddChild(holder);
                    holder.AddChild(model);
                    player.AddAnimationLibrary("", GD.Load<AnimationLibrary>($"res://assets/models/{words[0]}-rig-moves.res"));
                    player.Play(words[1]);
                    player.Seek(words[2].ToFloat() * player.CurrentAnimationLength, true);
                    player.Pause();
                }
            }
            else
                model = new MeshInstance3D { Mesh = GD.Load<Mesh>($"res://assets/models/{words[0]}.res") };
            var turned = new Node3D { RotationDegrees = new Vector3(Tilt, 180 + turn, 0) };
            spot.AddChild(turned);
            if (model.GetParent() is { } old)
                old.RemoveChild(model);
            turned.AddChild(model);
            // As large as fits
            var parts = model.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>().Concat(model is MeshInstance3D self ? [self] : []).ToList();
            var box = parts.Select(p => Under(p, spot) * p.GetAabb()).Aggregate((a, b) => a.Merge(b));
            float scale = cell * 0.85f / Mathf.Max(box.Size.X, box.Size.Y);
            turned.Scale = Vector3.One * scale;
            turned.Position = -(box.Position + box.Size / 2f) * scale;
            spot.AddChild(new Label3D { Text = $"{all[i]} {box.Size.X:0.00} x {box.Size.Y:0.00} x {box.Size.Z:0.00}", Position = new Vector3(0, -cell * 0.47f, 1f), PixelSize = 0.004f, FontSize = 26 });
        }
        var camera = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = rows * cell, Position = new Vector3(0, 0, 20f) };
        AddChild(camera);
        camera.MakeCurrent();
        GetWindow().Size = Whole > 0 ? new Vector2I((int)(across * Whole * slim), rows * Whole) : new Vector2I(Math.Min(1900, across * 320), Math.Min(1900, across * 320) * rows / across);
    }

    /// <summary>How much of what is around their right hand is to be seen, in meters, or 0 for all of them.</summary>
    public float Hand;

    /// <summary>Everyone's right hand from close by, each in a picture of its own.</summary>
    private void Hands(string[] all, int rows)
    {
        const int wide = 300;
        GetWindow().Size = new Vector2I(across * wide, rows * wide);
        for (int i = 0; i < all.Length; i++)
        {
            var view = new SubViewport { Size = new Vector2I(wide, wide), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Msaa4X };
            var on = new SubViewportContainer { Position = new Vector2(i % across * wide, i / across * wide), Size = new Vector2(wide, wide) };
            AddChild(on);
            on.AddChild(view);
            var person = (CharacterView)Person(all[i].Split('~')[0][1..]);
            var eye = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = Hand, Near = 0.01f, Far = 4f };
            view.AddChild(person);
            view.AddChild(eye);
            view.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-40, 180 - turn - 40, 0), LightEnergy = 1.1f });
            view.AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color("9fd0f5"), AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.White, AmbientLightEnergy = 0.55f } });
            on.AddChild(new Label { Text = all[i][(all[i].IndexOf('~') + 1)..], Position = new Vector2(6, 4) });
            var way = new Basis(Vector3.Up, Mathf.DegToRad(180f - turn)) * new Basis(Vector3.Right, Mathf.DegToRad(-Tilt));
            _acts.Add((_, _) => eye.GlobalTransform = new Transform3D(way, person.HandleAt + way * new Vector3(0f, 0f, 0.8f)));
        }
    }

    private static Transform3D Under(Node3D node, Node3D top) => node == top ? Transform3D.Identity : Under((Node3D)node.GetParent(), top) * node.Transform;

    private static T? Find<T>(Node node) where T : Node => node as T ?? node.GetChildren().Select(Find<T>).FirstOrDefault(n => n != null);

    public override void _Process(double delta)
    {
        _age += (float)delta;
        foreach (var act in _acts)
            act(_age, (float)delta);
        // Fruits take a while to grow, and pictures of them a little longer.
        if (Fruits.Growing > 0)
            _frame = Math.Min(_frame, 20);
        if (++_frame < 45)
            return;
        Directory.CreateDirectory(folder);
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(folder, "show.png"));
        GetTree().Quit();
    }
}
