using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.Client.People;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// A person: a body that walks, climbs, swims and fights, with whatever they wear, hold and ride. Clips move the legs. The arms are taken over
/// by hand whenever a weapon is raised or a shield held up, because others have to see that at exactly the right moment.
/// </summary>
public partial class CharacterView : Node3D
{
    private readonly Label3D _name = new()
    {
        Position = new Vector3(0, 2.2f, 0), FontSize = 48, PixelSize = 0.006f, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
    };
    /// <summary>Three dots above whoever is talking, larger for louder voices.</summary>
    private readonly Label3D _voice = new()
    {
        Text = "• • •", Position = new Vector3(0, 2.45f, 0), FontSize = 40, PixelSize = 0.006f, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Visible = false,
    };
    /// <summary>Everything but the name, so the body can lean without moving it.</summary>
    private readonly Node3D _lean = new();
    private readonly Puppet _body = null!;
    private readonly string _figure = "man";
    private float _flash, _tilt;
    private Ridden? _rides;
    private Node3D? _mount;
    /// <summary>How much higher someone sits than they would stand.</summary>
    private float _seat;

    // The bones that are turned by hand
    private readonly int _rightArm, _rightElbow, _rightHand, _leftArm, _leftElbow, _leftHand, _leftHip, _leftKnee, _leftFoot, _rightHip, _rightKnee, _rightFoot, _chest;
    private readonly int[] _straight = [];
    private readonly Node3D _head = null!;
    /// <summary>What is in the right hand: Y points back up the arm, and -Z is where a blade points.</summary>
    private readonly Node3D _grip = new();
    /// <summary>The same for the left lower arm, which carries the shield.</summary>
    private readonly Node3D _strap = new();

    private readonly Footfalls _steps = null!;

    /// <summary>Lets them groan, cry out or the like.</summary>
    /// <param name="what">As the recordings are called.</param>
    public void Speak(string what, float louder = 0f, float pitch = 1f) => _steps.Speak(what, this, louder: louder, pitch: pitch);

    public CharacterView() : this(Guise.Plain(Figure.Man), "") { }

    /// <summary>A player.</summary>
    /// <param name="wait">Whether to show nothing until their looks are worked out, instead of holding up the game for it.</param>
    public CharacterView(Guise guise, string label, bool wait = false) : this(guise.Figure == Figure.Woman ? "woman" : "man", label, true)
    {
        if (wait && Likeness.Find(guise) == null)
        {
            _lean.Visible = false;
            _coming = Likeness.Begin(guise);
        }
        else
            Become(Likeness.Of(guise));
    }

    // --- Looks ---------------------------------------------------------------------------------

    private Task<Likeness.Draft>? _coming;
    /// <summary>Whether it is known what they look like, so that they can be dressed.</summary>
    public bool Known => _coming == null;
    private Likeness? _like;
    /// <summary>How large they are compared to the model they are made from.</summary>
    private float _size = 1f, _armsAway;

    /// <summary>Takes on a likeness. It has to be of the same figure as before.</summary>
    public void Become(Likeness like)
    {
        _like = like;
        List<(Mesh, Material)> layers = [(like.Body, like.BodyLook), (like.Head, like.HeadLook)];
        if (like.Hair != null)
            layers.Add((like.Hair, like.HairLook!));
        if (like.Beard != null)
            layers.Add((like.Beard, like.BeardLook!));
        _body.Become(layers);
        _size = like.Guise.Tall / Guise.Usual(like.Guise.Figure);
        _armsAway = BodyShape.ArmsAway(like.Guise);
        float wide = 1f + BodyShape.ShouldersGrow(like.Guise);
        _body.Stretch(_leftArm, wide);
        _body.Stretch(_rightArm, wide);
        _lean.Scale = Vector3.One * _size;
        _lean.Visible = _beast == null;
        PlaceName();
        // What they wear is cut again to fit.
        _dressed = false;
        Again();
    }

    /// <summary>What they are made of, or null while that is still worked out.</summary>
    public Likeness? Like => _like;
    public Puppet Puppet => _body;
    public string Called => _name.Text;

    private void PlaceName()
    {
        float up = 2.2f * Mathf.Max(1f, _size) * Mathf.Max(0.6f, _grown) + _seat;
        (_name.Position, _voice.Position) = (new Vector3(0, up, 0), new Vector3(0, up + 0.25f, 0));
    }

    /// <summary>Presses hair and scalp in under a hat, or lets them be as they are again.</summary>
    private void PutUnder(Hats.Kind? kind, Mesh? hat)
    {
        if (_like == null)
            return;
        List<Mesh> layers = [_like.Head];
        if (_like.Hair != null)
            layers.Add(_like.Hair);
        if (_like.Beard != null)
            layers.Add(_like.Beard);
        for (int i = 0; i < layers.Count; i++)
        {
            var seen = hat == null || kind == null ? layers[i] : Hats.Under(_like, layers[i], kind, hat);
            _body.Skins[i + 1].Visible = seen != null;
            _body.Skins[i + 1].Mesh = seen ?? layers[i];
        }
    }

    /// <param name="model">Which baked person it is.</param>
    public CharacterView(string model, string label) : this(model, label, false)
    {
        // The two that players start as have no head of their own any more.
        if (model is "man" or "woman")
            Become(Likeness.Of(Guise.Plain(model == "woman" ? Figure.Woman : Figure.Man)));
    }

    private CharacterView(string model, string label, bool _)
    {
        _figure = model;
        Notice(this, 1.6f);
        _steps = new Footfalls(model);
        AddChild(_lean);
        AddChild(_name);
        AddChild(_voice);
        ShowAs(label);
        _lean.AddChild(_body = new Puppet(model, model + "-rig"));
        int Of(string bone) => _body.Bone("mixamorig_" + bone);
        (_rightArm, _rightElbow, _rightHand) = (Of("RightArm"), Of("RightForeArm"), Of("RightHand"));
        (_leftArm, _leftElbow, _leftHand) = (Of("LeftArm"), Of("LeftForeArm"), Of("LeftHand"));
        (_leftHip, _leftKnee, _leftFoot) = (Of("LeftUpLeg"), Of("LeftLeg"), Of("LeftFoot"));
        (_rightHip, _rightKnee, _rightFoot) = (Of("RightUpLeg"), Of("RightLeg"), Of("RightFoot"));
        (_chest, _waist) = (Of("Spine1"), Of("Hips"));
        _skull = Of("Head");
        (_rightTip, _leftTip) = (Of("RightHandMiddle4"), Of("LeftHandMiddle4"));
        (_shoulderR, _shoulderL) = (Of("RightShoulder"), Of("LeftShoulder"));
        (_right, _left) = (PalmOf("Right"), PalmOf("Left"));
        _head = _body.Attach(_skull);
        _straight = [Of("Hips"), Of("Spine"), Of("Spine1"), Of("Spine2"), Of("Neck"), Of("Head"), _leftHip, _leftKnee, _leftFoot, _rightHip, _rightKnee, _rightFoot];
        _lean.AddChild(_grip);
        _lean.AddChild(_strap);
    }

    // --- Riding --------------------------------------------------------------------------------

    /// <summary>Puts them on a horse or in a boat, or takes that away again.</summary>
    public void Ride(Ridden? what)
    {
        if (what is { Form.Kind: ObjectKind.Boat } boat && _mount is BoatModel shown)
            shown.Show(boat.Cargo);
        if (what?.Form == _rides?.Form && what?.Driver == _rides?.Driver)
            return;
        _rides = what;
        _mount?.QueueFree();
        _mount = what is not { Driver: 0 } it ? null : it.Form.Kind switch { ObjectKind.Horse => new HorseModel(it.Form.Variant, tame: true), ObjectKind.Flyer => new FlyerModel(it.Form.Flyer, saddle: true), _ => new BoatModel(it.Form.Boat) };
        if (_mount != null)
            AddChild(_mount);
        (_mount as BoatModel)?.Show(what!.Value.Cargo);
        // Sitting, their hips are half a meter up already.
        _seat = what == null ? 0f : what.Value.Form.Kind switch { ObjectKind.Horse => HorseModel.Seat - 0.52f, ObjectKind.Flyer => FlyerModel.Back * what.Value.Form.Flyer.Size - Locomotion.FlyerBelow - 0.52f, _ => BoatModel.SeatOf(what.Value.Form.Boat) };
        if (_mount is FlyerModel)
            _mount.Position = new Vector3(0, -Locomotion.FlyerBelow, 0);
        PlaceName();
    }

    /// <summary>Whether they stand on a raft.</summary>
    private bool Upright => _rides is { Form: { Kind: ObjectKind.Boat } boat } && BoatModel.StandsIn(boat.Boat);
    private bool Astride => _rides?.Form.Kind is ObjectKind.Horse or ObjectKind.Flyer;

    // --- Moving --------------------------------------------------------------------------------

    private bool _posed, _stands, _down;
    /// <summary>Whether they sit on the ground with their legs stretched out.</summary>
    public bool Sits;
    /// <summary>Whether they stand up straight and look ahead, to be looked at.</summary>
    public bool Still;
    /// <summary>What someone who lives on an island is busy with: they dance, work, kneel, or are made of stone.</summary>
    public Stance Does;
    /// <summary>Whether what they do with their hands is taking, sorting and laying out goods, rather than hammering or praying.</summary>
    public bool Deft;
    /// <summary>Whether they hold out their right hand, and the left one too.</summary>
    public bool Reaches, Shows;
    /// <summary>The palm of the right hand in the world, and of the left one.</summary>
    public Vector3 Palm => PalmOf(_rightHand, _rightElbow);
    public Vector3 LeftPalm => PalmOf(_leftHand, _leftElbow);
    private Vector3 PalmOf(int hand, int elbow) => _body.ToGlobal(_body.PoseOf(hand).Origin + (_body.PoseOf(hand).Origin - _body.PoseOf(elbow).Origin).Normalized() * 0.09f) + Vector3.Up * 0.02f;
    /// <summary>Whether they pass smoothly from one thing they do to another.</summary>
    public bool Flows;
    private (Stance, bool, bool, bool, bool, bool) _did;
    private float _busy;
    private bool _statue;
    /// <summary>Whether what they hold on to tries to throw them off.</summary>
    public bool Bucks;
    private GliderModel? _glider;
    /// <summary>What kind of wing they have, if they fly with one.</summary>
    public GliderForm Wing;
    /// <summary>How high above their feet the bar is, for someone of ordinary size.</summary>
    private const float BarHeight = 1.94f;
    /// <summary>Where their shoulders are below the bar, and how far their body was moved for that.</summary>
    private static readonly Vector3 BelowBar = new(0f, -0.50f, 0.10f);
    private Vector3 _hangs;
    /// <summary>How they swing below the bar, forward and to the side, and how fast. The body follows the wing a little later.</summary>
    private Vector2 _dangles, _dangling;
    private MoveFlags _flags;
    private Vector3? _was;
    private ushort _wasOn;
    /// <summary>How they move over whatever they stand on, as seen from themselves.</summary>
    private Vector3 _pace;
    /// <summary>How large what they hang on makes them.</summary>
    public float Large { get; init; } = 1f;
    private float _rolls, _airborne;

    private ushort _on;
    private Vector3 _late;
    private bool _placed;

    /// <summary>
    /// Puts someone else where they are. Islands are shown where they are now, but people where they stood a moment ago, so whoever steps
    /// from one to the other would jump by how far the island came in the meantime. Instead that fades away.
    /// </summary>
    /// <param name="on">The island they are on.</param>
    public void Place(Vector3 at, ushort on, float delta)
    {
        if (_placed && on != _on)
            _late = Position - at is var gap && gap.Length() < 5f ? gap : default;
        (_on, _placed) = (on, true);
        _late *= Mathf.Exp(-6f * delta);
        Position = at + _late;
    }

    /// <summary>Tells how far their feet got since the last time. Islands and ships that carry them don't count.</summary>
    /// <param name="at">Where they are on whatever they stand on.</param>
    /// <param name="facing">Which way they look there.</param>
    public void Tread(Vector3 at, float facing, ushort on, float delta)
    {
        if (delta <= 0f)
            return;
        var moved = _was is { } was && on == _wasOn && at.DistanceSquaredTo(was) < 9f ? (at - was) / delta : default;
        _went += moved.Rotated(Vector3.Up, -facing) * delta;
        _slid += moved.Rotated(Vector3.Up, -facing) with { Y = 0f } * delta / Large;
        (_spun, _faced) = (_spun + Mathf.AngleDifference(_faced, facing), facing);
        (_was, _wasOn) = (at, on);
        // Whoever is twice as large takes half as many steps.
        _pace = _pace.Lerp(moved.Rotated(Vector3.Up, -facing) / Large, 1f - Mathf.Exp(-12f * delta));
        if (IsInsideTree())
        {
            Wake.Tread(GetInstanceId(), GlobalPosition, delta, _rides != null ? 1.6f : 1f);
            if (_rides is not { Form: { Kind: ObjectKind.Boat } boat })
                Ripples.Touch(GetInstanceId(), GlobalPosition, _rides == null ? 1.75f : 2f, _rides == null ? 0.35f : 0.7f, delta, alive: true);
            else if (_rides.Value.Driver == 0)
                BoatModel.Stir(GetInstanceId(), boat.Boat, GlobalPosition, GlobalBasis.Z, delta);
        }
    }

    public void ShowAs(string name) => _name.Text = name;

    /// <summary>The names of people of the same clan are green.</summary>
    public void ShowMate(bool mate) => _name.Modulate = mate ? new Color(0.55f, 1f, 0.55f) : Colors.White;

    public void ShowName(bool show) => _name.Visible = show;

    /// <param name="loudness">Null while they are silent.</param>
    public void ShowVoice(Loudness? loudness, bool muted)
    {
        _voice.Visible = loudness != null || muted;
        if (!_voice.Visible)
            return;
        _voice.Text = muted ? "muted" : "• • •";
        _voice.Modulate = muted ? new Color(1f, 0.6f, 0.5f) : Colors.White;
        _voice.Scale = Vector3.One * (muted ? 0.6f : loudness switch { Loudness.Whisper => 0.6f, Loudness.Shout => 1.6f, _ => 1f });
    }

    /// <param name="swings">Whether to swing for as long as the attack button is down. Otherwise call <see cref="Swing"/> for each attack.</param>
    public void Pose(float facing, MoveFlags flags, bool swings)
    {
        bool glides = (flags & MoveFlags.Gliding) != 0;
        if (glides && _glider == null)
        {
            AddChild(_glider = new GliderModel(Wing) { Position = new Vector3(0f, BarHeight * _size, 0f) });
            // The wing catches the air, and their legs swing on.
            _dangling = new Vector2(0.8f, 0f);
        }
        else if (!glides && _glider != null)
        {
            _glider.Fold();
            _glider = null;
        }
        Rotation = new Vector3(0, facing, 0);
        if ((flags & MoveFlags.Dodging) != 0 && (_flags & MoveFlags.Dodging) == 0)
            _rolls = RollSeconds;
        _flags = flags;
        _stands = (flags & MoveFlags.Grounded) != 0;
        _down = (flags & MoveFlags.Down) != 0;
        bool winding = (flags & MoveFlags.Winding) != 0;
        _guarding = (flags & MoveFlags.Guarding) != 0;
        if (_bow && winding && !_winding && IsInsideTree())
            Sounds.At("bow-draw", GlobalPosition + Vector3.Up * 1.3f);
        _winding = winding;
        if (swings && !_staff && !_weapon && !_fists && _untilNext <= 0f && (flags & (MoveFlags.AttackHeld | MoveFlags.Swimming | MoveFlags.Climbing)) == MoveFlags.AttackHeld)
            Swing();
    }

    private const float RollSeconds = 0.62f;
    /// <summary>How much higher than their feet say they are drawn.</summary>
    private float _afloat;

    /// <summary>Chooses the clip that goes with what they do.</summary>
    private void Move(float delta)
    {
        bool Is(MoveFlags flag) => (_flags & flag) != 0;
        float ahead = -_pace.Z, over = new Vector2(_pace.X, _pace.Z).Length();
        _rolls = Mathf.MoveToward(_rolls, 0f, delta);
        _airborne = _stands ? 0f : _airborne + delta;
        if (_down)
            // Whoever comes into view asleep was lying there already.
            _body.Play("sleep", 0.5f, blend: _posed ? 0.22f : 0f);
        else if (Does == Stance.Stone)
            _body.Play("idle", blend: _posed ? 0.2f : 0f);
        else if (Sits)
            _body.Play("sit", 0.4f, blend: _posed ? 0.3f : 0f);
        else if (_rides != null)
            _body.Play(Upright ? "idle" : "sit", 0.6f, blend: _posed ? -1f : 0f);
        else if (Is(MoveFlags.Gliding))
            _body.Play("hang");
        else if (Is(MoveFlags.Swimming))
        {
            if (over > 0.6f)
                _body.Play("swim", Mathf.Clamp(over / 2.2f, 0.7f, 1.6f));
            else
                _body.Play("tread");
        }
        else if (Is(MoveFlags.Climbing))
            // Only how they hang there. What their hands and feet do follows from how far they get.
            _body.Play("climb", 0.0001f, 1f);
        else if (Surfs)
            _body.Play("idle", blend: 0.2f);
        else if (_rolls > 0f)
        {
            if (_body.Clip != "roll")
                _body.Restart("roll", 1.83f / RollSeconds * 0.85f, 0.15f);
        }
        // Whoever jumps is off the ground at once. Those who only step off something small go on walking.
        else if (_topped <= 0f && (_airborne > 0.12f || _airborne > 0f && _pace.Y > 1.5f))
        {
            if (_pace.Y < -9f)
                _body.Play("fall");
            else if (_body.Clip != "jump")
                _body.Play("jump", 0.75f, 0.52f, 0.06f);
        }
        else if (over < 0.35f || Toils)
            _body.Play("idle", blend: Flows ? 0.45f : -1f);
        else
        {
            float way = ahead < -0.3f * over ? -1f : 1f;
            if (over < 2.4f)
                _body.Play("walk", way * Mathf.Clamp(over / 1.5f, 0.6f, 1.6f), blend: Flows ? 0.45f : -1f);
            else
                _body.Play("run", way * Mathf.Clamp(over / 5.2f, 0.75f, 1.5f));
        }
        // Stone stays as it was made, even while it slides nearer.
        if (Does != Stance.Stone || !_posed)
            _body.Step(delta);
        Strafe(delta);
        Linger(delta);
        if (Astride && !_down)
            Astraddle(delta);
        _posed = true;
        if (Does == Stance.Stone != _statue)
            Under((_statue = !_statue) ? Spell.Stone : Spell.None);
        float tilt = Astride && Is(MoveFlags.Sprinting) ? -0.3f : Is(MoveFlags.Gliding) ? -0.35f : Is(MoveFlags.Climbing) ? -0.07f : 0f;
        // Stretched out they lie at the surface, not as deep as their feet were.
        float floats = Sits ? -0.38f : Does == Stance.Kneels ? -0.42f : Does == Stance.Dances ? 0.09f * Mathf.Abs(Mathf.Sin(_busy * 5.5f)) : Is(MoveFlags.Swimming) && _rides == null && _body.Clip == "swim" ? 0.8f : 0f;
        // Down and up again as fast as the legs fold
        _afloat = Turning ? Mathf.Lerp(_afloatFrom, floats, Mathf.SmoothStep(0f, 1f, _body.Easing)) : Mathf.MoveToward(_afloat, floats, delta * 1.5f);
        float grows = Deed.Size(_under);
        if (_grown != grows)
        {
            _grown = Mathf.MoveToward(_grown, grows, delta * 2.5f);
            PlaceName();
        }
        _beast?.Step(delta, over);
        _tilt = Mathf.Lerp(_tilt, tilt, 1f - Mathf.Exp(-10f * delta));
        _lean.Transform = new Transform3D(new Basis(Vector3.Right, _tilt).Scaled(Vector3.One * _size * _grown), new Vector3(0, _seat, 0f) + Vector3.Up * _afloat);
        // Whoever flies hangs from the bar by their arms, and their body sways a little below it.
        if (_glider != null)
        {
            var shoulders = GlobalTransform.AffineInverse() * _body.ToGlobal((_body.PoseOf(_leftArm).Origin + _body.PoseOf(_rightArm).Origin) / 2f);
            var wants = _glider.Position + BelowBar * _size - shoulders;
            _hangs = _hangs.Lerp(wants, _frozen ? 1f : 1f - Mathf.Exp(-9f * delta));
        }
        else
            _hangs *= Mathf.Exp(-9f * delta);
        _lean.Position += _hangs;
        if (_glider != null || _dangles.LengthSquared() > 1e-6f)
        {
            if (!_frozen)
                GliderModel.Swings(ref _dangles, ref _dangling, _glider is { } wing ? new Vector2(wing.Rotation.X * 0.5f, wing.Rotation.Z) : Vector2.Zero, _glider != null ? 3.4f : 9f, _glider != null ? 0.3f : 1f, delta);
            var bar = new Vector3(0f, BarHeight * _size, 0f);
            var about = new Basis(Vector3.Back, _dangles.Y) * new Basis(Vector3.Right, _dangles.X);
            _lean.Transform = new Transform3D(about, bar - about * bar) * _lean.Transform;
            if (_glider != null)
                foreach (int hip in new[] { _leftHip, _rightHip })
                    _body.Turn(hip, new Quaternion(Vector3.Back, Mathf.Clamp(-_dangling.Y * 0.16f, -0.2f, 0.2f)) * new Quaternion(Vector3.Right, Mathf.Clamp(-_dangling.X * 0.16f, -0.2f, 0.2f)));
        }
        _lean.Position += Leaning;
        // Whoever rides goes up and down with the back of the horse.
        if (_mount is HorseModel ridden)
            _lean.Position += ridden.Sways;
        // Close enough to the wall to reach it
        _lean.Position += Vector3.Forward * 0.04f * _clings;
        // Those who sit are as far above the seat as their legs are long.
        if (_rides != null && !Upright || Sits)
            _lean.Position += Vector3.Up * 0.52f * (1f - _size);
        Balance(delta);
        Dip(delta);
        if (_armsAway > 0f && !_down)
        {
            _body.Turn(_leftArm, new Quaternion(Vector3.Forward, _armsAway));
            _body.Turn(_rightArm, new Quaternion(Vector3.Forward, -_armsAway));
        }
        // Nobody can throw their heels up in a long robe. They would come out at its back.
        _reined = Mathf.MoveToward(_reined, _binds && _body.Clip is ("walk" or "run" or "jump") ? 1f : 0f, delta * 6f);
        if (_reined > 0f && _binds)
            foreach (var (hip, knee, foot) in new[] { (_leftHip, _leftKnee, _leftFoot), (_rightHip, _rightKnee, _rightFoot) })
            {
                // Shorter steps as well
                _body.Point(hip, knee, Vector3.Down, _reined * 0.35f);
                Vector3 at = _body.PoseOf(knee).Origin, thigh = at - _body.PoseOf(hip).Origin, shin = _body.PoseOf(foot).Origin - at;
                float bent = thigh.AngleTo(shin);
                if (bent > 0.35f)
                    _body.Point(knee, foot, thigh, _reined * (1f - (0.35f + (bent - 0.35f) * 0.2f) / bent));
            }
        if (Still)
            foreach (int bone in _straight)
                _body.Straighten(bone, 0.93f);
        if (Sits || _rides is { Form: { Kind: ObjectKind.Boat, Boat: BoatKind.Canoe } })
        {
            // It is too shallow for anything but legs stretched out.
            foreach (var (hip, knee, foot, side) in new[] { (_leftHip, _leftKnee, _leftFoot, -1f), (_rightHip, _rightKnee, _rightFoot, 1f) })
            {
                _body.Point(hip, knee, new Vector3(side * 0.12f, 0.32f, -1f));
                _body.Point(knee, foot, new Vector3(side * -0.05f, -0.42f, -1f));
            }
        }
        Steady(delta);
        if (Does is Stance.Dances or Stance.Works or Stance.Kneels || _toils > 0f)
            Busy(delta);
        Speak(delta);
        Tender(delta);
        if (!Astride)
            return;
        // Legs around whatever they ride
        _body.Point(_leftHip, _leftKnee, new Vector3(-0.72f, -0.55f, -0.42f));
        _body.Point(_rightHip, _rightKnee, new Vector3(0.72f, -0.55f, -0.42f));
        _body.Point(_leftKnee, _leftFoot, new Vector3(0.06f, -1f, 0.28f));
        _body.Point(_rightKnee, _rightFoot, new Vector3(-0.06f, -1f, 0.28f));
    }

    private float _gives, _bobs;

    /// <summary>
    /// Sits upright on whatever they ride, hands at its neck. The clip for sitting is of someone on a bench, who bends over and rubs their hands.
    /// Their back gives a little whenever the animal comes up, and the hands stay with it. Weapons and all else come on top of this.
    /// </summary>
    private void Astraddle(float delta)
    {
        var sways = (_mount as HorseModel)?.Sways ?? default;
        float rises = delta > 0f ? Mathf.Clamp((sways.Y - _bobs) / delta, -1.2f, 1.2f) : 0f;
        _bobs = sways.Y;
        _gives = Mathf.Lerp(_gives, rises, 1f - Mathf.Exp(-14f * delta));
        foreach (int bone in _straight.AsSpan(0, 6))
            _body.Straighten(bone, 1f);
        _breath += delta * 1.45f;
        float air = 0.014f * Mathf.Sin(_breath);
        // The head stays level while the back bends.
        _body.Turn(_straight[1], new Quaternion(Vector3.Right, -0.07f - 0.05f * _gives));
        _body.Turn(_chest, new Quaternion(Vector3.Right, air - 0.05f * _gives));
        _body.Turn(_straight[4], new Quaternion(Vector3.Right, 0.05f - air + 0.08f * _gives));
        foreach (var (arm, elbow, hand, side) in new[] { (_leftArm, _leftElbow, _leftHand, -1f), (_rightArm, _rightElbow, _rightHand, 1f) })
        {
            _body.Point(arm, elbow, new Vector3(side * 0.26f, -1f, -0.42f - 0.1f * _gives));
            // On a horse they hold on to its mane.
            _body.Point(elbow, hand, new Vector3(side * -0.3f, (_mount is HorseModel ? -0.42f : -0.28f) - 0.12f * _gives, -1f));
        }
    }

    /// <summary>Moves arms and legs for what they do, on top of the clip.</summary>
    private void Busy(float delta)
    {
        _busy += delta;
        void Arms(Vector3 left, Vector3 leftOn, Vector3 right, Vector3 rightOn, float share = 1f)
        {
            _body.Point(_leftArm, _leftElbow, left, share);
            _body.Point(_leftElbow, _leftHand, leftOn, share);
            _body.Point(_rightArm, _rightElbow, right, share);
            _body.Point(_rightElbow, _rightHand, rightOn, share);
        }
        // Up in front of them, ready for whatever comes next
        static Vector3 ReadyUpper(float side) => new(side * 0.3f, -0.95f, -0.32f);
        static Vector3 ReadyLower(float side) => new(side * -0.28f, 0.02f, -1f);
        switch (Does)
        {
            case Stance.Dances:
                // Both arms up, swaying from side to side
                float sway = Mathf.Sin(_busy * 5.5f);
                _body.Turn(_chest, new Quaternion(Vector3.Back, sway * 0.16f));
                Arms(new Vector3(-1f, 0.35f + sway * 0.4f, -0.2f), new Vector3(-0.35f + sway * 0.4f, 1f, -0.1f), new Vector3(1f, 0.35f - sway * 0.4f, -0.2f), new Vector3(0.35f + sway * 0.4f, 1f, -0.1f));
                break;
            case Stance.Free:
                Arms(ReadyUpper(-1f), ReadyLower(-1f), ReadyUpper(1f), ReadyLower(1f), Mathf.SmoothStep(0f, 1f, _toils));
                break;
            case Stance.Works when Deft:
                // Bent forward a little, one hand after the other
                float turns = Mathf.Sin(_busy * 3.1f) * _seeks, slow = Mathf.Sin(_busy * 1.3f) * _seeks;
                _body.Turn(_chest, new Quaternion(Vector3.Right, -0.08f - (0.22f + 0.06f * slow) * _seeks) * new Quaternion(Vector3.Up, turns * 0.1f));
                if (_seeks < 1f)
                    Arms(ReadyUpper(-1f), ReadyLower(-1f), ReadyUpper(1f), ReadyLower(1f));
                if (_seeks > 0f)
                    Arms(ReadyUpper(-1f).Lerp(new Vector3(-0.22f, -0.75f - 0.12f * turns, -0.75f), _seeks), ReadyLower(-1f).Lerp(new Vector3(0.22f, -0.12f - 0.2f * turns, -1f), _seeks), ReadyUpper(1f).Lerp(new Vector3(0.22f, -0.75f + 0.12f * turns, -0.75f), _seeks), ReadyLower(1f).Lerp(new Vector3(-0.22f, -0.12f + 0.2f * turns, -1f), _seeks));
                break;
            case Stance.Works:
                // Up slowly and down hard, bent over what lies before them
                float beat = _busy * 1.1f % 1f, up = beat < 0.65f ? Mathf.SmoothStep(0f, 1f, beat / 0.65f) : 1f - (beat - 0.65f) / 0.12f;
                up = Mathf.Max(0f, up);
                _body.Turn(_chest, new Quaternion(Vector3.Right, -0.32f + up * 0.22f));
                Arms(new Vector3(-0.25f, -0.75f, -0.75f), new Vector3(0.3f, -0.1f, -1f), new Vector3(0.25f, -0.9f + up * 1.2f, -0.6f), new Vector3(-0.1f, -0.5f + up * 1.5f, -0.9f + up * 0.6f));
                break;
            default:
                foreach (var (hip, knee, foot, side) in new[] { (_leftHip, _leftKnee, _leftFoot, -1f), (_rightHip, _rightKnee, _rightFoot, 1f) })
                {
                    _body.Point(hip, knee, new Vector3(side * 0.12f, -1f, -0.35f));
                    _body.Point(knee, foot, new Vector3(0f, -0.12f, 1f));
                }
                if (Deft)
                {
                    // Down to what lies on the ground before them
                    float puts = Mathf.Sin(_busy * 2.4f) * _seeks;
                    _body.Turn(_chest, new Quaternion(Vector3.Right, -0.25f - (0.3f + 0.12f * puts) * _seeks));
                    Arms(new Vector3(-0.2f, -0.8f, -0.6f), new Vector3(0.15f, -0.6f - 0.2f * puts, -0.8f), new Vector3(0.2f, -0.8f, -0.6f), new Vector3(-0.15f, -0.6f + 0.25f * puts, -0.8f));
                    break;
                }
                _body.Turn(_chest, new Quaternion(Vector3.Right, -0.3f - 0.2f * (0.5f + 0.5f * Mathf.Sin(_busy * 0.9f))));
                Arms(new Vector3(-0.2f, -0.8f, -0.5f), new Vector3(0.55f, 0.75f, -0.6f), new Vector3(0.2f, -0.8f, -0.5f), new Vector3(-0.55f, 0.75f, -0.6f));
                break;
        }
    }

    // --- Work ----------------------------------------------------------------------------------

    /// <summary>Whether they are at some work with both feet on the ground, or only step aside from it. Nothing of how people stand around is left then.</summary>
    private bool Toils => Flows && Deft && !Sits && !_down && _stands && _rides == null && (Does is Stance.Works or Stance.Kneels || Does == Stance.Free && _toils > 0f && new Vector2(_pace.X, _pace.Z).Length() is > 0.12f and var over && -_pace.Z < 0.6f * over);
    /// <summary>1 while they do, and 1 while their hands look for something rather than move it.</summary>
    private float _toils, _seeks, _idles;

    private struct Footing
    {
        /// <summary>In the world: where it stands or goes to, and where it came from.</summary>
        public Vector3 To, From;
        /// <summary>From 0 to 1 during a step.</summary>
        public float Way;
    }

    private readonly Footing[] _feet = new Footing[2];
    private float _twist, _twisting;

    /// <summary>Upright and still, as someone stands who works. What the body does then follows from the hands and feet.</summary>
    private void Steady(float delta)
    {
        bool toils = Toils;
        _toils = Mathf.MoveToward(_toils, toils ? 1f : 0f, delta * 2.4f);
        _idles = _handles > 0f || Does == Stance.Free ? 0f : _idles + delta;
        _seeks = Mathf.MoveToward(_seeks, _idles > 1f ? 1f : 0f, delta * 1.8f);
        if (_toils <= 0f)
            return;
        float share = Mathf.SmoothStep(0f, 1f, _toils);
        _body.Settle(_waist, share);
        foreach (int bone in _straight)
            _body.Straighten(bone, share);
        // Breath
        _body.Turn(_chest, new Quaternion(Vector3.Right, 0.012f * Mathf.Sin(_busy * 1.7f) * share));
    }

    /// <summary>
    /// Each foot stays where it stands until the body has gone too far from it, and then takes a step. The other one waits for that.
    /// </summary>
    private void Stepping(float delta)
    {
        if (_toils <= 0f || Does == Stance.Kneels || Sits)
        {
            _feet[0] = _feet[1] = default;
            return;
        }
        float share = Mathf.SmoothStep(0f, 1f, _toils);
        const float takes = 0.36f;
        // Knees a little bent, or they couldn't reach to the side
        _lean.Position += Vector3.Down * 0.035f * share;
        var pace = GlobalBasis * new Vector3(_pace.X, 0f, _pace.Z);
        var leans = GlobalBasis * new Vector3(_aims.X * 0.55f, 0f, _aims.Z * 0.35f);
        Vector3 Home(int i) => ToGlobal(new Vector3((i == 0 ? -0.135f : 0.135f) * _size, 0f, i == 0 ? -0.07f : 0.09f)) + leans;
        int most = -1;
        float far = 0.12f;
        for (int i = 0; i < 2; i++)
        {
            ref var foot = ref _feet[i];
            if (foot.To == default)
            {
                var stands = _body.ToGlobal(_body.PoseOf(i == 0 ? _leftFoot : _rightFoot).Origin);
                foot = new Footing { To = stands with { Y = GlobalPosition.Y }, From = stands with { Y = GlobalPosition.Y }, Way = 1f };
            }
            if (foot.Way < 1f)
            {
                foot.Way = Mathf.Min(1f, foot.Way + delta / takes);
                // It lands where the body will be by then.
                foot.To = foot.To.Lerp((Home(i) + pace * (takes * (1f - foot.Way) + 0.14f)) with { Y = GlobalPosition.Y }, 1f - Mathf.Exp(-12f * delta * (1f - foot.Way)));
                if (foot.Way >= 1f && IsInsideTree() && foot.From.DistanceTo(foot.To) > 0.15f)
                    Sounds.At("step-" + (Sounds.Underfoot?.Invoke(foot.To + Vector3.Up * 0.15f) ?? "grass"), foot.To, -12f);
            }
            else if (_feet[1 - i].Way >= 1f && foot.To.DistanceTo((Home(i) + pace * 0.14f) with { Y = GlobalPosition.Y }) is var off && off > far)
                (most, far) = (i, off);
        }
        if (most >= 0)
            _feet[most] = _feet[most] with { From = _feet[most].To, Way = 0.001f };
        // The weight is on the foot that stands.
        for (int i = 0; i < 2; i++)
            if (_feet[i].Way < 1f)
                _lean.Position += (ToLocal(_feet[1 - i].To) - ToLocal(Home(1 - i) - leans)) with { Y = 0f } * 0.12f * Mathf.Sin(_feet[i].Way * Mathf.Pi) * share + Vector3.Right * ((i == 0 ? 0.035f : -0.035f) * Mathf.Sin(_feet[i].Way * Mathf.Pi) * share);
        for (int i = 0; i < 2; i++)
        {
            var (hip, knee, ankle, side) = i == 0 ? (_leftHip, _leftKnee, _leftFoot, -1f) : (_rightHip, _rightKnee, _rightFoot, 1f);
            var foot = _feet[i];
            float lifts = Mathf.Sin(foot.Way * Mathf.Pi) * Mathf.Min(0.1f, 0.03f + foot.From.DistanceTo(foot.To) * 0.2f);
            var at = foot.From.Lerp(foot.To, HandMotion.Smooth(foot.Way)) + Vector3.Up * (lifts + _body.RestOf(ankle).Origin.Y * _body.GlobalBasis.Scale.Y);
            Grasp(hip, knee, ankle, _body.PoseOf(ankle).Origin.Lerp(_body.ToLocal(at), share), new Vector3(side * 0.25f, 0f, -1f), 0f);
            _body.Straighten(ankle, share);
            _body.Turn(ankle, new Quaternion(Vector3.Right, -0.35f * Mathf.Sin(foot.Way * Mathf.Pi) * share));
        }
    }

    // --- Goods ---------------------------------------------------------------------------------

    private ItemStack _borne;
    /// <summary>What they carry in both hands.</summary>
    public ItemStack Borne => _borne;
    private Node3D? _goods, _pack;
    /// <summary>1 while their hands are where the goods are, and while one is held out.</summary>
    private float _bears, _offers, _shows;

    /// <summary>Where what they carry in both hands is, in the world.</summary>
    public Vector3 BeforeThem => _lean.ToGlobal(Held);
    private static readonly Vector3 Held = new(0f, 1.12f, -0.4f);

    /// <summary>Gives them something to carry in both hands, before their chest.</summary>
    /// <param name="handed">Whether it flies between their hands and the table, where that is drawn already.</param>
    public void Bear(in ItemStack items, GameData data, bool handed)
    {
        if (items == _borne)
            return;
        _borne = items;
        if (_goods is { } old)
        {
            if (handed || !IsInsideTree())
                old.QueueFree();
            else
            {
                // Into the bag
                var away = old.CreateTween().SetParallel();
                away.TweenProperty(old, "position", Held + new Vector3(0f, -0.12f, -0.22f), 0.3f).SetTrans(Tween.TransitionType.Sine);
                away.TweenProperty(old, "scale", Vector3.One * 0.05f, 0.3f).SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.In);
                away.Chain().TweenCallback(Callable.From(old.QueueFree));
            }
        }
        _goods = null;
        if (items.Empty || items.Item >= data.Items.Count)
            return;
        _lean.AddChild(_goods = StallField.Shown(items, data, 0.62f));
        _goods.Position = Held;
        if (!IsInsideTree())
            return;
        if (handed)
        {
            _goods.Visible = false;
            _goods.CreateTween().TweenProperty(_goods, "visible", true, 0f).SetDelay(StallField.PicksUp(Does == Stance.Kneels));
            return;
        }
        (_goods.Position, _goods.Scale) = (Held + new Vector3(0f, -0.12f, -0.22f), Vector3.One * 0.05f);
        var comes = _goods.CreateTween().SetParallel();
        comes.TweenProperty(_goods, "position", Held, 0.4f).SetTrans(Tween.TransitionType.Sine);
        comes.TweenProperty(_goods, "scale", Vector3.One, 0.4f).SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
    }

    /// <summary>Puts a pack on their back, or takes it off.</summary>
    /// <param name="colors">Which two colors it has. See <see cref="Find.PaintOf"/>.</param>
    public void Shoulder((int Main, int Second)? colors)
    {
        if (colors != null == (_pack != null))
            return;
        _pack?.QueueFree();
        _pack = null;
        if (colors is not var (main, second))
            return;
        _lean.AddChild(_pack = CampModel.OnBack(main, second));
        _pack.Position = new Vector3(0f, 0.93f, 0.33f);
        if (!_posed || !IsInsideTree())
            return;
        // It is on its way up there first.
        _pack.Visible = false;
        _pack.CreateTween().TweenProperty(_pack, "visible", true, 0f).SetDelay(CampModel.PackSeconds);
    }

    private bool _hoists;

    /// <summary>Puts a folded stand under their right arm, or takes it from there.</summary>
    /// <param name="whose">The number of the caravan.</param>
    public void Hoist((int Main, int Second)? colors, uint whose)
    {
        if (colors != null == _hoists)
            return;
        _hoists = colors != null;
        _load?.QueueFree();
        _load = null;
        if (colors is not var (main, second))
            return;
        // Along the way they walk. The end that will stand on the ground is in front, and what will be its front is above, so that they only have to tip it down.
        _load = new CaseModel(whose, main, second) { Transform = new Transform3D(new Basis(Vector3.Back, 0.07f) * new Basis(Vector3.Back, Vector3.Down, Vector3.Right), new Vector3(0.37f, 0.92f, 0.02f)) };
        _lean.AddChild(_load);
        Again();
    }

    /// <summary>What their left and right hand have hold of, in the world.</summary>
    public (Vector3? Left, Vector3? Right) Handles;
    /// <summary>How many times as fast as usual their hands go there, for what is done in a moment.</summary>
    public float Haste = 1f;
    /// <summary>Whether they reach under something, and shouldn't bend over it.</summary>
    public bool Ducks;
    private readonly int _waist = -1;
    private float _eases = 0.45f;
    private bool _low;
    private struct Holding
    {
        /// <summary>What it holds or goes to, and how far it was from that when it set out.</summary>
        public Vector3 Wanted, Off;
        /// <summary>How fast that moves.</summary>
        public Vector3 Goes;
        /// <summary>Where the hand really was in the last frame, in the world and as seen from themselves when it let go.</summary>
        public Vector3 Is, Left;
        /// <summary>For how long it has been on its way, how long that takes, and 0 once it hangs down again.</summary>
        public float Since, Takes, Share;
    }

    private readonly Holding[] _hands = new Holding[2];
    private Vector3 _shifts;
    private readonly int _skull = -1;
    private float _stooping, _looks;
    private Vector3 _gaze;

    /// <summary>Follows something like a weight on a spring that never swings past it. There is no jerk, however that jumps.</summary>
    private static void Follow(ref float at, ref float speed, float to, float quick, float delta)
    {
        float off = at - to, more = (speed + quick * off) * delta, left = Mathf.Exp(-quick * delta);
        (speed, at) = ((speed - quick * more) * left, to + (off + more) * left);
    }

    private static void Follow(ref Vector3 at, ref Vector3 speed, Vector3 to, float quick, float delta)
    {
        Vector3 off = at - to, more = (speed + quick * off) * delta;
        float left = Mathf.Exp(-quick * delta);
        (speed, at) = ((speed - quick * more) * left, to + (off + more) * left);
    }
    /// <summary>1 while their hands are at something like that.</summary>
    private float _handles, _stoops;
    /// <summary>How far they shift their weight to reach it.</summary>
    private Vector3 _shift, _aims;
    /// <summary>How far their hands are from what they should be holding, or null if that is nothing.</summary>
    public float? Misses { get; private set; }
    /// <summary>The same as a way, as seen from themselves.</summary>
    public Vector3 Lacks { get; private set; }
    /// <summary>Where their hands and their head are in the world.</summary>
    public (Vector3 Left, Vector3 Right, Vector3 Head) Limbs => (_body.ToGlobal(_body.PoseOf(_leftHand).Origin), _body.ToGlobal(_body.PoseOf(_rightHand).Origin), _body.ToGlobal(_body.PoseOf(_skull).Origin));

    /// <summary>
    /// Whatever is moved leads, and the hands follow it. The body bends and shifts as far as they need to get there. Comes last, after everything
    /// else that moves the arms.
    /// </summary>
    private void Handle(float delta)
    {
        // The arm is around it, with the hand at its forward strap. Nobody bends down for that.
        bool tucked = _hoists && Handles is (null, null);
        if (tucked && _load is { } load)
            Handles.Right = load.ToGlobal(new Vector3(-0.12f, -0.03f, 0.12f));
        Misses = null;
        float leans = 6.5f * Haste, bends = 5f * Haste;
        bool any = Handles.Left != null || Handles.Right != null;
        _handles = Mathf.MoveToward(_handles, any ? 1f : 0f, delta * 1.5f * Haste);
        if (_handles <= 0f && _hands[0].Share <= 0f && _hands[1].Share <= 0f)
        {
            (_shift, _aims, _shifts, _stoops, _stooping, _looks, _gaze, _twist, _twisting) = (default, default, default, 0f, 0f, 0f, default, 0f, 0f);
            return;
        }
        // Down to what is low
        float high = (((Handles.Left ?? Handles.Right)?.Y + (Handles.Right ?? Handles.Left)?.Y) / 2f - GlobalPosition.Y) / GlobalBasis.Scale.Y ?? 1.3f;
        float top = (Mathf.Max(Handles.Left?.Y ?? -1e6f, Handles.Right?.Y ?? -1e6f) - GlobalPosition.Y) / GlobalBasis.Scale.Y;
        Follow(ref _stoops, ref _stooping, !any || tucked ? 0f : Ducks ? 0.35f : Mathf.Clamp((1.25f - high) * 0.9f + Mathf.Clamp(-_aims.Z * 1.2f, 0f, 0.5f) + (Does == Stance.Kneels ? 0.2f : 0f), -0.08f, Does == Stance.Kneels ? 1.12f : 1.1f), bends, delta);
        float share = Mathf.SmoothStep(0f, 1f, _handles);
        // The feet stay where they are. Hips and knees give way.
        Transform3D left = _body.PoseOf(_leftFoot), right = _body.PoseOf(_rightFoot);
        Vector3 moved = _lean.Position;
        _lean.Position += _shift * share;
        // They bend at the hips first, and the back does the rest.
        float bows = Mathf.Max(0f, _stoops * share);
        var legs = new[] { (_leftHip, _leftKnee, _leftFoot), (_rightHip, _rightKnee, _rightFoot) }.Select(l => (l, Thigh: _body.PoseOf(l.Item2).Origin - _body.PoseOf(l.Item1).Origin, Shin: _body.PoseOf(l.Item3).Origin - _body.PoseOf(l.Item2).Origin)).ToArray();
        _body.Turn(_waist, new Quaternion(Vector3.Right, -0.5f * bows));
        foreach (var (l, thigh, shin) in legs)
        {
            _body.Point(l.Item1, l.Item2, thigh);
            _body.Point(l.Item2, l.Item3, shin);
        }
        moved = _body.GlobalBasis.Inverse() * (GlobalBasis * (_lean.Position - moved));
        if (!Sits && Does != Stance.Kneels)
            foreach (var (hip, knee, foot, stood, side) in new[] { (_leftHip, _leftKnee, _leftFoot, left, -1f), (_rightHip, _rightKnee, _rightFoot, right, 1f) })
            {
                // On their toes for what is high
                float heels = Mathf.Max(0f, _shift.Y * share - 0.02f);
                Grasp(hip, knee, foot, stood.Origin - moved + Vector3.Up * heels, new Vector3(side * 0.25f, 0f, -1f), 0f);
                _body.Turn(foot, (new Quaternion(Vector3.Right, -Mathf.Min(0.7f, heels * 5f)) * stood.Basis.GetRotationQuaternion() * _body.PoseOf(foot).Basis.GetRotationQuaternion().Inverse()).Normalized());
            }
        _body.Turn(_chest, new Quaternion(Vector3.Right, bows > 0f ? -0.6f * bows : -_stoops * share));
        // Their shoulders turn toward what they do.
        var amid = tucked ? null : Handles is ({ } l1, { } r1) ? (l1 + r1) / 2f : Handles.Left ?? Handles.Right;
        var toward1 = amid is { } mid ? ToLocal(mid) - _shift : default;
        Follow(ref _twist, ref _twisting, amid == null ? 0f : Mathf.Clamp(-Mathf.Atan2(toward1.X, Mathf.Max(0.25f, -toward1.Z)) * 0.5f, -0.65f, 0.65f), 5.5f, delta);
        _body.Turn(_chest, new Quaternion(Vector3.Up, _twist * share));
        // How far each hand is from where it has to be soon, if they stood up straight. The body needs that long to follow.
        var (needs, arms) = (new Vector3[2], new float[2]);
        for (int i = 0; i < 2; i++)
        {
            var (arm, elbow, hand, side) = i == 0 ? (_leftArm, _leftElbow, _leftHand, -1f) : (_rightArm, _rightElbow, _rightHand, 1f);
            ref var it = ref _hands[i];
            Vector3 shoulder = _body.PoseOf(arm).Origin, now = _body.PoseOf(hand).Origin;
            float reach = shoulder.DistanceTo(_body.PoseOf(elbow).Origin) + _body.PoseOf(elbow).Origin.DistanceTo(now) + 0.07f;
            if ((i == 0 ? Handles.Left : Handles.Right) is { } at)
            {
                Vector3 way = _body.ToLocal(at) - shoulder;
                bool near = way.Length() < reach + (it.Share > 0f ? 0.65f : 0.5f) + (Does == Stance.Kneels ? 0.45f : 0f);
                // It sets out from where it is, and takes as long as that is far. Once there, it stays on it, however that moves.
                bool jumps = it.Wanted.DistanceTo(at) > 0.05f && it.Wanted.DistanceTo(at - it.Goes * delta) > 0.05f;
                if (near && (it.Share < 1f || jumps) && (it.Share > 0f ? it.Is : _body.ToGlobal(now)) is var begins)
                    (it.Off, it.Since, it.Takes) = (begins - at, 0f, HandMotion.Reach(begins.DistanceTo(at)) / Haste);
                if (near)
                    (it.Goes, it.Wanted) = (jumps || delta <= 0f ? default : it.Goes.Lerp((at - it.Wanted) / delta, 1f - Mathf.Exp(-20f * delta)), at);
                it.Share = near ? 1f : Mathf.MoveToward(it.Share, 0f, delta * 1.5f);
                var soon = _body.ToLocal(at + (it.Goes * (2f / leans)).LimitLength(0.45f)) - (shoulder - moved);
                if (near && !tucked)
                    (needs[i], arms[i]) = (GlobalBasis.Inverse() * (_body.GlobalBasis * soon), reach * 0.92f * _body.GlobalBasis.Scale.Y / GlobalBasis.Scale.Y);
            }
            else
                it.Share = Mathf.MoveToward(it.Share, 0f, delta * 1.5f);
            it.Since += delta;
            if (it.Share <= 0f)
                continue;
            float yet = it.Takes <= 0f ? 0f : 1f - HandMotion.Smooth(it.Since / it.Takes);
            // Once it has let go it comes along with them.
            bool free = it.Share < 1f;
            var to = _body.ToLocal(free ? ToGlobal(it.Left) : it.Wanted + it.Off * yet);
            Grasp(arm, elbow, hand, now.Lerp(to, Mathf.SmoothStep(0f, 1f, it.Share)), new Vector3(side * 0.9f, -0.9f, 0.25f), free ? 0f : 0.07f * (1f - yet));
            it.Is = _body.ToGlobal(_body.PoseOf(hand).Origin);
            if (!free)
                it.Left = ToLocal(it.Is);
            // Hands that are still on their way to the next thing move nothing yet.
            if (it.Share >= 1f && it.Since >= it.Takes && Mathf.Max(0f, _body.PoseOf(hand).Origin.DistanceTo(_body.ToLocal(it.Wanted)) - 0.07f) is var off && off >= (Misses ?? 0f))
                (Misses, Lacks) = (off, GlobalBasis.Inverse() * (it.Wanted - _body.ToGlobal(_body.PoseOf(hand).Origin)));
        }
        // To where both hands can get there, or as near to that as they can go
        Vector3 Within(Vector3 aims) => new(Mathf.Clamp(aims.X, -0.35f, 0.35f), Sits || Does == Stance.Kneels ? 0f : Mathf.Clamp(aims.Y, Ducks ? -0.6f : Mathf.Lerp(-0.55f, -0.13f, Mathf.SmoothStep(0.6f, 1.05f, high)), top > 1.55f ? 0.18f : 0.05f), Mathf.Clamp(aims.Z, Ducks ? -0.15f : Does == Stance.Kneels ? -0.7f : -0.38f, 0.12f));
        var most = Vector3.Zero;
        for (int pass = 0; pass < 6; pass++)
            for (int i = 0; i < 2; i++)
                if (arms[i] > 0f && needs[i] - most is var way && way.Length() > arms[i])
                    most = Within(most + way * (1f - arms[i] / way.Length()));
        _aims = most;
        Follow(ref _shift, ref _shifts, most, leans, delta);
        // They look at what they do.
        if (_skull < 0)
            return;
        _looks = Mathf.MoveToward(_looks, any && !tucked ? 1f : 0f, delta * 1.8f);
        if (any && !tucked)
        {
            var sees = Handles is ({ } l, { } r) ? (l + r) / 2f : Handles.Left ?? Handles.Right!.Value;
            _gaze = _gaze == default ? sees : _gaze.Lerp(sees, 1f - Mathf.Exp(-5f * delta));
        }
        var head = _body.PoseOf(_skull);
        Vector3 ahead = head.Basis.GetRotationQuaternion() * _body.RestOf(_skull).Basis.GetRotationQuaternion().Inverse() * Vector3.Forward, toward = (_body.ToLocal(_gaze) - head.Origin).Normalized();
        float turned = ahead.AngleTo(toward);
        if (turned > 0.01f && turned < 3f)
            _body.Turn(_skull, new Quaternion(ahead.Cross(toward).Normalized(), Mathf.Min(turned * 0.7f, 0.75f) * Mathf.SmoothStep(0f, 1f, _looks)));
    }

    /// <summary>Hands that carry goods, or are held out for some.</summary>
    private void Tender(float delta)
    {
        _bears = Mathf.MoveToward(_bears, _goods != null ? 1f : 0f, delta * (Flows ? 2.2f : 5f));
        _offers = Mathf.MoveToward(_offers, Reaches ? 1f : 0f, delta * 1.8f);
        _shows = Mathf.MoveToward(_shows, Shows ? 1f : 0f, delta * 1.8f);
        _grip.Visible = _strap.Visible = _goods == null && !_hoists && !Deft && _glider == null;
        if (_bears > 0f)
            foreach (var (arm, elbow, hand, side) in new[] { (_leftArm, _leftElbow, _leftHand, -1f), (_rightArm, _rightElbow, _rightHand, 1f) })
                Grasp(arm, elbow, hand, _body.PoseOf(hand).Origin.Lerp(_body.ToLocal(_lean.ToGlobal(Held + new Vector3(side * 0.15f, -0.06f, 0.04f))), Mathf.SmoothStep(0f, 1f, _bears)), new Vector3(side * 0.8f, -1f, 0.3f), 0.08f * Mathf.SmoothStep(0f, 1f, _bears));
        if (_offers <= 0f)
            return;
        // Leans forward, palm up
        float out_ = Mathf.SmoothStep(0f, 1f, _offers);
        float both = Mathf.SmoothStep(0f, 1f, _shows);
        _body.Turn(_chest, new Quaternion(Vector3.Right, Mathf.Lerp(-0.22f, -0.06f, both) * out_));
        Grasp(_rightArm, _rightElbow, _rightHand, _body.PoseOf(_rightHand).Origin.Lerp(_body.ToLocal(_lean.ToGlobal(new Vector3(0.16f, 0.93f, -0.68f).Lerp(new Vector3(0.27f, 1.02f, -0.5f), both))), out_), new Vector3(0.6f, -1f, 0.2f), 0.08f * out_);
        if (both > 0f)
            Grasp(_leftArm, _leftElbow, _leftHand, _body.PoseOf(_leftHand).Origin.Lerp(_body.ToLocal(_lean.ToGlobal(new Vector3(-0.27f, 1.12f, -0.48f))), both), new Vector3(-0.6f, -1f, 0.2f), 0.08f * both);
    }

    // --- Walls ---------------------------------------------------------------------------------

    /// <summary>Tells where a line first meets something solid.</summary>
    public static Func<Vector3, Vector3, Vector3?>? Solid { get; set; }

    /// <summary>How far someone gets while one hand holds on, reaches for the next hold and takes it, and which share of that way it holds on.</summary>
    private const float Haul = 1.12f, Grips = 0.6f;
    /// <summary>How far they got since the last frame, as seen from themselves.</summary>
    private Vector3 _went;
    /// <summary>How many times each hand and foot took hold, and 1 while they climb.</summary>
    private float _hauls, _clings;
    /// <summary>Which way along the wall they climb.</summary>
    private Vector2 _wall = new(0f, 1f);
    private readonly float[] _deep = [0.35f, 0.35f, 0.35f, 0.35f];

    /// <summary>
    /// Hands and feet take hold of the wall and stay there while the body moves past, whichever way it goes and however fast. A hand goes with the foot
    /// of the other side.
    /// </summary>
    private void Cling(float delta)
    {
        var went = new Vector2(_went.X, _went.Y);
        _went = default;
        bool climbs = (_flags & MoveFlags.Climbing) != 0 && !_down && _rides == null;
        _clings = Mathf.MoveToward(_clings, climbs ? 1f : 0f, delta * 7f);
        if (_clings <= 0f)
            return;
        float size = _size * Large, way = went.Length();
        if (climbs && way > 1e-4f)
        {
            _wall = _wall.Lerp(went / way, 1f - Mathf.Exp(-10f * delta));
            _hauls = Mathf.PosMod(_hauls + way / (Haul * size), 1f);
        }
        // The clip is of someone in the middle of a pull, who is bent and turned to one side. They face the wall instead, close to it, and look up a little.
        foreach (int bone in _straight.AsSpan(0, 6))
            _body.Straighten(bone, _clings);
        _body.Settle(_straight[0], _clings);
        // The shoulders follow the hand that reaches, and the hips the foot of the other side. Both sides do the same.
        float turns = Mathf.Cos(_hauls * Mathf.Tau) * _clings;
        _body.Turn(_straight[0], new Quaternion(Vector3.Back, -0.05f * turns) * new Quaternion(Vector3.Up, 0.07f * turns));
        _body.Turn(_chest, new Quaternion(Vector3.Up, -0.2f * turns) * new Quaternion(Vector3.Back, 0.07f * turns));
        _body.Turn(_straight[4], new Quaternion(Vector3.Up, 0.1f * turns) * new Quaternion(Vector3.Right, 0.22f * _clings));
        for (int i = 0; i < 4; i++)
        {
            bool hand = i < 2;
            float side = i % 2 == 0 ? -1f : 1f, part = Mathf.PosMod(_hauls + (i is 0 or 3 ? 0f : 0.5f), 1f);
            // It moves back as fast as the body goes forward, so it stays where it is. Then it goes ahead, off the wall.
            float reach = part / Grips, off = 0f;
            float along = Haul * Grips * (part < Grips ? 0.5f - reach : Mathf.SmoothStep(0f, 1f, reach = (part - Grips) / (1f - Grips)) - 0.5f);
            if (part >= Grips)
                off = 0.13f * Mathf.Sin(reach * Mathf.Pi);
            var at = new Vector3(side * (hand ? 0.25f : 0.17f) + _wall.X * along * 0.7f, (hand ? 1.5f : 0.45f) + _wall.Y * along, 0f) * size;
            float deep = 0.35f;
            if (Solid != null && IsInsideTree() && Solid(ToGlobal(at + new Vector3(0f, 0f, 0.1f)), ToGlobal(at + new Vector3(0f, 0f, -0.9f))) is { } found)
                deep = Mathf.Clamp(-ToLocal(found).Z, 0.15f, 0.7f);
            _deep[i] = Mathf.Lerp(_deep[i], deep, 1f - Mathf.Exp(-14f * delta));
            var there = _body.ToLocal(ToGlobal(at with { Z = -_deep[i] + off + (hand ? 0.02f : 0.12f) }));
            var (upper, middle, end) = i switch { 0 => (_leftArm, _leftElbow, _leftHand), 1 => (_rightArm, _rightElbow, _rightHand), 2 => (_leftHip, _leftKnee, _leftFoot), _ => (_rightHip, _rightKnee, _rightFoot) };
            Grasp(upper, middle, end, _body.PoseOf(end).Origin.Lerp(there, _clings), hand ? new Vector3(side * 0.9f, -0.7f, 0.4f) : new Vector3(side * 0.7f, 0.5f, -0.6f), hand ? 0.08f : 0f);
        }
    }

    // --- Ledges --------------------------------------------------------------------------------

    /// <summary>Tells how far above someone's feet the ledge is that they can get their hands onto, from where they are in the world and which way they look.</summary>
    public static Func<Vector3, float, float?>? LedgeOver { get; set; }

    /// <summary>For pictures: how far above their feet a ledge is, wherever they are.</summary>
    public float? Below { get; set; }

    /// <summary>How high the ledge is that they hold on to, where they are.</summary>
    private float _ledge;
    /// <summary>1 while their hands are on it, and for how much longer whoever let go of it counts as getting onto it.</summary>
    private float _holds, _topped;

    /// <summary>Climbers put their hands on the ledge once they reach it, and leave them there until they have pushed themselves up over it.</summary>
    private void Vault(float delta)
    {
        bool climbs = (_flags & MoveFlags.Climbing) != 0;
        if (climbs && IsInsideTree() && _was is { } at && (Below ?? LedgeOver?.Invoke(GlobalPosition, GlobalRotation.Y)) is { } found)
            _ledge = at.Y + found;
        else if (climbs)
            _ledge = float.NegativeInfinity;
        float over = _was is { } feet ? _ledge - feet.Y : float.NegativeInfinity;
        bool holds = over is > 0.35f and < 3f && !_down && _rides == null && (climbs || !_stands);
        _holds = Mathf.MoveToward(_holds, holds ? 1f : 0f, delta * (holds ? 9f : 6f));
        // Getting onto it is a step, not a jump.
        _topped = holds ? 0.4f : Mathf.MoveToward(_topped, 0f, delta);
        if (_holds <= 0f || !float.IsFinite(over))
            return;
        // One knee comes up onto it, and the back bends over it.
        float up = Mathf.SmoothStep(1.35f, 0.6f, over) * _holds;
        if (up > 0f)
        {
            _body.Turn(_chest, new Quaternion(Vector3.Right, -0.8f * up));
            // Not in a long robe, where the knee would come out at the front.
            if (_binds)
                up *= 0.35f;
            _body.Point(_leftHip, _leftKnee, new Vector3(-0.12f, 0.25f, -1f), up);
            _body.Point(_leftKnee, _leftFoot, new Vector3(0f, -1f, 0.35f), up);
            _body.Point(_rightHip, _rightKnee, new Vector3(0.06f, -1f, 0.1f), up);
            _body.Point(_rightKnee, _rightFoot, new Vector3(0f, -1f, 0.25f), up);
        }
        foreach (var (arm, elbow, hand, side) in new[] { (_leftArm, _leftElbow, _leftHand, -1f), (_rightArm, _rightElbow, _rightHand, 1f) })
        {
            var there = _body.ToLocal(ToGlobal(new Vector3(side * 0.24f, over - 0.04f, -Locomotion.CapsuleRadius - 0.12f)));
            Grasp(arm, elbow, hand, _body.PoseOf(hand).Origin.Lerp(there, Mathf.SmoothStep(0f, 1f, _holds)), new Vector3(side * 0.8f, -0.3f, 0.5f));
        }
    }

    // --- Arms ----------------------------------------------------------------------------------

    private bool _weapon, _bow, _staff, _winding, _guarding, _large;
    /// <summary>1 while a weapon is held up to strike, and while guarding.</summary>
    private float _raised, _guard;
    private Node3D? _tool, _shield;
    private ushort? _held;
    private Find _find;
    /// <summary>1 at the start of a swing, 0 when there is none.</summary>
    private float _swing;
    private const float SwingSeconds = 0.42f, SecondsBetweenSwings = Locomotion.AttackTicks * SimConfig.TickDelta;
    /// <summary>Time until a held button swings again.</summary>
    private float _untilNext;
    /// <summary>How much each arm is turned by hand instead of by a clip.</summary>
    private float _rightShare, _leftShare;

    /// <summary>Starts a swing with fists or a tool, unless one is under way. The next follows as long after this one as real attacks do. For weapons see <see cref="Strikes"/>.</summary>
    public void Swing()
    {
        if (_weapon || _fists)
            return;
        _untilNext = SecondsBetweenSwings;
        _swing = _swing > 0f ? _swing : 1f;
        // Someone who stands in water hits that too.
        if (!IsInsideTree())
            return;
        if (!_bow)
            Sounds.At("swing", GlobalPosition + Vector3.Up * 1.3f, -4f);
        Ripples.Hit(GlobalPosition + GlobalBasis * new Vector3(0f, 0f, -0.9f), 3f, 0.25f, deep: 1.6f);
    }

    private void Reach(float delta)
    {
        // Up over the shoulder, then down hard. A bow is held out in front instead.
        const float rest = 0.5f;
        float high = _bow || _large ? 1.55f : 2.6f, done = 1f - _swing;
        _raised = Mathf.MoveToward(_raised, _winding && !_weapon ? 1f : 0f, delta * 8f);
        _guard = Mathf.MoveToward(_guard, _guarding && !_weapon ? 1f : 0f, delta * 10f);
        bool strikes = _swing > 0f;
        // Behind the shield if there is one, or else with the weapon across the chest.
        float across = _shield == null ? _guard : 0f;
        float right = !strikes ? Mathf.Lerp(Mathf.Lerp(rest, high, _raised), 1.15f, across)
            : done < 0.4f ? Mathf.Lerp(rest, 2.6f, done / 0.4f) : Mathf.Lerp(2.6f, 0.55f, Mathf.Min(1f, (done - 0.4f) / 0.3f));
        bool gun = _bow || _large;
        float wanted = _load != null && !Flows || strikes || _raised > 0f || across > 0f ? 1f : _staff || _large ? 0.75f : 0f;
        _rightShare = Mathf.MoveToward(_rightShare, wanted, delta * (strikes ? 14f : 7f));
        float left = _bow && _raised > 0f ? _raised : _shield != null ? _guard : across;
        _leftShare = Mathf.MoveToward(_leftShare, left > 0f ? 1f : 0f, delta * 9f);
        if (_down || _glider != null)
            _rightShare = _leftShare = 0f;

        // The body turns into a blow.
        float twist = strikes ? done < 0.4f ? done / 0.4f * -0.3f : Mathf.Lerp(-0.3f, 0.4f, Mathf.Min(1f, (done - 0.4f) / 0.3f)) * Mathf.Min(1f, _swing * 4f) : -0.3f * _raised * (gun ? 0f : 1f);
        if (twist != 0f && !_down)
            _body.Turn(_chest, new Quaternion(Vector3.Up, twist));

        var turn = _load != null ? new Basis(Vector3.Right, 2.5f) : Basis.FromEuler(new Vector3(right, across * 1.1f, 0));
        float bend = _load != null ? 0.9f : gun ? 0f : 0.35f;
        Bend(_rightArm, _rightElbow, _rightHand, turn, bend, 0.05f, _rightShare);
        Hand(_grip, _rightElbow, _rightHand, turn, _rightShare, 0.07f);
        _gripTurn = turn;

        turn = Basis.FromEuler(_bow ? new Vector3(1.35f, -0.6f, 0) : _shield != null ? new Vector3(1.25f, -0.75f, 0) : new Vector3(0.95f, -0.7f, 0));
        Bend(_leftArm, _leftElbow, _leftHand, turn, 0.45f, -0.05f, _leftShare);
        Hand(_strap, _leftElbow, _leftHand, turn, _leftShare, -0.08f);
        _strapTurn = turn;
        _swing = Mathf.MoveToward(_swing, 0f, delta / SwingSeconds);
        _untilNext -= delta;
    }

    private Basis _gripTurn, _strapTurn;

    /// <summary>What they hold stays in the hands while these are still on their way somewhere.</summary>
    private void Follow()
    {
        Hand(_grip, _rightElbow, _rightHand, _gripTurn, _rightShare, 0.07f);
        Hand(_strap, _leftElbow, _leftHand, _strapTurn, _leftShare, -0.08f);
    }

    /// <summary>Puts both hands on the oars, or on whatever else moves the boat.</summary>
    private void Row(BoatModel boat)
    {
        var (left, right) = boat.Hands;
        Grasp(_leftArm, _leftElbow, _leftHand, _body.ToLocal(boat.ToGlobal(left)), new Vector3(-0.5f, -1f, 0.3f));
        Grasp(_rightArm, _rightElbow, _rightHand, _body.ToLocal(boat.ToGlobal(right)), new Vector3(0.5f, -1f, 0.3f));
    }

    /// <summary>Bends an arm so that its hand gets to a place, or as close as it can.</summary>
    /// <param name="bent">Where the elbow goes when the arm is not stretched.</param>
    /// <param name="fingers">What the fingers hold is this much further than the wrist.</param>
    private void Grasp(int arm, int elbow, int hand, Vector3 to, Vector3 bent, float fingers = 0.08f)
    {
        Vector3 shoulder = _body.PoseOf(arm).Origin, middle = _body.PoseOf(elbow).Origin, way = to - shoulder;
        float upper = shoulder.DistanceTo(middle), lower = middle.DistanceTo(_body.PoseOf(hand).Origin), far = way.Length();
        // Neither further than it is long, nor closer than the joint in the middle lets it
        var (least, most) = Span(upper, lower, arm == _leftHip || arm == _rightHip ? KneeShuts : ElbowShuts);
        far = Mathf.Clamp(far, least, most);
        way = way.Normalized();
        far = Mathf.Max(far - fingers, least);
        float along = (upper * upper - lower * lower + far * far) / (2f * far), aside = Mathf.Sqrt(Mathf.Max(0f, upper * upper - along * along));
        Vector3 bends = shoulder + way * along + (bent - way * bent.Dot(way)).Normalized() * aside;
        _body.Point(arm, elbow, bends - shoulder);
        _body.Point(elbow, hand, shoulder + way * far - bends);
    }

    /// <summary>Points an arm somewhere. Without a turn it hangs down.</summary>
    /// <param name="bend">How much further the lower arm turns.</param>
    private void Bend(int arm, int elbow, int hand, in Basis turn, float bend, float outward, float share)
    {
        if (share <= 0f)
            return;
        _body.Point(arm, elbow, turn * new Vector3(outward * 3f, -1f, 0), share);
        _body.Point(elbow, hand, turn * (new Basis(Vector3.Right, bend) * new Vector3(outward, -1f, 0)), share);
    }

    /// <summary>Puts what someone holds where the hand is, pointing away from the lower arm at a right angle.</summary>
    private void Hand(Node3D grip, int elbow, int hand, in Basis turn, float share, float further)
    {
        Vector3 from = _body.PoseOf(elbow).Origin, to = _body.PoseOf(hand).Origin, up = (from - to).Normalized();
        Vector3 side = Vector3.Right.Lerp(turn.X, share);
        side = (side - up * side.Dot(up)).Normalized();
        grip.Transform = new Transform3D(new Basis(side, up, side.Cross(up)), to - up * further);
    }

    // --- Things in hand ------------------------------------------------------------------------

    /// <summary>Which model shows an item in hand, and how it lies there.</summary>
    private static (string Model, Color Tint, float Glow)? ModelOf(ItemKind kind)
    {
        (string, Color, float)? One(string model, Color? tint = null, float glow = 0f) => (model, tint ?? Colors.White, glow);
        return kind.Id switch
        {
            "stone_axe" => One("axe-stone"), "iron_axe" => One("axe-iron"), "stone_pick" => One("pick-stone"), "iron_pick" => One("pick-iron"),
            "stone_shovel" => One("shovel"), "stone_hammer" => One("hammer"), "club" => One("club"),
            "stone_spear" => One("spear-stone"), "fang_spear" => One("spear-stone", new Color(1f, 0.96f, 0.82f)), "iron_spear" => One("spear-iron"),
            "stone_sword" => One("sword-stone"), "iron_sword" => One("sword-iron"), "sky_sword" => One("sword-sky", glow: 0.35f), "found_blade" => One("sword-iron"), "glass_blade" => One("sword-stone", new Color(0.42f, 0.36f, 0.62f), 0.2f),
            "bow" => One("bow"), "matchlock" or "loaded_matchlock" => One("matchlock"), "grapple" => One("grapple"),
            _ when kind.Rocket || kind.Flute || kind.Snow => One(kind.Id),
            "staff_fire" => One("staff", new Color(1f, 0.55f, 0.4f), 0.5f), "staff_wind" => One("staff", new Color(0.6f, 1f, 0.85f), 0.5f),
            "staff_ward" => One("staff", new Color(0.65f, 0.75f, 1f), 0.5f), "staff_leap" => One("staff", new Color(1f, 0.9f, 0.5f), 0.5f),
            _ => null,
        };
    }

    /// <summary>A tool or weapon as it lies in the hand, or null if a picture has to do. -Z is where a blade points.</summary>
    public static Node3D? InHand(ItemKind kind, float cord = 0.004f)
    {
        if (kind.Find.Made)
        {
            var found = new Node3D();
            found.AddChild(new MeshInstance3D { Mesh = kind.Toy ? Trinkets.Toy(kind.Find) : Blades.Of(kind.Find) });
            return found;
        }
        if (ModelOf(kind) is not { } look)
            return null;
        var all = new Node3D();
        var model = Arts.Model(look.Model);
        all.AddChild(model);
        model.SetInstanceShaderParameter("tint", look.Tint);
        model.SetInstanceShaderParameter("glow", look.Glow);
        bool large = kind.Loads != null || kind.Bow is { Gun: true };
        if (large)
            // Held along the arm once that points ahead, like a bow
            model.RotationDegrees = new Vector3(-90, 0, 0);
        else if (kind.Bow != null)
            all.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = cord, BottomRadius = cord, Height = 1.38f, RadialSegments = 3, Rings = 1 }, MaterialOverride = Arts.Stuff("canvas", new Color(1.3f, 1.25f, 1.15f), 0.2f),
                Position = new Vector3(0, 0.16f, 0), RotationDegrees = new Vector3(90, 0, 0),
            });
        return all;
    }

    /// <summary>Which model is worn on the head or the arm, or null for clothes.</summary>
    public static string? OnBody(ItemKind kind) => kind.Id switch
    {
        "shell_shield" => "shield-shell", "iron_shield" => "shield-iron", "wooden_shield" => "shield-wood",
        "straw_hat" => "hat-straw", "reed_mask" => "mask-reed", "hide_cap" => "cap-hide", "scale_cap" => "cap-scale", "sky_cap" => "cap-sky", "iron_cap" => "cap-iron", _ => null,
    };

    private Spell _under;
    /// <summary>How large a power makes them now, and the animal that they are instead, if any.</summary>
    private float _grown = 1f;
    private BeastModel? _beast;
    private bool _shines;

    /// <summary>What someone looks like that others did something to.</summary>
    private static Color? Tint(Hex hex) => hex switch
    {
        Hex.Slowed => new(0.55f, 0.7f, 0.9f, 0.35f), Hex.Frozen => new(0.6f, 0.9f, 1f, 0.75f), Hex.Rooted => new(0.4f, 0.65f, 0.25f, 0.45f), Hex.Heavy => new(0.35f, 0.28f, 0.55f, 0.5f), Hex.Adrift => new(0.85f, 0.75f, 1f, 0.4f),
        Hex.Confused => new(1f, 0.5f, 0.95f, 0.4f), Hex.Silenced => new(0.45f, 0.45f, 0.75f, 0.45f), Hex.Blind => new(0.12f, 0.08f, 0.2f, 0.6f), Hex.Weak => new(0.6f, 0.72f, 0.35f, 0.45f), Hex.Marked => new(1f, 0.85f, 0.3f, 0.55f),
        Hex.Slippery => new(0.8f, 0.97f, 1f, 0.3f), _ => null,
    };

    private void Cover(Material? over)
    {
        void Each(Node node)
        {
            if (node is MeshInstance3D mesh)
                mesh.MaterialOverlay = over;
            foreach (var child in node.GetChildren())
                Each(child);
        }
        Each(_body);
        if (_beast != null)
            Each(_beast);
    }

    private float _untouchable;
    private ShaderMaterial? _rim;

    /// <summary>A rim of light around someone who parried, for as long as nothing hurts them.</summary>
    /// <param name="seconds">From now on.</param>
    public void Untouchable(float seconds)
    {
        _untouchable = Mathf.Max(_untouchable, seconds);
        // What a power does to them shows more.
        if (_under != Spell.None || _shines)
            return;
        _rim ??= new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/untouchable.gdshader") };
        _rim.SetShaderParameter("strength", 1f);
        Cover(_rim);
    }

    private void FadeRim(float delta)
    {
        if (_untouchable <= 0f)
            return;
        _untouchable -= delta;
        // Dims in the last moments, so that both see it end
        _rim?.SetShaderParameter("strength", Mathf.Clamp(_untouchable / 0.2f, 0f, 1f));
        if (_untouchable <= 0f && _under == Spell.None && !_shines)
            Cover(null);
    }

    /// <summary>Lets them be seen through walls, or no more.</summary>
    /// <param name="seen">Whether whoever plays sees everyone like that right now.</param>
    public void Shine(bool seen)
    {
        if (seen == _shines)
            return;
        _shines = seen;
        var deed = _under;
        _under = Spell.None;
        Under(deed);
        if (seen && deed == Spell.None)
            _over = Through(new Color(1f, 0.88f, 0.4f, 0.4f));
        else if (deed == Spell.None)
            _over = null;
        Again();
    }

    private static StandardMaterial3D Through(Color color) => new() { AlbedoColor = color, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, NoDepthTest = true };

    /// <summary>Shows what a power of theirs does to them right now: they turn to stone, or shine.</summary>
    public void Under(Spell deed)
    {
        if (deed == _under)
            return;
        var before = _under;
        _under = deed;
        var hex = Deed.HexOf(deed);
        var over = deed switch
        {
            Spell.Stone => new StandardMaterial3D { AlbedoTexture = Arts.Picture("rock-grey"), AlbedoColor = new Color(1.9f, 1.9f, 2f, 0.93f), Uv1Triplanar = true, Uv1Scale = Vector3.One * 1.5f, Roughness = 1f, Transparency = BaseMaterial3D.TransparencyEnum.Alpha },
            Spell.Feather => Sheen(new Color(1f, 1f, 1f, 0.45f)), Spell.Tread => Sheen(new Color(0.35f, 0.8f, 1f, 0.35f)), Spell.Shade => Sheen(new Color(0.12f, 0.08f, 0.22f, 0.7f)), Spell.Fury => Sheen(new Color(1f, 0.15f, 0.08f, 0.2f)),
            Spell.Leech => Sheen(new Color(0.7f, 0.05f, 0.2f, 0.2f)), Spell.Bounce => Sheen(new Color(1f, 0.45f, 0.75f, 0.3f)), Spell.Swift or Spell.Skate or Spell.Skywalk or Spell.Soar => Sheen(new Color(1f, 1f, 0.8f, 0.08f)),
            _ when hex == Hex.Marked || _shines => Through(Tint(hex) ?? new Color(1f, 0.88f, 0.4f, 0.4f)), _ when Tint(hex) is { } tint => Sheen(tint with { A = tint.A * (hex == Hex.Frozen ? 1f : 0.6f) }), _ => null,
        };
        if (Deed.Beast(deed) != Deed.Beast(before))
        {
            _beast?.QueueFree();
            _beast = null;
            if (Deed.Beast(deed) is { } kind)
                AddChild(_beast = new BeastModel(kind) { Scale = Vector3.One * (kind == CreatureKind.Rabbit ? 1.2f : 1f) });
        }
        _lean.Visible = _beast == null && Known;
        _over = over;
        Again();
        Burn(deed == Spell.Thrust);
        if (deed == Spell.Thrust && _engine == EngineDoes.Kick)
            Sounds.At("engine-kick", _grip.GlobalPosition);
        static StandardMaterial3D Sheen(Color color) => new() { AlbedoColor = color, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha };
    }

    /// <summary>What lies over all of them now because of a power.</summary>
    private Material? _over;
    private bool _faded, _covered;

    /// <summary>Does to all of them what a power does to how they look. Whatever they put on or take in hand later needs it as well.</summary>
    private void Again()
    {
        // Those hard to see are only a shimmer. To themselves they look a little clearer.
        float away = Deed.Hides(_under) ? 0.9f : _under == Spell.Shade ? 0.6f : 0f;
        if (away > 0f || _faded)
            Fade(_lean, away);
        _faded = away > 0f;
        if (_over != null || _covered)
            Cover(_over);
        _covered = _over != null;
    }

    private static void Fade(Node node, float away)
    {
        if (node is GeometryInstance3D shape)
            shape.Transparency = away;
        foreach (var child in node.GetChildren())
            Fade(child, away);
    }

    private Node3D? _burns;
    private EngineDoes _engine;

    /// <summary>What comes out of the engine in their hand while it runs.</summary>
    private void Burn(bool runs)
    {
        _burns?.QueueFree();
        _burns = null;
        if (!runs)
            return;
        _grip.AddChild(_burns = new Node3D { Position = new Vector3(0, -0.18f, 0.3f) });
        foreach (var (size, back) in new[] { (0.5f, 0f), (0.36f, 0.22f), (0.24f, 0.4f) })
        {
            var flame = Flames.Flame(size, size * 0.7f);
            flame.Position = new Vector3(0, -size * 0.4f, back);
            _burns.AddChild(flame);
        }
        _burns.AddChild(Flames.Embers(8, smoke: true));
        _burns.AddChild(new OmniLight3D { LightColor = Flames.Light, OmniRange = 5f, LightEnergy = 1.6f });
    }

    /// <summary>Puts something in the hand: a tool, or a small picture of anything else.</summary>
    public void Hold(ushort? item, GameData data, Find find = default)
    {
        if (item == _held && find == _find)
            return;
        Take(item, data, find);
        Again();
    }

    private void Take(ushort? item, GameData data, Find find)
    {
        _toLips = 0f;
        (_held, _find) = (item, find);
        _weapon = _bow = _staff = _large = _flute = _snowball = _grasps = false;
        _fists = item == null;
        _engine = EngineDoes.None;
        _tool?.QueueFree();
        _tool = _tip = null;
        if (item is not { } index || index >= data.Items.Count)
            return;
        var kind = data.KindOf(new ItemStack(index, 1, Find: find));
        _tool = new Node3D();
        _grip.AddChild(_tool);
        if (Glows.Of(kind) is { } light)
        {
            light.Position = new Vector3(0, 0.6f, 0);
            _tool.AddChild(light);
        }
        // Used once for each press, so holding the button swings nothing.
        _staff = kind.Spell != null || kind.Grapple > 0 || kind.Engine != null;
        _engine = kind.Engine?.Does ?? EngineDoes.None;
        _bow = kind.Bow != null;
        _flute = kind.Flute;
        _snowball = kind.Snow;
        _large = kind.Loads != null || kind.Bow is { Gun: true };
        _weapon = kind.Weapon != null && !_bow && !_large && !_staff;
        // Whatever has a handle
        _grasps = kind.Weapon != null && !_large || _bow && !_large || kind.Tool != default || _staff || kind.Id == "pan";
        if (kind.Tool == ToolKind.Rod)
        {
            // Points up and ahead, whatever the arm does with other tools.
            _tool.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.008f, BottomRadius = 0.022f, Height = 2.4f, RadialSegments = 5, Rings = 1 }, MaterialOverride = Arts.Painted("bark-palm"),
                Position = new Vector3(0, 0.45f, -0.95f), RotationDegrees = new Vector3(-65, 0, 0),
            });
            _tip = new Node3D { Position = new Vector3(0, 0.96f, -2.03f) };
            _tool.AddChild(_tip);
            return;
        }
        if (kind.Id is "pot" or "pan")
        {
            // The pan by its handle
            _tool.AddChild(kind.Id == "pan" ? Arts.Model("pan", new Vector3(0, -0.07f, -0.3f), new Vector3(0, -90, 0)) : Arts.Model("pot", new Vector3(0, -0.32f, -0.16f), scale: 0.8f));
            return;
        }
        if (InHand(kind) is { } tool)
        {
            _tool.AddChild(tool);
            // In the palm and not around the wrist
            if (kind.Fruit || kind.Snow || kind.Family is FindSort.Orb or FindSort.Metal && kind.Find.Made || kind.Find is { Made: true, Clothes: true })
                (tool.Position, tool.Scale) = (kind.Snow ? BallAt : new Vector3(0, -0.03f, kind.Fruit ? -0.15f : -0.13f), Vector3.One * (kind.Fruit ? 1.7f : 1f));
            // Upright and turned to whoever stands before them, or flat in the palm
            if (kind.Family == FindSort.Luck)
                (tool.Position, tool.RotationDegrees) = kind.Find.Form is BladeForm.Deck ? (new Vector3(0, 0.02f, -0.16f), new Vector3(-75, 0, 0)) : (new Vector3(0, kind.Find.Form is BladeForm.Jar or BladeForm.MusicBox ? 0.03f : -0.03f, -0.14f), Vector3.Zero);
            // Under the arm, across the hand
            // The hand belongs right behind the guard.
            if (_weapon && !kind.Find.Made && kind.Weapon!.TwoHanded != true && (kind.Id.Contains("sword") || kind.Id.Contains("blade")))
                tool.Position = new Vector3(0, 0, 0.055f);
            _thick = 0.018f;
            if (_grasps)
                Fit(tool);
            Weigh(kind);
            if (kind.Find.ShipPart)
                (tool.Position, tool.RotationDegrees, tool.Scale) = (new Vector3(0, 0.02f, -0.2f), kind.Family == FindSort.Helm ? new Vector3(0, 90, 0) : new Vector3(0, 90, 12), Vector3.One * 0.7f);
            if (kind.Family is FindSort.Charm or FindSort.Shield)
                (tool.Position, tool.RotationDegrees) = (new Vector3(0, -0.05f, -0.12f), new Vector3(0, 90, 0));
            return;
        }
        if (kind.Stands != null || data.PieceOf(kind) != null)
        {
            // A small one of it, which grows to its size where it goes
            var small = Things.Of(kind, data);
            var room = Things.RoomOf(small).Size;
            (small.Scale, small.Position) = (Vector3.One * (0.42f / Mathf.Max(0.1f, Mathf.Max(room.X, Mathf.Max(room.Y, room.Z)))), new Vector3(0, 0.02f, -0.2f));
            _tool.AddChild(small);
            return;
        }
        var trinket = Trinket(kind, 0.3f);
        _tool.AddChild(trinket);
        trinket.Position = new Vector3(0, -0.06f, -0.08f);
    }

    /// <summary>A picture of an item that stands upright and turns towards whoever looks at it.</summary>
    public static Node3D Trinket(ItemKind kind, float size) => Arts.Icon(kind) is { } icon
        ? new Sprite3D
        {
            Texture = icon, PixelSize = size / icon.GetWidth(), Billboard = BaseMaterial3D.BillboardModeEnum.FixedY, AlphaCut = SpriteBase3D.AlphaCutMode.Discard,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps, Shaded = true,
        }
        : new MeshInstance3D { Mesh = new BoxMesh { Size = Vector3.One * size * 0.6f }, MaterialOverride = Arts.Stuff("canvas", new Color(kind.Color << 8 | 0xFF) * 1.3f, 0.5f) };

    private Node3D? _tip;
    /// <summary>The end of the fishing rod in hand, or null.</summary>
    public Vector3? RodTip => _tip?.GlobalPosition;

    private ItemStack _carried;
    private Node3D? _load;

    /// <summary>Puts something large on the right shoulder.</summary>
    public void Carry(in ItemStack item, GameData data)
    {
        if (item == _carried)
            return;
        _carried = item;
        _load?.QueueFree();
        _load = null;
        if (item.Empty || item.Item >= data.Items.Count)
            return;
        _load = CartModel.Large(data.KindOf(item), data);
        _load.Position = new Vector3(0.3f, 1.72f, 0);
        _lean.AddChild(_load);
    }

    // --- Clothes -------------------------------------------------------------------------------

    private (ushort? Head, Dress Dress, ushort? Arm, Find Shield, Find Hat) _worn;
    private readonly List<Node3D> _clothes = [];
    private bool _dressed;

    /// <param name="found">What makes their shield different.</param>
    public void Wear(ushort? head, Dress dress, ushort? arm, GameData data, Find found = default, Find foundHat = default)
    {
        // Clothes are cut from the body, so it has to be there first.
        if (_worn == (head, dress, arm, found, foundHat) && _dressed || _coming != null)
            return;
        (_worn, _dressed) = ((head, dress, arm, found, foundHat), true);
        _lifts = false;
        _shield?.QueueFree();
        _shield = null;
        ItemKind? Of(ushort? item) => item is { } i && i < data.Items.Count ? data.Items[i] : null;
        if (Of(arm) is { } shield)
        {
            _shield = found.Made ? new MeshInstance3D { Mesh = Blades.Of(found), Position = new Vector3(-0.09f, 0.04f, 0), RotationDegrees = new Vector3(0, 90, 0) }
                : Arts.Model(OnBody(shield) ?? "shield-wood", new Vector3(-0.09f, 0.04f, 0), new Vector3(0, 90, 0));
            _strap.AddChild(_shield);
        }
        foreach (var old in _clothes)
            old.QueueFree();
        _clothes.Clear();
        if (Of(head) is { } hat)
        {
            var plain = foundHat.Made ? Blades.Of(foundHat) : Arts.Mesh(OnBody(hat) ?? "cap-iron");
            var kind = Hats.Of(hat, foundHat);
            // Those without a likeness of their own have heads like the first man.
            var cap = new MeshInstance3D { Mesh = Hats.For(_like ?? Likeness.Of(Guise.Plain(Figure.Man)), kind, plain) };
            _head.AddChild(cap);
            _clothes.Add(cap);
            PutUnder(kind, plain);
            // Those that shine light the way.
            if (Glows.Of(data.KindOf(new ItemStack(hat.Index, 1, Find: foundHat))) is { } shine)
            {
                shine.Position = new Vector3(0, 0.1f, 0);
                _head.AddChild(shine);
                _clothes.Add(shine);
            }
        }
        else
            PutUnder(null, null);
        Sew(dress);
        // What is made rather than found is cut one by one, first what is on the body and then what hangs over it.
        foreach (var garb in new[] { dress.Body, dress.Back })
        {
            if (garb.Find.Made || Of(garb.Item) is not { } coat)
                continue;
            string cloth = coat.Id switch
            {
                "fur_cloak" => "wear-fur", "bear_cloak" => "wear-bear", "toad_cloak" => "wear-toad", "spotted_cloak" => "wear-spotted", "ember_vest" => "wear-ember", "boar_vest" => "wear-bear",
                "scale_vest" => "wear-scale", "iron_vest" => "wear-iron", "sky_vest" => "wear-sky", _ => "wear-hide",
            };
            var layer = _body.Dress(Garments.Cut(_body, coat.Id.EndsWith("cloak")));
            layer.MaterialOverride = Arts.Painted(cloth);
            if (coat.Id is "ember_vest" or "sky_vest")
                layer.SetInstanceShaderParameter("glow", 0.35f);
            _clothes.Add(layer);
            if (Glows.Of(coat) is { } light)
            {
                light.Position = new Vector3(0, 1.2f, 0);
                _lean.AddChild(light);
                _clothes.Add(light);
            }
        }
        Again();
    }

    private static ulong _uploaded;
    /// <summary>Whether nobody else gave new meshes to the graphics card for this picture.</summary>
    private static bool MayUpload()
    {
        ulong now = Engine.GetProcessFrames() + 1;
        if (_uploaded == now)
            return false;
        _uploaded = now;
        return true;
    }

    private MeshInstance3D? _sewn;
    private Task<Tailor.Outfit>? _sewing;
    private Likeness.Set _wants;
    /// <summary>Whether what they wear can be blown about, and how far it is blown now.</summary>
    private bool _blows, _binds;
    /// <summary>How much a long robe holds their legs back now.</summary>
    private float _reined;
    private Vector3 _blown;

    /// <summary>Puts on what was found, all of it in one piece. It is sewn beside the game the first time, and they keep on what they had until then.</summary>
    private void Sew(in Dress dress)
    {
        _wants = new(dress.Body.Find, dress.Legs.Find, dress.Feet.Find, dress.Hands.Find, dress.Back.Find);
        _sewing = null;
        if (_like == null || _wants == default)
        {
            PutOn(null);
            return;
        }
        if (_like.Wears(_wants) is { } known)
        {
            PutOn(known);
            return;
        }
        var (shape, what) = (_like.Frame, _wants);
        _sewing = Task.Run(() => Tailor.Sew(shape, Wardrobe.Of(shape.Base, what)));
    }

    private void PutOn(Likeness.Clad? clothes)
    {
        _sewn?.QueueFree();
        _sewn = null;
        if (_like != null)
        {
            _body.Skins[0].Mesh = clothes?.Body ?? _like.Body;
            _body.Skins[0].Visible = clothes == null || clothes.Body != null;
        }
        if (clothes != null)
            _sewn = _body.Dress(clothes.Clothes);
        (_blows, _binds) = (clothes is { Blows: true }, clothes is { Binds: true });
        _blown = Vector3.Zero;
        Again();
    }

    /// <summary>Capes stay behind whoever moves, and rise when they fall.</summary>
    private void Blow(float delta)
    {
        if (!_blows || _sewn == null)
            return;
        var turn = GlobalBasis.Orthonormalized();
        var past = _pace;
        // Never forward, or it would go through whoever wears it.
        float ahead = Mathf.Max(0f, -past.Z), falls = Mathf.Max(0f, -past.Y);
        var wants = new Vector3(Mathf.Clamp(-past.X * 0.03f, -0.15f, 0.15f), Mathf.Min(0.6f, ahead * 0.05f + falls * 0.06f), Mathf.Min(0.75f, 0.1f + ahead * 0.11f + falls * 0.02f + MathF.Abs(past.X) * 0.02f));
        // Whoever sits has it lying behind them.
        if (Sits || _mount is not null)
            wants = Sits ? new Vector3(0f, 0.22f, 0.4f) : new Vector3(wants.X, MathF.Max(wants.Y, 0.42f), MathF.Max(wants.Z, 0.5f));
        _blown = _blown.Lerp(turn * wants, 1f - MathF.Exp(-delta * 6f));
        _sewn.SetInstanceShaderParameter("blown", _blown);
    }

    public void Flash() => _flash = 1f;
    /// <summary>Whether they do something against a blow, as far as anyone can see.</summary>
    public bool Answers => _guarding || _rolls > 0f;

    public override void _Process(double delta)
    {
        // Where many come into view at once, one after the other gets their looks, or all would stand still for a moment.
        if (_coming is { IsCompleted: true } done && MayUpload())
        {
            _coming = null;
            Become(Likeness.Keep(done.Result));
        }
        if (_sewing is { IsCompleted: true } sewn && _like != null && MayUpload())
        {
            _sewing = null;
            if (sewn.IsCompletedSuccessfully)
                PutOn(_like.Keep(_wants, sewn.Result));
            else
                GD.PushError($"Nobody could sew these clothes: {sewn.Exception?.InnerException}");
        }
        (_mount as HorseModel)?.Step((float)delta, graze: false, at: _was, air: !_stands, facing: _faced);
        (_mount as FlyerModel)?.Step((float)delta, _stands, Bucks);
        (_mount as BoatModel)?.Step((float)delta, rowed: true);
        CountBreath((float)delta);
        bool changes = Changes();
        // A blow that meets something stops them for a moment.
        float passes = Passes((float)delta);
        Move(passes);
        _steps.Step(this, _pace, _flags, _rides, _rolls > 0f, _down || Sits, passes);
        Reach(passes);
        Cling(passes);
        Vault(passes);
        Carry(passes);
        Sneak(passes);
        Fight(passes);
        HoldOn(passes);
        if (_mount is BoatModel boat)
            Row(boat);
        Flutes((float)delta);
        StandOnShield((float)delta);
        FormSnow();
        Flow((float)delta, changes);
        if (_flowing)
            Follow();
        // People on the road go from one thing to the next without a jerk.
        if (Flows)
        {
            var does = (Does, Sits, Reaches, _handles > 0.5f, _down, _goods != null);
            // Down on their knees or up again is further than an arm goes.
            bool low = Does is Stance.Kneels or Stance.Sits;
            if (does != _did)
                _eases = low != _low ? 0.9f : 0.65f;
            _low = low;
            _body.Ease((float)delta, does != _did, _eases);
            _did = does;
            Stepping((float)delta);
            Handle((float)delta);
        }
        _body.Settle();
        Lift((float)delta);
        Board();
        Scrape();
        Thaw((float)delta);
        Blow((float)delta);
        if (_burns != null && _engine is (EngineDoes.Jet or EngineDoes.Lift))
            Sounds.Keep(this, _engine == EngineDoes.Jet ? "engine-jet" : "engine-lift", _burns.GlobalPosition, 1f);
        FadeRim((float)delta);
        if (_flash <= 0f)
            return;
        _flash = Mathf.MoveToward(_flash, 0f, (float)delta * 3f);
        _body.Shade("flash", _flash);
    }
}
