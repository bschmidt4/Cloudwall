using Cloudwall.Shared;
using Cloudwall.Shared.Net;

namespace Cloudwall.Server;

/// <summary>Takes what players tell about problems with the game. Whoever runs the server keeps it.</summary>
public sealed partial class GameServer
{
    private const uint ProblemEveryTicks = 60 * SimConfig.TickRate;

    /// <summary>When each person may send another one, by their key, and the same for what the game sends after a crash. Joining again doesn't help.</summary>
    private readonly Dictionary<(string Key, bool Crash), uint> _nextProblem = [];

    /// <summary>Raised with each one that arrived.</summary>
    public event Action<SentProblem>? ProblemSent;

    private bool OnProblem(ServerPlayer p, ref PacketReader r)
    {
        var what = Problem.Read(ref r);
        uint picture = r.VarUInt();
        if (!r.Complete || picture > Problem.MostPicture)
            return false;
        // The rest of the picture of an earlier one won't come any more.
        FinishProblem(p, left: true);
        foreach (var old in _nextProblem.Where(n => CurrentTick >= n.Value).Select(n => n.Key).ToList())
            _nextProblem.Remove(old);
        if (_nextProblem.ContainsKey((p.Key, what.Crash)))
        {
            Tell(p, "Wait a minute before you send another one.");
            return true;
        }
        _nextProblem[(p.Key, what.Crash)] = CurrentTick + ProblemEveryTicks;
        p.Problem = new SentProblem(p.Name, what, p.World, new byte[picture]);
        p.PictureHas = 0;
        if (picture == 0)
            FinishProblem(p);
        return true;
    }

    private bool OnPicture(ServerPlayer p, ref PacketReader r)
    {
        var part = r.Bytes(Problem.PictureStep);
        if (!r.Complete || part.Length == 0)
            return false;
        if (p.Problem is not { } problem)
            return true;
        if (p.PictureHas + part.Length > problem.Picture.Length)
            return false;
        part.CopyTo(problem.Picture.AsSpan(p.PictureHas));
        p.PictureHas += part.Length;
        if (p.PictureHas == problem.Picture.Length)
            FinishProblem(p);
        return true;
    }

    /// <summary>Hands it on, without the picture if that never arrived or is none.</summary>
    private void FinishProblem(ServerPlayer p, bool left = false)
    {
        if (p.Problem is not { } problem)
            return;
        p.Problem = null;
        bool whole = !left && problem.Picture is [0xFF, 0xD8, 0xFF, ..];
        ProblemSent?.Invoke(whole ? problem : problem with { Picture = [] });
        if (!left)
            Tell(p, Problem.Arrived);
        foreach (var o in _byPeer.Values)
            if (o != p && IsAdmin(o))
                Tell(o, $"{p.Name} sent a note about a problem with the game.");
    }
}
