using System.Collections.Generic;
using Cloudwall.Shared.Net;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Everyone the player has met, below the pack, to choose who may build at their place.</summary>
public partial class PeopleView(ClientSession session) : PanelContainer
{
    private readonly GridContainer _list = new() { Columns = 2 };
    private readonly Dictionary<string, CheckBox> _boxes = [];

    public PeopleView() : this(null!) { }

    public override void _Ready()
    {
        var back = new StyleBoxFlat { BgColor = new Color(0.1f, 0.12f, 0.14f, 0.92f) };
        back.SetCornerRadiusAll(8);
        back.SetContentMarginAll(16);
        AddThemeStyleboxOverride("panel", back);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        AddChild(box);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        box.AddChild(new Label { Text = "Who may build at your place, and open its doors and chests:", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(280, 0) });
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(0, 74), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _list.AddThemeConstantOverride("h_separation", 24);
        scroll.AddChild(_list);
        box.AddChild(scroll);
        session.PeopleChanged += Refresh;
        Refresh();
    }

    public override void _ExitTree() => session.PeopleChanged -= Refresh;

    private void Refresh()
    {
        Visible = session.People.Count > 0;
        foreach (var (name, allowed) in session.People)
        {
            if (!_boxes.TryGetValue(name, out var box))
            {
                _boxes[name] = box = new CheckBox { Text = name, FocusMode = FocusModeEnum.None };
                box.Toggled += on => session.Allow(name, on);
                _list.AddChild(box);
            }
            box.SetPressedNoSignal(allowed);
        }
    }
}
