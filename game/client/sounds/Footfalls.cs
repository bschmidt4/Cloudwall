using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>What is heard of one person because of how they move: their feet, hands and breath. They all go by what is drawn, so they fit what is seen.</summary>
internal sealed class Footfalls(string figure)
{
    /// <summary>Beyond this nobody hears any of it.</summary>
    private const float Near = 60f;
    private readonly string _voice = figure is "woman" ? "woman" : figure is "bandit" or "archer" or "chief" ? "" : "man";
    private float _way, _air, _deepest;
    private bool _stood = true, _rolled, _glided, _screamed;
    private int _beat;
    private Vector3 _last;

    /// <param name="who">Whose feet they are.</param>
    /// <param name="pace">How they move over whatever they stand on.</param>
    public void Step(Node3D who, Vector3 pace, MoveFlags flags, in Ridden? rides, bool rolls, bool lies, float delta)
    {
        if (!who.IsInsideTree() || !who.IsVisibleInTree() || who.GetViewport().GetCamera3D() is not { } camera || camera.GlobalPosition.DistanceSquaredTo(who.GlobalPosition) > Near * Near)
        {
            // Nobody hears what they did meanwhile once they are near again.
            (_way, _air, _deepest, _stood) = (0f, 0f, 0f, true);
            return;
        }
        // Whoever was sent elsewhere did not fall there.
        if (_last.DistanceTo(who.GlobalPosition) > 8f)
            (_way, _air, _deepest, _stood, _screamed) = (0f, 0f, 0f, true, false);
        _last = who.GlobalPosition;
        Vector3 at = who.GlobalPosition + new Vector3(0f, 0.15f, 0f);
        bool stands = (flags & MoveFlags.Grounded) != 0, glides = (flags & MoveFlags.Gliding) != 0, swims = (flags & MoveFlags.Swimming) != 0, climbs = (flags & MoveFlags.Climbing) != 0;
        float over = new Vector2(pace.X, pace.Z).Length();
        if (glides && !_glided)
            Sounds.At("glider-opens", at + Vector3.Up * 1.8f);
        _glided = glides;
        if (rides is { } mount)
        {
            (_air, _deepest, _stood) = (0f, 0f, true);
            if (mount.Driver == 0 && mount.Form.Kind == Shared.Sim.ObjectKind.Horse && stands)
                Hooves(at, over, ref _way, delta);
            return;
        }
        if (rolls && !_rolled)
        {
            Sounds.At("roll", at);
            Speak("effort", who, 0.4f, -4f);
        }
        _rolled = rolls;
        if (lies)
            return;
        if ((flags & MoveFlags.Surfing) != 0 && stands)
        {
            if (!_stood && _air > 0.15f)
                Sounds.At("land", at, -4f);
            (_stood, _air, _deepest, _screamed, _way) = (true, 0f, 0f, false, 0f);
            return;
        }
        if (swims || climbs)
        {
            (_air, _deepest, _stood, _screamed) = (0f, 0f, true, false);
            _way += (climbs ? pace.Length() : 0.35f + over) * delta;
            if (_way < (climbs ? 0.7f : 1.7f))
                return;
            _way = 0f;
            Sounds.At(climbs ? "climb" : "swim", at + Vector3.Up * (climbs ? 1.2f : 0.8f), swims && over < 0.6f ? -6f : 0f);
            return;
        }
        if (!stands)
        {
            if (_stood && pace.Y > 1.5f)
                Speak("effort", who, 0.3f, -6f);
            _stood = false;
            _air += delta;
            _deepest = glides ? 0f : Mathf.Min(_deepest, pace.Y);
            // From high enough to hurt badly, or into the void
            if (_deepest < -19f && !_screamed && _voice != "")
            {
                _screamed = true;
                Sounds.At($"{_voice}-falls", at + Vector3.Up * 1.5f);
            }
            return;
        }
        if (!_stood && _air > 0.22f)
        {
            string ground = Sounds.Underfoot?.Invoke(at) ?? "grass";
            float hard = Mathf.Clamp((-_deepest - 3f) / 9f, 0f, 1f);
            Sounds.At(ground == "water" ? "splash" : "land", at, -8f + 8f * hard);
            Sounds.At("step-" + ground, at, 1f + 3f * hard);
            _way = 0f;
        }
        (_stood, _air, _deepest, _screamed) = (true, 0f, 0f, false);
        if (over < 0.5f)
        {
            _way = 0.35f;
            return;
        }
        _way += over * delta;
        // Longer steps when they run, about three each second
        if (_way < Mathf.Lerp(0.72f, 1.75f, Mathf.Clamp((over - 1.4f) / 5f, 0f, 1f)))
            return;
        _way = 0f;
        Sounds.At("step-" + (Sounds.Underfoot?.Invoke(at) ?? "grass"), at, (flags & MoveFlags.Crouching) != 0 ? -13f : over < 2.2f ? -5f : over > 5.5f ? 1.5f : -1f);
    }

    /// <summary>Four beats and a moment between them at a walk, and three quick ones at a gallop.</summary>
    private void Hooves(Vector3 at, float over, ref float way, float delta) => _beat = Hoof(at, over, ref way, _beat, delta);

    internal static int Hoof(Vector3 at, float over, ref float way, int beat, float delta)
    {
        if (over < 0.4f)
            return beat;
        way += over * delta;
        bool fast = over > 5f;
        float next = fast ? (beat % 4 == 3 ? 1.9f : 0.75f) : 0.55f;
        if (way < next)
            return beat;
        way = 0f;
        string ground = Sounds.Underfoot?.Invoke(at) ?? "grass";
        if (ground is "stone" or "wood" or "gravel")
            Sounds.At("hoof", at, fast ? 1f : -4f);
        else
        {
            // Dull on soft ground, with the ground itself
            Sounds.At("hoof", at, fast ? -6f : -11f, 0.8f);
            Sounds.At("step-" + ground, at, fast ? 0f : -5f, 0.85f);
        }
        return beat + 1;
    }

    /// <param name="chance">How likely they make any sound at all, as nobody groans at every step.</param>
    public void Speak(string what, Node3D who, float chance = 1f, float louder = 0f, float pitch = 1f)
    {
        if (_voice != "" && who.IsInsideTree() && GD.Randf() < chance)
            Sounds.At($"{_voice}-{what}", who.GlobalPosition + Vector3.Up * 1.55f, louder, pitch);
        else if (_voice == "" && what is "hurt" or "dies" && who.IsInsideTree())
            Sounds.At("rough-" + what, who.GlobalPosition + Vector3.Up * 1.55f, louder, pitch);
    }
}
