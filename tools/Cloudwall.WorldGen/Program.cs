using System.Diagnostics;
using System.Globalization;
using Cloudwall.Shared.World;
using Cloudwall.WorldGen;

// Makes the mainland and saves it. The result is committed, so this only runs when the land should change.
// Usage: dotnet run -c Release --project tools/Cloudwall.WorldGen -- <output file> [seed] [radius] [preview.bmp]
// Or: -- ways <map file> <output file> to find the ways along the roads of a finished map, and places for camps.
// The radius of the full mainland is 4000. With 1000 it makes the first test land, and with less a tiny one.
if (args.Length == 0)
{
    Console.WriteLine("Usage: <output file> [seed] [radius] [preview.bmp]");
    return 1;
}
var clock = Stopwatch.StartNew();
if (args[0] == "ways")
{
    var land = LandMap.Load(args[1]);
    var roads = Ways.Find(land);
    roads = RoadMap.Create(roads.Land, roads.Places, roads.Starts, roads.Ways, Camps.Find(land, roads));
    File.WriteAllText(args[2], roads.Write());
    Console.WriteLine($"[ways] {roads.Places.Count} places, {roads.Ways.Count} ways, {roads.Camps.Count} camps, {roads.Ways.Sum(w => w.Length) / 1000f:0.0} km in {clock.Elapsed.TotalSeconds:0.0} s");
    return 0;
}
uint seed = args.Length > 1 ? uint.Parse(args[1], CultureInfo.InvariantCulture) : 4;
float radius = args.Length > 2 ? float.Parse(args[2], CultureInfo.InvariantCulture) : 4000f;
var map = new LandMap(radius > 2000f ? LandGenerator.Mainland(seed, radius) : LandGenerator.Create(seed, radius));
map.Save(args[0]);
if (args.Length > 3)
    Preview.Save(map, args[3]);
Console.WriteLine($"[worldgen] seed={seed} id={map.Id:x16} size={new FileInfo(args[0]).Length / 1e6:0.0} MB in {clock.Elapsed.TotalSeconds:0.0} s");
foreach (var p in map.Starts.Concat(map.Places))
    Console.WriteLine($"[worldgen] {p.Name}: {p.X:0}, {p.Z:0} at {map.SurfaceAt(p.X, p.Z):0} m, {map.BiomeAt((int)p.X, (int)p.Z)}");
return 0;
