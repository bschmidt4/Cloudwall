using System.Linq;
using System;
using System.IO;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// Films an animal doing everything it can, 30 pictures a second, on ground with lines on it so that every foot that slides can be seen. Run with:
/// -- --beasts folder --ids wolf
/// "rider" is a horse with someone on it, and "climber" someone on a wall.
/// </summary>
public partial class BeastShow(string folder, string id) : Node3D
{
    private readonly record struct Part(string Does, float Seconds, Stance Stance, float Speed = 0f);
    private const float Rate = 30f;

    private readonly Atmosphere _air = new();
    private readonly Camera3D _eye = new() { Fov = 34f };
    private readonly Label3D _says = new() { PixelSize = 0.0028f, FontSize = 44, OutlineSize = 10, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled };
    private Node3D _model = null!;
    private Part[] _parts = [];
    private int _part, _frame;
    private float _since, _size = 1f, _far, _facing;

    public BeastShow() : this("", "") { }

    public override void _Ready()
    {
        AddChild(_air);
        _air.SetTime(0.3f);
        bool ridden = id == "rider", climbs = id == "climber";
        var kind = ridden || climbs ? CreatureKind.Horse : Enum.Parse<CreatureKind>(id, true);
        bool rides = kind is CreatureKind.Horse or CreatureKind.Mule;
        AddChild(_model = ridden || climbs ? new CharacterView("man", "") : rides ? new HorseModel(1, mule: kind == CreatureKind.Mule) : new BeastModel(kind));
        if (ridden)
            ((CharacterView)_model).Ride(new Ridden(new ObjectForm(ObjectKind.Horse)));
        _size = kind switch { CreatureKind.Rabbit => 0.42f, CreatureKind.Fowl => 0.42f, CreatureKind.Horse or CreatureKind.Mule => 1.3f, CreatureKind.Lizard => 1.45f, CreatureKind.Bear => 1.35f, _ => 0.9f };
        (float walk, float flee, bool fierce) = kind switch
        {
            CreatureKind.Rabbit => (1.2f, 7f, false), CreatureKind.Fowl => (0.8f, 6f, false), CreatureKind.Boar => (1f, 10f, true), CreatureKind.Wolf => (1.5f, 7f, true), CreatureKind.Bear => (1.2f, 6.5f, true),
            CreatureKind.Scorpion => (0.8f, 3.4f, true), CreatureKind.Crawler => (1f, 4.8f, true), CreatureKind.Cat => (1.4f, 8.5f, true), CreatureKind.Toad => (0.8f, 4f, true), CreatureKind.Lizard => (1f, 6f, true), _ => (1.3f, 11f, false),
        };
        Part[] goes = [new("stands", 3f, Stance.Free), new("walks", 3.5f, Stance.Free, walk), new(rides ? "trots" : "runs", 2.5f, Stance.Free, rides ? 3.4f : flee * 0.6f), new("runs", 3f, Stance.Free, flee), new("stands", 1.2f, Stance.Free)];
        Part[] fights = [new("warns", 1.3f, Stance.Warns), new("strikes", 0.75f, Stance.Readies), new("strikes", 0.8f, Stance.Strikes), new("rests", 1.2f, Stance.Rests)];
        _parts = climbs ? [new("waits", 1f, Stance.Free), new("climbs up", 4f, Stance.Free, 1.4f), new("waits", 1f, Stance.Free), new("climbs aside", 2.5f, Stance.Free, 1.2f), new("climbs down", 2.5f, Stance.Free, 1.2f), new("waits", 1f, Stance.Free)] : ridden ? [.. goes, .. goes[1..]] : [.. goes, .. fierce ? fights : [], new("is hit", 1.6f, Stance.Free), new("dies", 2.6f, Stance.Free)];
        var lines = Image.CreateEmpty(128, 128, true, Image.Format.Rgb8);
        for (int y = 0; y < 128; y++)
            for (int x = 0; x < 128; x++)
                lines.SetPixel(x, y, x < 2 || y < 2 ? new Color(0.2f, 0.24f, 0.13f) : (x / 64 + y / 64) % 2 == 0 ? new Color(0.36f, 0.42f, 0.24f) : new Color(0.33f, 0.39f, 0.22f));
        lines.GenerateMipmaps();
        AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = Vector2.One * 400f }, MaterialOverride = new StandardMaterial3D { AlbedoTexture = ImageTexture.CreateFromImage(lines), Uv1Scale = new Vector3(400f, 400f, 1f), Roughness = 1f, TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic } });
        if (climbs)
            AddChild(new MeshInstance3D { Mesh = new QuadMesh { Size = Vector2.One * 60f }, Position = new Vector3(0f, 0f, -0.39f), MaterialOverride = new StandardMaterial3D { AlbedoTexture = ImageTexture.CreateFromImage(lines), Uv1Scale = new Vector3(60f, 60f, 1f), AlbedoColor = new Color(1.9f, 1.5f, 1.6f), Roughness = 1f } });
        AddChild(_says);
        AddChild(_eye);
        _eye.MakeCurrent();
        Directory.CreateDirectory(folder);
    }

    private readonly System.Collections.Generic.Dictionary<int, Vector3> _feet = [];

    private void Climbs(Part part, float delta)
    {
        var person = (CharacterView)_model;
        person.Position += (part.Does switch { "climbs up" => Vector3.Up, "climbs aside" => new Vector3(0.9f, 0.45f, 0f), "climbs down" => Vector3.Down, _ => default }) * part.Speed * delta;
        person.Tread(person.Position, 0f, 0, delta);
        person.Pose(0f, MoveFlags.Climbing, swings: false);
        // From straight behind, then from one side and from the other
        float around = 1.1f * Mathf.Sin(_frame * 0.017f);
        var middle = person.Position + Vector3.Up;
        _eye.Position = middle + new Vector3(Mathf.Sin(around), 0.12f, Mathf.Cos(around)) * 4.2f;
        _eye.LookAt(middle);
        _says.Text = part.Does;
        _says.Position = middle + Vector3.Up * 1.25f;
        if (_frame > 9)
            GetViewport().GetTexture().GetImage().SaveJpg(Path.Combine(folder, $"{_frame - 9:00000}.jpg"), 0.9f);
        if ((_since += delta) >= part.Seconds)
            (_part, _since) = (_part + 1, 0f);
    }

    /// <summary>Says how fast the feet slide over the ground while they stand on it, in each gait.</summary>
    private void Slides(Part part, float delta)
    {
        if (_model.FindChildren("*", "Skeleton3D", true, false) is not { Count: > 0 } found)
            return;
        var bones = found.Cast<Skeleton3D>().FirstOrDefault(b => b.FindBone("IKFrontLeg.L") >= 0 || b.FindBone("frontLwr.L") >= 0);
        if (bones == null)
            return;
        if (part.Speed > 0f && _since > 0.8f)
        {
            // How far the trunk goes up and down, and how far it tips
            for (int i = bones.FindBone("head") >= 0 ? bones.FindBone("head") : bones.FindBone("Head"); i >= 0; i = bones.GetBoneParent(i))
            {
                var pose = bones.GetBoneGlobalPose(i);
                var way = pose.Basis.Y.Normalized();
                _rocks.TryAdd(i, []);
                _rocks[i].Add((pose.Origin.Y, Mathf.RadToDeg(Mathf.Atan2(way.Y, way.Z))));
            }
            int tip = Enumerable.Range(0, bones.GetBoneCount()).LastOrDefault(b => bones.GetBoneName(b).StartsWith("Tail"), -1);
            if (tip >= 0)
                _tips.Add(bones.GetBoneGlobalPose(tip).Origin);
            for (int i = 0; i < bones.GetBoneCount(); i++)
            {
                if (bones.GetBoneName(i) is not ("IKFrontLeg.L" or "IKFrontLeg.R" or "IKBackLeg.L" or "IKBackLeg.R" or "frontHorselink.L" or "rearFoot.L" or "rearHorselink.L" or "rearToe.L"))
                    continue;
                var at = (bones.GlobalTransform * bones.GetBoneGlobalPose(i)).Origin;
                if (_feet.TryGetValue(i, out var was))
                {
                    var moved = (at - was) / delta;
                    _slid.TryAdd(i, []);
                    _slid[i].Add((at.Y, moved.Dot(new Vector3(-Mathf.Sin(_facing), 0f, -Mathf.Cos(_facing)))));
                }
                _feet[i] = at;
            }
        }
        if (_since + delta >= part.Seconds)
        {
            if (_slid.Count > 0)
                GD.Print($"[slides] {id} {part.Does} at {part.Speed:0.0}: " + string.Join(", ", _slid.Select(s =>
                {
                    float low = s.Value.Min(f => f.Height), high = s.Value.Max(f => f.Height);
                    var on = s.Value.Where(f => f.Height < low + 0.15f * (high - low)).Select(f => f.Slides).Order().ToList();
                    return $"{bones.GetBoneName(s.Key)} {on[on.Count / 2]:+0.00;-0.00}";
                })));
            foreach (var (bone, all) in _rocks)
            {
                float first = all[0].Tips;
                var tips = all.Select(a => Mathf.RadToDeg(Mathf.AngleDifference(Mathf.DegToRad(first), Mathf.DegToRad(a.Tips)))).ToList();
                GD.Print($"[rocks] {id} {part.Does} {bones.GetBoneName(bone)}: up and down {100f * (all.Max(a => a.Height) - all.Min(a => a.Height)):0.0} cm, tips {tips.Max() - tips.Min():0.0} degrees");
            }
            if (_tips.Count > 1)
                GD.Print($"[tail] {id} {part.Does}: aside {100f * (_tips.Max(t => t.X) - _tips.Min(t => t.X)):0} cm, up and down {100f * (_tips.Max(t => t.Y) - _tips.Min(t => t.Y)):0} cm, at most {_tips.Zip(_tips.Skip(1), (a, b) => a.DistanceTo(b) * Rate).Max():0.0} m/s");
            _tips.Clear();
            _rocks.Clear();
            _slid.Clear();
            _feet.Clear();
        }
    }

    private readonly System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<(float Height, float Slides)>> _slid = [];
    private readonly System.Collections.Generic.List<Vector3> _tips = [];
    private readonly System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<(float Height, float Tips)>> _rocks = [];

    public override void _Process(double _)
    {
        // The first few pictures are dark.
        if (++_frame <= 8)
            return;
        if (_part >= _parts.Length)
        {
            GetTree().Quit();
            return;
        }
        const float delta = 1f / Rate;
        var part = _parts[_part];
        if (id == "climber")
        {
            Climbs(part, delta);
            return;
        }
        bool begins = _since == 0f;
        float speed = part.Speed;
        // It runs in a wide bend.
        float spin = speed > 3f ? 0.5f : speed > 0f ? 0.12f : 0f;
        _facing += spin * delta;
        _model.Position += new Vector3(-Mathf.Sin(_facing), 0, -Mathf.Cos(_facing)) * speed * delta;
        _model.Rotation = new Vector3(0, _facing, 0);
        if (_model is HorseModel horse)
        {
            if (part.Does == "is hit" && begins)
                horse.Flinch();
            if (part.Does == "dies")
                horse.Perish(delta);
            else
                horse.Step(delta, graze: true, at: _model.Position, facing: _facing);
        }
        else if (_model is CharacterView person)
        {
            bool air = part.Does == "jumps";
            _model.Position = _model.Position with { Y = air ? 4f * 1.1f * (_since / part.Seconds) * (1f - _since / part.Seconds) : 0f };
            person.Tread(_model.Position, _facing, 0, delta);
            person.Pose(0f, air ? MoveFlags.None : MoveFlags.Grounded, swings: false);
        }
        else if (_model is BeastModel beast)
        {
            if (part.Does == "is hit" && begins)
                beast.Flinch();
            if (part.Does == "dies")
                beast.Perish(delta);
            else
                beast.Act(part.Stance, _since, 0.75f, speed, spin, delta);
        }
        Slides(part, delta);
        _far = Mathf.Lerp(_far, 1f, 0.1f);
        Vector3 at = _model.Position, middle = at + Vector3.Up * 0.62f * _size;
        _eye.Position = middle + new Vector3(Mathf.Cos(_facing - 0.35f), 0.28f, -Mathf.Sin(_facing - 0.35f)) * 4.6f * _size;
        _eye.LookAt(middle);
        _says.Text = $"{id} {part.Does}";
        _says.Position = at + Vector3.Up * 1.85f * _size;
        _says.PixelSize = 0.0022f * _size;
        if (_frame > 9)
            GetViewport().GetTexture().GetImage().SaveJpg(Path.Combine(folder, $"{_frame - 9:00000}.jpg"), 0.9f);
        if ((_since += delta) >= part.Seconds)
            (_part, _since) = (_part + 1, 0f);
    }
}
