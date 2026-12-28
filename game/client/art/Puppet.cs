using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// A model with a skeleton that plays clips. On top of those its bones can be turned by hand, always as seen by someone it stands in front of:
/// X to its right, Y up, and -Z ahead.
/// </summary>
public partial class Puppet : Node3D
{
    private static readonly Dictionary<string, PackedScene> Scenes = [];
    private static readonly Dictionary<string, AnimationLibrary> Libraries = [];

    private readonly Skeleton3D _bones = null!;
    private readonly AnimationPlayer _player = null!;
    private readonly List<MeshInstance3D> _skins = [];
    /// <summary>From the space of the skeleton to that of this node.</summary>
    private readonly Transform3D _up;
    private readonly List<(Node3D Node, int Bone, Transform3D Stood)> _attached = [];

    public Puppet() { }

    /// <param name="model">Which baked model it is.</param>
    /// <param name="moves">Whose clips it plays.</param>
    public Puppet(string model, string moves)
    {
        if (!Scenes.TryGetValue(model, out var scene))
            Scenes[model] = scene = GD.Load<PackedScene>($"res://assets/models/{model}.scn");
        if (!Libraries.TryGetValue(moves, out var library))
            Libraries[moves] = library = Stay(GD.Load<AnimationLibrary>($"res://assets/models/{moves}-moves.res"));
        var root = scene.Instantiate<Node3D>();
        AddChild(root);
        _bones = (Skeleton3D)root.FindChild("Skeleton3D", true, false);
        _skins.AddRange(root.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>());
        _player = new AnimationPlayer { CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Manual, PlaybackDefaultBlendTime = 0.18 };
        _bones.GetParent().AddChild(_player);
        _player.AddAnimationLibrary("", library);
        for (Node3D at = _bones; at != this; at = (Node3D)at.GetParent())
            _up = at.Transform * (at == _bones ? Transform3D.Identity : _up);
        foreach (var skin in _skins)
            // Whatever it does, its limbs stay within this.
            skin.CustomAabb = new Aabb(new Vector3(-1.5f, -1f, -1.5f), new Vector3(3f, 4f, 3f));
    }

    /// <summary>
    /// Takes the way up out of clips that rise by themselves. The game moves whoever climbs or jumps already. With both, climbers would be more than
    /// a meter above where they are and then snap back, over and over.
    /// </summary>
    private static AnimationLibrary Stay(AnimationLibrary library)
    {
        void Hips(string name, System.Func<float, float, float> height)
        {
            if (!library.HasAnimation(name))
                return;
            var clip = library.GetAnimation(name);
            for (int t = 0; t < clip.GetTrackCount(); t++)
                if (clip.TrackGetType(t) == Animation.TrackType.Position3D && clip.TrackGetPath(t).ToString().EndsWith("Hips"))
                    for (int k = 0; k < clip.TrackGetKeyCount(t); k++)
                    {
                        var at = clip.TrackGetKeyValue(t, k).AsVector3();
                        clip.TrackSetKeyValue(t, k, at with { Y = height(at.Y, (float)(clip.TrackGetKeyTime(t, k) / clip.Length)) });
                    }
        }
        const float climbs = 1.17f, stands = 0.98f;
        Hips("climb", (y, done) => y - climbs * done);
        Hips("jump", (y, _) => Mathf.Min(y, stands));
        return library;
    }

    public IReadOnlyList<MeshInstance3D> Skins => _skins;
    public Skeleton3D Bones => _bones;
    public string Clip => _player.CurrentAnimation;
    public bool Has(string clip) => _player.HasAnimation(clip);

    /// <summary>Goes on with a clip, or fades into it.</summary>
    /// <param name="from">Where to begin if it isn't under way, in seconds.</param>
    public void Play(string clip, float speed = 1f, float from = 0f, float blend = -1f)
    {
        if (_player.CurrentAnimation != clip)
        {
            _player.Play(clip, blend, speed);
            if (from > 0f)
                _player.Seek(from);
        }
        _player.SpeedScale = 1f;
        // Changing the speed of what plays already needs no fading.
        if (_player.GetPlayingSpeed() != speed)
            _player.Play(clip, 0, speed);
    }

    /// <summary>Starts a clip anew, even if it is the one that plays.</summary>
    public void Restart(string clip, float speed, float from = 0f)
    {
        _player.Play(clip, 0.08, speed);
        _player.Seek(from);
    }

    public float Position01 => _player.CurrentAnimationLength > 0 ? (float)(_player.CurrentAnimationPosition / _player.CurrentAnimationLength) : 0f;
    public float Seconds => (float)_player.CurrentAnimationPosition;

    /// <summary>Moves the clip on. Whatever turns bones by hand comes after this, and then <see cref="Settle"/>.</summary>
    public void Step(float delta) => _player.Advance(delta);

    public int Bone(string name) => _bones.FindBone(name);

    /// <summary>Where a bone is now.</summary>
    public Transform3D PoseOf(int bone) => _up * _bones.GetBoneGlobalPose(bone);
    /// <summary>Where it is when it stands at rest.</summary>
    public Transform3D RestOf(int bone) => _up * _bones.GetBoneGlobalRest(bone);

    /// <summary>Turns a bone, and all that hangs on it, around where it begins.</summary>
    public void Turn(int bone, Quaternion by)
    {
        if (bone < 0)
            return;
        var up = _up.Basis.GetRotationQuaternion();
        var parent = _bones.GetBoneParent(bone) is >= 0 and var p ? _bones.GetBoneGlobalPose(p).Basis.GetRotationQuaternion() : Quaternion.Identity;
        // Its turn as seen from outside, seen from its parent
        var seen = (up * parent).Normalized();
        _bones.SetBonePoseRotation(bone, (seen.Inverse() * by * seen * _bones.GetBonePoseRotation(bone)).Normalized());
    }

    /// <summary>Turns a bone back to how it rests, as seen from outside.</summary>
    public void Straighten(int bone, float share)
    {
        if (bone < 0)
            return;
        var parent = _bones.GetBoneParent(bone) is >= 0 and var p ? _bones.GetBoneGlobalPose(p).Basis.GetRotationQuaternion() : Quaternion.Identity;
        var wanted = (parent.Inverse() * _bones.GetBoneGlobalRest(bone).Basis.GetRotationQuaternion()).Normalized();
        _bones.SetBonePoseRotation(bone, _bones.GetBonePoseRotation(bone).Slerp(wanted, share));
    }

    /// <summary>Turns a bone so that the next one lies in some direction from it.</summary>
    /// <param name="share">0 leaves it as it is, and 1 turns it all the way.</param>
    public void Point(int bone, int next, Vector3 way, float share = 1f)
    {
        Vector3 now = PoseOf(next).Origin - PoseOf(bone).Origin;
        if (now.LengthSquared() < 1e-8f || share <= 0f)
            return;
        var turn = Between(now.Normalized(), way.Normalized());
        Turn(bone, share >= 1f ? turn : Quaternion.Identity.Slerp(turn, share));
    }

    private static Quaternion Between(Vector3 a, Vector3 b) => a.Dot(b) < -0.999f ? new Quaternion(Vector3.Right, Mathf.Pi) : new Quaternion(a, b);

    /// <summary>Something that moves along with a bone. It is placed as if the model stood at rest.</summary>
    public Node3D Attach(int bone)
    {
        var node = new Node3D();
        AddChild(node);
        _attached.Add((node, bone, RestOf(bone).AffineInverse()));
        return node;
    }

    /// <summary>Moves whatever is attached to where its bone is now.</summary>
    public void Settle()
    {
        foreach (var (node, bone, rest) in _attached)
            node.Transform = (PoseOf(bone) * rest).Orthonormalized();
    }

    public void Shade(StringName parameter, Variant value)
    {
        foreach (var skin in _skins)
            skin.SetInstanceShaderParameter(parameter, value);
    }

    /// <summary>Shows other skins on the same bones instead of its own. The first is the body, which clothes are cut from.</summary>
    public void Become(IEnumerable<(Mesh Mesh, Material Look)> layers)
    {
        foreach (var old in _skins.Skip(1))
            old.QueueFree();
        _skins.RemoveRange(1, _skins.Count - 1);
        foreach (var (mesh, look) in layers)
        {
            var skin = _skins[0];
            if (_became)
                _skins.Add(skin = Dress(mesh));
            else
                (skin.Mesh, _became) = (mesh, true);
            skin.MaterialOverride = look;
        }
        _became = false;
    }

    private bool _became;

    /// <summary>Moves a bone to another place on the one that it hangs on, as a share of how far it is.</summary>
    public void Stretch(int bone, float by) => _bones.SetBonePosePosition(bone, _bones.GetBoneRest(bone).Origin * by);

    /// <summary>Draws one more layer on the same bones, such as clothes.</summary>
    public MeshInstance3D Dress(Mesh mesh)
    {
        var layer = new MeshInstance3D { Mesh = mesh, Skin = _skins[0].Skin, CustomAabb = _skins[0].CustomAabb };
        _skins[0].GetParent().AddChild(layer);
        layer.Skeleton = layer.GetPathTo(_bones);
        layer.Transform = _skins[0].Transform;
        return layer;
    }
}
