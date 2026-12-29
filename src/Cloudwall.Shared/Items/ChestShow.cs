using System;
using System.Numerics;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.Items;

/// <summary>How a chest shines while it opens, which tells how good the best thing in it is.</summary>
public enum ChestLight : byte { Plain, Good, Relic, Wonder }

/// <summary>A chest that opens right now, as everyone nearby sees it.</summary>
/// <param name="Tick">When it began.</param>
/// <param name="By">Who opened it.</param>
/// <param name="Wide">How wide the things in the air are spread, from 0 to 1. Less than 1 where walls are close.</param>
/// <param name="Turn">Which way the half circle faces, measured from the front of the chest. It is toward whoever opens it.</param>
/// <param name="Flies">What flies out, in that order, so the best is last.</param>
public sealed record ChestOpening(uint Tick, uint By, ChestLight Light, float Wide, float Turn, ItemStack[] Flies);

/// <summary>
/// What happens when while a found chest opens, in ticks since someone touched it. The same for whoever lets things fall and whoever draws and plays it.
/// Things fly out into half a circle above the chest with the best in the middle, hang there for a while, and then all fall at once.
/// </summary>
public static class ChestShow
{
    /// <summary>When the lid begins to go up, when the first thing flies out, and when the last and best does, which is on the last note.</summary>
    public const int Lifts = 9, First = 18, Last = 40;
    /// <summary>How long each takes to its place, and how long all of them hang there.</summary>
    public const int Rises = 12, Hangs = 2 * SimConfig.TickRate;
    /// <summary>When all of it is over, and what came out falls. Nobody has to wait for that if there was only a strange fruit.</summary>
    public static int Takes(int things) => things == 0 ? Last + 26 : Last + Rises + Hangs;

    public static int FliesAt(int which, int of) => of <= 1 ? Last : (int)MathF.Round(First + (Last - First) * (which / (of - 1f)));

    /// <summary>In seconds.</summary>
    public static float Seconds(int ticks) => ticks * SimConfig.TickDelta;

    /// <summary>How far above the ground the middle of the half circle is, and the least that it is from there to each thing. High enough to be seen past whoever stands in front.</summary>
    public const float Middle = 0.95f, Radius = 1f;

    /// <summary>Where one of the things hangs, measured from the foot of the chest, with whoever opens it toward +Z.</summary>
    /// <param name="which">The number in the order in which they fly out.</param>
    /// <param name="fruit">Whether a strange fruit has the place in the middle.</param>
    public static Vector3 PlaceOf(int which, int of, bool fruit, float wide)
    {
        // The best is in the middle, and the others are beside it to either side in turn.
        int rank = of - 1 - which + (fruit ? 1 : 0), steps = (of + (fruit ? 1 : 0)) / 2;
        float step = steps == 0 ? 0f : MathF.Min(0.66f, 1.36f / steps), turn = step * ((rank + 1) / 2) * (rank % 2 == 1 ? 1f : -1f);
        float far = steps == 0 ? Radius : MathF.Max(Radius, 0.42f / step);
        // Between walls it is taller instead, so that nothing hangs in front of something else.
        float tall = wide <= 0f ? 1f : 1f + 0.7f * (1f - wide);
        return new Vector3(MathF.Sin(turn) * far * wide, Middle + MathF.Cos(turn) * far * tall, 0.2f);
    }

    /// <summary>How they are turned as they begin to fall: with what is their upper side on the ground toward whoever stands in front.</summary>
    public static readonly Quaternion Shown = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.9f) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f);

    public static ChestLight LightOf(in ItemStack stack, GameData data)
    {
        var kind = data.KindOf(stack);
        return kind.Fruit || stack.Find.Grade == FindGrade.Wonder ? ChestLight.Wonder
            : stack.Find.Grade == FindGrade.Relic || stack.Traits != Trait.None || kind.Grants != null ? ChestLight.Relic
            : stack.Find.Made ? ChestLight.Good : ChestLight.Plain;
    }

    /// <summary>For the order in which things come out.</summary>
    public static float WorthOf(in ItemStack stack, GameData data) => (int)LightOf(stack, data) * 1000f + (data.KindOf(stack).Uses > 0 ? 500f : 0f) - Math.Min((int)stack.Count, 400);
}
