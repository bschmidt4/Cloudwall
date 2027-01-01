using System.Numerics;

namespace Cloudwall.Shared.Sim;

public struct SweepHit
{
    /// <summary>How far the character got before touching something.</summary>
    public Vector3 Travel;
    public Vector3 Normal;
    /// <summary>Too smooth to climb, such as a built stone wall.</summary>
    public bool Smooth;
}

/// <summary>Answers "how far can a character capsule move?" The engine provides the real one, tests a simple one.</summary>
public interface ICollisionWorld
{
    /// <summary>Sweeps a character standing at <paramref name="feet"/> (world space). True if it hit something.</summary>
    bool Sweep(Vector3 feet, Vector3 motion, out SweepHit hit);

    /// <summary>The same for the wheels of a cart, which other carts don't stop, or two left in one place would be stuck for good.</summary>
    bool SweepWheels(Vector3 axle, Vector3 motion, out SweepHit hit) => Sweep(axle, motion, out hit);

    /// <summary>The same world for someone on a horse or in a boat, who takes up more room.</summary>
    ICollisionWorld Riding => this;

    /// <summary>Whether someone stands on an old road.</summary>
    bool OnRoad(Vector3 feet) => false;

    /// <summary>Whether snow lies where someone stands.</summary>
    bool OnSnow(Vector3 feet) => false;

    /// <summary>The first solid thing on a straight line: ground, trees, logs or anything built.</summary>
    bool Ray(Vector3 from, Vector3 to, out Vector3 at)
    {
        at = to;
        return false;
    }

    /// <summary>The same, with the ship that it belongs to, or 0.</summary>
    bool Ray(Vector3 from, Vector3 to, out Vector3 at, out ushort ship)
    {
        ship = 0;
        return Ray(from, to, out at);
    }

    /// <summary>How far a character gets before it touches this ship, whatever else is in the way, or null if it doesn't.</summary>
    float? Reaches(ushort ship, Vector3 feet, Vector3 motion) => null;

    /// <summary>Like <see cref="Sweep"/>, but as if this ship weren't there.</summary>
    bool SweepBeside(ushort ship, Vector3 feet, Vector3 motion, out SweepHit hit) => Sweep(feet, motion, out hit);

    /// <summary>What a hook on a rope meets first on a straight line, which it holds on to: anything solid.</summary>
    /// <param name="frame">The island it is on, or 0.</param>
    bool Hook(Vector3 from, Vector3 to, out Vector3 at, out ushort frame)
    {
        (at, frame) = (to, 0);
        return false;
    }

    /// <summary>Whether what a hook holds on to is still there.</summary>
    bool HookHolds(Vector3 at) => true;

    /// <summary>What an arrow meets on a piece of its way, from 0 to 1, or null. Islands count as being where they are at the moments it is there, not where they are now.</summary>
    /// <param name="before">When it is at the beginning, and <paramref name="after"/> at the end.</param>
    /// <param name="ship">The ship that it meets, or 0.</param>
    float? Meets(Vector3 from, Vector3 to, FrameTable frames, double before, double after, out ushort ship) =>
        Ray(from, to, out var at, out ship) ? Math.Clamp(Vector3.Distance(from, at) / MathF.Max(Vector3.Distance(from, to), 1e-3f), 0f, 1f) : null;

    /// <summary>Whether a box would touch the land, a building or an island. Neither ships nor anything loose count.</summary>
    /// <param name="island">The island that it touches, or 0.</param>
    bool Blocks(in Building.SolidBox box, out ushort island)
    {
        island = 0;
        return false;
    }

    /// <summary>Whether a built wall is between two points.</summary>
    bool WallBetween(Vector3 from, Vector3 to) => false;

    /// <summary>Puts moving islands where they are at this tick. Called before any sweeps for that tick.</summary>
    void PlaceFrames(FrameTable frames, double tick) { }

    /// <summary>Height of diggable ground at this spot. NaN if there is none, or if a cellar is below it.</summary>
    float GroundAt(Vector3 feet) => float.NaN;

    /// <summary>Height of the water surface over this spot and its current. NaN if there is no water.</summary>
    float WaterAt(Vector3 feet, out Vector3 flow)
    {
        flow = default;
        return float.NaN;
    }
}

/// <summary>
/// Character movement. The server and the predicting client run this same code, so given the same
/// inputs they reach the same place.
/// </summary>
public static partial class Locomotion
{
    public const float WalkSpeed = 4.5f;
    public const float SprintSpeed = 7.5f;
    /// <summary>How fast someone is who stays low.</summary>
    public const float CrouchSpeed = 2.2f;
    public const float GroundAcceleration = 45f;
    public const float AirAcceleration = 12f;
    /// <summary>How fast someone who was knocked down comes to a stop.</summary>
    private const float SlideAcceleration = 9f;
    /// <summary>How soon they get anywhere with a weapon that is on its way or while they reel, and how soon they step into a blow.</summary>
    private const float HeavyAcceleration = 16f, StepAcceleration = 60f, SkidAcceleration = 42f;
    public const float JumpSpeed = 8f;
    /// <summary>
    /// A jump still works this long after losing one's footing, and when pressed this long before landing. On uneven
    /// things such as logs, footing comes and goes, and the server and client can disagree about it for a tick.
    /// </summary>
    public const byte JumpGraceTicks = 4;
    public const float Gravity = 22f;
    public const float MaxFallSpeed = 55f;
    public const float StepHeight = 0.4f;
    public const float CapsuleRadius = 0.35f;
    public const float CapsuleHeight = 1.8f;
    /// <summary>Several people can raise the same spot at once, so allow for a few digs together.</summary>
    private const float MaxBuried = 2.5f;
    public const byte AttackTicks = 15;

    public const ushort MaxStamina = 3000;
    /// <summary>Ten seconds from full to empty.</summary>
    private const int SprintCost = 10;
    /// <summary>Four seconds from empty to full.</summary>
    private const int StaminaRecovery = 25;

    /// <summary>The least that is left when someone gets into deep water.</summary>
    public const ushort FirstBreath = 300;

    private static readonly float MinFloorY = MathF.Cos(48f * MathF.PI / 180f);
    private const int MaxSlides = 4;

    /// <summary>Advances one tick. Returns true if an attack started.</summary>
    /// <param name="since">When they last took a step, if that was not in the tick before.</param>
    public static bool Step(ref MoveState s, in PlayerInput given, ICollisionWorld world, FrameTable frames, double tick, double? since = null)
    {
        if (frames.Ships.Count == 0)
            return StepInWorld(ref s, given, world, frames, tick);
        Shove(ref s, world, frames, since ?? tick - 1.0, tick);
        // A ship turns, so everything is measured along its own axes and turns with it. The step itself happens along those of the world.
        Placed on = frames.At(s.Frame, tick), hooked = frames.At(s.HookFrame, tick);
        var before = s;
        (s.Position, s.Velocity, s.Facing, s.Hook) = (on.Out(s.Position), on.Out(s.Velocity), on.FacingOut(s.Facing), hooked.Out(s.Hook));
        var turned = s;
        bool attacked = StepInWorld(ref s, given, world, frames, tick);
        Placed now = s.Frame == before.Frame ? on : frames.At(s.Frame, tick), holds = s.HookFrame == before.HookFrame ? hooked : frames.At(s.HookFrame, tick);
        // Turning there and back would let whoever stands still creep along.
        bool same = s.Frame == before.Frame;
        s.Position = same && s.Position == on.Middle + turned.Position - on.Middle ? before.Position : now.In(s.Position);
        s.Velocity = same && s.Velocity == turned.Velocity ? before.Velocity : now.In(s.Velocity);
        s.Facing = same && s.Facing == turned.Facing ? before.Facing : now.FacingIn(s.Facing);
        s.Hook = s.HookFrame == before.HookFrame && s.Hook == turned.Hook ? before.Hook : holds.In(s.Hook);
        return attacked;
    }

    /// <summary>A ship pushes whoever is in its way ahead of itself. Where they can't get out of the way, they end up on top of it.</summary>
    private static void Shove(ref MoveState s, ICollisionWorld world, FrameTable frames, double since, double tick)
    {
        const float least = 1e-4f, squeezed = 0.05f, over = 0.3f;
        if (since >= tick)
            return;
        Placed on = frames.At(s.Frame, tick);
        Vector3 feet = on.ToWorld(s.Position), before = frames.Carry(s.Frame, feet, tick, since);
        bool moved = false;
        foreach (var ship in frames.Ships)
        {
            if (ship.Id == s.Frame)
                continue;
            Placed now = ship.PlacedAt(tick, frames);
            Vector3 beside = ship.PlacedAt(since, frames).ToLocal(before);
            if (!ship.Contains(beside, alreadyAboard: true) && !ship.Contains(now.ToLocal(feet), alreadyAboard: true))
                continue;
            // As if they had been carried along, and went back from there to where they are.
            Vector3 carried = now.ToWorld(beside), back = feet - carried;
            if (back.Length() < least || world.Reaches(ship.Id, carried, back) is not { } far)
                continue;
            Vector3 goal = carried + Vector3.Normalize(back) * far, way = goal - feet;
            if (way.Length() < least)
                continue;
            if (world.SweepBeside(ship.Id, feet, way, out var hit) && (way - hit.Travel).Length() > squeezed)
            {
                goal = feet + hit.Travel;
                Vector3 above = goal with { Y = now.Middle.Y + ship.Box.Most.Y + over };
                if (above.Y > goal.Y && world.Reaches(ship.Id, above, goal - above) is { } down)
                    goal = above - new Vector3(0f, down, 0f);
            }
            (feet, moved) = (goal, true);
        }
        if (moved)
            s.Position = on.ToLocal(feet);
    }

    private static bool StepInWorld(ref MoveState s, in PlayerInput given, ICollisionWorld world, FrameTable frames, double tick)
    {
        const float dt = SimConfig.TickDelta;

        // Whoever lies on the ground can't do anything, but still falls and slides.
        bool down = s.Down > 0;
        bool dazed = !down && s.Stagger > 0;
        s.Thrusting = false;
        bool called = CallGift(ref s, given), stone = s.Under(Spell.Stone) || s.Under(Hex.Frozen);
        var input = down || stone || s.Burden == Burden.Helm ? given with { MoveX = 0, MoveY = 0, Buttons = Buttons.None } : Bewitch(s, dazed ? given with { Buttons = Buttons.None } : given);
        if (s.Burden == Burden.None)
            Lift(ref s);
        if (down)
            s.Down--;
        if (s.Stagger > 0)
            s.Stagger--;
        if (s.GuardRest > 0)
            s.GuardRest--;
        if (s.SpellWait > 0)
            s.SpellWait--;
        bool clicked = (given.Buttons & Buttons.Attack) != 0 && !s.ClickHeld, fell = !s.Grounded;
        s.ClickHeld = (given.Buttons & Buttons.Attack) != 0;
        // Each strike takes a press of its own. One during a strike counts for the next.
        byte keys = (byte)(((given.Buttons & Buttons.Thrust) != 0 ? 1 : 0) | ((given.Buttons & Buttons.Overhead) != 0 ? 2 : 0)), pressed = (byte)(keys & ~s.KeysHeld);
        s.KeysHeld = keys;
        Strike? asks = (pressed & 2) != 0 ? Strike.Overhead : (pressed & 1) != 0 ? Strike.Thrust : clicked ? Strike.Slash : null;
        s.Set(MoveFlags.Down, down);
        s.Set(MoveFlags.Staggered, dazed);
        bool pushed = StartEngine(ref s, input, clicked, !down && !dazed && !stone && s is { Burden: Burden.None, Climbing: false, Swimming: false, Speared: 0, Rope: 0f, Guarded: 0, Dodge: 0 });

        // Everything below happens relative to the frame, which stands still for the length of a step.
        // That's why walking on a moving island needs no special handling.
        Vector3 frameOrigin = frames.At(s.Frame, tick).Middle;
        Vector3 feet = frameOrigin + s.Position;

        // Someone may have raised the ground into this character. Lift them, or they would drop through it.
        // Anyone deeper than the limit is under the land itself, such as falling past the cliffs.
        float buried = world.GroundAt(feet) - feet.Y;
        if (buried is > 0.2f and < MaxBuried)
            feet.Y += buried;

        Vector3 start = feet;
        bool loaded = s.Burden != Burden.None;

        float surface = world.WaterAt(feet, out Vector3 flow);
        float depth = float.IsNaN(surface) ? 0f : surface - feet.Y;
        if (Treads(s, depth))
            depth = 0f;

        Vector2 move = new(input.MoveX / 127f, input.MoveY / 127f);
        if (move.LengthSquared() > 1f)
            move = Vector2.Normalize(move);
        bool sprinting = (input.Buttons & Buttons.Sprint) != 0 && move != Vector2.Zero && !s.Has(MoveFlags.Exhausted) && !s.Climbing && !loaded
            && s.Windup == 0 && s.Rests == 0 && s.Guarded == 0 && s.Dodge == 0 && !s.Gliding;
        s.Set(MoveFlags.Sprinting, sprinting);
        // Also while they are hit or strike, or they would stand up in the middle of it.
        s.Set(MoveFlags.Crouching, (given.Buttons & Buttons.Crouch) != 0 && !down && !sprinting && s is { Burden: Burden.None, Climbing: false, Swimming: false, Gliding: false, Surfing: false, Speared: 0, Rope: 0f, Dodge: 0, AirTicks: <= JumpGraceTicks } && !Items.Deed.Handless(s.Now));

        (float sin, float cos) = MathF.SinCos(input.YawRadians);
        // Yaw 0 looks along -Z, matching Godot.
        var direction = new Vector3(move.X * cos - move.Y * sin, 0f, -move.X * sin - move.Y * cos);
        bool jumpHeld = (input.Buttons & Buttons.Jump) != 0;
        bool jump = jumpHeld && !s.Has(MoveFlags.JumpHeld) && !loaded && s.Dodge == 0 && !s.Committed;
        // Even while they can't do anything, or a button that is still held would count as a new press afterwards.
        s.Set(MoveFlags.JumpHeld, (given.Buttons & Buttons.Jump) != 0);

        if (s.Surfing && !MaySurf(s, 0f))
            s.Set(MoveFlags.Surfing, false);

        if (s.Speared > 0)
        {
            Haul(ref s, direction, ref feet, world, frames, tick);
            s.Position = feet - frameOrigin;
            frames.Reframe(ref s, tick, world);
            CoolDown(ref s, input);
            s.Disarm();
            s.Set(MoveFlags.AttackHeld, false);
            return false;
        }

        if (s.Burden.Rides())
        {
            Ride(ref s, direction, (input.Buttons & Buttons.Sprint) != 0 && move != Vector2.Zero, ref feet, surface, flow, world, frames, tick);
            KeepOffShips(ref s, !fell, start, ref feet, world, frames, tick);
            s.Position = feet - frameOrigin;
            frames.Reframe(ref s, tick, world);
            // Horses and boats stay behind on the land.
            if (s.Frame != 0)
                s.LetGo();
            CoolDown(ref s, input);
            s.Disarm();
            s.Set(MoveFlags.AttackHeld, false);
            return false;
        }

        if (s.Burden == Burden.Flyer)
        {
            Fly(ref s, input, move, direction, ref feet, surface, world);
            s.Position = feet - frameOrigin;
            frames.Reframe(ref s, tick, world);
            if (s.Buck == 0 && s.Burden == Burden.Flyer)
                // A staff that carries people off would leave it behind.
                return UpdateAttack(ref s, input, clicked && s.Spell != Spell.Blink, asks, world, frames, tick);
            // Both hands hold on.
            CoolDown(ref s, input);
            s.Disarm();
            s.Set(MoveFlags.AttackHeld, false);
            return false;
        }

        bool thrown = Throw(ref s, input, clicked, feet, world, frames, tick);
        if (s.Rope > 0f && Swing(ref s, input, direction, jump, depth > (s.Swimming ? OutOfWater : SwimDepth), ref feet, world, frames, tick))
        {
            s.Set(MoveFlags.Sprinting, false);
            s.Position = feet - frameOrigin;
            frames.Reframe(ref s, tick, world);
            CoolDown(ref s, input);
            s.Disarm();
            return thrown;
        }

        bool held = s.Climbing;
        if (s.Climbing && depth > SwimDepth && move.Y < 0f)
            s.Set(MoveFlags.Climbing, false);
        if (!s.Climbing && !s.Swimming && depth > SwimDepth)
        {
            s.Set(MoveFlags.Swimming, true);
            // Nobody drowns the moment they touch the water, however out of breath they were. But whoever climbs down into it knew that before.
            if (!held)
                s.Stamina = Math.Max(s.Stamina, FirstBreath);
            s.Set(MoveFlags.Grounded, false);
            // Nobody can swim with a log on their shoulder.
            s.LetGo();
        }
        if (s.Climbing || s.Swimming)
        {
            s.Set(MoveFlags.Gliding | MoveFlags.Surfing, false);
            if (s.Climbing)
                Climb(ref s, ref feet, move, jump, (input.Buttons & Buttons.Drop) != 0, world);
            else
                Swim(ref s, ref feet, direction, sprinting, (input.Buttons & Buttons.Drop) != 0, surface, flow, world);
            s.AirTicks = s.Grounded ? (byte)0 : byte.MaxValue;
            s.JumpWait = 0;
            s.Disarm();
            s.Position = feet - frameOrigin;
            frames.Reframe(ref s, tick, world);
            CoolDown(ref s, input);
            if (called && Items.Deed.Anywhere(s.Gift, s.Swimming))
                UseGift(ref s, input, fell, world, frames, tick);
            return thrown;
        }

        if (Surf(ref s, input, direction, jump, pushed || clicked || asks != null || called && s.GiftReady && !s.GiftAlone, depth, ref feet, world, frames, tick))
        {
            KeepOffShips(ref s, !fell, start, ref feet, world, frames, tick);
            s.Position = feet - frameOrigin;
            frames.Reframe(ref s, tick, world);
            CoolDown(ref s, input);
            s.Disarm();
            s.Set(MoveFlags.AttackHeld, false);
            return thrown;
        }

        bool dodgeHeld = (input.Buttons & Buttons.Dodge) != 0;
        bool committed = s.Committed;
        if (dodgeHeld && !committed && !s.Has(MoveFlags.DodgeHeld | MoveFlags.Exhausted) && s.Stamina > CombatRules.DodgeCost && s.Grounded && !loaded && s.Dodge == 0 && !jump && s.JumpWait == 0)
            // The way they are told to go, or are going, or look
            StartDodge(ref s, move != Vector2.Zero ? Vector3.Normalize(direction) : new Vector3(s.Velocity.X, 0f, s.Velocity.Z) is var goes && goes.LengthSquared() > 1f ? Vector3.Normalize(goes)
                : new Vector3(-MathF.Sin(s.Facing), 0f, -MathF.Cos(s.Facing)));
        // Whoever presses it during a strike rolls as soon as that is over.
        s.Set(MoveFlags.DodgeHeld, dodgeHeld && (!committed || s.Has(MoveFlags.DodgeHeld)));
        float speed = sprinting ? SprintSpeed * (1f + s.Fleet / 100f) * Quicker(s) : dazed ? WalkSpeed * 0.3f : s.Guarded > 0 ? WalkSpeed * 0.55f : s.Rests > 0 ? WalkSpeed * 0.15f : committed ? WalkSpeed * 0.35f : s.Windup > 0 ? WalkSpeed * (s.DrawTicks > 0 ? 0.5f : 0.75f) : WalkSpeed * Quicker(s);
        if (s.Crouching)
            speed = MathF.Min(speed, CrouchSpeed);
        bool road = s.Grounded && world.OnRoad(feet);
        Vector3 wish = direction * (speed * WadeFactor(depth) * s.PaceOn(road) * (road ? RoadSpeed : 1f));
        if (s.Under(Hex.Slowed) || s.Under(Hex.Heavy))
            wish *= 0.5f;
        bool rushes = s.Under(Spell.Dash) || s.Under(Spell.Ram);
        bool fast = s.Dodge > CombatRules.DodgeEndTicks;
        if (fast)
            // Straight on, wherever they look or walk by now.
            wish = new Vector3(s.Velocity.X, 0f, s.Velocity.Z) is var going && going.LengthSquared() > 1f ? Vector3.Normalize(going) * (DodgeSpeed * WadeFactor(depth) * s.Pace) : default;
        else if (move != Vector2.Zero && s.Dodge == 0 && !committed && !(s.Alert > 0 && !sprinting))
            s.Facing = MathF.Atan2(-wish.X, -wish.Z);
        else if ((input.Buttons & Buttons.Face) != 0 && s.Grounded && !committed && s.Dodge == 0)
            s.Facing = TurnTo(s.Facing, input.YawRadians, 7f * dt);
        // Whoever fights keeps looking at the other, whichever way they step. A weapon that is on its way can't be led after them.
        if (committed && s.Rests == 0)
            s.Facing = TurnTo(s.Facing, input.YawRadians, s.Falls > 0 ? 0.05f : s.Strike.Runs() ? 0.12f : s.Windup <= 3 ? 1.6f : 0.3f);
        else if ((s.Windup > 0 || s.Guarded > 0) && s.Rests == 0)
            s.Facing = input.YawRadians;
        else if (s.Alert > 0 && !sprinting && s.Dodge == 0 && !dazed && !committed)
            s.Facing = TurnTo(s.Facing, input.YawRadians, 0.35f);
        s.Alert = s.SwingTicks > 0 && s.DrawTicks == 0 && s.Grounded && !sprinting && (committed || dazed || s.Guarded > 0) ? MoveState.AlertTicks : (byte)Math.Max(0, s.Alert - 1);
        // Whoever strikes from a run goes on running until it lands, and can only turn a little.
        bool dashes = committed && s.Rests == 0 && s.Strike.Runs() && !s.Under(Hex.Rooted);
        if (dashes)
            wish = Forward(s.Facing) * ((s.Falls > 0 ? s.Strike.Kind().Step : s.Strike.Kind().Runs) * WadeFactor(depth) * s.Pace);
        bool steps = !dashes && s.Falls > 0 && s.Grounded && move.Y >= 0f && !s.Under(Hex.Rooted);
        if (steps)
            // Into the blow, and further for whoever walks ahead. A slash or a punch from standing doesn't, or it would carry someone right through what they go on striking.
            wish = Forward(s.Facing) * (s.Strike.Kind().Step * (move.Y > 0f ? 1f : s.Fists || s.Strike.IsSlash() ? 0f : 0.4f) * WadeFactor(depth) * s.Pace);

        // In the air too, or hopping along would make sprinting free.
        if (sprinting)
            s.Spend(SprintCost);

        bool grounded = s.Grounded;
        Vector3 horizontal = Approach(new Vector3(s.Velocity.X, 0f, s.Velocity.Z), wish,
            (down ? SlideAcceleration : Slips(s) ? SlipAcceleration : !grounded ? AirAcceleration : steps ? StepAcceleration : dashes ? GroundAcceleration : committed && s.Strike.Runs() ? SkidAcceleration : dazed || committed ? HeavyAcceleration : GroundAcceleration) * dt);
        float vertical = s.Velocity.Y;
        if (rushes)
            horizontal = Forward(s.Facing) * RushSpeed;
        // Nobody strikes themselves over the edge of an island.
        if (committed && grounded && horizontal.LengthSquared() > 0.04f && !world.Sweep(feet + Vector3.Normalize(horizontal) * 0.6f + new Vector3(0f, 0.3f, 0f), new Vector3(0f, -2.5f, 0f), out _))
            horizontal = default;

        if (dashes && grounded && Leaves(s) is > 0 and var air && Lands(feet, Forward(s.Facing), s.Strike.Kind().Runs * air * dt, world))
        {
            // Just high enough to be down again when the blow lands
            vertical = Gravity * frames.PullAt(s.Frame) * air * dt / 2f;
            grounded = false;
            s.AirTicks = byte.MaxValue;
            s.JumpWait = 0;
        }

        if (!grounded && TurnGlider(ref s, feet, jump, world, frames, tick))
            s.JumpWait = 0;
        else if (jump)
            s.JumpWait = JumpGraceTicks + 1;
        bool jumped = s.JumpWait > 0 && (grounded || s.AirTicks <= JumpGraceTicks);
        if (s.JumpWait > 0)
            s.JumpWait--;
        if (jumped)
        {
            vertical = JumpSpeed * (s.Under(Spell.Hare) ? 1.6f : 1f);
            grounded = false;
            s.JumpWait = 0;
        }

        if (s.Under(Spell.Soar) && !down)
        {
            (horizontal, vertical, grounded) = (Soar(s, input, move), SoarUp(s, input, move, jumpHeld), false);
            s.AirTicks = byte.MaxValue;
        }

        if (pushed && grounded)
        {
            // Off the ground first
            (grounded, vertical) = (false, 2f);
            s.AirTicks = byte.MaxValue;
        }

        if (grounded)
        {
            if (!sprinting && s.Guarded == 0 && s.Windup == 0 && s.Rests == 0 && s.Dodge == 0)
                s.Recover(StaminaRecovery);
            vertical = 0f;
            Vector3 before = feet;
            bool blocked = SlideAlongGround(ref feet, ref horizontal, world);
            // Stay glued to the ground when walking downhill or off small ledges.
            grounded = world.Sweep(feet, new Vector3(0f, -StepHeight, 0f), out var floor) && floor.Normal.Y >= MinFloorY;
            if (grounded)
                feet += floor.Travel;
            else if (feet.Y > before.Y + StepHeight)
                feet.Y = before.Y + StepHeight;
            // Someone pushing against a wall on a slope would otherwise creep down and hop back up without end, and never
            // at the same moment on both sides of the connection. Someone standing still on a slope would slowly slide down,
            // because the physics pushes them out of the ground a little in every step, and not straight up.
            float still = horizontal == Vector3.Zero ? StandDistance : StuckDistance;
            if ((blocked || horizontal == Vector3.Zero) && grounded && Vector3.DistanceSquared(feet, before) < still * still)
                // The speed along the wall stays, so that pushing at a slight angle still builds up to sliding past it.
                feet = before;
        }
        else
        {
            if (s.Gliding)
                (horizontal, vertical) = Glide(ref s, feet, vertical, move, direction, input.YawRadians, frames, tick);
            else if (!s.Under(Spell.Soar) || down)
                vertical = rushes ? 0f : s.Under(Hex.Adrift) ? Approach(new Vector3(0f, vertical, 0f), new Vector3(0f, 0.6f, 0f), 20f * dt).Y : s.Under(Spell.Feather) ? FallLikeAFeather(vertical) : MathF.Max(vertical - Gravity * frames.PullAt(s.Frame) * dt, -MaxFallSpeed);
            if (pushed)
                Push(ref s, input, ref horizontal, ref vertical);
            float falls = vertical;
            grounded = SlideThroughAir(ref feet, ref horizontal, ref vertical, world, out Vector3 wall);
            if (grounded && s.Under(Spell.Bounce) && falls < -6f)
                // Back up, a little less high each time
                (grounded, vertical) = (false, MathF.Min(22f, -falls * 0.8f));
            if (!grounded && vertical is < 1f and > -MaxGrabSpeed && (input.Buttons & Buttons.Drop) == 0 && !loaded && !dashes && TryGrab(ref s, feet, wall, direction, world))
                horizontal = new Vector3(vertical = 0f);
        }

        StandOnWater(s, ref feet, ref vertical, ref grounded, !fell && !jumped, world);
        if (s.Under(Spell.Skywalk) && !grounded && !jumped && !s.Climbing && vertical <= 0f && !down)
            (grounded, vertical) = (true, 0f);
        if (grounded && s.Under(Spell.Slam))
            // Down there. The server sees to it what that does to others.
            s.GiftFor = 0;

        if (s.Burden.Pulls())
            Haul(ref s, start, ref feet, ref horizontal, grounded, world, frames, tick);

        s.AirTicks = grounded ? (byte)0 : jumped || pushed || s.AirTicks == byte.MaxValue || s.Climbing ? byte.MaxValue : (byte)(s.AirTicks + 1);
        s.Set(MoveFlags.Grounded, grounded);
        if (grounded || s.Climbing)
            s.Set(MoveFlags.Gliding, false);
        s.Velocity = horizontal with { Y = vertical };
        KeepOffShips(ref s, !fell, start, ref feet, world, frames, tick);
        s.Position = feet - frameOrigin;
        frames.Reframe(ref s, tick, world);

        if (!s.Burden.Allows(s.Frame))
            s.LetGo();
        if (s.Climbing || loaded || s.Gliding)
        {
            CoolDown(ref s, input);
            s.Disarm();
            if (loaded)
                s.Set(MoveFlags.AttackHeld, false);
            return thrown;
        }
        if (clicked && fell && grounded && s.Spell == Spell.Blink)
        {
            // They have to feel the ground first, or a jump in this very moment would save them from any fall. It comes one tick later.
            s.ClickHeld = clicked = false;
        }
        bool attacked = UpdateAttack(ref s, input, clicked, asks, world, frames, tick) || thrown;
        if (called && !stone)
            UseGift(ref s, input, fell, world, frames, tick);
        return attacked;
    }

    public const float DodgeSpeed = 9f;

    /// <summary>For how many ticks someone is off the ground who jumps into a strike in this very moment, or 0.</summary>
    private static int Leaves(in MoveState s)
    {
        int air = s.Strike.AirTicks(s.SwingTicks, s.Fists);
        return air > 0 && s.Falls == 0 && s.Strike.LandTicks(s.SwingTicks) + 1 - s.Windup == air ? air : 0;
    }

    /// <summary>Whether there is ground where a jump ends, so that nobody leaps off an island by a blow.</summary>
    private static bool Lands(Vector3 feet, Vector3 way, float far, ICollisionWorld world) =>
        world.Sweep(feet + way * far + new Vector3(0f, 1f, 0f), new Vector3(0f, -4f, 0f), out _);

    /// <summary>A roll, head first the way it goes.</summary>
    private static void StartDodge(ref MoveState s, Vector3 direction)
    {
        s.Disarm();
        s.Spend(CombatRules.DodgeCost);
        s.Dodge = CombatRules.DodgeTicks;
        s.Velocity = direction * (DodgeSpeed * s.Pace);
        s.Facing = MathF.Atan2(-direction.X, -direction.Z);
    }

    /// <param name="clicked">Whether they pressed the button just now.</param>
    /// <param name="asks">The strike whose key they pressed just now.</param>
    private static bool UpdateAttack(ref MoveState s, in PlayerInput input, bool clicked, Strike? asks, ICollisionWorld world, FrameTable frames, double tick)
    {
        if (s.Dodge > 0)
            s.Dodge--;
        s.Set(MoveFlags.Dodging, s.Dodge > CombatRules.DodgeEndTicks);
        bool free = s.Dodge == 0 && s.Down == 0 && s.Stagger == 0;
        UpdateGuard(ref s, free && (input.Buttons & Buttons.Guard) != 0, input.YawRadians);
        if (s.DrawTicks > 0)
            return UpdateBow(ref s, input, free);
        // An animal has no fists.
        if (s.SwingTicks > 0 && !(s.Fists && Items.Deed.Handless(s.Now)))
            return UpdateWeapon(ref s, input, free, asks);
        // Whoever switched to a tool has nothing raised any more.
        (s.Windup, s.Falls, s.Next) = (0, 0, 0);
        s.Set(MoveFlags.Winding, false);
        free &= s.Rests == 0;
        if (s.Spell != Spell.None)
            return UpdateSpell(ref s, input, free && clicked, world, frames, tick);
        // A grapple is thrown before anyone moves.
        if (!free || s.Guarded > 0 || s.Grapple > 0 || s.Engine != EngineDoes.None)
        {
            CoolDown(ref s, input);
            s.Set(MoveFlags.AttackHeld, false);
            return false;
        }
        // Holding the button keeps swinging, or felling a tree would take a lot of clicking.
        if (!CoolDown(ref s, input) || s.AttackCooldown > 0)
            return false;
        s.AttackCooldown = AttackTicks;
        s.Facing = input.YawRadians;
        return true;
    }

    /// <summary>Nobody can guard right after a strike, or striking would never be a risk.</summary>
    private static void UpdateGuard(ref MoveState s, bool wanted, float yaw)
    {
        bool guards = wanted && s.Guard != Guard.None && !s.Has(MoveFlags.Exhausted) && s.Windup == 0 && s.Rests == 0
            && (s.Guarded > 0 || s.SwingTicks > 0 || s.AttackCooldown <= Math.Max(s.SwingTicks, AttackTicks) / 3);
        if (guards)
        {
            s.Guarded = s.Guarded > 0 ? (byte)Math.Min(byte.MaxValue, s.Guarded + 1) : s.GuardRest > 0 ? (byte)(CombatRules.ParryTicks + 1) : (byte)1;
            // From the first moment on, also for someone who was walking away.
            s.Facing = yaw;
        }
        else if (s.Guarded > 0)
            (s.Guarded, s.GuardRest) = (0, CombatRules.GuardRestTicks);
        s.Set(MoveFlags.Guarding, guards);
    }

    /// <summary>
    /// A press raises the weapon, and from then on nothing but a blow or a fall ends it before it has landed and they have hold of it again. That is what
    /// makes a strike worth thinking about, and gives the other time to answer.
    /// </summary>
    private static bool UpdateWeapon(ref MoveState s, in PlayerInput input, bool free, Strike? asks)
    {
        bool follows = s.Rests > 0 && s.Strike is Strike.Slash or Strike.Sweep, lands = false, held = CoolDown(ref s, input);
        s.Set(MoveFlags.AttackHeld, false);
        if (!free || s.Guarded > 0)
            (s.Windup, s.Falls, s.Next) = (0, 0, 0);
        else
        {
            // Fists go on for as long as the button is down, or it would take a lot of clicking to get anything with bare hands.
            if (s.Fists && held)
                asks ??= Strike.Slash;
            // One that is asked for while another goes up is only impatience.
            if (asks is { } wants && (s.Windup == 0 || s.Falls > 0))
                s.Next = (byte)(wants + 1);
            if (s.Falls > 0)
                lands = --s.Falls == 0;
            else if (s.Windup > 0)
            {
                int raise = s.Strike.RaiseTicks(s.SwingTicks);
                bool holds = s.Strike == Strike.Overhead && (input.Buttons & Buttons.Overhead) != 0 && s.Windup < raise + Strikes.HeldTicks;
                if (s.Windup < raise || holds)
                    s.Windup++;
                else
                    s.Falls = Strikes.FallTicks;
            }
            else if (s.Next > 0 && s.AttackCooldown == 0)
            {
                var next = (Strike)(s.Next - 1);
                // Whoever goes on slashing at once does it from the side where the weapon is by now.
                s.Strike = next == Strike.Slash && follows ? Strike.Backslash : next;
                if (Runs(s, input))
                    s.Strike = next.FromRun(s.Fists);
                (s.Next, s.Windup) = (0, 1);
            }
        }
        if (lands)
        {
            s.Set(MoveFlags.Heavy, s.Strike.Base() == Strike.Overhead && !s.Has(MoveFlags.Exhausted));
            s.Windup = 0;
            s.Rests = s.AttackCooldown = s.Strike.RestTicks(s.SwingTicks);
            s.Spend(s.Strike.CostWith(s.SwingTicks));
            if (s.Burden == Burden.Flyer)
                s.Facing = input.YawRadians;
        }
        s.Set(MoveFlags.Winding, s.Windup > 0);
        return lands;
    }

    /// <summary>Whether someone runs as fast as it takes to strike out of it. It is no matter if they let go of the way ahead in that very moment.</summary>
    private static bool Runs(in MoveState s, in PlayerInput input) => (s.Has(MoveFlags.Sprinting) || (input.Buttons & Buttons.Sprint) != 0 && !s.Has(MoveFlags.Exhausted)) && s is { Grounded: true, Burden: Burden.None } && new Vector2(s.Velocity.X, s.Velocity.Z).Length() > SprintSpeed * 0.75f * s.Pace;

    /// <summary>Holding the button draws a bow, and letting go shoots. The guard button lowers it without a shot.</summary>
    private static bool UpdateBow(ref MoveState s, in PlayerInput input, bool free)
    {
        bool held = CoolDown(ref s, input), shoots = false;
        s.Set(MoveFlags.AttackHeld, false);
        if (!free || s.DrawTicks == MoveState.NoArrow || (input.Buttons & Buttons.Guard) != 0 || s.Has(MoveFlags.Exhausted))
        {
            if (s.Windup > 0)
                s.AttackCooldown = Math.Max(s.AttackCooldown, CombatRules.FlinchTicks);
            s.Windup = 0;
        }
        else if (s.Windup == 0)
            s.Windup = held && s.AttackCooldown == 0 ? (byte)1 : (byte)0;
        else if (held && s.Windup < s.DrawTicks)
            s.Windup++;
        else if (held)
            s.Spend(CombatRules.HoldCost);
        else
        {
            shoots = s.Windup >= CombatRules.ShortestDraw;
            s.Windup = 0;
            if (shoots)
            {
                s.AttackCooldown = CombatRules.BowRestTicks;
                s.Spend(CombatRules.ShotCost);
            }
        }
        s.Set(MoveFlags.Winding, s.Windup > 0);
        return shoots;
    }

    /// <summary>Returns true if the attack button is down.</summary>
    private static bool CoolDown(ref MoveState s, in PlayerInput input)
    {
        if (s.AttackCooldown > 0)
            s.AttackCooldown--;
        if (s.Rests > 0)
            s.Rests--;
        bool held = (input.Buttons & Buttons.Attack) != 0;
        s.Set(MoveFlags.AttackHeld, held);
        return held;
    }

    /// <summary>Getting less far than this in a step, with a wall in the way, counts as standing still.</summary>
    private const float StuckDistance = 0.008f;
    /// <summary>The same for someone who doesn't try to go anywhere. The physics pushes them this far on stairs or on the steepest slope they can stand on.</summary>
    private const float StandDistance = 0.015f;

    /// <summary>Returns whether a wall was in the way.</summary>
    /// <param name="step">How far past an edge they must get to stand on it.</param>
    private static bool SlideAlongGround(ref Vector3 feet, ref Vector3 velocity, ICollisionWorld world, float step = 0.14f)
    {
        bool blocked = false;
        Vector3 motion = velocity * SimConfig.TickDelta;
        for (int i = 0; i < MaxSlides && motion.LengthSquared() > 1e-8f; i++)
        {
            if (!world.Sweep(feet, motion, out var hit))
            {
                feet += motion;
                return blocked;
            }
            feet += hit.Travel;
            Vector3 left = motion - hit.Travel;
            if (hit.Normal.Y >= MinFloorY)
            {
                // Walkable slope: follow it at the same horizontal speed.
                float rise = -(hit.Normal.X * left.X + hit.Normal.Z * left.Z) / hit.Normal.Y;
                motion = new Vector3(left.X, rise, left.Z);
                continue;
            }
            if (TryStepUp(ref feet, left, world, step))
                return false;
            blocked = true;
            // Wall or steep slope: slide sideways, never upward.
            Vector3 wall = new(hit.Normal.X, 0f, hit.Normal.Z);
            if (wall.LengthSquared() < 1e-6f)
            {
                velocity = Vector3.Zero;
                return true;
            }
            wall = Vector3.Normalize(wall);
            left.Y = 0f;
            motion = left - wall * MathF.Min(0f, Vector3.Dot(left, wall));
            velocity -= wall * MathF.Min(0f, Vector3.Dot(velocity, wall));
        }
        return blocked;
    }

    private static bool TryStepUp(ref Vector3 feet, Vector3 motion, ICollisionWorld world, float step)
    {
        motion.Y = 0f;
        float length = motion.Length();
        if (length < 1e-4f)
            return false;
        // The rounded capsule must get far enough past the edge that it rests on a walkable angle.
        // With a 0.35 m radius and a 48 degree limit that takes 0.09 m, plus some slack.
        motion *= MathF.Max(length, step) / length;

        Vector3 p = feet;
        p += world.Sweep(p, new Vector3(0f, StepHeight, 0f), out var up) ? up.Travel : new Vector3(0f, StepHeight, 0f);
        float lifted = p.Y - feet.Y;
        // The physics lets things sink in by about 2 cm before calling it a hit. Without room to spare, someone pushing
        // against a wall at the top of a slope would step into it and be thrown back out, over and over.
        if (lifted < 0.02f || world.Sweep(p, motion * ((motion.Length() + 0.05f) / motion.Length()), out _))
            return false;
        p += motion;
        if (!world.Sweep(p, new Vector3(0f, -lifted, 0f), out var down) || down.Normal.Y < MinFloorY)
            return false;
        feet = p + down.Travel;
        return true;
    }

    /// <param name="wall">Direction out of the last steep surface touched, or zero.</param>
    private static bool SlideThroughAir(ref Vector3 feet, ref Vector3 horizontal, ref float vertical, ICollisionWorld world, out Vector3 wall)
    {
        wall = default;
        Vector3 velocity = horizontal with { Y = vertical };
        Vector3 motion = velocity * SimConfig.TickDelta;
        bool landed = false;
        for (int i = 0; i < MaxSlides && motion.LengthSquared() > 1e-8f; i++)
        {
            if (!world.Sweep(feet, motion, out var hit))
            {
                feet += motion;
                break;
            }
            feet += hit.Travel;
            if (hit.Normal.Y >= MinFloorY && velocity.Y <= 0f)
            {
                landed = true;
                velocity.Y = 0f;
                break;
            }
            wall = hit.Normal;
            Vector3 left = motion - hit.Travel;
            motion = left - hit.Normal * MathF.Min(0f, Vector3.Dot(left, hit.Normal));
            velocity -= hit.Normal * MathF.Min(0f, Vector3.Dot(velocity, hit.Normal));
        }
        horizontal = velocity with { Y = 0f };
        vertical = velocity.Y;
        return landed;
    }

    private static Vector3 Approach(Vector3 from, Vector3 to, float maxDelta)
    {
        Vector3 d = to - from;
        float length = d.Length();
        return length <= maxDelta ? to : from + d * (maxDelta / length);
    }
}
