using System.IO;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// Visits fixed viewpoints without a server, saves a picture at each and measures the frame rate.
/// Run with: -- --photos some/folder [--map testland] [--time 0.6] [--weather storm] [--stops 1,4] [--lines 1440]
/// </summary>
public partial class PhotoTour(string folder, LandMap picked, float time, SkyKind sky = SkyKind.Clear, string only = "", float lines = Retro.Classic, uint pick = 1) : Node3D
{
    /// <summary>What the pictured islands have to be like, such as "Frosty,Beacon". Any, if empty.</summary>
    public static string Like { get; set; } = "";
    /// <summary>What the people of islands should be like: how large, and Packed for very many. None shows nobody.</summary>
    public static string People { get; set; } = "";
    private readonly System.Collections.Generic.List<CharacterView> _people = [];
    private double _took;
    /// <summary>The sky of each island that has one of its own.</summary>
    private readonly System.Collections.Generic.Dictionary<string, SkyKind> _skies = [];
    private readonly Downfall _downfall = new();

    private const int MeasureFrames = 120;
    /// <summary>For how many frames everything gets ready. Islands on their own have no land that must be loaded first.</summary>
    private int SettleFrames => _stop < _stops.Length && _stops[_stop].Name[0] is 't' or 'w' or 's' ? 60 : 240;

    private readonly Camera3D _camera = new() { Fov = 65, Far = 5000 };
    private (string Name, Vector3 At, Vector3 Toward)[] _stops = [];
    private int _stop, _frame;
    private double _gpuMs, _cpuMs, _slowest;

    public PhotoTour() : this("", null!, 0f) { }

    private static readonly float[] Radii = [45f, 95f, 120f, 190f];

    private readonly Atmosphere _atmosphere = new();
    /// <summary>Runs in circles, to show how grass is trodden down.</summary>
    private CharacterView? _runner;
    private Vector3 _around, _lake;
    private float _fell;
    private readonly System.Collections.Generic.List<CharacterView> _crew = [];
    private int _manned = -1;

    /// <summary>A boat with everyone in it, on its way across the lake.</summary>
    private void Boat(string name, float delta)
    {
        var kind = name[1] switch { 'g' => Shared.Sim.BoatKind.Canoe, 'h' => Shared.Sim.BoatKind.Raft, _ => Shared.Sim.BoatKind.Longboat };
        var form = Shared.Sim.ObjectForm.BoatOf(kind);
        if (_manned != _stop)
        {
            _crew.ForEach(c => c.QueueFree());
            _crew.Clear();
            for (int i = 0; i <= form.Hull.Seats.Length; i++)
            {
                var one = new CharacterView(i % 2 == 0 ? "man" : "woman", "");
                AddChild(one);
                one.Ride(new Shared.Sim.Ridden(form, Driver: i == 0 ? 0u : 1u, Cargo: kind == Shared.Sim.BoatKind.Raft ? (byte)2 : (byte)1, Seat: (byte)System.Math.Max(0, i - 1)));
                _crew.Add(one);
            }
            _manned = _stop;
        }
        _ran += delta * 0.25f;
        var at = _lake + new Vector3(Mathf.Cos(_ran) * 9f, -form.Hull.Draft, Mathf.Sin(_ran) * 9f);
        float facing = -_ran - Mathf.Pi;
        for (int i = 0; i < _crew.Count; i++)
        {
            _crew[i].Position = at + (i == 0 ? Vector3.Zero : form.Hull.SeatAt(i - 1, facing).ToGodot());
            _crew[i].Tread(_crew[i].Position, facing, 0, delta);
            _crew[i].Pose(facing, Shared.Sim.MoveFlags.Grounded, swings: false);
        }
        var from = name[1] == 'i' ? new Vector3(0.8f, 3.4f, 5.4f) : kind == Shared.Sim.BoatKind.Longboat ? new Vector3(2.4f, 2.3f, -2.6f) : new Vector3(1.9f, 1.7f, -2.4f);
        _camera.LookAtFromPosition(at + from.Rotated(Vector3.Up, facing), at + Vector3.Up * 0.7f);
    }
    private float _ran;
    private Vector3 _burning, _stones, _logs;
    private readonly Vector3[] _campfires = new Vector3[2];
    /// <summary>What tools were used on.</summary>
    private readonly System.Collections.Generic.Dictionary<PropId, Scar[]> _worked = [];

    /// <summary>A tree and two boulders someone has been at, each seen from the side they stood on.</summary>
    private System.Collections.Generic.IEnumerable<(string, Vector3, Vector3)> Worked(TerrainMap map, Vector3 near)
    {
        var (tx, tz) = TerrainMap.TileOf((int)near.X, (int)near.Z);
        var all = (from x in Enumerable.Range(tx - 12, 25) from z in Enumerable.Range(tz - 12, 25) from p in map.Flora.InTile((x, z))
                   orderby p.Position.ToGodot().DistanceTo(near) select (Id: new PropId((short)x, (short)z, p.Index), Prop: p)).ToList();
        var trees = all.Where(a => a.Prop.IsTree).ToList();
        var rocks = all.Where(a => a.Prop.Kind == PropKind.Rock && a.Prop.Scale > 0.8f).ToList();
        foreach (var (name, (id, prop), count) in new[] { ("1j-tree", trees[0], 1), ("1k-tree", trees[1], 9), ("1l-boulder", rocks[0], 4), ("1m-boulder", rocks[1], 11) })
        {
            var random = new System.Random(5);
            float Some(float most) => (random.NextSingle() * 2f - 1f) * most;
            _worked[id] = [.. Enumerable.Range(0, count).Select(_ => prop.IsTree ? Scar.At(0.4f + Some(0.12f), 1.1f + Some(0.08f), 2) : Scar.At(0.4f + Some(0.7f), prop.Scale * (0.45f + Some(0.35f)), 2))];
            float side = 0.4f + prop.Yaw + 0.5f;
            var at = prop.Position.ToGodot() + Vector3.Up * (prop.IsTree ? 1.1f : prop.Scale * 0.5f);
            yield return (name, at + new Vector3(Mathf.Sin(side), 0.35f, Mathf.Cos(side)) * (prop.IsTree ? 1.5f : prop.Scale * 2.6f), at);
        }
    }

    /// <summary>Boulders of each kind beside each other, from whole to nearly gone.</summary>
    private void Boulders(TerrainMap map, Vector3 at)
    {
        int[] counts = [0, 1, 2, 4, 7, 11, 16];
        for (int kind = 0; kind < 3; kind++)
            for (int i = 0; i < counts.Length; i++)
            {
                var random = new System.Random(kind * 7 + 3);
                float Some(float most) => (random.NextSingle() * 2f - 1f) * most;
                var place = at + new Vector3((i - 3) * 3.4f, 0f, kind * -3.6f);
                var prop = new Prop(PropKind.Rock, new System.Numerics.Vector3(place.X, map.HeightAt(place.X, place.Z), place.Z), 1.3f, 0.395f + kind * 0.01f, 1);
                // Someone who hits it from the front, as the server works it out
                float high = prop.Radius * 0.5f;
                Scar[] scars = [.. Enumerable.Range(0, counts[i]).Select(_ => Scar.At(-prop.Yaw + Some(0.5f), high + Some(prop.Radius * 0.35f), 2))];
                var whole = PropField.WholeOf(map.Land, prop);
                var mesh = new Cuts((_, _) => scars).Of(new PropId(0, 0, 1), prop, whole) ?? whole;
                GD.Print($"[photos] boulder {kind} after {counts[i]}: {mesh.GetAabb()}");
                AddChild(new MeshInstance3D { Mesh = mesh, Transform = PropField.PlaceOf(prop) });
            }
    }

    /// <summary>Logs and felled trees beside each other, from whole to nearly cut up.</summary>
    private void Logs(TerrainMap map, Vector3 at)
    {
        int[] counts = [0, 1, 3, 6];
        for (int kind = 0; kind < 3; kind++)
            for (int i = 0; i < counts.Length; i++)
            {
                var random = new System.Random(4);
                float Some(float most) => (random.NextSingle() * 2f - 1f) * most;
                Scar[] scars = [.. Enumerable.Range(0, counts[i]).Select(_ => Scar.At(0.2f + Some(0.3f), Some(0.15f) + (kind == 0 ? 0f : 3f), 2))];
                var stretch = kind == 0 ? new Vector3(Shared.Sim.LogShape.Radius * 2f, Shared.Sim.LogShape.Length, Shared.Sim.LogShape.Radius * 2f) : Vector3.One;
                var whole = kind == 0 ? Art.Arts.Mesh("log") : Props.Detailed(kind == 1 ? PropKind.Pine : PropKind.Broadleaf, 1);
                var mesh = new Cuts((_, _) => scars).Of(1u, whole, stretch) ?? whole;
                var place = at + new Vector3((i - 1.5f) * 3f, 0f, kind * -9f);
                place.Y = map.HeightAt(place.X, place.Z) + 0.35f;
                AddChild(new MeshInstance3D { Mesh = mesh, Transform = new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2f) * Basis.FromScale(stretch), place - (kind == 0 ? Vector3.Zero : new Vector3(0f, 0f, 3f))) });
            }
    }

    private readonly Shared.Sim.Wildfire _burns = new();
    private FireField? _fires;
    private const uint FireTick = 100_000;

    /// <summary>Grass that burns: a front that the wind drives on, with black ground behind it.</summary>
    private void Burn(TerrainMap map, Vector3 at)
    {
        var random = new System.Random(3);
        var (cx, cz) = Shared.Sim.Wildfire.SquareAt(at.X, at.Z);
        var wind = Shared.World.SkyState.WindWay;
        for (int z = -9; z <= 9; z++)
            for (int x = -9; x <= 9; x++)
            {
                // Seconds since it caught fire
                float along = x * wind.X + z * wind.Y, across = x * -wind.Y + z * wind.X, since = 10f - along * 2.2f - Mathf.Abs(across) * 1.5f + random.NextSingle() * 4f;
                if (since <= 0f || since > 45f || Mathf.Abs(across) > 8f)
                    continue;
                var middle = Shared.Sim.Wildfire.MiddleOf((cx + x, cz + z));
                uint from = FireTick - (uint)(since * 30f);
                _burns.Set((cx + x, cz + z), new Shared.Sim.Blaze(from, from + Shared.Sim.Wildfire.BurnTicks + (uint)random.Next(90), map.HeightAt(middle.X, middle.Y)));
            }
        AddChild(_fires = new FireField(_burns));
        for (int i = 0; i < 2; i++)
        {
            var fire = new FireModel { Position = at + new Vector3(30f + i * 5f, 0f, 6f) };
            fire.Position = fire.Position with { Y = map.HeightAt(fire.Position.X, fire.Position.Z) };
            _campfires[i] = fire.Position;
            AddChild(fire);
            fire.Burn(600f);
            if (i == 1)
                fire.Cook(new Shared.Items.PotView(_data.Find("pan")!.Index, 0, Shared.Items.Smell.Plain, [], default), _data, null);
        }
    }

    private Shared.Items.GameData _data = null!;

    public override void _Ready()
    {
        KitModels.Prepare();
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        AddChild(new Retro { Lines = lines });
        RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
        var map = new TerrainMap(picked);
        static string Read(string name) => Godot.FileAccess.GetFileAsString("res://data/" + name);
        _data = Shared.Items.GameData.Parse(Read("items.json"), Read("rules.json"), Read("recipes.json"), Read("pieces.json"));
        map.Flora.Wild = _data.Wild;
        var land = map.Land;
        AddChild(_downfall);
        AddChild(_atmosphere);
        AddChild(new GroundView(map));
        AddChild(new LandScenery(map, cuts: new Cuts((prop, _) => prop is { } id && _worked.TryGetValue(id, out var scars) ? scars : [])));
        AddChild(_camera);

        Vector3 Ground(float degrees, float inward)
        {
            float a = Mathf.DegToRad(degrees), c = Mathf.Cos(a), s = Mathf.Sin(a), r = land.EdgeRadius(c, s) - inward;
            return new Vector3(c * r, land.SurfaceAt(c * r, s * r), s * r);
        }
        var stand = Ground(20, 9);
        var hero = new CharacterView("man", "") { Position = stand, RotationDegrees = new Vector3(0, -110, 0) };
        AddChild(hero);
        Vector3 Place(string name, float x, float y, float z)
        {
            var p = land.Starts.Concat(land.Places).First(m => m.Name == name);
            return new Vector3(p.X + x, land.SurfaceAt(p.X + x, p.Z + z) + y, p.Z + z);
        }
        // On the surface, a good way from the shore
        Vector3 Lake(float x, float y, float z)
        {
            var p = Place("Lake 1", 0, 0, 0) + new Vector3(12f + x, 0f, 8f + z);
            return p with { Y = picked.WaterAt(p.X, p.Z, out _) + y };
        }
        Vector3 lotus = default, lava = default;
        _lake = land.Radius > 2000f ? Lake(0f, 0f, 0f) : default;
        if (land.Radius > 2000f)
        {
            var (bog, hot) = (Place("Swamp 1", 0, 0, 0), Place("Volcanic 1", 700, 0, 0));
            var (bx, bz) = TerrainMap.TileOf((int)bog.X, (int)bog.Z);
            lotus = (from x in Enumerable.Range(bx - 25, 51) from z in Enumerable.Range(bz - 25, 51) from p in map.Flora.PlantsIn((x, z))
                     where p.Kind == PropKind.Lotus let at = p.Position.ToGodot() orderby at.DistanceTo(bog) select at).FirstOrDefault(bog);
            // Someone at the edge of the lava, with ash all around on this side
            lava = (from i in Enumerable.Range(0, 10000) let x = hot.X + i % 100 * 2f - 100f let z = hot.Z + i / 100 * 2f - 100f
                    where Glows.Hot(map, x + 4f, z) && Glows.Hot(map, x + 9f, z) && Enumerable.Range(0, 6).All(k => !Glows.Hot(map, x - k * 2f, z))
                    select new Vector3(x, map.HeightAt(x, z), z)).FirstOrDefault(hot);
            _around = Place("Meadow", -25, 0, 25);
            _burning = Place("Meadow", 60, 0, -60);
            Burn(map, _burning);
            Boulders(map, _stones = Place("Meadow", -60, 0, 60));
            Logs(map, _logs = Place("Meadow", -60, 0, 90));
            AddChild(_runner = new CharacterView("man", ""));
            AddChild(new CharacterView("woman", "") { Position = lava + new Vector3(1f, 0, 0), RotationDegrees = new Vector3(0, 60, 0) });
        }
        _stops = land.Radius < 2000f ?
        [
            ("1-meadow-edge", Ground(20, 14.5f) + new Vector3(0, 2.4f, 0), Ground(20, -60) + new Vector3(0, 4, 0)),
            ("2-forest", Place("Forest", 40, 2, 0), Place("Forest", 0, 2, 0)),
            ("3-highlands", Place("Highlands", 0, 25, 60), Place("Highlands", 60, 0, -60)),
            ("4-mountains", Place("Mountains", 60, 30, 60), Place("Mountains", -60, 30, -60)),
            ("5-canyon", Place("Canyon", 0, 35, 80), Place("Canyon", 60, -10, -60)),
            ("6-river-mouth", Ground(33.2f, -90) + new Vector3(0, 20, 0), Ground(33.2f, 0) + new Vector3(0, -20, 0)),
            ("7-lake", Place("Lake 1", 60, 12, 30), Place("Lake 1", 0, 0, 0)),
            ("8-from-above", new Vector3(700, 600, 1300), new Vector3(0, 0, 0)),
        ] :
            [
                ("1-start", Place("Meadow", 6, 3, 6), Place("Meadow", -60, 4, -50)),
                ("1a-runner", _around + new Vector3(0, 3.4f, 5.6f), _around + new Vector3(0, 0f, 1.5f)),
                ("1d-swimmer", Lake(5.5f, 3f, 5f), Lake(0f, 0f, 0f)),
                ("1e-splash", Lake(5.5f, 2.6f, 5f), Lake(0f, 0f, 0f)),
                .. new[] { "1f-longboat", "1g-canoe", "1h-raft", "1i-longboat-behind" }.Select(n => (n, Lake(5f, 3f, 5f), Lake(0f, 0f, 0f))),
                ("1n-campfire", _campfires[0] + new Vector3(1.6f, 1.2f, 2.4f), _campfires[0] + new Vector3(0f, 0.6f, 0f)),
                ("1o-pan", _campfires[1] + new Vector3(1.4f, 1.3f, 1.9f), _campfires[1] + new Vector3(0f, 0.45f, 0f)),
                ("1p-grass-fire", _burning + new Vector3(13f, 2f, 9f), _burning + new Vector3(0f, 0.3f, 0f)),
                ("1q-grass-fire-above", _burning + new Vector3(-4f, 14f, 24f), _burning),
                ("1r-burnt", _burning + new Vector3(8f, 2.4f, 9f), _burning + new Vector3(-4f, 0f, -2f)),
                ("1s-boulders", _stones + new Vector3(0f, 5.5f, 12f), _stones + new Vector3(0f, 0.3f, -2.5f)),
                ("1t-boulders-close", _stones + new Vector3(-1f, 2f, 4.5f), _stones + new Vector3(-1f, 0.5f, 0f)),
                ("1u-logs", _logs + new Vector3(0f, 3.2f, 5.5f), _logs + new Vector3(0f, 0.3f, -1.5f)),
                ("1v-logs-close", _logs + new Vector3(3f, 1.8f, 2.6f), _logs + new Vector3(0f, 0.3f, 0f)),
                .. Worked(map, Place("Forest", 0, 0, 0)),
                ("1b-lake", Place("Lake 1", 40, 5, 25), Place("Lake 1", 0, -3, 0)),
                ("1c-under-trees", Place("Forest", 20, 1.7f, 30), Place("Forest", 60, 2f, 60)),
                ("2-mountains", Place("Mountains 1", -500, 60, -300), Place("Mountains 1", 0, 0, 0)),
                ("3-canyon", Place("Canyon 1", 0, 30, 80), Place("Canyon 1", 60, -10, -60)),
                ("4-swamp", Place("Swamp 1", 0, 6, 0), Place("Swamp 1", 60, 0, 40)),
                ("5-jungle", Place("Jungle 1", 0, 12, 0), Place("Jungle 1", 80, 0, 60)),
                ("6-volcano", Place("Volcanic 1", 700, 30, 0), Place("Volcanic 1", 0, 20, 0)),
                ("4a-lotus", lotus + new Vector3(2.4f, 1.5f, 0), lotus),
                ("6a-lava", lava + new Vector3(-2.5f, 1.9f, 3.5f), lava + new Vector3(1.5f, 1f, 0)),
                ("7-river-mouth", Place("River mouth 2", 60, 30, 130), Place("River mouth 2", 0, 0, 0)),
                ("7a-forest", Place("Forest", 40, 3, 0), Place("Forest", 0, 3, 10)),
                ("7b-highlands", Place("Highlands", 0, 8, 40), Place("Highlands", 60, 0, -60)),
                ("7c-gorge", Place("Canyon 1", 300, 40, 200), Place("Canyon 1", 180, -20, 60)),
                // Close to the ground and far from the middle, where numbers are less exact
                ("7d-far-out", Ground(95, 160) + new Vector3(0, 2, 0), Ground(97, 130)),
                ("7e-cliff", Ground(20, -7) + new Vector3(0, -5, 0), Ground(21, 1) + new Vector3(0, -7, 0)),
                ("8-from-above", new Vector3(0, 700, 1500), new Vector3(0, 0, 0)),
                ("9-over-the-edge", Ground(20, 300) + new Vector3(0, 90, 0), Ground(35, 0)),
                ("a-islands-from-the-cliff", Ground(60, 6) + new Vector3(0, 3, 0), Isle(0) + new Vector3(0, 10, 0)),
                .. Enumerable.Range(0, 4).Select(i => ("d-vault-" + i, Vault(i, 9f, 5f), Vault(i, 0f, 1f))),
                ("b-far-island", Isle(3) + new Vector3(330, 130, 60), Isle(3)),
                ("c-on-a-far-island", Isle(3) + On(3, 90, 0) + new Vector3(0, 3, 0), Isle(3) + On(3, 0, 0) + new Vector3(0, 4, 0)),
            ];
        // A small, a large, and two far ones, off the cliffs at 60 degrees
        for (int i = 0; i < 4; i++)
        {
            ulong start = Time.GetTicksMsec();
            var isle = new IslandView((uint)(i + 11), Radii[i], 40f) { Position = Isle(i) };
            AddChild(isle);
            isle.Pass(new Vector3(-2f, 0f, 2f), 1000.0, falls: false);
            GD.Print($"[photos] an island of {Radii[i]} m took {Time.GetTicksMsec() - start} ms");
        }
        Vector3 Isle(int i) => Ground(60 + (i - 1.2f) * 2f, -Radii[i] - (i < 2 ? 50 + i * 60 : 500 + (i - 2) * 500)) with { Y = i < 2 ? 5f : 40f + i * 20f };
        // In front of a door, among the stones of its puzzle
        Vector3 Vault(int i, float away, float up)
        {
            var shape = IslandShape.Of((uint)(i + 11), Radii[i]);
            var out1 = System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitZ, shape.Door.Turn);
            var vault = shape.Walls.Where(w => System.Numerics.Vector3.Distance(w.Center, shape.Door.Center) < 5f && w.Size.X + w.Size.Z > 3f).ToList();
            var middle = vault.Aggregate(System.Numerics.Vector3.Zero, (sum, w) => sum + w.Center) / System.Math.Max(1, vault.Count);
            if (System.Numerics.Vector3.Dot(out1, middle - shape.Door.Center) > 0f)
                out1 = -out1;
            return Isle(i) + (shape.Door.Center + out1 * away).ToGodot() + new Vector3(0, up, 0);
        }
        static Vector3 On(int i, float x, float z) => new(x, IslandShape.Of((uint)(i + 11), Radii[i]).GroundAt(x, z), z);
        static bool Fits(Shared.World.Towns.IslandTheme theme, uint seed) =>
            Like.Split(',', System.StringSplitOptions.RemoveEmptyEntries).All(l => l == $"{Shared.World.Towns.Town.LookOf(theme, seed)}" || l == $"{Shared.World.Towns.Town.EventOf(theme, seed)}" || l == $"{Shared.World.Towns.Town.LandmarkOf(theme, seed)}" || l == $"{Shared.World.Towns.Town.FolkOf(theme, seed)}" || l == $"{Shared.World.Towns.Arms.DefenseOf(theme, Shared.World.Towns.Town.FolkOf(theme, seed), seed)}");
        bool Strange(uint seed, float radius, string l) => IslandShape.Of(seed, radius).Wonders is var its && (l == $"{its.Sky}" || l == $"{its.Stream}" && l != "None" || l == "Burns" && its.Burns || l == "Light" && its.Light);
        // One island of each theme, far out at sea, from the air, from where people land and from the square
        var themes = System.Enum.GetValues<Shared.World.Towns.IslandTheme>();
        for (int i = 0; i < themes.Length * 2; i++)
        {
            string code = $"t{i}";
            if (!Asked(code))
                continue;
            float radius = (i < themes.Length ? 90f : 160f) + IslandShape.Themed;
            uint seed = pick;
            while (IslandShape.ThemeOf(seed, radius) != themes[i % themes.Length] || !(Like != "" && Like.Split(',').All(l => Strange(seed, radius, l)) || Fits(themes[i % themes.Length], seed)) || People != "" && !People.Split(',').All(l => l == "None" || IslandShape.Of(seed, radius).People is var folk && (l == $"{folk.Build}" || l == "Packed" && folk.Crowd > 3f)))
                seed++;
            ulong start = Time.GetTicksMsec();
            var shape = IslandShape.Of(seed, radius);
            _ = shape.Rooted.Count + shape.Walls.Count;
            if (shape.Town is { } town)
                TownView.PlanOf(town);
            ulong drawn = Time.GetTicksMsec();
            var at = new Vector3(i * 500f - 3000f, 60f, -land.Radius - 1500f);
            AddChild(new IslandView(seed, radius, 40f) { Position = at });
            GD.Print($"[photos] {code}: {shape.Name}, {shape.About} {shape.Biome}, {shape.Walls.Count} walls, {shape.Town?.Parts.Count} parts, took {drawn - start} ms on the side and {Time.GetTicksMsec() - drawn} ms to draw");
            if (!People.Contains("None"))
                Populate(shape, at);
            Vector3 heart = at + shape.Heart.ToGodot(), wind = at + shape.Site(SiteKind.Wind).At.ToGodot();
            Vector3 inward = ((heart - wind) with { Y = 0f }).Normalized(), aside = inward.Cross(Vector3.Up);
            float room = shape.Town != null ? shape.Sites[0].Radius : radius * 0.6f;
            // The middle of a hilly island lies deeper than its ground.
            Vector3 eyes = heart + aside * 5.5f - inward * 3f;
            eyes.Y = at.Y + shape.GroundAt(eyes.X - at.X, eyes.Z - at.Z) + 1.9f;
            if (shape.Town?.Guns is { Count: > 0 } guns)
            {
                // One from close by, turned a little, and what it looks out on
                var gun = guns.FirstOrDefault(g => g.Bolts, guns[0]);
                Vector3 stands = at + gun.Middle.ToGodot(), way = Shared.World.Towns.GunSpot.Way(gun.Yaw, 0f).ToGodot();
                _stops = [.. _stops, ($"{code}-gun", stands - way * 4.2f + way.Cross(Vector3.Up) * 3f + Vector3.Up * 1.6f, stands + way), ($"{code}-front", stands + way * 16f + way.Cross(Vector3.Up) * 5f + Vector3.Up, stands)];
            }
            _stops = [.. _stops, ($"{code}-side", at - inward * radius * 1.75f + aside * radius * 0.9f + Vector3.Up * radius * 0.42f, at + Vector3.Down * radius * 0.16f), ($"{code}-air", heart - inward * room * 1.25f + aside * room * 0.5f + Vector3.Up * room * 0.75f, heart), ($"{code}-landing", wind + Vector3.Up * 2.2f, heart + Vector3.Up * 4f),
                ($"{code}-square", Foot(heart + aside * 5.5f - inward * 3f, 1.9f), Foot(heart + inward * 14f - aside * 4f, 2.6f))];
            // On the ground there, or above whatever stands on it
            Vector3 Foot(Vector3 p, float up) => p with { Y = at.Y + (shape.GroundAt(p.X - at.X, p.Z - at.Z) is var y && float.IsFinite(y) ? y : shape.Heart.Y) + up };
            // Gardens and small scenes: the first two and the last two, from where nothing is in the way
            var meadows = shape.Town?.Meadows ?? [];
            foreach (int k in new[] { 0, 1, meadows.Count - 2, meadows.Count - 1 }.Where(k => k >= 0 && k < meadows.Count).Distinct())
            {
                var plot = meadows[k];
                var middle = Foot(at + new Vector3(plot.At.X, 0f, plot.At.Y), 0.7f);
                float away = plot.Half.Length() + 3.2f;
                var from = Enumerable.Range(0, 16).Select(i => Foot(middle + new Vector3(Mathf.Sin(i * Mathf.Tau / 16f), 0f, Mathf.Cos(i * Mathf.Tau / 16f)) * away, 2.3f))
                    .MaxBy(p => Enumerable.Range(0, 12).Count(i => p.Lerp(middle, i / 12f) is var on && !shape.CoversAt(new(on.X - at.X, on.Z - at.Z), on.Y - at.Y - 1f, 0.3f)));
                _stops = [.. _stops, ($"{code}-meadow{k}", from, middle)];
            }
            // Inside of the largest room, from one corner to the other
            if (shape.Town is { Levels.Count: > 0 } lived)
                foreach (var (hall, k) in lived.Levels.Where(l => l.Reach < 5f).Select((l, k) => (l, k)).Where(l => l.k % 5 == 0).Take(4))
                {
                    // Below that floor, from a corner of the room across it
                    var corner = Enumerable.Range(0, 4).Select(c => new System.Numerics.Vector2(hall.At.X, hall.At.Z) + new System.Numerics.Vector2(c % 2 * 2 - 1, c / 2 * 2 - 1) * (hall.Reach * 0.62f)).FirstOrDefault(c => !shape.CoversAt(c, hall.At.Y - 3f, 0.4f), new(hall.At.X, hall.At.Z));
                    var eye = at + new Vector3(corner.X, hall.At.Y - 0.75f, corner.Y);
                    var over = at + hall.At.ToGodot() + Vector3.Down * 2.2f;
                    _stops = [.. _stops, ($"{code}-inside{k}", eye, over + (over - eye) with { Y = 0f } * 0.5f + new Vector3(0.01f, 0f, 0f))];
                }
        }
        // Wild islands, each unlike the last: from the air, and from the ground
        uint wild = pick;
        for (int i = 0; i < 40 && Enumerable.Range(i, 40).Any(k => Asked($"w{k}")); i++, wild++)
        {
            float radius = (i % 5 == 4 ? 160f : 90f) + IslandShape.Themed;
            string[] Marvels = ["Rain", "Storm", "Fog", "Blizzard", "Sandstorm", "Eruption", "Water", "Lava", "Burns", "Light"];
            bool Wanted() => IslandShape.ThemeOf(wild, radius) == Shared.World.Towns.IslandTheme.Wild && (Like == "" || new Nature(wild) is var its && Like.Split(',').All(l => Enum.TryParse<Landform>(l, out var form) ? IslandShape.Of(wild, radius).Landform == form : Marvels.Contains(l) ? Strange(wild, radius, l) : l == $"{its.Full}" || l == $"{its.Spread}" || l == $"{its.Ground}" || l == $"{its.Drift}" || its.Trees.Any(t => l == $"{t.Form}")));
            while (!Wanted())
                wild++;
            if (!Asked($"w{i}"))
                continue;
            ulong start = Time.GetTicksMsec();
            var shape = IslandShape.Of(wild, radius);
            _ = shape.Rooted.Count + shape.Walls.Count;
            ulong drawn = Time.GetTicksMsec();
            var at = new Vector3(i * 500f - 3000f, 60f, -land.Radius - 2300f);
            AddChild(new IslandView(wild, radius, 40f) { Position = at });
            GD.Print($"[photos] w{i}: seed {wild}, {shape.Name}, {shape.About} {shape.Biome}, {shape.Style}, {shape.Nature!.Full}, {shape.Rooted.Count} trees and boulders, took {drawn - start} ms on the side and {Time.GetTicksMsec() - drawn} ms to draw");
            Vector3 wind = at + shape.Site(SiteKind.Wind).At.ToGodot(), heart = at + (shape.Chests.Count > 0 ? shape.Chests[0].At : shape.Heart).ToGodot();
            Vector3 inward = ((heart - wind) with { Y = 0f }).Normalized(), feet = heart - inward * 13f;
            feet.Y = at.Y + shape.GroundAt(feet.X - at.X, feet.Z - at.Z) + 2f;
            foreach (var chest in shape.Chests)
                AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = IslandShape.ChestSize.ToGodot() }, MaterialOverride = Art.Arts.Stuff("planks"), Position = at + chest.At.ToGodot() + new Vector3(0f, 0.35f, 0f), Rotation = new Vector3(0f, chest.Yaw, 0f) });
            _stops = [.. _stops, ($"w{i}-side", at - inward * radius * 1.75f + inward.Cross(Vector3.Up) * radius * 0.9f + Vector3.Up * radius * 0.42f, at + Vector3.Down * radius * 0.16f), ($"w{i}-air", at - inward * radius * 0.95f + Vector3.Up * radius * 0.6f, at), ($"w{i}-ground", feet, heart + Vector3.Up * 2.5f)];
            if (shape.Landform == Landform.Shaft)
            {
                float wide = shape.PitWide, deep = shape.PitDeep;
                Vector3 By(float turn, float part, float over) => new Vector3(MathF.Sin(turn), 0f, MathF.Cos(turn)) * wide * part is var p ? p with { Y = shape.GroundAt(p.X, p.Z) + over } : default;
                _stops = [.. _stops, ($"w{i}-brink", at + By(1.35f, 1.02f, 6f), at + Vector3.Down * deep * 0.6f), ($"w{i}-over", at + new Vector3(wide * 0.9f, wide * 1.7f, wide * 0.9f), at + Vector3.Down * deep * 0.4f), ($"w{i}-end", at + By(2f, 0.2f, 1.9f), at + new Vector3(-wide * 0.6f, -deep * 0.35f, wide * 0.3f)), ($"w{i}-half", at + By(4f, 0.6f, 2f), at + By(5.4f, 0.55f, 0f))];
            }
            if (shape.Landform == Landform.Spores && shape.Relic is { Chests.Count: > 0, Airs: var airs } tall)
            {
                Vector3 top = tall.Chests[0].At.ToGodot(), beside = top with { Y = 0f } + new Vector3(15f, 0f, 9f);
                beside.Y = shape.GroundAt(beside.X, beside.Z) is var y && float.IsFinite(y) ? y + 2f : top.Y;
                _stops = [.. _stops, ($"w{i}-stair", at + beside, at + top * new Vector3(1f, 0f, 1f) + Vector3.Up * (top.Y * 0.6f + beside.Y * 0.4f)), ($"w{i}-cap", at + top + new Vector3(3.4f, 2.6f, 2.4f), at + new Vector3(0f, shape.GroundAt(0f, 0f) + 5f, 0f))];
                if (airs.Count > 0 && airs[0] is var air && air.At.ToGodot() + new Vector3(air.Radius * 1.3f, 0f, 2f) is var by && float.IsFinite(shape.GroundAt(by.X, by.Z)))
                    _stops = [.. _stops, ($"w{i}-foul", at + by with { Y = shape.GroundAt(by.X, by.Z) + 2f }, at + air.At.ToGodot() + Vector3.Up * 4f)];
            }
            if (shape.Landform != Landform.Spores && shape.Relic is { Crags: { Count: > 0 } crags })
            {
                // What it is known for: from beside it, and from where people would come to it
                Vector3 low = crags.SelectMany(c => c.Points).Aggregate(new Vector3(1e9f, 1e9f, 1e9f), (m, p) => m.Min(p.ToGodot())), high = crags.SelectMany(c => c.Points).Aggregate(-Vector3.One * 1e9f, (m, p) => m.Max(p.ToGodot()));
                Vector3 mid = (low + high) / 2f;
                // From where no land is in the way
                float Hidden(Vector3 way) => Enumerable.Range(1, 9).Max(k => mid + way * 24f * (k / 9f) is var p && shape.GroundAt(p.X, p.Z) is var y && float.IsFinite(y) ? y - (k == 9 ? low.Y + 3f : p.Y) : k == 9 ? 9f : -9f);
                var open = Enumerable.Range(0, 24).Select(k => new Vector3(MathF.Sin(k * MathF.Tau / 24f), 0f, MathF.Cos(k * MathF.Tau / 24f))).MinBy(Hidden);
                Vector3 eye = shape.Landform == Landform.Cave ? shape.Relic.Plots[^1] is var plot ? new Vector3(plot.At.X, 0f, plot.At.Y) + new Vector3(MathF.Sin(plot.Yaw), 0f, MathF.Cos(plot.Yaw)) * 17f + new Vector3(3f, 0f, 0f) : default : mid + open * 24f;
                eye.Y = shape.GroundAt(eye.X, eye.Z) is var under && float.IsFinite(under) ? under + 2.2f : high.Y + 3f;
                if (shape.Landform is Landform.Islets or Landform.Hanging)
                {
                    // One of the small islands and its bridge, from beside them
                    Vector3 top = crags[^1].Points[0].ToGodot(), out1 = (top with { Y = 0f }).Normalized();
                    (mid, eye) = (top - out1 * 8f, top + out1.Cross(Vector3.Up) * 19f + Vector3.Up * 5f);
                }
                _stops = [.. _stops, ($"w{i}-form", at + eye, at + mid)];
                if (shape.Landform == Landform.Hanging)
                {
                    // From the land up to all of them, and down from the last of the way up
                    Vector3 end = shape.Chests[^1].At.ToGodot(), foot = shape.Relic.Plots[0].At is var p ? new Vector3(p.X * 0.6f, 0f, p.Y * 0.6f) : default;
                    foot.Y = shape.GroundAt(foot.X, foot.Z) + 2f;
                    _stops = [.. _stops, ($"w{i}-up", at + foot, at + crags[Math.Min(3, crags.Count - 1)].Points[0].ToGodot() + Vector3.Up * 4f), ($"w{i}-down", at + end + end.Normalized() with { Y = 0f } * 3f + Vector3.Up * 2.4f, at + end * 0.35f)];
                }
                if (shape.Landform == Landform.Cave)
                    _stops = [.. _stops, ($"w{i}-in", heart + (at + eye - heart) with { Y = 0f } * 0.33f + Vector3.Up * 1.9f, heart + Vector3.Up)];
                if (shape.Landform == Landform.Islets && crags.Count > 1)
                    _stops = [.. _stops, ($"w{i}-from", at + crags[0].Points[0].ToGodot() + Vector3.Up * 2f + (crags[0].Points[0].ToGodot() with { Y = 0f }).Normalized().Rotated(Vector3.Up, 0.9f) * 3f, at + (crags[1].Points[0].ToGodot() * 0.6f) with { Y = crags[1].Points[0].Y })];
            }
            if (shape.Landform == Landform.Volcano)
                _stops = [.. _stops, ($"w{i}-top", at + new Vector3(0.7f, 0f, 0.7f) * shape.Crater * 3f + Vector3.Up * (shape.Highest + shape.Crater * 1.3f), at + Vector3.Up * (shape.Highest - 4f))];
            if (shape.Wonders.Sky is { } own)
                _skies[$"w{i}"] = own;
            if (shape.Embers is { Squares.Count: > 0 } burning)
            {
                // The square with the most fire around it
                var (square, blaze) = burning.Squares.MaxBy(s => burning.Squares.Keys.Count(o => System.Math.Abs(o.Item1 - s.Key.Item1) + System.Math.Abs(o.Item2 - s.Key.Item2) < 5));
                var core = Shared.Sim.Wildfire.MiddleOf(square);
                var fire = at + new Vector3(core.X, blaze.Ground, core.Y);
                Vector3 back = ((at - fire) with { Y = 0f }).Normalized() * 11f, seen = fire + back;
                seen.Y = at.Y + shape.GroundAt(seen.X - at.X, seen.Z - at.Z) + 2.4f;
                _stops = [.. _stops, ($"w{i}-fire", seen, fire + Vector3.Up)];
            }
            if (shape.Stream.Count > 0)
            {
                var (end, before, spring) = (shape.Stream[^1], shape.Stream[^4], shape.Stream[shape.Stream.Count / 2]);
                Vector3 lip = at + new Vector3(end.At.X, end.Level, end.At.Y), off = (lip - at - new Vector3(before.At.X, end.Level, before.At.Y)).Normalized();
                _stops = [.. _stops, ($"w{i}-fall", lip + off * 34f + off.Cross(Vector3.Up) * 22f + Vector3.Up * 6f, lip + Vector3.Down * 9f), ($"w{i}-river", at + new Vector3(spring.At.X, spring.Level + 2.4f, spring.At.Y), lip)];
            }
        }
        // Islands as they would come by in the game, one after another: s1, s2 and so on. Only their numbers are drawn for those that are left out.
        var dice = new System.Random((int)pick);
        List<IslandTraits> passed = [];
        for (int i = 1; i <= 200 && only.Split(',').Any(o => o.StartsWith('s')); i++)
        {
            float radius = System.MathF.Floor(dice.Next(4) == 0 ? dice.Next(110, 200) : dice.Next(45, 95)) + IslandShape.Themed;
            uint seed;
            do
                seed = (uint)dice.NextInt64(1, uint.MaxValue);
            while (!IslandTraits.Of(seed, radius).Differs(passed.TakeLast(12), 2));
            passed.Add(IslandTraits.Of(seed, radius));
            if (!Asked($"s{i}"))
                continue;
            var shape = IslandShape.Of(seed, radius);
            _ = shape.Rooted.Count + shape.Walls.Count;
            if (shape.Town is { } town)
                TownView.PlanOf(town);
            var at = new Vector3(i % 25 * 900f - 11000f, 60f, -land.Radius - 3500f);
            AddChild(new IslandView(seed, radius, 40f) { Position = at });
            GD.Print($"[photos] s{i}|{seed}|{radius:0}|{shape.Theme}|{shape.About}|{shape.Wonders.Sky}");
            Vector3 heart = at + shape.Heart.ToGodot(), wind = at + shape.Site(SiteKind.Wind).At.ToGodot(), inward = ((heart - wind) with { Y = 0f }).Normalized(), aside = inward.Cross(Vector3.Up);
            if (shape.Town == null)
                foreach (var chest in shape.Chests)
                    AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = IslandShape.ChestSize.ToGodot() }, MaterialOverride = Art.Arts.Stuff("planks"), Position = at + chest.At.ToGodot() + new Vector3(0f, 0.35f, 0f), Rotation = new Vector3(0f, chest.Yaw, 0f) });
            float wide = shape.Town != null ? shape.Sites[0].Radius * 1.25f : radius * 0.95f;
            Vector3 feet = heart - inward * 16f;
            feet.Y = at.Y + shape.GroundAt(feet.X - at.X, feet.Z - at.Z) + 3f;
            if (shape.Wonders.Sky != null)
                _stops = [.. _stops, ($"s{i}", heart - inward * radius * 1.5f + aside * radius * 0.5f + Vector3.Up * (shape.Highest + 6f), heart + Vector3.Up * 6f)];
            else
                _stops = [.. _stops, ($"s{i}", heart - inward * wide + aside * wide * 0.4f + Vector3.Up * wide * 0.6f, heart)];
        }
        if (only != "")
            _stops = [.. _stops.Where(s => only.Split(',').Any(o => o == s.Name || o == s.Name.Split('-')[0]))];
        Directory.CreateDirectory(folder);
    }

    /// <summary>Whether any picture of an island was asked for, all of them or a single one.</summary>
    private bool Asked(string island) => only.Split(',').Any(o => o.Split('-')[0] == island);

    /// <summary>About as the server would do it: they stand around at the square, and walk about on the spot.</summary>
    private void Populate(IslandShape shape, Vector3 at)
    {
        if (shape.Town is not { Folk: not Shared.World.Towns.IslandFolk.Nobody } town)
            return;
        var data = Shared.Items.GameData.Parse(Read("items.json"), Read("rules.json"), Read("recipes.json"), Read("pieces.json"));
        var (middle, room) = town.Squares.Count > 0 ? town.Squares[0] : (System.Numerics.Vector2.Zero, 8f);
        bool fights = town.Folk is Shared.World.Towns.IslandFolk.Warlike or Shared.World.Towns.IslandFolk.Robbers;
        var dice = new Dice(7);
        int many = fights ? shape.People.Fighters(shape.Far ? 6 : 3) : shape.People.Villagers(shape.Radius);
        for (uint id = 1; id < 400 && _people.Count < many; id++)
        {
            var kind = fights ? id == 1 ? Shared.Sim.CreatureKind.Chief : Shared.Sim.CreatureKind.Bandit : id == 1 ? Shared.Sim.CreatureKind.Trader : id == 2 ? Shared.Sim.CreatureKind.Guard : Shared.Sim.CreatureKind.Villager;
            var spot = middle + dice.InDisc(id % 2 == 0 ? room : System.MathF.Min(shape.Radius * 0.5f, 60f));
            float size = shape.People.SizeOf(kind, id), ground = shape.GroundAt(spot.X, spot.Y);
            if (float.IsNaN(ground) || shape.CoversAt(spot, ground, 0.4f, size))
                continue;
            var one = new CharacterView(shape.People.GuiseOf(kind, id), "") { Large = size };
            CreatureField.Clothe(one, shape.People, kind, id, data);
            var stand = new Node3D { Position = at + new Vector3(spot.X, ground, spot.Y), Rotation = new Vector3(0f, dice.Between(0f, Mathf.Tau), 0f), Scale = Vector3.One * size };
            stand.AddChild(one);
            AddChild(stand);
            _people.Add(one);
        }
        GD.Print($"[photos] {_people.Count} people, {shape.People.Size:0.00} large");
    }

    private static string Read(string name) => Godot.FileAccess.GetFileAsString("res://data/" + name);

    public override void _Process(double delta)
    {
        foreach (var one in _people)
        {
            one.Tread(new Vector3(0f, 0f, one.GetInstanceId() % 8 < 2 ? -1.4f * _frame * (float)delta : 0f), 0f, 0, (float)delta);
            one.Pose(0f, Shared.Sim.MoveFlags.Grounded, swings: false);
        }
        if (_stop == _stops.Length)
        {
            GetTree().Quit();
            return;
        }
        var (name, at, toward) = _stops[_stop];
        if (_frame == 0)
            Pace.Rush(3);
        _camera.LookAtFromPosition(at, toward);
        _atmosphere.Enter(picked.BiomeAt((int)at.X, (int)at.Z), 100f);
        var above = SkyState.Of(_skies.GetValueOrDefault(name.Split('-')[0], sky));
        _atmosphere.SetTime(time, above);
        _downfall.Show(_camera, above, above.Sand > 0f ? FallKind.Sand : above.Ash > 0f ? FallKind.Ash : above.Frost > 0f ? FallKind.Snow : FallKind.Rain, null, _atmosphere.Brightness, (float)delta);
        FireField.Now = () => (100000.0 + Time.GetTicksMsec() * 0.03, above.Wind);
        Ripples.Rain = above.Falling;
        if (_runner != null)
        {
            bool swims = name.StartsWith("1d"), falls = name.StartsWith("1e");
            _ran += (float)delta * (swims ? 3f : 5f) / 3f;
            var place = (swims || falls ? _lake : _around) + new Vector3(Mathf.Cos(_ran), 0, Mathf.Sin(_ran)) * 3f;
            _runner.Position = place with { Y = swims ? _lake.Y - Shared.Sim.Locomotion.FloatDepth : picked.SurfaceAt(place.X, place.Z) };
            if (falls)
            {
                // Someone jumps in, and is seen just after that.
                _fell = _frame < SettleFrames + MeasureFrames - 110 ? 6f : System.MathF.Max(-1.35f, _fell - 10f * (float)delta);
                _runner.Position = _lake + Vector3.Up * _fell;
            }
            _runner.Tread(_runner.Position, -_ran - Mathf.Pi, 0, (float)delta);
            _runner.Pose(-_ran - Mathf.Pi, swims ? Shared.Sim.MoveFlags.Swimming : falls ? Shared.Sim.MoveFlags.None : Shared.Sim.MoveFlags.Grounded | Shared.Sim.MoveFlags.Sprinting, swings: false);
        }
        _fires?.Draw(FireTick + (name.StartsWith("1r") ? 40.0 * 30 : 0.0) + _frame * 0.25, at, Shared.World.SkyState.Of(sky).Wind);
        if (name[0] == '1' && name[1] is >= 'f' and <= 'i')
            Boat(name, (float)delta);
        _slowest = System.Math.Max(_slowest, _frame > 1 ? delta : 0);
        _frame++;
        if (_frame > SettleFrames)
        {
            _took += delta;
            _gpuMs += RenderingServer.ViewportGetMeasuredRenderTimeGpu(GetViewport().GetViewportRid());
            _cpuMs += RenderingServer.ViewportGetMeasuredRenderTimeCpu(GetViewport().GetViewportRid());
        }
        if (_frame != SettleFrames + MeasureFrames)
            return;
        var image = GetViewport().GetTexture().GetImage();
        image.SavePng(Path.Combine(folder, name + ".png"));
        float scale = GetViewport().Scaling3DScale;
        if (Sward.On)
            GD.Print("[photos] tufts: " + string.Join("; ", GetTree().Root.FindChildren("*", "", true, false).OfType<Sward>().Select(s => string.Join(" ", s.Tally()))));
        if (Rays.On)
            GD.Print($"[photos] rays: {_atmosphere.RayThings} things");
        GD.Print($"[photos] {name}: gpu {_gpuMs / MeasureFrames:0.0} ms, cpu {_cpuMs / MeasureFrames:0.0} ms per frame at {image.GetWidth() * scale:0}x{image.GetHeight() * scale:0}, " +
                 $"{Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame) / 1e6:0.0}M triangles, {_took * 1000 / MeasureFrames:0.0} ms per frame in all, {Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame)} draws, " +
                 $"{System.Environment.WorkingSet / 1e6:0} MB, slowest frame {_slowest * 1000:0} ms");
        _slowest = 0;
        _stop++;
        _frame = 0;
        _gpuMs = _cpuMs = _took = 0;
    }
}
