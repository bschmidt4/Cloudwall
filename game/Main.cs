using Cloudwall.Game.Server;
using Godot;

namespace Cloudwall.Game;

/// <summary>Starts as a server (--server or a dedicated server build) or as a client.</summary>
public partial class Main : Node
{
    public override void _Ready()
    {
        var args = new LaunchArgs(OS.GetCmdlineUserArgs());
        if (args.Has("server") || OS.HasFeature("dedicated_server"))
            AddChild(new ServerMain(args) { Name = "Server" });
        else
            GD.Print("The client is not built yet. Start with: -- --server");
    }
}
