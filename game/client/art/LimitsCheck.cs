using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// Lets every body go through a fight with every kind of a weapon, and looks at each moment of it: arms, hands and blades stay out of the body, no joint
/// goes further than it can, and nothing jumps. It prints the worst of everything, and where that was.
/// </summary>
public partial class LimitsCheck(string only, string log, string look, string folder) : Node
{
    private static readonly string[] Bodies = ["man", "woman", "bandit", "guard", "chief", "trader", "archer"];
    private static readonly (string Name, string Held, string Shield)[] Arms = [("fists", "", ""), ("sword", "stone_sword", ""), ("shield", "iron_sword", "wooden_shield"), ("spear", "iron_spear", ""), ("club", "club", "")];

    /// <summary>What they do, for how long, and what begins it.</summary>
    private static readonly (string Does, float Lasts, MoveFlags Flags, float Walks, Strike? Strikes)[] Acts =
    [
        ("stands", 0.6f, 0, 0f, null), ("walks", 1.1f, 0, 1.7f, null), ("runs", 1f, 0, 5.5f, null),
        ("slash", 1f, 0, 0f, Strike.Slash), ("backslash", 1f, 0, 0f, Strike.Backslash), ("slash2", 0.7f, 0, 0f, Strike.Slash), ("backslash2", 1f, 0, 0f, Strike.Backslash),
        ("thrust", 1.2f, 0, 0f, Strike.Thrust), ("overhead", 1.6f, 0, 0f, Strike.Overhead), ("ready", 0.8f, 0, 0f, null), ("steps", 0.8f, 0, -1.4f, null),
        ("walks and slashes", 1f, 0, 1.2f, Strike.Slash), ("walks and thrusts", 1.1f, 0, 1.2f, Strike.Thrust),
        ("guard", 0.6f, MoveFlags.Guarding, 0f, null), ("blocks", 0.6f, MoveFlags.Guarding, 0f, null), ("parries", 0.6f, MoveFlags.Guarding, 0.8f, null), ("lets go", 0.5f, 0, 0f, null),
        ("hit by a slash", 0.6f, 0, 0f, null), ("hit by a thrust", 0.6f, 0, 0f, null), ("hit by an overhead", 0.6f, 0, 0f, null), ("reels", 1.3f, MoveFlags.Staggered, 0f, null), ("over", 4.5f, 0, 0f, null),
        ("runs again", 0.6f, 0, 7.5f, null), ("sweep", 1.5f, 0, 6.5f, Strike.Sweep), ("runs on", 0.6f, 0, 7.5f, null), ("lunge", 1.6f, 0, 6.5f, Strike.Lunge), ("runs more", 0.6f, 0, 7.5f, null), ("leap", 2.3f, 0, 6.5f, Strike.Leap), ("rests", 4.5f, 0, 0f, null),
        ("crouches", 0.8f, MoveFlags.Crouching, 0f, null), ("sneaks", 1.3f, MoveFlags.Crouching, 2.2f, null), ("crouches and slashes", 1f, MoveFlags.Crouching, 0f, Strike.Slash), ("crouches and thrusts", 1.2f, MoveFlags.Crouching, 0f, Strike.Thrust), ("crouches and strikes down", 1.6f, MoveFlags.Crouching, 0f, Strike.Overhead),
        ("crouches and guards", 0.6f, MoveFlags.Crouching | MoveFlags.Guarding, 0f, null), ("crouches ready", 0.8f, MoveFlags.Crouching, 0f, null), ("stands up", 0.8f, 0, 0f, null),
    ];

    /// <param name="Most">More than that is wrong.</param>
    private sealed record Kind(string Name, float Most, string Unit);
    /// <summary>Sleeves, coats and armor give a little, and the stout ones have the most of it. Few moments may come close to any of these.</summary>
    private static readonly Kind[] Kinds =
    [
        new("arm in the body", 0.17f, "m"), new("hand in the body", 0.03f, "m"), new("blade in the body", 0.04f, "m"), new("elbow shuts to", 30f, "°"), new("lower arm rolls", 100f, "°"),
        new("wrist goes up or down", 52f, "°"), new("wrist goes to the side", 8f, "°"), new("knee shuts to", 30f, "°"), new("head turns", 80f, "°"), new("legs in each other", 0.05f, "m"), new("weapon off its way", 95f, "°"), new("right hand turns in a frame", 60f, "°"), new("left hand turns in a frame", 75f, "°"), new("right hand moves in a frame", 0.35f, "m"), new("left hand moves in a frame", 0.35f, "m"), new("right hand jerks", 0.25f, "m"), new("left hand jerks", 0.3f, "m"),
    ];

    private int _frame;

    public override void _Process(double delta)
    {
        // Whatever loads in the background has to be there first.
        if (++_frame < 3)
            return;
        SetProcess(false);
        var data = Shared.Items.GameData.Parse(Read("items.json"), Read("rules.json"), Read("recipes.json"), Read("pieces.json"));
        var worst = new Dictionary<(int Kind, string Does), (float Much, string Where)>();
        int frames = 0, beyond = 0;
        bool slim = false;
        var by = new Dictionary<string, int>();
        foreach (string body in Bodies)
            foreach (var (name, held, shield) in Arms)
            {
                if (only != "" && !(body + "/" + name).StartsWith(only))
                    continue;
                var person = new CharacterView(body, "");
                AddChild(person);
                person.SetProcess(false);
                ushort? Of(string id) => id == "" ? null : data.Find(id)!.Index;
                person.Wear(null, default, Of(shield), data);
                person.Hold(Of(held), data);
                Vector3 at = default;
                CharacterView.Strained? was = null, before = null;
                const float step = 1f / 60f;
                foreach (var act in Acts)
                {
                    // Only players ever do that.
                    if (body is not ("man" or "woman") && (act.Does.StartsWith("crouches") || act.Does is "sneaks" or "stands up"))
                        continue;
                    if (act.Does == "blocks")
                        person.Jolt(Vector3.Back, 1f, Strike.Slash);
                    if (act.Does == "parries")
                        person.TurnAside();
                    if (act.Does.StartsWith("hit by"))
                        person.Jolt(Vector3.Back, 1f, act.Does.EndsWith("slash") ? Strike.Slash : act.Does.EndsWith("thrust") ? Strike.Thrust : Strike.Overhead);
                    if (act.Does == "reels")
                        person.Jolt(Vector3.Back, 1.5f, Strike.Overhead);
                    int swing = held == "" ? 16 : name == "club" ? 30 : 22;
                    float raises = act.Strikes?.RaiseTicks(swing) * SimConfig.TickDelta ?? 0f, falls = raises + Strikes.FallTicks * SimConfig.TickDelta, rests = falls + (act.Strikes?.RestTicks(swing) * SimConfig.TickDelta ?? 0f);
                    for (float t = 0f; t < act.Lasts; t += step)
                    {
                        if (act.Strikes is { } strike)
                            person.Strikes(strike, t < raises ? StrikePhase.Raises : t < falls ? StrikePhase.Falls : t < rests ? StrikePhase.Follows : StrikePhase.None, swing);
                        else
                            person.Strikes(Strike.Slash, StrikePhase.None, swing);
                        // Out of a run they go on until it lands, and then skid to a stop. Some of them jump.
                        float pace = act.Walks, high = 0f;
                        if (act.Strikes is { } runs && runs.Runs())
                        {
                            pace = t < raises ? pace : t < falls ? runs.Kind().Step : Mathf.Max(0f, runs.Kind().Step - 42f * (t - falls));
                            float air = runs.AirTicks(swing, held == "") * SimConfig.TickDelta, up = t - (falls - air);
                            high = air > 0f && up > 0f && up < air ? Locomotion.Gravity / 2f * up * (air - up) : 0f;
                        }
                        at += new Vector3(0f, 0f, -pace * step);
                        person.Tread(at with { Y = high }, 0f, 0, step);
                        person.Pose(0f, act.Flags | (high > 0f ? 0 : MoveFlags.Grounded), swings: false);
                        person._Process(step);
                        var now = person.Strain();
                        float[] all =
                        [
                            now.Arm, now.Hand, now.Blade, Mathf.RadToDeg(now.Elbow), Mathf.RadToDeg(now.Roll), Mathf.RadToDeg(now.Wrist), Mathf.RadToDeg(now.Aside), Mathf.RadToDeg(now.Knee), Mathf.RadToDeg(now.Head), now.Legs, Mathf.RadToDeg(now.Off),
                            was is { } a ? Mathf.RadToDeg(Turns(a.Right, now.Right)) : 0f, was is { } b ? Mathf.RadToDeg(Turns(b.Left, now.Left)) : 0f,
                            was is { } c ? c.Right.Origin.DistanceTo(now.Right.Origin) : 0f, was is { } d ? d.Left.Origin.DistanceTo(now.Left.Origin) : 0f,
                            Jerks(before, was, now, l => l.Right.Origin), Jerks(before, was, now, l => l.Left.Origin),
                        ];
                        (before, was) = (was, now);
                        frames++;
                        if (look != "" && act.Does == log && t >= look.ToFloat() - 0.001f)
                        {
                            Look(person);
                            return;
                        }
                        bool far = false;
                        for (int k = 0; k < all.Length; k++)
                        {
                            bool least = k is 3 or 7;
                            if (!worst.TryGetValue((k, act.Does), out var much) || (least ? all[k] < much.Much : all[k] > much.Much))
                                worst[(k, act.Does)] = (all[k], $"{body}/{name} at {t:0.00} s{(k == 0 ? ", " + now.Where : "")}");
                            // Whoever wears a coat or armor has more that gives.
                            float most = k == 0 && body is not ("chief" or "trader") ? 0.11f : Kinds[k].Most;
                            slim |= k == 0 && all[k] > most;
                            far |= least ? all[k] < Kinds[k].Most : all[k] > most;
                        }
                        beyond += far ? 1 : 0;
                        if (far)
                            by[act.Does + " " + name] = by.GetValueOrDefault(act.Does + " " + name) + 1;
                        if (log != "" && act.Does == log)
                            GD.Print($"[limits] {body}/{name} {t:0.00} {string.Join(" ", all.Select((a, k) => a.ToString(k is 0 or 1 or 2 or 9 or > 12 ? "0.00" : "0")))} {now.Where}");
                    }
                }
                person.QueueFree();
            }
        int bad = slim ? 1 : 0;
        for (int k = 0; k < Kinds.Length; k++)
        {
            bool least = k is 3 or 7;
            var all = worst.Where(w => w.Key.Kind == k).OrderBy(w => least ? w.Value.Much : -w.Value.Much).ToArray();
            bool ok = least ? all[0].Value.Much >= Kinds[k].Most : all[0].Value.Much <= Kinds[k].Most;
            bad += ok ? 0 : 1;
            GD.Print($"[limits] {(ok ? "ok " : "BAD")} {Kinds[k].Name} ({(least ? "at least" : "at most")} {Kinds[k].Most}{Kinds[k].Unit}): " + string.Join(", ", all.Take(ok ? 1 : 6).Select(w => $"{w.Value.Much:0.00} {w.Key.Does} [{w.Value.Where}]")));
        }
        GD.Print($"[limits] RESULT problems={bad} frames={frames} beyond={beyond}");
        GD.Print("[limits] beyond in " + string.Join(", ", by.OrderByDescending(b => b.Value).Take(12).Select(b => $"{b.Key}: {b.Value}")));
        GetTree().Quit(bad == 0 ? 0 : 1);
    }

    /// <summary>Takes a picture of that moment, from all sides.</summary>
    private async void Look(CharacterView person)
    {
        GetWindow().Size = new Vector2I(1920, 640);
        GD.Print($"[limits] {person.Strain()}");
        RemoveChild(person);
        var world = new SubViewport { Size = new Vector2I(480, 640), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Msaa4X };
        float[] turns = [0f, 60f, -60f, 180f];
        for (int i = 0; i < turns.Length; i++)
        {
            var on = new SubViewportContainer { Position = new Vector2(i * 480, 0) };
            AddChild(on);
            var view = i == 0 ? world : new SubViewport { Size = world.Size, World3D = world.FindWorld3D(), RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Msaa4X };
            on.AddChild(view);
            var way = new Basis(Vector3.Up, Mathf.DegToRad(180f + turns[i])) * new Basis(Vector3.Right, -0.15f);
            var eye = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 1.7f, Near = 0.01f, Far = 9f };
            view.AddChild(eye);
            eye.GlobalTransform = new Transform3D(way, person.Position + Vector3.Up * 1.15f + way * new Vector3(0f, 0f, 3f));
        }
        world.AddChild(person);
        world.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, 150, 0) });
        world.AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color("9fd0f5"), AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.White, AmbientLightEnergy = 0.55f } });
        for (int i = 0; i < 6; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng(folder);
        GetTree().Quit();
    }

    /// <summary>How suddenly something goes another way.</summary>
    private static float Jerks(CharacterView.Strained? before, CharacterView.Strained? was, CharacterView.Strained now, Func<CharacterView.Strained, Vector3> of) => before is { } a && was is { } b ? (of(now) - of(b) * 2f + of(a)).Length() : 0f;

    private static float Turns(Transform3D from, Transform3D to) => from.Basis.GetRotationQuaternion().AngleTo(to.Basis.GetRotationQuaternion());
    private static string Read(string name) => Godot.FileAccess.GetFileAsString("res://data/" + name);
}
