using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// Compares how large everything is that lies on the ground with what the server is told ("lies" in items.json, and <see cref="Lying"/> for finds).
/// Says what is wrong. Run with: --headless --path game -- --measure
/// </summary>
public partial class Measure : Node
{
    /// <summary>Nobody sees two centimeters, or a tenth.</summary>
    private const float Slack = 0.02f, Share = 0.1f;

    public override void _Ready()
    {
        static string Read(string name) => Godot.FileAccess.GetFileAsString("res://data/" + name);
        var data = GameData.Parse(Read("items.json"), Read("rules.json"), Read("recipes.json"), Read("pieces.json"));
        int wrong = 0;
        foreach (var kind in data.Items.Where(k => !k.Found && k != data.Gathering?.Log))
        {
            var size = SizeOf(kind, data).Max(Vector3.One * 0.02f);
            if (kind.Rolls)
                size = Vector3.One * Mathf.Max(size.X, Mathf.Max(size.Y, size.Z));
            var told = Lying.One(kind);
            if (kind.Lies != default && Fits(size, told))
                continue;
            wrong++;
            GD.Print(FormattableString.Invariant($"[measure] {kind.Id} \"lies\": [{size.X:0.##}, {size.Y:0.##}, {size.Z:0.##}]"));
        }
        foreach (var kind in data.Items.Where(k => k is { Found: true, Fruit: false }))
        {
            // Each is different, so the server only knows them roughly.
            List<Vector3> all = [], off = [];
            for (uint seed = 1; seed <= 40; seed++)
            {
                var dice = new Dice(seed);
                var find = Find.Roll(kind, FindGrade.Relic, Craftwork.Any(seed % 2 == 0, ref dice), ref dice);
                var made = kind with { Find = find };
                var told = Lying.One(made);
                var size = SizeOf(made, data);
                all.Add(size);
                off.Add(size - new Vector3(told.X, told.Y, told.Z));
            }
            Vector3 Mean(List<Vector3> of) => of.Aggregate((a, b) => a + b) / of.Count;
            Vector3 most = off.Aggregate((a, b) => a.Abs().Max(b.Abs()));
            GD.Print($"[measure] {kind.Id}: about {Mean(all):0.00}, off by {Mean(off):0.00}, at most {most:0.00}");
            if (Mean(off).Abs() is var m && Mathf.Max(m.X, Mathf.Max(m.Y, m.Z)) > 0.08f)
                wrong++;
        }
        GD.Print(wrong == 0 ? "[measure] RESULT: ok, everything is as large as the server thinks" : $"[measure] RESULT: {wrong} PROBLEMS");
        GetTree().Quit(wrong == 0 ? 0 : 1);
    }

    private static bool Fits(Vector3 size, System.Numerics.Vector3 told)
    {
        for (int i = 0; i < 3; i++)
            if (Mathf.Abs(size[i] - told[i]) > Mathf.Max(Slack, size[i] * Share))
                return false;
        return true;
    }

    private static Vector3 SizeOf(ItemKind kind, GameData data)
    {
        var thing = Things.Of(kind, data);
        var size = Things.RoomOf(thing).Size;
        thing.Free();
        return size;
    }
}
