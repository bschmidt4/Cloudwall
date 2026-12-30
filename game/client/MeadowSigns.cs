using Cloudwall.Game.Client.Art;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Writes above each chest of the test meadow what is in it. Only for trying things out.</summary>
public partial class MeadowSigns(ClientSession session) : Node3D
{
    private bool _done;

    public MeadowSigns() : this(null!) { }

    public override void _Process(double delta)
    {
        if (_done || session?.Terrain is not { } map || session.Data == null)
            return;
        _done = true;
        var (rows, _) = TestMeadow.Plan(map.Land, session.Data);
        void Write(string text, System.Numerics.Vector2 at, float up, int size, float from, Color color) => AddChild(new Label3D
        {
            Text = text, Font = Skin.Title, FontSize = size, PixelSize = 0.0032f, OutlineSize = 14, OutlineModulate = new Color(0.06f, 0.05f, 0.04f, 0.9f), Modulate = color, Shaded = false,
            Billboard = BaseMaterial3D.BillboardModeEnum.FixedY, Position = new Vector3(at.X, map.Land.SurfaceAt(at.X, at.Y) + up, at.Y), VisibilityRangeEnd = from, Width = 620f, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
        });
        foreach (var row in rows)
        {
            Write(row.Name, row.At, 2.1f, 120, 70f, new Color(1f, 0.85f, 0.45f));
            foreach (var spot in row.Spots)
                Write(spot.Label, spot.At, 1.0f, 58, 16f, Colors.White);
        }
    }
}
