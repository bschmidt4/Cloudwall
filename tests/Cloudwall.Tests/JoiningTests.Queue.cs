using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Xunit;

namespace Cloudwall.Tests;

public partial class JoiningTests
{
    [Fact]
    public void Whoever_comes_to_a_full_world_waits_and_gets_in()
    {
        var door = new Door(new ServerOptions { MostPlayers = 2 }).Open();
        var (ann, ben) = (door.Join("Ann"), door.Join("Ben"));
        ClientSession cat = door.Join("Cat"), dan = door.Join("Dan");
        Assert.True(ann.Joined && ben.Joined && !cat.Joined && !dan.Joined);
        Assert.Equal(((1, 2), (2, 2)), (cat.Queue, dan.Queue));
        // Longer than anyone may take to say hello
        door.Run(30 * SimConfig.TickRate);
        Assert.True(cat.DisconnectReason == null && dan.DisconnectReason == null);

        // Ben lost his connection, so he comes before Dan, but not before someone who is in already.
        door.Net.ServerEnd.Disconnect(1, "");
        door.Run(5);
        Assert.True(cat.Joined && !dan.Joined);
        Assert.Equal((1, 1), dan.Queue);
        ben = door.Join("Ben");
        Assert.Equal(((1, 2), (2, 2)), (ben.Queue, dan.Queue));
        // Someone who gives up makes room in the queue, and whoever tries again keeps their place.
        door.Net.ServerEnd.Disconnect(3, "");
        dan = door.Join("Dan");
        var eve = door.Join("Eve");
        var again = door.Join("Dan");
        Assert.Equal("You joined from somewhere else.", dan.DisconnectReason);
        Assert.Equal(((2, 3), (3, 3)), (again.Queue, eve.Queue));
        door.Net.ServerEnd.Disconnect(0, "");
        door.Run(5);
        Assert.True(ben.Joined && !again.Joined);
        Assert.Equal((2, 2), (door.Server.PlayerCount, door.Server.QueueLength));
        // Whoever is in never waits because of a second connection.
        Assert.True(door.Join("Cat").Joined);
        Assert.Equal(2, door.Server.PlayerCount);
    }

    [Fact]
    public void Coming_back_much_later_is_no_reason_to_go_first()
    {
        var door = new Door(new ServerOptions { MostPlayers = 1 }).Open();
        door.Join("Ann");
        var ben = door.Join("Ben");
        door.Net.ServerEnd.Disconnect(0, "");
        door.Run(5);
        Assert.True(ben.Joined);
        var cat = door.Join("Cat");
        // Ben goes on playing meanwhile.
        door.Run(5 * 60 * SimConfig.TickRate, () => ben.Tick(0f, 0f, 0f, Cloudwall.Shared.Sim.Buttons.None, door.Now));
        var ann = door.Join("Ann");
        Assert.Equal(((1, 2), (2, 2)), (cat.Queue, ann.Queue));
    }

    [Fact]
    public void Losing_the_connection_while_waiting_does_not_cost_the_place()
    {
        var door = new Door(new ServerOptions { MostPlayers = 1, MostWaiting = 3, NamesNeedKeys = true }).Open();
        using PlayerKey own = PlayerKey.Create(), other = PlayerKey.Create();
        var ann = door.Join("Ann", own);
        ClientSession ben = door.Join("Ben", own), cat = door.Join("Cat", own);
        // Nobody pushes out someone who waits by taking their name.
        Assert.Contains("waiting already", door.Join("Ben", other).DisconnectReason);
        Assert.Equal(((1, 2), (2, 2)), (ben.Queue, cat.Queue));
        door.Net.ServerEnd.Disconnect(1, "");
        door.Run(5);
        Assert.Equal((1, 1), cat.Queue);
        // Someone else who takes the name does not take the place.
        Assert.Equal((2, 2), door.Join("Ben", other).Queue);
        door.Net.ServerEnd.Disconnect(4, "");
        door.Run(5);
        Assert.Equal((2, 2), door.Join("Dan", own).Queue);
        Assert.Equal((3, 3), door.Join("Eve", own).Queue);
        // The line is full, but not for whoever was in it or in the world a moment ago.
        Assert.Contains("so is the line", door.Join("Fay", own).DisconnectReason);
        door.Net.ServerEnd.Disconnect(2, "");
        door.Run(5);
        Assert.Equal((3, 3), door.Join("Fay", own).Queue);
        cat = door.Join("Cat", own);
        Assert.Equal((1, 4), cat.Queue);
        Assert.True(ann.Joined);
        door.Net.ServerEnd.Disconnect(0, "");
        door.Run(5);
        Assert.True(cat.Joined);
        Assert.Equal((1, 4), door.Join("Ann", own).Queue);
    }

    [Fact]
    public void Admins_never_wait()
    {
        var door = new Door(new ServerOptions { MostPlayers = 1, NamesNeedKeys = true, Admins = ["everyone"] }).Open();
        using PlayerKey one = PlayerKey.Create(), two = PlayerKey.Create();
        Assert.True(door.Join("Ann", one).Joined && door.Join("Ben", two).Joined);
    }
}
