using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>What people say without words: they wave, bow, point, clap and cheer. Sitting, kneeling and dancing are done elsewhere, but flow the same way.</summary>
public partial class CharacterView
{
    /// <summary>For how long they have been saying it.</summary>
    private double _says;
    private Stance _said;
    private (Stance Does, bool Sits, bool Plays) _wasAt;
    private bool _flowing;
    /// <summary>How high they were drawn when they began to sit down, kneel or get up.</summary>
    private float _afloatFrom;

    /// <summary>Where both hands and the head are, as seen from whoever they belong to.</summary>
    public (Vector3 Left, Vector3 Right, Vector3 Head) Ends => (_lean.Transform * _body.PoseOf(_leftHand).Origin, _lean.Transform * _body.PoseOf(_rightHand).Origin, _lean.Transform * _body.PoseOf(_skull).Origin);

    /// <summary>Whether they say something with their arms and stand still meanwhile.</summary>
    private bool Speaks => Does is Stance.Waves or Stance.Bows or Stance.Points or Stance.Claps or Stance.Cheers;
    /// <summary>Whether they are on their way from one thing they do to the next. Traders have a way of their own for that.</summary>
    private bool Turning => _flowing && _body.Easing < 1f;

    /// <summary>Comes before anything moves, as long as the body is still how it was drawn last.</summary>
    private bool Changes()
    {
        var now = (Does, Sits, AtLips);
        if (now == _wasAt || Flows)
            return false;
        bool shown = _posed && Does != Stance.Stone && _wasAt.Does != Stance.Stone;
        _wasAt = now;
        if (!shown)
            return _flowing = false;
        _afloatFrom = _afloat;
        _body.Remember();
        return _flowing = true;
    }

    /// <summary>Lets the body go on from how it was. Getting down or up takes longer than raising an arm.</summary>
    private void Flow(float delta, bool changed)
    {
        if (!_flowing)
            return;
        _body.Ease(delta, changed, Sits || Does == Stance.Kneels || _afloatFrom < -0.1f ? 0.85f : 0.42f);
        if (_body.Easing >= 1f)
            _flowing = false;
    }

    private void Speak(float delta)
    {
        if (Does != _said)
            (_said, _says) = (Does, 0);
        if (!Speaks || Sits || _down)
            return;
        _says += delta;
        float t = (float)_says;
        void Arm(float side, Vector3 upper, Vector3 lower)
        {
            var (arm, elbow, hand) = side < 0f ? (_leftArm, _leftElbow, _leftHand) : (_rightArm, _rightElbow, _rightHand);
            _body.Point(arm, elbow, upper);
            _body.Point(elbow, hand, lower);
        }
        // Whoever has something in the right hand uses the other one.
        float with = _held != null ? -1f : 1f;
        switch (Does)
        {
            case Stance.Waves:
                float swings = Mathf.Sin(t * 8.5f) * Mathf.SmoothStep(0.15f, 0.5f, t);
                _body.Turn(_chest, new Quaternion(Vector3.Back, with * (0.05f + 0.025f * swings)));
                Arm(with, new Vector3(with * 0.95f, 0.28f, -0.3f), new Vector3(with * (0.16f + 0.42f * swings), 1f, -0.22f));
                break;
            case Stance.Bows:
                // Down, a moment there, and slowly up again
                float low = Mathf.SmoothStep(0.05f, 0.7f, t) * (1f - Mathf.SmoothStep(1.25f, 2.1f, t));
                _body.Turn(_straight[1], new Quaternion(Vector3.Right, -0.42f * low));
                _body.Turn(_chest, new Quaternion(Vector3.Right, -0.36f * low));
                _body.Turn(_skull, new Quaternion(Vector3.Right, -0.22f * low));
                // One hand on the belly, the other one behind the back
                float folds = Mathf.SmoothStep(0f, 0.5f, t) * (1f - Mathf.SmoothStep(1.5f, 2.15f, t));
                _body.Point(with > 0f ? _rightArm : _leftArm, with > 0f ? _rightElbow : _leftElbow, new Vector3(with * 0.42f, -0.9f, -0.35f), folds);
                _body.Point(with > 0f ? _rightElbow : _leftElbow, with > 0f ? _rightHand : _leftHand, new Vector3(-with * 0.85f, -0.08f, -0.62f), folds);
                break;
            case Stance.Points:
                // The arm goes a little beyond, and comes back to it.
                float settles = 0.1f * Mathf.Exp(-4f * t) * Mathf.Sin(t * 11f);
                _body.Turn(_chest, new Quaternion(Vector3.Up, with * 0.16f));
                Arm(with, new Vector3(with * 0.12f, 0.02f + settles, -1f), new Vector3(with * -0.02f, 0.1f + settles, -1f));
                break;
            case Stance.Claps:
                // Together fast, and apart again more slowly
                float beat = t * 2.7f % 1f, open = beat < 0.7f ? Mathf.Sin(beat / 0.7f * Mathf.Pi / 2f) : Mathf.Cos((beat - 0.7f) / 0.3f * Mathf.Pi / 2f);
                foreach (float side in new[] { -1f, 1f })
                    Arm(side, new Vector3(side * (0.32f + 0.22f * open), -0.85f, -0.6f), new Vector3(-side * (0.86f - 0.5f * open), 0.42f, -0.85f));
                break;
            case Stance.Cheers:
                float up = Mathf.Abs(Mathf.Sin(t * 5.2f));
                _body.Turn(_chest, new Quaternion(Vector3.Right, 0.1f * up));
                foreach (float side in new[] { -1f, 1f })
                    Arm(side, new Vector3(side * 0.6f, 0.55f + 0.5f * up, -0.18f), new Vector3(side * (0.28f - 0.2f * up), 1f, -0.12f));
                break;
        }
    }
}
