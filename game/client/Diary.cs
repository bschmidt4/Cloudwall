using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// The last things that happened, for when something goes wrong. They stay on this computer until the player sends them. While the game runs they also lie
/// in a file, which goes away when it ends as it should. If one is still there at the next start, the game had stopped by itself.
/// </summary>
public static partial class Diary
{
    private const int Most = 80, LongestLine = 400;
    private static readonly Lock Gate = new();
    private static readonly LinkedList<string> Lines = [];
    private static readonly HashSet<string> Secrets = [];
    private static string _folder = "", _last = "";
    private static StreamWriter? _file;
    private static int _again;
    private static Listener? _listener;

    /// <summary>What happened before the game stopped by itself the last time, or null.</summary>
    public static string? Crash { get; private set; }
    /// <summary>The player wants that sent, as soon as there is a server to send it to.</summary>
    public static bool SendCrash { get; set; }

    public static string Events
    {
        get
        {
            lock (Gate)
                return string.Join('\n', Lines);
        }
    }

    /// <param name="folder">Where to keep it.</param>
    public static void Begin(string folder)
    {
        _folder = folder;
        OS.AddLogger(_listener = new Listener());
        try
        {
            Directory.CreateDirectory(folder);
            LookBack();
            _file = Open();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Then nobody will know what happened, but everyone can play.
            GD.Print($"[diary] {e.Message}");
        }
        Note($"The game starts, version {Version}");
    }

    /// <summary>The game ends as it should.</summary>
    public static void End()
    {
        if (_listener is { } listener)
            OS.RemoveLogger(listener);
        _listener = null;
        if (_folder == "")
            return;
        lock (Gate)
            Shut();
        Try(() => File.Delete(Mine));
    }

    private static string Mine => Path.Combine(_folder, $"running-{System.Environment.ProcessId}.txt");
    private static string Kept => Path.Combine(_folder, "crash.txt");

    /// <summary>Looks for what others left behind who are not running any more.</summary>
    private static void LookBack()
    {
        foreach (string left in Directory.GetFiles(_folder, "running-*.txt").OrderBy(File.GetLastWriteTimeUtc))
            if (!Runs(left))
                Try(() => File.Move(left, Kept, overwrite: true));
        Try(() =>
        {
            if (File.Exists(Kept))
                Crash = File.ReadAllText(Kept).Trim() is { Length: > 0 } text ? text : null;
        });
    }

    /// <summary>Whether whoever writes this file still does. Another program may have got its number meanwhile, but it began later than the file.</summary>
    private static bool Runs(string file)
    {
        if (!int.TryParse(Path.GetFileNameWithoutExtension(file)["running-".Length..], out int id) || id == System.Environment.ProcessId)
            return false;
        try
        {
            using var other = Process.GetProcessById(id);
            return other.StartTime.ToUniversalTime() <= File.GetCreationTimeUtc(file).AddSeconds(1);
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (Exception)
        {
            // It runs, but doesn't tell since when.
            return true;
        }
    }

    /// <summary>It was sent, or the player doesn't want to.</summary>
    public static void ForgetCrash()
    {
        (Crash, SendCrash) = (null, false);
        Try(() => File.Delete(Kept));
    }

    private static void Try(Action does)
    {
        try
        {
            does();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.Print($"[diary] {e.Message}");
        }
    }

    /// <summary>Never writes these words down, such as a password.</summary>
    public static void Hide(params string[] words)
    {
        lock (Gate)
            foreach (string word in words)
                if (word.Length > 2)
                    Secrets.Add(word);
    }

    public static void Note(string text)
    {
        lock (Gate)
        {
            string clean = Clean(text);
            // The same error in every frame would push out everything else.
            if (clean == _last)
            {
                _again++;
                return;
            }
            if (_again > 0)
                Write($"  {_again} more times");
            (_last, _again) = (clean, 0);
            Write($"{DateTime.Now:HH:mm:ss} {clean}");
        }
    }

    private static void Write(string line)
    {
        Lines.AddLast(line);
        while (Lines.Count > Most)
            Lines.RemoveFirst();
        try
        {
            _file?.WriteLine(line);
            if ((_length += line.Length) < MostInFile || _file == null)
                return;
            // Only what matters is kept, or an error that comes again and again would fill the disk.
            Shut();
            _file = Open();
            _length = 0;
            foreach (string last in Lines)
                _file.WriteLine(last);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Such as a full disk
            Shut();
        }
    }

    private const int MostInFile = 100_000;
    private static int _length;

    private static StreamWriter Open() => new(new FileStream(Mine, FileMode.Create, System.IO.FileAccess.Write, FileShare.Read)) { AutoFlush = true };

    private static void Shut()
    {
        try
        {
            _file?.Dispose();
        }
        catch (IOException)
        {
            // It is closed all the same.
        }
        _file = null;
    }

    [GeneratedRegex(@"\b\d{1,3}(\.\d{1,3}){3}\b|(?<![\w:])(?:(?:[0-9A-Fa-f]{1,4}:){4,7}[0-9A-Fa-f]{0,4}|(?:[0-9A-Fa-f]{1,4}(?::[0-9A-Fa-f]{1,4})*)?::[0-9A-Fa-f]{1,4}(?::[0-9A-Fa-f]{0,4})*)(?!\w)")]
    private static partial Regex Address();

    /// <summary>Without the name of whoever uses this computer, and without addresses.</summary>
    private static string Clean(string text)
    {
        string home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
        if (home.Length > 3)
            text = text.Replace(home, "~", StringComparison.OrdinalIgnoreCase).Replace(home.Replace('\\', '/'), "~", StringComparison.OrdinalIgnoreCase);
        foreach (string word in Secrets)
            text = text.Replace(word, "...", StringComparison.OrdinalIgnoreCase);
        text = Address().Replace(text, "(address)").ReplaceLineEndings(" / ");
        return text.Length > LongestLine ? text[..LongestLine] + "..." : text;
    }

    /// <summary>With the exact state of the code it was built from, if that is known.</summary>
    public static string Version
    {
        get
        {
            string code = typeof(Diary).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+') is [_, { Length: >= 8 } full] ? $" ({full[..8]})" : "";
            return $"{ProjectSettings.GetSetting("application/config/version").AsString()}{code}, protocol {SimConfig.ProtocolVersion}";
        }
    }

    /// <param name="crash">Whether this is about the last time.</param>
    public static Problem Tell(string note, bool crash) => new Problem(note, crash, Version, $"{RenderingServer.GetVideoAdapterName()}, {RenderingServer.GetVideoAdapterApiVersion()}",
        $"{OS.GetDistributionName()} {OS.GetVersion()}, {OS.GetProcessorName()}, {OS.GetMemoryInfo()["physical"].AsInt64() / 1_000_000_000} GB", crash ? Crash ?? "" : Events).Fitting();

    /// <summary>Hears of every error that the engine and the game report. That may come from any thread.</summary>
    private sealed partial class Listener : Logger
    {
        public override void _LogError(string function, string file, int line, string code, string rationale, bool editorNotify, int errorType, Godot.Collections.Array<ScriptBacktrace> scriptBacktraces) =>
            Note($"{((ErrorType)errorType == ErrorType.Warning ? "Warning" : "Error")}: {(rationale != "" ? rationale : code)} ({function}, {Path.GetFileName(file)}:{line})");
    }
}
