using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.Client.People;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Selfie;

/// <summary>
/// Tools for working on selfies, in a window as they take pictures. All of them begin with -- --selfie-show folder, and leave their pictures there.
/// --map looks at the plain head from several sides, and notes where each place of a face is on it (game/data/face-points.json). Needed again whenever the head,
/// the way it is painted or the net changes.
/// --pose man/Skin=70 takes the four pictures of someone that tools/test-creator.sh uses.
/// --trip 6 makes that many people up, takes pictures of them from --sides 0,35,-35 and tries to find them again.
/// --scan head.glb --skin picture.jpg does the same with a model of a real head, and tells how well it fits from sides that weren't used.
/// --photos-of a.jpg+b.jpg,c.jpg makes a character for each person, and shows both side by side.
/// </summary>
public partial class SelfieShow(LaunchArgs args) : Node3D
{
    public SelfieShow() : this(new LaunchArgs([])) { }

    private const int Large = 720;
    private readonly Camera3D _camera = new() { Fov = 40f };
    private readonly string _folder = args.Get("selfie-show", "");
    private Eyes _eyes = null!;
    private Node3D? _model;
    private CharacterView? _person;

    public override async void _Ready()
    {
        try
        {
            GetWindow().Size = new Vector2I(Large, Large);
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            var air = new Atmosphere();
            AddChild(air);
            air.Sun = 0.5f;
            air.SetTime(0.56f);
            AddChild(_camera);
            _camera.MakeCurrent();
            _eyes = new Eyes();
            Eyes.Loud = args.Has("loud");
            Directory.CreateDirectory(_folder);
            float[] sides = [.. args.Get("sides", "0,35,-35").Split(',').Select(s => s.ToFloat())];
            if (args.Has("map"))
                await Map();
            if (args.Get("mean", "") is { Length: > 0 } mean)
                Mean(mean);
            if (args.Get("pose", "") is { Length: > 0 } pose)
                await Pose(pose);
            if (args.Get("one", "") is { Length: > 0 } ones)
                foreach (string words in ones.Split(','))
                {
                    var guise = Bare;
                    foreach (string word in words.Split('/'))
                        if (word.Split('=') is [var shape, var much])
                            guise = guise.With(Enum.Parse<Shape>(shape), much.ToFloat());
                    await Show(guise);
                    var seen = new List<Seen>();
                    foreach (float side in sides)
                        seen.Add(_eyes.Look(await Shoot(side))!);
                    FaceFit.Fit(guise, seen, false, out float right);
                    FaceFit.Fit(Bare, seen, false, out float bare);
                    var found = FaceFit.Fit(Bare, seen, true, out float off);
                    GD.Print($"[selfie] {words}: truth {right:0.0000}, plain {bare:0.0000}, found {off:0.0000}: {Words(found)}");
                }
            if (args.Get("trip", 0) is > 0 and var many)
                await Trip(many, sides);
            if (args.Get("scan", "") is { Length: > 0 } scan)
                await Scan(scan, sides);
            if (args.Get("photos-of", "") is { Length: > 0 } photos)
            {
                await People(photos);
                Sheet();
            }
        }
        catch (Exception e)
        {
            GD.PrintErr(e);
        }
        _eyes?.Dispose();
        GetTree().Quit();
    }

    private async Task Frames(int many)
    {
        for (int i = 0; i < many; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    /// <summary>A picture of whoever is there, from a side in degrees and as near as a selfie.</summary>
    private async Task<Photo> Shoot(float side, float up = 0f, float far = 0.62f)
    {
        var way = Vector3.Forward.Rotated(Vector3.Up, Mathf.DegToRad(side)) * Mathf.Cos(Mathf.DegToRad(up)) + Vector3.Up * Mathf.Sin(Mathf.DegToRad(up));
        _camera.LookAtFromPosition(way * far, Vector3.Zero);
        _person?.Pose(0f, MoveFlags.Grounded, false);
        await Frames(4);
        return Photo.Of(GetViewport().GetTexture().GetImage());
    }

    private Transform3D Head(CharacterView person)
    {
        var puppet = person.Puppet;
        var body = BaseBody.Of(person.Like!.Guise.Figure);
        int head = puppet.Bone("mixamorig_Head");
        return puppet.GlobalTransform * puppet.PoseOf(head) * puppet.RestOf(head).AffineInverse() * body.Stand;
    }

    private async Task Show(Guise guise)
    {
        _person?.QueueFree();
        _model?.QueueFree();
        _model = null;
        AddChild(_person = new CharacterView(guise, "") { Still = true });
        _person.ShowName(false);
        for (int i = 0; i < 3; i++)
        {
            _person.Pose(0f, MoveFlags.Grounded, false);
            await Frames(2);
        }
        // The middle of the face to the middle of everything, and the face straight ahead
        var head = Head(_person);
        var ahead = head.Basis.Z;
        _person.RotateY(-Mathf.Atan2(ahead.X, ahead.Z) + Mathf.Pi);
        _person.Pose(_person.Rotation.Y, MoveFlags.Grounded, false);
        await Frames(1);
        _yaw = _person.Rotation.Y;
        _person.Position -= Head(_person) * BaseBody.Of(guise.Figure).Seat(new Vector3(0f, 0.05f, 0.05f));
        await Frames(2);
    }

    private float _yaw;

    private static Guise Bare
    {
        get
        {
            var guise = Guise.Plain(Figure.Man).With(HairStyle.Crop).With(BeardStyle.None);
            for (int i = 0; i < Guise.Shapes; i++)
                guise = guise.With((Shape)i, 0f);
            for (int i = 0; i < Guise.Marks; i++)
                guise = guise.With((Mark)i, 0f);
            return guise;
        }
    }

    private async Task Map()
    {
        ulong start = Time.GetTicksMsec();
        await Show(Bare);
        var middle = await Places([(0f, 0f), (12f, 0f), (-12f, 0f), (25f, 0f), (-25f, 0f), (38f, 0f), (-38f, 0f), (0f, 14f), (0f, -14f), (20f, 10f), (-20f, 10f)], "map");
        GD.Print($"[selfie] eyes at {middle[159]} and {middle[145]}, nose {middle[1]}, chin {middle[152]}, side {middle[454]}");
        // The same with every shape a good deal more and less. Nets find real people most likely, so a face often seems to change less than it does.
        const float much = 0.7f;
        var moved = new List<Vector3[]>();
        foreach (var shape in FaceFit.All)
        {
            var both = new Vector3[2][];
            for (int k = 0; k < 2; k++)
            {
                _person!.Become(Likeness.Of(Bare.With(shape, k == 0 ? -much : much)));
                await Frames(1);
                both[k] = await Places([(0f, 0f), (22f, 0f), (-22f, 0f), (38f, 0f), (-38f, 0f), (0f, 12f)], "");
            }
            // Only the difference between both, so that nothing counts that is the same without the shape
            moved.Add([.. both[0].Zip(both[1], (less, more) => (more - less) / (2f * much))]);
            float truly = 0f, seemingly = 0f;
            for (int i = 0; i < 468; i++)
            {
                var real = (HeadShape.Move(middle[i], Bare.With(shape, much)) - HeadShape.Move(middle[i], Bare.With(shape, -much))) / (2f * much);
                (truly, seemingly) = (truly + real.LengthSquared(), seemingly + real.Dot(moved[^1][i]));
            }
            GD.Print($"[selfie] {shape}: seems to do {seemingly / truly * 100f:0} % of what it does");
        }
        FaceFit.Save(ProjectSettings.GlobalizePath("res://data/face-points.json"), middle, moved);
        GD.Print($"[selfie] all measured in {(Time.GetTicksMsec() - start) / 1000} s");
    }

    /// <summary>Where every place of the face is on the head that is there now, in the space of the plain head.</summary>
    private async Task<Vector3[]> Places((float Side, float Up)[] from, string name)
    {
        var rays = new List<(Vector3 From, Vector3 Way)[]>();
        foreach (var (side, up) in from)
        {
            var photo = await Shoot(side, up);
            if (_eyes.Look(photo, _last.GetValueOrDefault((side, up)), name != "") is not { } seen)
            {
                GD.Print($"[selfie] nobody from {side}, {up}");
                continue;
            }
            _last[(side, up)] = seen;
            var back = Head(_person!).AffineInverse();
            var body = BaseBody.Of(Figure.Man);
            float scale = GetViewport().GetVisibleRect().Size.X / photo.Wide;
            rays.Add([.. seen.Points.Select(p =>
            {
                var at = new Vector2(p.X, p.Y) * scale;
                return ((back * _camera.ProjectRayOrigin(at) - body.Seat(Vector3.Zero)) / body.Size, (back.Basis * _camera.ProjectRayNormal(at)).Normalized());
            })]);
            if (name != "")
                await Save(photo.Picture(), seen, $"{name}{side}_{up}");
        }
        var places = new Vector3[478];
        for (int i = 0; i < 478; i++)
            // Lines through a place from several cameras nearly meet in one point, which is where it is. Those that miss by much count less.
            for (int round = 0; round < 12; round++)
            {
                var (a, b) = (new Basis(Vector3.Zero, Vector3.Zero, Vector3.Zero), Vector3.Zero);
                foreach (var ray in rays)
                {
                    var (at, way) = ray[i];
                    float off = (places[i] - at).Cross(way).Length(), sure = round == 0 ? 1f : 1f / (1f + off * off / 0.0001f);
                    a = new Basis(a.X + (Vector3.Right - way * way.X) * sure, a.Y + (Vector3.Up - way * way.Y) * sure, a.Z + (Vector3.Back - way * way.Z) * sure);
                    b += (at - way * at.Dot(way)) * sure;
                }
                places[i] = a.Inverse() * b;
            }
        // The same on both sides, as the head is
        _twins ??= [.. places.Select(p => Enumerable.Range(0, 478).MinBy(j => (places[j] - new Vector3(-p.X, p.Y, p.Z)).LengthSquared()))];
        return [.. places.Select((p, i) => (p + new Vector3(-places[_twins[i]].X, places[_twins[i]].Y, places[_twins[i]].Z)) / 2f)];
    }

    /// <summary>What was seen from each side before, as that is about where the face is again.</summary>
    private readonly Dictionary<(float, float), Seen> _last = [];
    private int[]? _twins;

    private async Task Trip(int many, float[] sides)
    {
        var random = new Random(5);
        var tests = new List<(Guise Truth, List<Seen> Seen, List<Side> Sides)>();
        for (int n = 0; n < many; n++)
        {
            var truth = Guise.Any(n % 2 == 0 ? Figure.Man : Figure.Woman, random).With(HairStyle.Crop).With(BeardStyle.None).With(ScarStyle.None).With(Mark.Stubble, 0f).With(Shape.Fat, 0f);
            if (args.Has("bare"))
                foreach (var shape in Enum.GetValues<Shape>())
                    truth = shape == 0 ? FaceFit.All.Aggregate(Bare, (g, s) => g.With(s, truth[s])) : truth;
            await Show(truth);
            var seen = new List<Seen>();
            foreach (float side in sides)
                if (_eyes.Look(await Shoot(side)) is { } one)
                {
                    seen.Add(one);
                    await Save(one.Photo.Picture(), one, $"trip{n}_{side}");
                }
            var aside = new List<Side>();
            if (_eyes.LookAside(await Shoot(90f)) is { } edge)
                aside.Add(edge);
            tests.Add((truth, seen, aside));
        }
        GD.Print($"[selfie] photos of each: {string.Join(" ", tests.Select(t => $"{t.Seen.Count}+{t.Sides.Count}"))}");
        foreach (float usual in args.Get("usual", FaceFit.Usual.ToString(System.Globalization.CultureInfo.InvariantCulture)).Split(',').Select(u => u.ToFloat()))
            foreach (float deep in args.Get("deep", FaceFit.Deep.ToString(System.Globalization.CultureInfo.InvariantCulture)).Split(',').Select(u => u.ToFloat()))
            foreach (bool side in new[] { false, true })
            {
                (FaceFit.Usual, FaceFit.Deep) = (usual, deep);
                var gain = FaceFit.All.ToDictionary(s => s, _ => (Same: 0f, Own: 0f, Off: 0f));
                float all = 0f, idle = 0f, edges = 0f, plains = 0f, fits = 0f, true_ = 0f, none = 0f;
                foreach (var (truth, seen, aside) in tests)
                {
                    var found = FaceFit.Fit(Guise.Plain(truth.Figure), seen, true, out float off, side ? aside : []);
                    if (side && aside.Count > 0 && FaceFit.Missed[0] > 0.03f)
                        found = FaceFit.Fit(Guise.Plain(truth.Figure), seen, true, out off);
                    foreach (var shape in FaceFit.All)
                    {
                        var (same, own, o) = gain[shape];
                        gain[shape] = (same + found[shape] * truth[shape], own + truth[shape] * truth[shape], o + MathF.Pow(found[shape] - truth[shape], 2f));
                    }
                    FaceFit.Fit(truth, seen, false, out float right);
                    FaceFit.Fit(Bare, seen, false, out float bare);
                    (true_, none) = (true_ + right / many, none + bare / many);
                    if (side && aside.Count > 0 && args.Has("all"))
                        Edges(aside[0], truth, found, seen, $"edge{tests.FindIndex(t => t.Truth == truth)}");
                    if (args.Has("faces-each"))
                    {
                        FaceFit.Fit(found, seen, false, out _, side ? aside : []);
                        float missed = side && aside.Count > 0 ? FaceFit.Missed[0] : 0f;
                        FaceFit.Fit(truth, seen, false, out _, side ? aside : []);
                        GD.Print($"[selfie]    {Apart(found, truth):0.00} of {Apart(Bare, truth):0.00}, profile {ApartIn(Side.Line, found, truth):0.00} of {ApartIn(Side.Line, Bare, truth):0.00}, edge off by {missed:0.000}, the truth by {(side && aside.Count > 0 ? FaceFit.Missed[0] : 0f):0.000}");
                    }
                    (edges, plains) = (edges + ApartIn(Side.Line, found, truth) / many, plains + ApartIn(Side.Line, Bare, truth) / many);
                    (all, idle, fits) = (all + Apart(found, truth) / many, idle + Apart(Bare, truth) / many, fits + off / many);
                }
                GD.Print($"[selfie] usual {usual} deep {deep}{(side ? ", with a side" : "")}: {all:0.00} mm instead of {idle:0.00}, the profile by {edges:0.00} instead of {plains:0.00}, off by {fits:0.0000}, the truth by {true_:0.0000}, the plain head by {none:0.0000}");
                if (args.Has("each"))
                    foreach (var (shape, (same, own, o)) in gain)
                        GD.Print($"[selfie]   {shape,-14} found {same / own * 100f,4:0} %, off by {MathF.Sqrt(o / many):0.00} of {MathF.Sqrt(own / many):0.00}");
            }
    }

    /// <summary>How far the skin of two faces is from one another in millimeters, when both are laid on each other as well as they can be.</summary>
    private static float Apart(Guise a, Guise b) => ApartIn(BaseBody.Plain.Points.Where(p => p.Z > 0.05f && p.Y > -0.28f).ToArray(), a, b);

    private static float ApartIn(Vector3[] plain, Guise a, Guise b)
    {
        Vector3[] x = [.. plain.Select(p => HeadShape.Move(p, a))], y = [.. plain.Select(p => HeadShape.Move(p, b))];
        Vector3 mx = x.Aggregate((u, v) => u + v) / x.Length, my = y.Aggregate((u, v) => u + v) / y.Length;
        // A photo doesn't tell how large someone is.
        float size = x.Zip(y, (u, v) => (u - mx).Dot(v - my)).Sum() / x.Sum(u => (u - mx).LengthSquared());
        return x.Zip(y, (u, v) => ((u - mx) * size + my - v).Length()).Average() * 325f;
    }

    private async Task Scan(string file, float[] sides)
    {
        await Show(Bare);
        _person!.QueueFree();
        _person = null;
        var gltf = new GltfDocument();
        var state = new GltfState();
        gltf.AppendFromFile(file, state);
        AddChild(_model = (Node3D)gltf.GenerateScene(state));
        var mesh = _model.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>().First();
        var skin = Image.LoadFromFile(args.Get("skin", ""));
        skin.FlipY();
        mesh.MaterialOverride = new StandardMaterial3D { AlbedoTexture = ImageTexture.CreateFromImage(skin), Roughness = 0.8f };
        var box = mesh.GlobalTransform * mesh.GetAabb();
        GD.Print($"[selfie] the scan is {box.Size} at {box.Position}");
        float scale = 0.42f / box.Size.Y;
        _model.Scale = Vector3.One * scale;
        _model.RotationDegrees = new Vector3(0f, 180f, 0f);
        _model.Position = new Vector3(0f, -(box.GetCenter().Y + box.Size.Y * 0.07f) * scale, 0f);
        var seen = new Dictionary<float, Seen>();
        foreach (float side in sides.Concat([0f, 20f, -20f, 45f, -45f, 60f, 75f, 90f]).Distinct())
        {
            var photo = await Shoot(side);
            if (_eyes.Look(photo) is { } one)
            {
                seen[side] = one;
                await Save(photo.Picture(), one, $"scan{side}");
            }
            else
                GD.Print($"[selfie] nobody from {side}");
        }
        var profile = _eyes.LookAside(await Shoot(90f));
        GD.Print($"[selfie] the side of the scan: {(profile == null ? "not found" : $"{profile.Edge.Length} lines")}, from 75: {_eyes.LookAside(await Shoot(75f)) != null}, from 60: {_eyes.LookAside(await Shoot(60f)) != null}, from 45: {_eyes.LookAside(await Shoot(45f)) != null}, from 0: {_eyes.LookAside(await Shoot(0f)) != null}");
        foreach (float[] set in new float[][] { sides, [0f], [0f, 20f, -20f], [0f, 45f, -45f], [0f, 45f, -45f, 75f], [0f, 45f, -45f, 90f], [0f, 90f] })
        {
            Seen[] used = [.. set.Where(seen.ContainsKey).Select(s => seen[s])];
            var found = FaceFit.Fit(Guise.Plain(Figure.Man), used, [], out float off);
            GD.Print($"[selfie] scan from {string.Join(",", set)}: off by {off:0.0000}, from others: " + string.Join(" ", seen.Select(s =>
            {
                FaceFit.Fit(found, [s.Value], false, out float other);
                return $"{s.Key}:{other:0.0000}";
            })) + "\n   " + Words(found));
        }
        FaceFit.Fit(Bare, [seen[0f]], false, out float none);
        GD.Print($"[selfie] the plain head: {none:0.0000}");
        Seen[] three = [.. sides.Where(seen.ContainsKey).Select(s => seen[s])];
        var photos = new List<Image>();
        foreach (float side in new[] { 0f, 45f, 90f })
            photos.Add((await Shoot(side)).Picture());
        await Beside([.. photos.Select(p => (Image)p.Duplicate())], FaceFit.Fit(Guise.Plain(Figure.Man).With(HairStyle.Bald), three, [], out _), [0f, 45f, 90f], "scan");
        await Beside([.. photos], FaceFit.Fit(Guise.Plain(Figure.Man).With(HairStyle.Bald), three, profile == null ? [] : [profile], out _), [0f, 45f, 90f], "scan-side");
    }

    private static string Words(Guise guise) => string.Join(" ", FaceFit.All.Where(s => MathF.Abs(guise[s]) > 0.04f).Select(s => $"{s}={guise[s]:0.00}"));

    /// <summary>Takes the pictures that tools/test-creator.sh uses instead of a camera: of someone of the game, as nobody else has to be in there.</summary>
    private async Task Pose(string who)
    {
        await Show(FaceShow.Read(who));
        foreach (var (side, name) in new[] { (0f, "1-front"), (24f, "2-half"), (-24f, "3-other-half"), (90f, "4-side") })
            (await Shoot(side)).Picture().SaveJpg(Path.Combine(_folder, name + ".jpg"), 0.88f);
    }

    /// <summary>Which shapes the average person has, from the average face that belongs to the net (canonical_face_model.obj).</summary>
    private void Mean(string file)
    {
        Vector3[] all = [.. File.ReadLines(file).Where(l => l.StartsWith("v ")).Select(l => l.Split(' ')).Select(w => new Vector3(w[1].ToFloat(), w[2].ToFloat(), w[3].ToFloat()))];
        var seen = new List<Seen>();
        foreach (float side in new[] { 0f, 35f, -35f })
        {
            // In centimeters, from half a meter away
            Vector3[] points = [.. all.Concat(Enumerable.Repeat(Vector3.Zero, 10)).Select(p => p.Rotated(Vector3.Up, Mathf.DegToRad(side))).Select(p => new Vector3(500f + p.X * 1500f / (55f - p.Z), 500f - p.Y * 1500f / (55f - p.Z), -p.Z * 27f))];
            seen.Add(new Seen(new Photo(1000, 1000, new byte[3000000]), points, new Patch(new Vector2(500, 500), 800f, 0f), new byte[Seen.Fine * Seen.Fine]));
        }
        var found = FaceFit.Fit(Guise.Plain(Figure.Man), seen, [], out float off);
        GD.Print($"[selfie] the average face, off by {off:0.0000}: {Words(found)}");
    }

    private async Task People(string photos)
    {
        _sheet.Clear();
        int n = 0;
        foreach (string person in photos.Split(','))
        {
            string[] files = person.Split('+');
            var seen = new List<Seen>();
            var sides = new List<Side>();
            foreach (string file in files)
            {
                ulong before = Time.GetTicksMsec();
                var photo = Photo.Load(file);
                var one = photo == null ? null : _eyes.Look(photo);
                if (photo != null && one == null && _eyes.LookAside(photo) is { } aside)
                {
                    sides.Add(aside);
                    GD.Print($"[selfie] {Path.GetFileName(file)} is from the side");
                    continue;
                }
                GD.Print($"[selfie] {Path.GetFileName(file)}: {(photo == null ? "not a photo" : one == null ? "nobody" : $"aside {one.Aside:0.00}, large {one.Large:0}")} in {Time.GetTicksMsec() - before} ms");
                if (one == null)
                    continue;
                seen.Add(one);
                await Save(photo!.Picture(), one, "seen-" + Path.GetFileNameWithoutExtension(file));
            }
            if (seen.Count == 0)
                continue;
            ulong start = Time.GetTicksMsec();
            var found = FaceLook.Of(Guise.Plain(args.Get("women", "").Split(',').Contains(n.ToString()) ? Figure.Woman : Figure.Man), seen, sides, out float off, GD.Print);
            GD.Print($"[selfie] {person.GetFile()}: off by {off:0.0000} in {Time.GetTicksMsec() - start} ms\n   {Words(found)}");
            await Beside([.. seen.Take(1).Select(s => Face(s))], found, [0f], "person" + n++);
            // The same distances in the first photo and on the head that was made, both seen by the net
            await Show(found);
            if (_eyes.Look(await Shoot(0f)) is { } again)
                GD.Print("[selfie]   photo and head: " + string.Join(", ", new[] { ("nose", 48, 278, true), ("nostrils", 129, 358, true), ("mouth", 61, 291, true), ("eye", 33, 133, true), ("eyes apart", 468, 473, true), ("jaw", 172, 397, true), ("chin", 149, 378, true), ("brow to eye", 105, 159, false), ("eye open", 159, 145, false), ("nose long", 168, 2, false), ("nose to mouth", 2, 13, false), ("mouth to chin", 14, 152, false), ("lips", 0, 17, false) }
                    .Select(d => $"{d.Item1} {Share(seen[0], d.Item2, d.Item3, d.Item4):0.000} {Share(again, d.Item2, d.Item3, d.Item4):0.000}")));
            _sheet.Add(Image.LoadFromFile(Path.Combine(_folder, $"person{n - 1}.png")));
        }
    }

    /// <summary>How far two places are apart, as a share of how wide or high the face is.</summary>
    private static float Share(Seen face, int a, int b, bool wide) => (face[a] - face[b]).Length() / (wide ? face[234] - face[454] : face[10] - face[152]).Length();

    /// <summary>Draws edges over each other: what was seen in white, the head as it really is in green, and as it was found in red.</summary>
    private void Edges(Side side, Guise truth, Guise found, IReadOnlyList<Seen> photos, string name)
    {
        var picture = Image.CreateEmpty(700, 900, false, Image.Format.Rgb8);
        void Draw(IEnumerable<Vector2> line, Color color)
        {
            foreach (var p in line)
                picture.FillRect(new Rect2I((int)(150 + p.X * 300f), (int)(400 - p.Y * 300f), 4, 4), color);
        }
        Draw(side.Edge.Where((_, i) => side.Sure[i] > 0f), Colors.White);
        FaceFit.Fit(truth, photos, false, out _, [side]);
        Draw(FaceFit.Laid[0], Colors.Green);
        FaceFit.Fit(found, photos, false, out _, [side]);
        Draw(FaceFit.Laid[0], Colors.Red);
        picture.SavePng(Path.Combine(_folder, name + ".png"));
    }

    private readonly List<Image> _sheet = [];

    private void Sheet()
    {
        var all = Image.CreateEmpty(960 * 2, 480 * ((_sheet.Count + 1) / 2), false, Image.Format.Rgb8);
        for (int i = 0; i < _sheet.Count; i++)
            all.BlitRect(_sheet[i], new Rect2I(0, 0, 960, 480), new Vector2I(i % 2 * 960, i / 2 * 480));
        all.SavePng(Path.Combine(_folder, "sheet.png"));
    }

    /// <summary>The face out of a photo, as large as the ones of the game.</summary>
    private static Image Face(Seen seen)
    {
        var middle = (seen[10] + seen[152]) / 2f;
        var cut = seen.Photo.Cut(new Patch(middle, seen.Large * 1.9f, 0f), Large);
        var bytes = new byte[cut.Length * 3];
        for (int i = 0; i < cut.Length; i++)
            (bytes[i * 3], bytes[i * 3 + 1], bytes[i * 3 + 2]) = ((byte)cut[i].X, (byte)cut[i].Y, (byte)cut[i].Z);
        return Image.CreateFromData(Large, Large, false, Image.Format.Rgb8, bytes);
    }

    /// <summary>Saves photos above what was made of them.</summary>
    private async Task Beside(Image[] photos, Guise found, float[] sides, string name)
    {
        const int size = 480;
        await Show(found);
        var all = Image.CreateEmpty(size * Math.Max(photos.Length, sides.Length) * (sides.Length == 1 ? 2 : 1), size * (sides.Length == 1 ? 1 : 2), false, Image.Format.Rgb8);
        for (int i = 0; i < photos.Length; i++)
        {
            photos[i].Resize(size, size);
            all.BlitRect(photos[i], new Rect2I(0, 0, size, size), new Vector2I(i * size, 0));
        }
        for (int i = 0; i < sides.Length; i++)
        {
            var picture = (await Shoot(sides[i])).Picture();
            picture.Resize(size, size);
            all.BlitRect(picture, new Rect2I(0, 0, size, size), sides.Length == 1 ? new Vector2I(size, 0) : new Vector2I(i * size, size));
        }
        all.SavePng(Path.Combine(_folder, name + ".png"));
    }

    private Task Save(Image picture, Seen seen, string name)
    {
        if (!args.Has("all"))
            return Task.CompletedTask;
        Color[] kinds = [Colors.Black, Colors.Red, Colors.Orange, Colors.Yellow, Colors.Blue, Colors.Magenta];
        for (int y = 0; y < seen.Photo.High; y++)
            for (int x = 0; x < seen.Photo.Wide; x++)
                picture.SetPixel(x, y, picture.GetPixel(x, y).Lerp(kinds[(int)seen.At(new Vector2(x, y))], 0.18f));
        int r = Math.Max(2, (int)(seen.Large / 200f));
        foreach (var p in seen.Points)
            picture.FillRect(new Rect2I((int)p.X - r / 2, (int)p.Y - r / 2, r, r), Colors.Cyan);
        picture.SavePng(Path.Combine(_folder, name + ".png"));
        return Task.CompletedTask;
    }
}
