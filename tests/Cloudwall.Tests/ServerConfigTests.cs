using Cloudwall.Server;
using Xunit;

namespace Cloudwall.Tests;

public class ServerConfigTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "cloudwall-config");

    [Fact]
    public void Remarks_and_empty_values_are_left_out_and_the_world_is_looked_for_beside_the_file()
    {
        var args = ServerConfig.Read("\uFEFF# Remark\r\n\r\n port = 7800 \r\npassword = a = b # c\nadmins =\nWorld = world/mainland.db", Folder);
        Assert.Equal(["--port", "7800", "--password", "a = b # c", "--world", Path.GetFullPath(Path.Combine(Folder, "world/mainland.db"))], args);
    }

    [Theory]
    [InlineData("port 7777", "Line 1")]
    [InlineData("\nshortcuts = yes", "Line 2")]
    [InlineData("port = many", "from 1 to 65535")]
    [InlineData("max-players = 0", "from 1 to 65535")]
    [InlineData("port = 1\nport = 2", "twice")]
    public void Whatever_makes_no_sense_is_refused_with_its_line(string text, string says)
        => Assert.Contains(says, Assert.Throws<InvalidDataException>(() => ServerConfig.Read(text, Folder)).Message);

    [Fact]
    public void The_example_that_comes_along_is_fine()
    {
        string? at = AppContext.BaseDirectory;
        while (at != null && !File.Exists(Path.Combine(at, "server", "server.cfg.example")))
            at = Path.GetDirectoryName(at);
        var args = ServerConfig.Read(File.ReadAllText(Path.Combine(at!, "server", "server.cfg.example")), Folder);
        Assert.Equal(["--port", "--max-players", "--max-per-address", "--world"], args.Where((_, i) => i % 2 == 0));
    }
}
