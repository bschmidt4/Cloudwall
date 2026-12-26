using System.Collections.Generic;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>The top row of the pack along the bottom of the screen, with what is in hand marked.</summary>
public partial class QuickBar(ClientSession session) : HBoxContainer
{
    private const int SlotSize = 72;

    private readonly List<(Panel Panel, StyleBoxFlat Back, ColorRect Color, Label Name, Label Count)> _slots = [];
    private int _shown = -1;

    public QuickBar() : this(null!) { }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeConstantOverride("separation", 6);
        const int width = Pack.HandSlots * (SlotSize + 6) - 6;
        (AnchorLeft, AnchorRight, AnchorTop, AnchorBottom) = (0.5f, 0.5f, 1f, 1f);
        (OffsetLeft, OffsetRight, OffsetTop, OffsetBottom) = (-width / 2f, width / 2f, -SlotSize - 14, -14);
        for (int i = 0; i < Pack.HandSlots; i++)
        {
            var back = new StyleBoxFlat { BgColor = new Color(0.1f, 0.12f, 0.14f, 0.6f), BorderColor = new Color(1f, 0.85f, 0.4f) };
            back.SetCornerRadiusAll(6);
            var panel = new Panel { CustomMinimumSize = new Vector2(SlotSize, SlotSize), MouseFilter = MouseFilterEnum.Ignore };
            panel.AddThemeStyleboxOverride("panel", back);
            var color = new ColorRect { Position = new Vector2(18, 8), Size = new Vector2(SlotSize - 36, 26), MouseFilter = MouseFilterEnum.Ignore };
            var key = new Label { Text = $"{i + 1}", Position = new Vector2(5, 1) };
            var count = new Label { Position = new Vector2(4, 1), Size = new Vector2(SlotSize - 9, 18), HorizontalAlignment = HorizontalAlignment.Right };
            var name = new Label
            {
                Position = new Vector2(2, 36), Size = new Vector2(SlotSize - 4, 34), HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            };
            foreach (var (label, size) in new[] { (key, 12), (count, 12), (name, 11) })
                label.AddThemeFontSizeOverride("font_size", size);
            foreach (var child in new Control[] { color, key, count, name })
                panel.AddChild(child);
            AddChild(panel);
            _slots.Add((panel, back, color, name, count));
        }
        session.PackChanged += Refresh;
        Refresh();
    }

    public override void _ExitTree() => session.PackChanged -= Refresh;

    public override void _Process(double delta)
    {
        if (_shown == session.Hand)
            return;
        _shown = session.Hand;
        for (int i = 0; i < _slots.Count; i++)
            _slots[i].Back.SetBorderWidthAll(i == _shown ? 3 : 0);
    }

    /// <summary>The slot at a place on the screen, or -1.</summary>
    public int SlotAt(Vector2 at) => _slots.FindIndex(s => s.Panel.GetGlobalRect().HasPoint(at) && s.Panel.IsVisibleInTree());

    private void Refresh()
    {
        for (int i = 0; i < _slots.Count; i++)
        {
            var (_, _, color, name, count) = _slots[i];
            var kind = session.Pack.KindIn(i);
            color.Visible = kind != null;
            if (kind == null)
            {
                name.Text = count.Text = "";
                continue;
            }
            var stack = session.Pack.Slots[i];
            color.Color = new Color(session.Data.ColorOf(stack) << 8 | 0xFF);
            // Too little room for what is better about a relic. The pack tells.
            name.Text = stack.Traits == Trait.None ? session.Data.NameOf(stack) : session.Data.Items[stack.Item].Name;
            name.Modulate = stack.Traits == Trait.None ? Colors.White : PackView.RelicColor;
            count.Text = PackView.Amount(kind, stack);
        }
    }
}
