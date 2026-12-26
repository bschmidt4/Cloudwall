using System;
using System.Linq;
using Cloudwall.Server;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using NQuaternion = System.Numerics.Quaternion;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Server;

/// <summary>For load tests: covers an area with lying logs and keeps a number of them rolling.</summary>
public sealed class LogTest
{
    private readonly WorldObjects _objects;
    private readonly Random _random = new(1);
    private readonly uint[] _ids;
    private readonly int _rolling;

    public LogTest(WorldObjects objects, TerrainMap map, int count, int rolling, float radius)
    {
        _objects = objects;
        _rolling = rolling;
        var middle = map.Land.Starts[0];
        for (int tries = count * 20; objects.Count < count && tries > 0; tries--)
        {
            float a = _random.NextSingle() * MathF.Tau, r = MathF.Sqrt(_random.NextSingle()) * radius, yaw = _random.NextSingle() * MathF.Tau;
            float x = middle.X + MathF.Cos(a) * r, z = middle.Z + MathF.Sin(a) * r;
            // Lay it on the ground under its two ends.
            var half = new NVector3(MathF.Cos(yaw), 0, MathF.Sin(yaw)) * (LogShape.Length / 2f - LogShape.Radius);
            NVector3 End(float side) => new(x + half.X * side, map.HeightAt(x + half.X * side, z + half.Z * side) + LogShape.Radius, z + half.Z * side);
            NVector3 from = End(-1), to = End(1), along = NVector3.Normalize(to - from);
            if (!float.IsFinite(from.Y + to.Y) || map.Land.HasWater((int)x, (int)z))
                continue;
            var turn = NQuaternion.CreateFromAxisAngle(NVector3.Normalize(NVector3.Cross(NVector3.UnitY, along)), MathF.Acos(Math.Clamp(along.Y, -1f, 1f)));
            objects.Add(new ObjectPose((from + to) / 2f, turn), resting: true);
        }
        _ids = objects.Ids.ToArray();
    }

    public void Tick()
    {
        // A few tries per tick is plenty to keep the number up.
        for (int i = 0; i < 4 && _objects.MovingCount < _rolling; i++)
        {
            uint id = _ids[_random.Next(_ids.Length)];
            if (_objects.PoseOf(id) != null && !_objects.IsMoving(id))
                _objects.Push(id, new NVector3(_random.NextSingle() * 10f - 5f, 5f, _random.NextSingle() * 10f - 5f),
                    new NVector3(_random.NextSingle() * 6f - 3f, _random.NextSingle() * 6f - 3f, _random.NextSingle() * 6f - 3f));
        }
    }
}
