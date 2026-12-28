using System.Collections.Generic;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>The top row of the pack along the bottom of the screen, with what is in hand marked.</summary>
public partial class QuickBar(ClientSession session) : HBoxContainer
{
    private const int SlotSize = 72;

    private readonly List<(Panel Panel, ItemPicture Picture, Label Name, Label Count)> _slots = [];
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
            var panel = new Panel { CustomMinimumSize = new Vector2(SlotSize, SlotSize), MouseFilter = MouseFilterEnum.Ignore };
            Skin.Slot(panel, false);
            var picture = new ItemPicture { Position = new Vector2(11, 11), Size = new Vector2(SlotSize - 22, SlotSize - 22) };
            var key = new Label { Text = $"{i + 1}", Position = new Vector2(8, 3) };
            var count = new Label { Position = new Vector2(4, SlotSize - 22), Size = new Vector2(SlotSize - 12, 18), HorizontalAlignment = HorizontalAlignment.Right };
            // Pictures tell the rest. Only what is in hand has its name above it.
            var name = new Label { Position = new Vector2(-120, -34), Size = new Vector2(SlotSize + 240, 26), HorizontalAlignment = HorizontalAlignment.Center, Visible = false };
            foreach (var (label, size) in new[] { (key, 12), (count, 14), (name, 16) })
            {
                label.AddThemeFontSizeOverride("font_size", size);
                Skin.Float(label);
            }
            name.AddThemeFontOverride("font", Skin.Title);
            name.AddThemeFontSizeOverride("font_size", 20);
            key.AddThemeColorOverride("font_color", Skin.Bright with { A = 0.75f });
            foreach (var child in new Control[] { picture, key, count, name })
                panel.AddChild(child);
            AddChild(panel);
            _slots.Add((panel, picture, name, count));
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
        {
            Skin.Slot(_slots[i].Panel, i == _shown);
            _slots[i].Name.Visible = i == _shown;
        }
    }

    /// <summary>The slot at a place on the screen, or -1.</summary>
    public int SlotAt(Vector2 at) => _slots.FindIndex(s => s.Panel.GetGlobalRect().HasPoint(at) && s.Panel.IsVisibleInTree());

    private void Refresh()
    {
        for (int i = 0; i < _slots.Count; i++)
        {
            var (_, picture, name, count) = _slots[i];
            var kind = session.Pack.KindIn(i);
            picture.Visible = kind != null;
            if (kind == null)
            {
                name.Text = count.Text = "";
                continue;
            }
            var stack = session.Pack.Slots[i];
            picture.Show(kind, session.Data.ColorOf(stack));
            // Too little room for what is better about a relic. The pack tells.
            name.Text = stack.Traits == Trait.None ? session.Data.NameOf(stack) : session.Data.Items[stack.Item].Name;
            name.Modulate = stack.Traits == Trait.None ? Colors.White : PackView.RelicColor;
            count.Text = PackView.Amount(kind, stack);
        }
    }
}
