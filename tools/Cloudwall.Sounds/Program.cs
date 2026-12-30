using Cloudwall.Sounds;

// Makes the sounds of the game from recordings that anyone may use for anything.
//   look FILE…     what is in these recordings, part by part
//   make [NAME…]   everything in art/sounds.json, or only these
//   notes          the notes of the flute that people play in the game
//   music [NAME…]  plays the sheets in art/music, and the short ones in art/tunes
//   levels FILE…   how loud a recording of the game is, second by second

string root = Path.GetFullPath(".");
while (!File.Exists(Path.Combine(root, "art", "sounds.json")))
    root = Path.GetDirectoryName(root) ?? throw new FileNotFoundException("Run this inside the project, where art/sounds.json is.");
var recipe = Recipe.Load(root);
switch (args.FirstOrDefault())
{
    case "look":
        await Parallel.ForEachAsync(args.Skip(1), new ParallelOptions { MaxDegreeOfParallelism = 6 }, async (name, _) =>
        {
            try
            {
                string text = "";
                foreach (var file in recipe.Find(name))
                    text += Recipe.Describe(file, Files.Read(await recipe.Fetch(file)));
                Console.Write(text);
            }
            catch (Exception e)
            {
                Console.WriteLine($"{name}: {e.Message}");
            }
        });
        break;
    case "make":
        await recipe.Make(args[1..]);
        break;
    case "music":
        var music = new Music(recipe);
        foreach (var piece in Directory.GetFiles(Path.Combine(root, "art", "music"), "*.txt").Where(f => args.Length == 1 || args.Contains(Path.GetFileNameWithoutExtension(f))).Order())
            await music.Play(piece, Path.Combine(root, "game", "assets", "music"));
        foreach (var tune in Directory.GetFiles(Path.Combine(root, "art", "tunes"), "*.txt").Where(f => args.Length == 1 || args.Contains(Path.GetFileNameWithoutExtension(f))).Order())
            await music.Play(tune, Path.Combine(root, "game", "assets", "sounds"));
        break;
    case "notes":
        await new Music(recipe).Notes("flute", ["G4", "A4", "C5", "D5", "E5", "G5", "A5", "C6", "D6", "E6"], Path.Combine(root, "game", "assets", "sounds"));
        break;
    case "levels":
        foreach (string file in args.Skip(1))
        {
            var heard = Files.Read(file);
            Console.WriteLine($"{file}: {heard.Seconds:0} s, peak {20 * MathF.Log10(heard.Peak + 1e-6f):0.0} dB");
            for (int from = 0; from + heard.Hz <= heard.Length; from += heard.Hz)
                Console.Write($"{heard.Cut(from, heard.Hz).Loudness(0.9):0} ");
            Console.WriteLine();
        }
        break;
    default:
        Console.WriteLine("look FILE…, make [NAME…], music [NAME…], notes or levels FILE…");
        break;
}
