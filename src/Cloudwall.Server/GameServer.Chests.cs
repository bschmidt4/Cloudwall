using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>
/// Chests that are found burst open: the lid goes up, and what is in there flies out one after another and hangs in half a circle above it, the best
/// of it in the middle. After two seconds all of it falls, and lies around for anyone. Only a strange fruit stays in the air above the chest until
/// someone takes it. When what happens is in <see cref="ChestShow"/>. Until it falls, everything still is in the chest, so nothing can get lost.
/// </summary>
public sealed partial class GameServer
{
    private readonly List<(ServerPlayer By, uint Chest, ChestOpening It)> _openings = [];

    private void OpenChest(ServerPlayer p, uint id)
    {
        var all = Objects!.ContentsOf(id)!;
        ItemStack[] flies = [.. all.Where(s => !_options.Data.KindOf(s).Fruit).OrderBy(s => ChestShow.WorthOf(s, _options.Data))];
        var turned = Objects.PoseOf(id)!.Value.Rotation;
        float turn = MathF.IEEERemainder(LooksOf(p) - 2f * MathF.Atan2(turned.Y, turned.W), MathF.Tau);
        var it = new ChestOpening(CurrentTick, p.Id, all.Count == 0 ? ChestLight.Plain : all.Max(s => ChestShow.LightOf(s, _options.Data)), RoomAbove(Fan(id, turn), flies, all.Count > flies.Length), turn, flies);
        uint now = Objects.OpenChest(id, it);
        Took(p, id, now);
        _openings.Add((p, now, it));
    }

    /// <summary>From where, and turned how, things hang above a chest.</summary>
    private ObjectPose Fan(uint chest, float turn) => Objects!.PoseOf(chest)!.Value is var pose ? pose with { Rotation = pose.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn) } : default;

    /// <summary>Which way someone looks in the world.</summary>
    private float LooksOf(ServerPlayer p) => Frames.At(p.State.Frame, CurrentTick).FacingOut(p.LooksAt);

    /// <summary>How wide things can be spread above a chest, so that none is in a wall or beyond the edge of an island.</summary>
    private float RoomAbove(ObjectPose fan, ItemStack[] flies, bool fruit)
    {
        Vector3 mouth = fan.Position + new Vector3(0f, IslandShape.ChestSize.Y + 0.2f, 0f);
        foreach (float wide in (float[])[1f, 0.85f, 0.7f, 0.55f, 0.4f, 0.25f])
            if (Enumerable.Range(0, flies.Length).All(i => fan.Position + Vector3.Transform(ChestShow.PlaceOf(i, flies.Length, fruit, wide), fan.Rotation) is var at
                && !_collision.WallBetween(mouth, at + (at - mouth) * 0.2f) && _collision.Ray(at, at - new Vector3(0f, 4f, 0f), out _)))
                return wide;
        return 0f;
    }

    /// <summary>Call once per tick.</summary>
    private void UpdateChests()
    {
        for (int i = _openings.Count - 1; i >= 0; i--)
        {
            var (by, chest, it) = _openings[i];
            // It may have been put away as nobody is near any more, or its island is gone.
            if (Objects?.ContentsOf(chest) is not { } contents)
            {
                _openings.RemoveAt(i);
                continue;
            }
            if (CurrentTick < it.Tick + ChestShow.Takes(it.Flies.Length))
                continue;
            _openings.RemoveAt(i);
            var left = contents.ToList();
            ItemStack[] falls = [.. it.Flies.Where(left.Remove)];
            var pose = Fan(chest, it.Turn);
            ushort frame = Objects.FrameOf(chest);
            bool fruit = left.Count > 0;
            Took(by, chest, Objects.SetContents(chest, [.. left]));
            // The world is full, so all of it stays together.
            if (falls.Length > 0 && !RoomFor(falls.Length))
                LetFall(pose, frame, ChestShow.PlaceOf(0, 1, false, 0f), falls);
            else
                for (int n = 0; n < falls.Length; n++)
                    LetFall(pose, frame, ChestShow.PlaceOf(n, falls.Length, fruit, it.Wide), [falls[n]]);
        }
    }

    /// <summary>Lets something that hangs above a chest fall to the ground toward whoever opened it, or wherever else there is ground.</summary>
    private void LetFall(ObjectPose fan, ushort frame, Vector3 place, ItemStack[] what)
    {
        var at = fan.Position + Vector3.Transform(place, fan.Rotation);
        Vector3 speed = default;
        foreach (float ahead in (float[])[1f, 0.6f, -1f])
        {
            var way = Vector3.Transform(new Vector3(place.X * -0.3f, 0f, ahead), fan.Rotation);
            var lands = at + way * 0.6f;
            if (_collision.WallBetween(at, lands) || !_collision.Ray(lands, lands - new Vector3(0f, 4f, 0f), out _))
                continue;
            speed = way + new Vector3(0f, 0.5f, 0f);
            break;
        }
        Leave(frame, at, what, speed, fan.Rotation * ChestShow.Shown);
    }
}
