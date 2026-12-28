using System;
using System.IO;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// Saves a picture of people side by side, from close by or as a whole, to see whether every shape and style comes out right. Run with:
/// -- --faces folder --ids man,woman/Hair=Bun/Fat=0.8/Skin=70,any/12 [--across 4] [--turn 25] [--whole]
/// </summary>
public partial class FaceShow(string folder, string ids, int across, float turn, bool whole) : Node3D
{
    private readonly System.Collections.Generic.List<CharacterView> _people = [];
    private int _frame;

    public FaceShow() : this("", "", 1, 0f, false) { }

    /// <summary>A guise in words: who to begin with, and what is different.</summary>
    public static Guise Read(string words)
    {
        string[] w = words.Split('/');
        var guise = w[0] == "any" ? Guise.Any(w[1].ToInt() % 2 == 0 ? Figure.Man : Figure.Woman, new Random((int)GD.Hash(w[1] + "somebody") >> 1)) : Guise.Plain(w[0] == "woman" ? Figure.Woman : Figure.Man);
        foreach (string word in w)
        {
            if (word.Split('=') is not [var name, var much])
                continue;
            // "@EarTop=0.3:1:0" pulls both of them out and up, and "@-EarTop" only the right one.
            if (name.StartsWith('@'))
            {
                float[] by = [.. much.Split(':').Select(m => m.ToFloat())];
                foreach (bool right in name[1] == '-' ? [true] : new[] { false, true })
                    guise = guise.With(new Pulled(Enum.Parse<Spot>(name.TrimStart('@', '-')), right, by[0], by[1], by[2]));
                continue;
            }
            guise = name switch
            {
                "Hair" => guise.With(Enum.Parse<HairStyle>(much)), "Beard" => guise.With(Enum.Parse<BeardStyle>(much)), "Fringe" => guise.With(Enum.Parse<FringeStyle>(much)), "Tips" => guise.WithTipColor(Convert.ToUInt32(much, 16)), "RightEye" => guise.WithRightEyeColor(Convert.ToUInt32(much, 16)), "Scar" => guise.With(Enum.Parse<ScarStyle>(much)), "Skin" => guise.WithSkin(much.ToInt(), guise.Warmth),
                "HairColor" => guise.WithHairColor(Convert.ToUInt32(much, 16)).WithBeardColor(Convert.ToUInt32(much, 16)), "EyeColor" => guise.WithEyeColor(Convert.ToUInt32(much, 16)), "Lips" => guise.WithLipColor(Convert.ToUInt32(much, 16)),
                _ => Enum.TryParse<Shape>(name, out var shape) ? guise.With(shape, much.ToFloat()) : guise.With(Enum.Parse<Mark>(name), much.ToFloat()),
            };
        }
        return guise;
    }

    public override void _Ready()
    {
        var air = new Atmosphere();
        AddChild(air);
        air.SetTime(0.3f);
        string[] all = ids.Split(',');
        int rows = (all.Length + across - 1) / across;
        float cell = whole ? 2.2f : 0.46f;
        for (int i = 0; i < all.Length; i++)
        {
            ulong before = Time.GetTicksUsec();
            var person = new CharacterView(Read(all[i]), "");
            GD.Print($"[faces] {all[i]}: {(Time.GetTicksUsec() - before) / 1000f:0.0} ms");
            _people.Add(person);
            var spot = new Vector3((i % across - (across - 1) / 2f) * cell, ((rows - 1) / 2f - i / across) * cell, whole ? 0f : i / across * 2f);
            var stand = new Node3D { Position = spot + new Vector3(0, whole ? -1f : -1.66f * person.Like!.Guise.Tall / 1.8f, 0), RotationDegrees = new Vector3(0, 180 + turn, 0) };
            AddChild(stand);
            stand.AddChild(person);
            AddChild(new Label3D { NoDepthTest = true, Text = all[i], Position = spot + new Vector3(0, -cell * 0.47f, 2f), PixelSize = cell * 0.0016f, FontSize = 26 });
        }
        var camera = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = rows * cell, Position = new Vector3(0, 0, 20f) };
        AddChild(camera);
        camera.MakeCurrent();
        int wide = Math.Min(1900, across * 460);
        GetWindow().Size = new Vector2I(wide, wide * rows / across);
    }

    public override void _Process(double delta)
    {
        foreach (var person in _people)
            person.Pose(0f, MoveFlags.Grounded, false);
        if (++_frame < 30)
            return;
        Directory.CreateDirectory(folder);
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(folder, "faces.png"));
        GetTree().Quit();
    }
}
