using System.Text;
using System.Text.Json;

namespace Cloudwall.Sounds;

/// <summary>Where recordings come from and what becomes of them, as written in art/sounds.json.</summary>
public sealed class Recipe
{
    /// <param name="Repo">Owner and name on GitHub, and the exact version of it.</param>
    /// <param name="Folder">Where the pack is in there.</param>
    public sealed record Pack(string Repo, string Folder, string Title, string By, string Page);

    /// <summary>How to cut one sound, which may have many versions of itself.</summary>
    public sealed record Entry
    {
        public string Name { get; init; } = "";
        /// <summary>Pack and file. A star stands for anything.</summary>
        public string[] From { get; init; } = [];
        /// <summary>Which of the parts of each recording, counted from 0. None: all of it is one sound.</summary>
        public int[]? Parts { get; init; }
        /// <summary>How long it has to be quiet between two parts, in seconds.</summary>
        public double Gap { get; init; } = 0.09;
        /// <summary>How much quieter than the loudest moment still belongs to a part.</summary>
        public float Quiet { get; init; } = 34f;
        /// <summary>Where to begin and how long it may be, in seconds.</summary>
        public double Start { get; init; }
        public double Most { get; init; }
        /// <summary>How loud its loudest moment becomes, in decibels.</summary>
        public float Loud { get; init; } = -16f;
        /// <summary>Everything deeper or higher than this is taken out.</summary>
        public float Above { get; init; } = 45f;
        public float Below { get; init; }
        public double Pitch { get; init; } = 1.0;
        /// <summary>How quickly it fades in and out.</summary>
        public double In { get; init; } = 0.002;
        public double Out { get; init; } = 0.03;
        /// <summary>For how many seconds the end is laid over the beginning. Then it goes round and round, in stereo.</summary>
        public double Loop { get; init; }
        public bool Stereo { get; init; }
    }

    private sealed record File_(Dictionary<string, string> Repos, Dictionary<string, Pack> Packs, List<Entry> Sounds);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
    };
    private static readonly HttpClient Web = new() { Timeout = TimeSpan.FromMinutes(5) };

    private string _root = "";
    private File_ _file = null!;
    private readonly Dictionary<string, List<string>> _lists = [];
    private readonly SemaphoreSlim _one = new(1);

    public static Recipe Load(string root) => new()
    {
        _root = root, _file = JsonSerializer.Deserialize<File_>(System.IO.File.ReadAllText(Path.Combine(root, "art", "sounds.json")), Options)!,
    };

    private string Cache => Path.Combine(_root, "art", "raw", "sounds");
    private string Out => Path.Combine(_root, "game", "assets", "sounds");

    private Pack PackOf(string file) => _file.Packs.GetValueOrDefault(file.Split('/')[0]) ?? throw new KeyNotFoundException("no such pack");

    /// <summary>All files that fit something like "pack/*.ogg".</summary>
    public IEnumerable<string> Find(string name)
    {
        if (!name.Contains('*'))
            return [name];
        var pack = PackOf(name);
        string id = name.Split('/')[0];
        List<string> all;
        lock (_lists)
            if (!_lists.TryGetValue(pack.Repo, out all!))
                _lists[pack.Repo] = all = ListOf(pack.Repo).GetAwaiter().GetResult();
        string folder = pack.Folder == "" ? "" : pack.Folder + "/";
        return [.. all.Where(f => f.StartsWith(folder)).Select(f => id + "/" + f[folder.Length..])
            .Where(f => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(name, f)
                && Path.GetExtension(f).ToLowerInvariant() is ".ogg" or ".wav" or ".mp3" or ".flac").OrderBy(f => f, StringComparer.Ordinal)];
    }

    private async Task<List<string>> ListOf(string repo)
    {
        var (name, version) = Place(repo);
        string kept = Path.Combine(Cache, name.Replace('/', '_') + ".json");
        if (!System.IO.File.Exists(kept))
        {
            Directory.CreateDirectory(Cache);
            var ask = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{name}/git/trees/{version}?recursive=1");
            ask.Headers.UserAgent.ParseAdd("sound-tool");
            var answer = await Web.SendAsync(ask);
            answer.EnsureSuccessStatusCode();
            await System.IO.File.WriteAllTextAsync(kept, await answer.Content.ReadAsStringAsync());
        }
        using var doc = JsonDocument.Parse(await System.IO.File.ReadAllTextAsync(kept));
        return [.. doc.RootElement.GetProperty("tree").EnumerateArray().Where(e => e.GetProperty("type").GetString() == "blob").Select(e => e.GetProperty("path").GetString()!)];
    }

    private (string Name, string Version) Place(string repo) => _file.Repos[repo].Split('@') is [var name, var version] ? (name, version) : throw new FormatException(repo);

    /// <summary>Where the recording is on this computer. It is only ever fetched once.</summary>
    public async Task<string> Fetch(string file)
    {
        var pack = PackOf(file);
        string kept = Path.Combine(Cache, file.Replace('/', Path.DirectorySeparatorChar));
        if (System.IO.File.Exists(kept))
            return kept;
        var (name, version) = Place(pack.Repo);
        string rest = file[(file.IndexOf('/') + 1)..], path = pack.Folder == "" ? rest : pack.Folder + "/" + rest;
        var answer = await Web.GetAsync($"https://raw.githubusercontent.com/{name}/{version}/{string.Join('/', path.Split('/').Select(Uri.EscapeDataString))}");
        answer.EnsureSuccessStatusCode();
        Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
        await System.IO.File.WriteAllBytesAsync(kept + ".part", await answer.Content.ReadAsByteArrayAsync());
        System.IO.File.Move(kept + ".part", kept, true);
        return kept;
    }

    public static string Describe(string file, Sound sound)
    {
        var text = new StringBuilder($"{file}: {sound.Seconds:0.00} s, {sound.Hz} Hz x{sound.Channels.Length}, loud {sound.Loudness(0.1):0}, peak {20 * MathF.Log10(sound.Peak + 1e-6f):0}\n");
        var parts = sound.Parts(0.09, 34f);
        for (int i = 0; i < Math.Min(parts.Count, 40) && parts.Count > 1; i++)
        {
            var part = sound.Cut(parts[i].From, parts[i].Length);
            text.Append($"   {i}: {(double)parts[i].From / sound.Hz:0.00}+{part.Seconds:0.00} {part.Loudness(0.05):0}dB {part.Brightness():0}Hz");
            if (i % 4 == 3)
                text.Append('\n');
        }
        return parts.Count > 1 ? text.Append('\n').ToString() : text.ToString().TrimEnd() + $", {sound.Brightness():0} Hz\n";
    }

    public async Task Make(string[] only)
    {
        Directory.CreateDirectory(Out);
        await Parallel.ForEachAsync(_file.Sounds.Where(s => only.Length == 0 || only.Contains(s.Name)), new ParallelOptions { MaxDegreeOfParallelism = 6 }, async (entry, _) =>
        {
            try
            {
                foreach (var old in Directory.GetFiles(Out, entry.Name + ".*").Concat(Directory.GetFiles(Out, entry.Name + "-?.*")).Concat(Directory.GetFiles(Out, entry.Name + "-??.*")))
                    if (Path.GetExtension(old) != ".import")
                        System.IO.File.Delete(old);
                var made = new List<Sound>();
                foreach (var file in entry.From.SelectMany(Find))
                    made.AddRange(Cut(entry, Files.Read(await Fetch(file))));
                for (int i = 0; i < made.Count; i++)
                {
                    string name = Path.Combine(Out, made.Count == 1 ? entry.Name : $"{entry.Name}-{i + 1}");
                    if (entry.Loop > 0 || made[i].Seconds > 6)
                        Files.WriteOgg(name + ".ogg", made[i], 0.4f);
                    else
                        Files.WriteWav(name + ".wav", made[i]);
                }
                Console.WriteLine($"{entry.Name}: {made.Count}, {string.Join(" ", made.Select(m => m.Seconds.ToString("0.00")))} s");
            }
            catch (Exception e)
            {
                Console.WriteLine($"FAILED {entry.Name}: {e.Message}");
                Environment.ExitCode = 1;
            }
        });
        await _one.WaitAsync();
        List();
    }

    private static IEnumerable<Sound> Cut(Entry entry, Sound sound)
    {
        if (!entry.Stereo && entry.Loop == 0)
            sound = sound.Mono();
        if (entry.Start > 0)
            sound = sound.Cut((int)(entry.Start * sound.Hz), sound.Length);
        // Silence around it would make it come late.
        var parts = entry.Loop > 0 ? [(0, sound.Length)] : sound.Parts(entry.Parts == null ? 9.0 : entry.Gap, entry.Parts == null ? entry.Quiet + 18f : entry.Quiet);
        foreach (int i in entry.Parts ?? [.. Enumerable.Range(0, parts.Count)])
        {
            var (from, length) = parts[i];
            var cut = sound.Cut(from, entry.Most > 0 ? Math.Min(length, (int)(entry.Most * sound.Hz)) : length);
            cut = cut.At(Sound.Rate).Pitched(entry.Pitch).Without(entry.Above, entry.Below);
            cut = entry.Loop > 0 ? cut.Looped(entry.Loop) : cut.Faded(entry.In, Math.Min(entry.Out, cut.Seconds / 2));
            float louder = MathF.Pow(10f, (entry.Loud - cut.Loudness(entry.Loop > 0 ? 3.0 : 0.08)) / 20f);
            yield return cut.Louder(Math.Min(louder, 3f / Math.Max(1e-4f, cut.Peak))).Soft();
        }
    }

    /// <summary>Writes where all of it came from, for the game to show and for us to prove.</summary>
    private void List()
    {
        var text = new StringBuilder("The sounds of Cloudwall were cut from these recordings. All of them are in the public domain (CC0 1.0,\n"
            + "https://creativecommons.org/publicdomain/zero/1.0/). Nobody asked for their names to be here. Thank you.\n\n");
        foreach (var (id, pack) in _file.Packs.OrderBy(p => p.Value.Title, StringComparer.OrdinalIgnoreCase))
            if (_file.Sounds.Where(s => s.From.Any(f => f.StartsWith(id + "/"))).Select(s => s.Name).Order().ToList() is var used && (used.Count > 0 || id is "meta-sound" or "vsco"))
                text.Append($"{pack.Title}, by {pack.By}\n    {pack.Page}\n    {(used.Count > 0 ? string.Join(", ", used) : id == "vsco" ? "the music, flute" : "the music")}\n");
        System.IO.File.WriteAllText(Path.Combine(_root, "game", "licenses", "sounds.txt"), text.ToString());
    }
}
