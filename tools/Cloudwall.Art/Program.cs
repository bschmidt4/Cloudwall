// Makes the pictures and models that art/manifest.json describes with Meshy, and keeps them in art/raw. What was made and what it cost is noted
// in art/ledger.json, so that nothing is ever paid for twice. The key is read from ~/.meshy_key and is never written anywhere.
//   run [ids or groups...] [--spend N]   makes what is missing, but stops before it has spent more than N credits
//   redo ids...                          forgets these, so that the next run makes them anew
//   plan                                 lists what is missing and what it would cost
//   balance | library WORD
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

const int AtOnce = 10;
string root = args.FirstOrDefault(a => a.StartsWith("--art="))?[6..] ?? "art";
string key = File.ReadAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".meshy_key")).Trim();
using var http = new HttpClient { BaseAddress = new Uri("https://api.meshy.ai"), Timeout = TimeSpan.FromMinutes(3) };
using var files = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);

var pretty = new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
string ledgerPath = Path.Combine(root, "ledger.json");
var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "manifest.json")))!;
var ledger = File.Exists(ledgerPath) ? JsonNode.Parse(File.ReadAllText(ledgerPath))!.AsObject() : [];
var assets = manifest["assets"]!.AsArray().Select(a => a!.AsObject()).ToDictionary(a => (string)a["id"]!);
var words = args.Skip(1).Where(a => !a.StartsWith("--")).ToList();
int Flag(string name, int otherwise) => Array.IndexOf(args, name) is >= 0 and var i ? int.Parse(args[i + 1]) : otherwise;
if (Array.IndexOf(args, "--spend") is >= 0 and var at)
    words.Remove(args[at + 1]);

switch (args.FirstOrDefault())
{
    case "balance":
        Console.WriteLine((await Get("/openapi/v1/balance")).ToJsonString());
        return 0;
    case "library":
        foreach (var a in Items(await Get($"/openapi/v2/animations/library?search={Uri.EscapeDataString(words[0])}")))
            Console.WriteLine($"{a["action_id"]} {a["name"]} [{a["rig_type"]} {a["category"]}/{a["sub_category"]}]");
        return 0;
    case "redo":
        foreach (string id in words)
            ledger.Remove(id);
        Save();
        return 0;
    case "plan":
        var missing = Wanted().Where(a => !Done((string)a["id"]!)).ToList();
        foreach (var a in missing)
            Console.WriteLine($"{Cost(a),4} {a["id"]} ({a["make"]})");
        Console.WriteLine($"{missing.Sum(Cost)} credits for {missing.Count}");
        return 0;
    case "run":
        return await Run();
    default:
        Console.WriteLine("run | plan | redo | balance | library");
        return 1;
}

static IEnumerable<JsonNode> Items(JsonNode answer) => (answer as JsonArray ?? answer["result"] as JsonArray ?? answer["data"] as JsonArray ?? answer["items"] as JsonArray ?? answer["animations"] as JsonArray)!.Select(n => n!);

IEnumerable<JsonObject> Wanted() => assets.Values.Where(a => words.Count == 0 || words.Contains((string)a["id"]!) || words.Contains((string?)a["group"] ?? ""));
bool Done(string id) => (string?)ledger[id]?["status"] == "done";
void Save() => File.WriteAllText(ledgerPath, ledger.ToJsonString(pretty) + "\n");

int Cost(JsonObject a) => (string)a["make"]! switch
{
    "image" => (string?)a["ai"] switch { "nano-banana-2" => 6, "nano-banana-pro" => 9, "nano-banana" => 3, "gpt-image-2" => 9, _ => 4 },
    "model" => (bool?)a["views"] == true ? 30 : (string?)a["ai"] switch { "meshy-t3-preview" => 20, "latest" or "meshy-7.5" => 30, _ => 15 },
    "rig" => 5,
    "moves" => 3 * a["actions"]!.AsArray().Count,
    "texture" => 10,
    _ => throw new InvalidOperationException($"unknown: {a["make"]}"),
};

// What to ask for, and where
(string Path, JsonObject Body) Request(JsonObject a)
{
    string From() => (string)ledger[(string)a["from"]!]!["task"]!;
    JsonArray Looks() => new([.. a["looks"]!.AsArray().Select(l => (JsonNode)("data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(Path.Combine(root, "raw", (string)l! + ".png")))))]);
    string Styled(string kind)
    {
        string said = $"{a["prompt"]} {manifest["styles"]![(string?)a["style"] ?? kind]}".Trim();
        return said.Length <= 800 ? said : throw new InvalidOperationException($"{a["id"]}: the prompt has {said.Length} characters, more than 800");
    }
    switch ((string)a["make"]!)
    {
        case "image":
            var image = new JsonObject { ["prompt"] = Styled("image"), ["ai_model"] = (string?)a["ai"] ?? "nano-banana-2-1", ["background"] = (string?)a["background"] ?? "opaque" };
            if (a["pose"] != null)
                image["pose_mode"] = (string)a["pose"]!;
            // Drawn from the front, the side and behind, for models whose back would otherwise be guessed
            if ((bool?)a["views"] == true)
            {
                image["generate_multi_view"] = true;
                image.Remove("background");
            }
            else if (a["pose"] == null)
                image["aspect_ratio"] = (string?)a["aspect"] ?? "1:1";
            if (a["from"] != null)
            {
                // The same one as in another picture
                image["input_task_id"] = From();
                image.Remove("pose_mode");
                return ("/openapi/v2/image-to-image", image);
            }
            return ("/openapi/v2/text-to-image", image);
        case "model":
            var model = new JsonObject
            {
                ["ai_model"] = (string?)a["ai"] ?? "meshy-t2.5", ["texture_model"] = "meshy-7", ["target_polycount"] = (int?)a["faces"] ?? 1500, ["target_formats"] = new JsonArray("glb"),
            };
            if (a["pose"] != null)
                model["pose_mode"] = (string)a["pose"]!;
            if (a["from"] != null)
            {
                model["input_task_id"] = From();
                if ((bool?)a["views"] == true)
                {
                    model["ai_model"] = (string?)a["ai"] ?? "latest";
                    model["should_remesh"] = true;
                    // They don't always come with the front first, as it has to be.
                    if (a["looks"] != null)
                    {
                        model.Remove("input_task_id");
                        model["image_urls"] = Looks();
                    }
                    return ("/openapi/v2/multi-image-to-3d", model);
                }
                if (a["prompt"] != null)
                    model["texture_prompt"] = Styled("model");
                return ("/openapi/v2/image-to-3d", model);
            }
            model["prompt"] = Styled("model");
            return ("/openapi/v2/text-to-3d", model);
        case "texture" when a["looks"] != null:
            // Painted from pictures, the first of them from the front
            return ("/openapi/v2/retexture", new JsonObject { ["input_task_id"] = From(), ["multiview_image_urls"] = Looks(), ["texture_model"] = "meshy-7", ["uv_mode"] = "preserve", ["target_formats"] = new JsonArray("glb") });
        case "texture":
            return ("/openapi/v2/retexture", new JsonObject { ["input_task_id"] = From(), ["texture_prompt"] = Styled("model"), ["texture_model"] = "meshy-7", ["uv_mode"] = "preserve", ["target_formats"] = new JsonArray("glb") });
        case "rig":
            var rig = new JsonObject { ["input_task_id"] = From(), ["animation_type"] = (string?)a["body"] ?? "biped" };
            if (a["height"] != null)
                rig["height_meters"] = (float)a["height"]!;
            return ("/openapi/v2/rigging", rig);
        default:
            return ("/openapi/v2/animations", new JsonObject { ["rig_task_id"] = From(), ["action_ids"] = a["actions"]!.DeepClone() });
    }
}

async Task<int> Run()
{
    int spend = Flag("--spend", 100), spent = 0, bad = 0;
    var waiting = Wanted().Where(a => !Done((string)a["id"]!)).ToList();
    // What the wanted ones are made from comes along.
    for (int i = 0; i < waiting.Count; i++)
        if ((string?)waiting[i]["from"] is { } from && !Done(from) && !waiting.Contains(assets[from]))
            waiting.Add(assets[from]);
    var running = new List<Task<bool>>();
    var failed = new HashSet<string>();
    while (waiting.Count > 0 || running.Count > 0)
    {
        for (int i = waiting.Count - 1; i >= 0; i--)
            if ((string?)waiting[i]["from"] is { } needs && failed.Contains(needs))
            {
                failed.Add((string)waiting[i]["id"]!);
                waiting.RemoveAt(i);
                bad++;
            }
        while (running.Count < AtOnce && waiting.FirstOrDefault(a => (string?)a["from"] is not { } needs || Done(needs)) is { } next)
        {
            string id = (string)next["id"]!;
            bool begun = ledger[id]?["task"] != null;
            if (!begun && spent + Cost(next) > spend)
            {
                Console.WriteLine($"stopping before {id}: {spent} of {spend} credits are spent");
                waiting.Clear();
                break;
            }
            waiting.Remove(next);
            spent += begun ? 0 : Cost(next);
            running.Add(Make(id, next));
        }
        if (running.Count == 0)
            break;
        var one = await Task.WhenAny(running);
        running.Remove(one);
        if (!await one)
            bad++;
    }
    Console.WriteLine($"spent about {spent} credits, {bad} failed, balance {(await Get("/openapi/v1/balance"))["balance"]}");
    return bad == 0 ? 0 : 1;

    async Task<bool> Make(string id, JsonObject a)
    {
        try
        {
            if ((string?)ledger[id]?["task"] is not { } task)
            {
                var (path, body) = Request(a);
                var answer = await Post(path, body);
                task = (string?)answer["id"] ?? (string)answer["result"]!;
                lock (ledger)
                {
                    ledger[id] = new JsonObject { ["task"] = task, ["status"] = "running", ["credits"] = Cost(a) };
                    Save();
                }
            }
            JsonNode state;
            while (true)
            {
                state = await Get($"/openapi/v2/tasks/{task}");
                if ((string?)state["status"] is "SUCCEEDED" or "FAILED" or "CANCELED")
                    break;
                await Task.Delay(5000);
            }
            if ((string?)state["status"] != "SUCCEEDED")
                throw new InvalidDataException($"{state["status"]} {state["task_error"]?.ToJsonString()}");
            var output = state["output"]!;
            int n = 0;
            foreach (var (name, url) in Results((string)a["make"]!, output))
            {
                await File.WriteAllBytesAsync(Path.Combine(root, "raw", id + name), await files.GetByteArrayAsync(url));
                n++;
            }
            if (n == 0)
                throw new InvalidDataException("nothing to download: " + output.ToJsonString());
            lock (ledger)
            {
                ledger[id]!["status"] = "done";
                Save();
            }
            Console.WriteLine($"done {id}");
            return true;
        }
        catch (Exception e)
        {
            Console.WriteLine($"FAILED {id}: {e.Message}");
            // What failed over there is forgotten. Anything else is asked for again next time.
            lock (ledger)
            {
                if (e is InvalidDataException && ledger[id] != null)
                    ledger.Remove(id);
                Save();
                failed.Add(id);
            }
            return false;
        }
    }
}

static IEnumerable<(string Name, string Url)> Results(string make, JsonNode output)
{
    if (make == "image")
    {
        var urls = output["image_urls"]!.AsArray();
        for (int i = 0; i < urls.Count; i++)
            yield return (i == 0 ? ".png" : $"-{i}.png", (string)urls[i]!);
        yield break;
    }
    if (make == "rig")
    {
        yield return (".glb", (string)output["rigged_character_glb_url"]!);
        foreach (string move in new[] { "walking", "running" })
            if ((string?)output["basic_animations"]?[$"{move}_glb_url"] is { } url)
                yield return ($"-{move}.glb", url);
        yield break;
    }
    if (make == "moves")
    {
        yield return (".glb", (string)output["animation_glb_url"]!);
        yield break;
    }
    yield return (".glb", (string)output["model_urls"]!["glb"]!);
    if ((string?)output["thumbnail_url"] is { } look)
        yield return ("-look.png", look);
}

async Task<JsonNode> Get(string path) => await Send(() => new HttpRequestMessage(HttpMethod.Get, path));
async Task<JsonNode> Post(string path, JsonObject body)
{
    string text = body.ToJsonString();
    return await Send(() => new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(text, Encoding.UTF8, "application/json") });
}

async Task<JsonNode> Send(Func<HttpRequestMessage> make)
{
    for (int tries = 0; ; tries++)
    {
        using var request = make();
        bool asks = request.Method == HttpMethod.Get;
        HttpResponseMessage answer;
        try { answer = await http.SendAsync(request); }
        // Something that costs credits is never sent twice without knowing whether it arrived.
        catch (Exception e) when (asks && tries < 6 && e is HttpRequestException or TaskCanceledException) { await Task.Delay(3000); continue; }
        using (answer)
        {
            string text = await answer.Content.ReadAsStringAsync();
            if (answer.IsSuccessStatusCode)
                return JsonNode.Parse(text)!;
            if ((answer.StatusCode == HttpStatusCode.TooManyRequests || asks && (int)answer.StatusCode >= 500) && tries < 40)
            {
                await Task.Delay(answer.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(8));
                continue;
            }
            throw new InvalidOperationException($"{(int)answer.StatusCode} {text}");
        }
    }
}
