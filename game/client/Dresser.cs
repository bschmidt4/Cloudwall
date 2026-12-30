using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;

namespace Cloudwall.Game.Client;

/// <summary>Puts clothes and arms on someone for a film. "7/GreatHelm:BlackIron,FullPlate:BlackIron,Straight" is a number for the dice, and what they wear and hold.</summary>
public static class Dresser
{
    public static IEnumerable<int> Dress(ClientSession session, string outfit)
    {
        if (outfit == "")
            yield break;
        string[] halves = outfit.Split('/');
        var dice = new Dice(uint.Parse(halves[0]));
        int weapon = -1;
        foreach (string piece in halves[1].Split(','))
        {
            string[] parts = piece.Split(':');
            var form = Enum.Parse<BladeForm>(parts[0]);
            var sort = (default(Find) with { Form = form }).Shape.Family;
            var kind = session.Data.Items.First(k => k.Found && k.Family == sort);
            bool arms = sort is FindSort.Blade or FindSort.Spear or FindSort.Club;
            var find = Find.Roll(kind, arms ? FindGrade.Used : FindGrade.Relic, Craftwork.Any(true, ref dice), ref dice);
            for (int i = 0; i < 4000 && find.Form != form; i++)
                find = Find.Roll(kind, arms ? FindGrade.Used : FindGrade.Relic, Craftwork.Any(true, ref dice), ref dice);
            if (parts.Length > 1)
                find = find with { Stuff = Enum.Parse<Stuff>(parts[1]) };
            int Slot() => session.Pack.Slots.ToList().FindIndex(s => s.Find == find);
            session.GiveItem(kind.Index, 1, find: find);
            for (int i = 0; i < 60 && Slot() < 0; i++)
                yield return 1;
            if (Slot() is var slot && slot < 0)
            {
                Godot.GD.Print($"PROBLEM: never got {piece}");
                continue;
            }
            if (arms)
                weapon = slot;
            else
                session.Wear(slot);
            yield return 6;
        }
        if (weapon >= 0)
            session.Hold(weapon);
    }
}
