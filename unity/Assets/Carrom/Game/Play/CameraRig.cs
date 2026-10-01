// A camera that sits behind the player to move, leaning over the board, and
// swings round the table when the turn passes in pass-and-play. It frames
// the whole board on any aspect ratio: portrait phones are the narrow case.
using UnityEngine;

namespace Carrom.Game.Play
{
    public sealed class CameraRig : MonoBehaviour
    {
        public Camera Camera { get; private set; }

        float _yaw, _yawTarget, _yawVelocity;
        float _shakeAmplitude, _shakeTime, _shakeDuration;

        /// <summary>A small decaying jolt (metres, seconds) — the break, nothing else.</summary>
        public void Shake(float amplitude, float seconds)
        {
            _shakeAmplitude = amplitude;
            _shakeDuration = Mathf.Max(0.01f, seconds);
            _shakeTime = _shakeDuration;
        }
        float _pitch = 58f, _pitchTarget = 58f, _pitchVelocity;
        bool _topDown;

        public void Attach(Camera cam)
        {
            Camera = cam;
            cam.fieldOfView = 38f;
            cam.nearClipPlane = 0.02f;
            cam.farClipPlane = 20f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.07f, 0.05f, 0.04f);
            Snap();
        }

        /// <summary>Look from behind a board seat (0 bottom, 1 right, 2 top, 3 left).</summary>
        public void FaceSeat(int seat, bool instant = false)
        {
            float target = -90f * seat;
            // Take the short way round.
            float delta = Mathf.DeltaAngle(_yaw, target);
            _yawTarget = _yaw + delta;
            if (instant) Snap();
        }

        public bool TopDown
        {
            get => _topDown;
            set
            {
                _topDown = value;
                _pitchTarget = value ? 89f : 58f;
            }
        }

        void Snap()
        {
            _yaw = _yawTarget;
            _pitch = _pitchTarget;
            Apply();
        }

        void LateUpdate()
        {
            if (Camera == null) return;
            _yaw = Mathf.SmoothDamp(_yaw, _yawTarget, ref _yawVelocity, 0.45f);
            _pitch = Mathf.SmoothDamp(_pitch, _pitchTarget, ref _pitchVelocity, 0.3f);
            Apply();
        }

        Vector3 ShakeOffset()
        {
            if (_shakeTime <= 0) return Vector3.zero;
            _shakeTime -= Time.deltaTime;
            float k = Mathf.Clamp01(_shakeTime / _shakeDuration);
            return new Vector3(Random.Range(-1f, 1f), 0, Random.Range(-1f, 1f)) * (_shakeAmplitude * k);
        }

        void Apply()
        {
            // Fit the board (with its frame) across the narrower screen dimension.
            float boardSpan = (BoardView.Half + 0.075f) * 2f;
            float vfov = Camera.fieldOfView * Mathf.Deg2Rad;
            float hfov = 2f * Mathf.Atan(Mathf.Tan(vfov / 2f) * Camera.aspect);
            float fitH = boardSpan * 0.5f / Mathf.Tan(hfov / 2f);
            float fitV = boardSpan * 0.5f / Mathf.Tan(vfov / 2f);
            float distance = Mathf.Max(fitH, fitV * 0.9f) * 1.08f;

            var rot = Quaternion.Euler(_pitch, _yaw, 0);
            // Aim slightly toward the player so their baseline sits lower on screen.
            var focus = Quaternion.Euler(0, _yaw, 0) * new Vector3(0, 0, -0.03f);
            Camera.transform.position = focus - rot * Vector3.forward * distance + ShakeOffset();
            Camera.transform.rotation = rot;
        }
    }
}
