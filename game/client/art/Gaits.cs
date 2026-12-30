using System;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>How fast the ground goes by below the feet of an animal in each of its clips, in meters per second. 0 for those it doesn't have.</summary>
public readonly record struct Paces(float Walk, float Trot, float Run);

/// <summary>
/// Chooses the clips of an animal: it walks, trots or runs so that its feet keep up with the ground, and while it stands it does something else now and then.
/// The clips are made in art/moves.
/// </summary>
public sealed class Gaits(Puppet body, string model, Paces paces, (string Clip, float Chance)[] whims, float calm = 11f)
{
    private readonly Random _dice = new();
    private readonly Strides _strides = new(body, model, ["walk", "trot", "run", "stalk"]);
    private float _reach = 1f;
    private string _clip = "";
    private float _until = float.MaxValue, _rate = 1f, _waits = float.MinValue, _pace;
    private bool _once;

    public string Clip => _clip;
    /// <summary>Whether a clip that is only played once is over, or as far as it should go.</summary>
    public bool Over => _once && body.Seconds >= Mathf.Min(_until, body.LengthOf(_clip)) - 0.02f;
    /// <summary>How fast it moves, evened out.</summary>
    public float Pace => _pace;

    public void Loop(string clip, float rate = 1f, float blend = 0.3f)
    {
        if (_clip != clip)
        {
            // From one way of walking to another the feet go on where they are in their step.
            float from = Walks(clip) && Walks(_clip) ? body.Position01 * body.LengthOf(clip) : Walks(clip) ? 0f : (float)_dice.NextDouble() * body.LengthOf(clip) * 0.8f;
            body.Play(clip, rate, from, blend);
        }
        else
            body.Play(clip, rate);
        (_clip, _rate, _once, _until) = (clip, rate, false, float.MaxValue);
    }

    /// <summary>Plays a clip once and then stays as it is at its end.</summary>
    /// <param name="until">Where to stop, in seconds, if that is not its end.</param>
    /// <param name="again">Whether it starts anew if it is the one that plays.</param>
    public void Once(string clip, float rate = 1f, float from = 0f, float until = float.MaxValue, float blend = 0.15f, bool again = false)
    {
        if (_clip != clip || !_once)
            body.Play(clip, rate, from, blend);
        else if (again && body.Seconds > from + 0.05f)
            body.Restart(clip, rate, from);
        else
            body.Play(clip, rate);
        (_clip, _rate, _once, _until) = (clip, rate, true, until);
    }

    private static bool Walks(string clip) => clip is "walk" or "trot" or "run" or "stalk";

    /// <param name="speed">In meters a second, for one of usual size.</param>
    /// <param name="spin">How fast it turns, in radians a second. Whoever turns on the spot has to step around.</param>
    /// <param name="whims">Whether it may do something else while it stands.</param>
    public void Go(float speed, float spin, float delta, bool whims = true)
    {
        _pace = Mathf.Lerp(_pace, Mathf.Max(speed, speed < 0.2f ? Mathf.Abs(spin) * 0.45f : 0f), 1f - Mathf.Exp(-9f * delta));
        if (_pace < 0.22f)
        {
            Rest(delta, whims);
            return;
        }
        _waits = float.MinValue;
        float trots = Mathf.Sqrt(paces.Walk * paces.Trot) * 1.15f, runs = paces.Run <= 0f ? float.MaxValue : paces.Trot > 0f ? Mathf.Sqrt(paces.Trot * paces.Run) * 1.12f : Mathf.Sqrt(paces.Walk * paces.Run) * 1.1f;
        // It doesn't change back and forth at the very speed where one becomes the other.
        if (_clip is "trot" or "run")
            trots *= 0.88f;
        if (_clip == "run")
            runs *= 0.88f;
        var (clip, usual) = _pace > runs ? ("run", paces.Run) : paces.Trot > 0f && _pace > trots ? ("trot", paces.Trot) : ("walk", paces.Walk);
        Keep(clip, _pace, usual);
    }

    /// <summary>Goes at some speed in one of its gaits, with steps that are as long and as quick as that takes.</summary>
    /// <param name="usual">How fast the ground goes by in that clip, for those whose feet can't be measured.</param>
    public void Keep(string clip, float speed, float usual)
    {
        float measured = _strides.PaceOf(clip), more = speed / (measured > 0f ? measured : usual);
        _reach = measured > 0f ? Strides.Share(more) : 1f;
        Loop(clip, Mathf.Clamp(more / _reach, 0.3f, 3f), 0.22f);
    }

    public void Rest(float delta, bool whims = true)
    {
        if (_once && !Over && Array.Exists(this.Whims, w => w.Clip == _clip))
            return;
        if (_waits == float.MinValue)
            _waits = calm * (0.15f + 0.9f * (float)_dice.NextDouble());
        _waits -= delta;
        if (_waits > 0f || !whims || Whims.Length == 0)
        {
            Loop("idle", 1f, 0.4f);
            return;
        }
        _waits = float.MinValue;
        double at = _dice.NextDouble() * Total();
        foreach (var (clip, chance) in Whims)
            if ((at -= chance) <= 0.0)
            {
                Once(clip, 0.9f + 0.2f * (float)_dice.NextDouble(), blend: 0.4f, again: true);
                return;
            }
    }

    private (string Clip, float Chance)[] Whims => whims;
    private double Total()
    {
        double all = 0.0;
        foreach (var (_, chance) in whims)
            all += chance;
        return all;
    }

    public void Step(float delta)
    {
        // A clip that has ended can't fade into the next one any more, so it stops just before that.
        if (_once)
            delta = Mathf.Min(delta, Mathf.Max(0f, Mathf.Min(_until, body.LengthOf(_clip) - 0.01f) - body.Seconds) / Mathf.Max(0.01f, _rate));
        body.Step(delta);
        _strides.Step(_clip, _reach, _rate, delta);
    }
}
