// The camera looks straight down at the board through a narrow lens (28°),
// so pieces keep a hint of depth without the board turning into a
// trapezoid. The board is always axis-aligned with the viewer's seat at the
// bottom; in pass-and-play the view snaps to the next player's side — it
// never turns through the angles in between.
//
// Framing contract (portrait, 1080×2400 reference; UI pixels are screen
// width / 1080): the board with its frame spans the width less 16 px gutters
// and its centre sits at 47% of the screen height. The UI owns a top band of
// about 300 px and a bottom band of about 360 px and never covers the board.
// Taller or shorter screens grow or shrink the bands, never the board — unless
// the bands would overlap it, when the board shrinks to fit between them.
// The board is kept off-centre with a lens shift (an off-axis projection),
// not by moving the camera, so its perspective stays symmetric.
using System;
using Carrom.Game.Art;
using UnityEngine;

namespace Carrom.Game.Play
{
    public sealed class CameraRig : MonoBehaviour
    {
        public const float FieldOfView = 28f;
        public const float ReferenceWidth = 1080f;
        public const float Gutter = 16f;
        public const float TopBand = 300f;
        public const float BottomBand = 360f;
        public const float CentreFromTop = 0.47f;

        /// <summary>Raised when a camera is attached, so the rendering setup (its own assembly) can configure it.</summary>
        public static event Action<Camera> Attached;

        public Camera Camera { get; private set; }

        /// <summary>The seat at the bottom of the screen (0 bottom, 1 right, 2 top, 3 left of the board).</summary>
        public int Seat { get; private set; }

        float _shakeAmplitude, _shakeTime, _shakeDuration;

        /// <summary>A small decaying jolt (metres, seconds) — the break, nothing else.</summary>
        public void Shake(float amplitude, float seconds)
        {
            _shakeAmplitude = amplitude;
            _shakeDuration = Mathf.Max(0.01f, seconds);
            _shakeTime = _shakeDuration;
        }

        public void Attach(Camera cam)
        {
            Camera = cam;
            cam.fieldOfView = FieldOfView;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.035f, 0.025f);
            cam.allowHDR = true;
            cam.allowMSAA = true;
            Apply();
            try
            {
                Attached?.Invoke(cam);
            }
            catch (Exception e)
            {
                // The rendering setup is polish; a failure there must not stop the game.
                Debug.LogWarning($"[carrom] camera setup failed: {e.Message}");
                Crash.Report(e, "render.setup", ("gfx_api", SystemInfo.graphicsDeviceType.ToString()), ("gpu", SystemInfo.graphicsDeviceName));
            }
        }

        /// <summary>Put board seat <paramref name="seat"/> at the bottom of the screen. Always a snap.</summary>
        public void FaceSeat(int seat, bool instant = false)
        {
            Seat = ((seat % 4) + 4) % 4;
            Lighting.FaceView(Yaw);
            if (Camera != null) Apply();
        }

        /// <summary>Kept for callers from the angled-camera days: the view is always top-down now.</summary>
        public bool TopDown
        {
            get => true;
            set { }
        }

        float Yaw => -90f * Seat;

        void LateUpdate()
        {
            if (Camera == null) return;
            Apply();
        }

        /// <summary>Where the camera goes for a screen of <paramref name="width"/>×<paramref name="height"/> pixels.</summary>
        public struct Framing
        {
            /// <summary>Camera height above the board, metres.</summary>
            public float Distance;
            /// <summary>Board (with frame) width on screen, pixels.</summary>
            public float BoardPixels;
            /// <summary>Board centre, pixels from the top of the screen.</summary>
            public float CentreFromTopPixels;
            /// <summary>Vertical lens shift as a projection-matrix term (m12).</summary>
            public float Shift;
        }

        /// <summary>The framing contract as numbers: pure, so tests can check any screen shape.</summary>
        public static Framing Fit(float width, float height, float fovDegrees, float boardSpan)
        {
            float unit = Mathf.Min(width, height) / ReferenceWidth;
            float gutter = Gutter * unit, top = TopBand * unit, bottom = BottomBand * unit;
            float board = Mathf.Min(width - 2 * gutter, height - top - bottom);
            board = Mathf.Max(board, 0.5f * Mathf.Min(width, height));
            float centre = Mathf.Clamp(CentreFromTop * height, top + board / 2, Mathf.Max(top + board / 2, height - bottom - board / 2));
            float visibleHeight = boardSpan * height / board;
            float distance = visibleHeight / (2f * Mathf.Tan(fovDegrees * Mathf.Deg2Rad / 2f));
            float viewportY = 1f - centre / height;
            return new Framing
            {
                Distance = distance,
                BoardPixels = board,
                CentreFromTopPixels = centre,
                Shift = 1f - 2f * viewportY,
            };
        }

        /// <summary>The board's outer size: the playing surface plus the frame on both sides.</summary>
        public static float BoardSpan => 2f * (BoardView.Half + BoardView.FrameWidth);

        Vector3 ShakeOffset()
        {
            if (_shakeTime <= 0) return Vector3.zero;
            _shakeTime -= Time.deltaTime;
            float k = Mathf.Clamp01(_shakeTime / _shakeDuration);
            return new Vector3(UnityEngine.Random.Range(-1f, 1f), 0, UnityEngine.Random.Range(-1f, 1f)) * (_shakeAmplitude * k);
        }

        void Apply()
        {
            float w = Mathf.Max(1, Camera.pixelWidth), h = Mathf.Max(1, Camera.pixelHeight);
            var f = Fit(w, h, FieldOfView, BoardSpan);
            // Frame the board at its caps' top, a centimetre above the surface, not at the felt.
            float d = f.Distance + BoardView.FrameTop;
            Camera.transform.SetPositionAndRotation(new Vector3(0, d, 0) + ShakeOffset(), Quaternion.Euler(90f, Yaw, 0f));
            // Tight clip planes: depth precision, and the main light's shadow map covers
            // only this slab (URP clamps the shadow distance to the far plane).
            Camera.nearClipPlane = Mathf.Max(0.05f, d - 0.35f);
            Camera.farClipPlane = d + 0.5f;
            Camera.fieldOfView = FieldOfView;
            Camera.ResetProjectionMatrix();
            var p = Camera.projectionMatrix;
            p.m12 = f.Shift;
            Camera.projectionMatrix = p;
        }
    }
}
