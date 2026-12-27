using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using System;
using VikingXNA;

namespace Hamr
{
    /// <summary>
    /// Moves the 3D camera around a mesh: the wheel zooms toward what is under the cursor, a left drag turns the
    /// mesh, a middle or right drag pans, and the keys fly.  Every speed follows
    /// <see cref="ViewDistance"/>, because a mesh spans from a few nanometres to hundreds of micrometres and no fixed step
    /// suits both.
    /// <para>The moves and their speeds are those of the SBFSEM-pytools 3D view (sbfsem_web render3d.js, 2026-12-21) at
    /// James's request, so a hand used to one is used to the other.  ChimeraX has the same three buttons, and ParaView, 3D Slicer
    /// and Neuroglancer also turn with the left one (their manuals, 2026-12-24).  The mesh turns
    /// about the screen's own axes without a fixed up, so no direction stops a drag.</para>
    /// </summary>
    internal sealed class MeshCameraControls
    {
        /// <summary>Closest view distance, in nm: keeps the speeds above zero at a surface.  render3d.js MIN_WORKING_UM.</summary>
        internal const float MinViewDistance = 250f;

        /// <summary>Share of a drag's remaining move made per frame, so it glides to a stop.  render3d.js dampingFactor.</summary>
        const double GlideShare = 0.12;

        /// <summary>Frames per second <see cref="GlideShare"/> was set for: a browser draws at the display's usual 60.</summary>
        const double GlideFramesPerSecond = 60;

        /// <summary>What is left of a turn, in radians, that is made at once.  render3d.js _applySpin.</summary>
        const double GlideEnd = 1e-5;

        /// <summary>Radians per unscaled pixel of a Shift drag.  render3d.js _bindEvents.</summary>
        const double RollRadiansPerPixel = 0.01;

        /// <summary>Radians per unscaled pixel of a Ctrl or Alt drag.  render3d.js _bindEvents.</summary>
        const double OneAxisRadiansPerPixel = 0.008;

        /// <summary>
        /// How far the turning point may lie from the mesh in the middle of the view, as a share of the view's half height
        /// there, before a turn measures it again.  pivot.js STALE_DEPTH.
        /// </summary>
        const float StaleDepth = 0.5f;

        /// <summary>Wheel notches closer together than this are one gesture and keep its target.  Chosen by eye.</summary>
        const double WheelGestureSeconds = 0.4;

        /// <summary>How often a held movement key looks up how far away the mesh is.  Chosen by eye.</summary>
        const double KeyPaceSeconds = 0.2;

        /// <summary>Longest frame a held key is credited with, so a stall does not throw the camera.</summary>
        const double MaxFrameSeconds = 0.1;

        /// <summary>What one wheel notch reports (Win32 WHEEL_DELTA).</summary>
        const float WheelDelta = 120f;

        /// <summary>
        /// How far the view may move away from a point set with P, as a multiple of its distance along the view when set,
        /// before the point lets go.  pivot.js PIVOT_ZOOM_OUT (there of the scale, which in perspective follows that distance).
        /// </summary>
        const float PivotZoomOut = 4;

        enum TurnKind { Free, Roll, PitchOnly, YawOnly }

        float _viewDistance = MinViewDistance;
        MouseState _lastMouse;
        bool _haveMouse;
        Vector3? _wheelTarget;
        double _sinceWheel = double.MaxValue;
        double _sinceKeyPace = double.MaxValue;
        bool _keysWereHeld;
        Vector3 _pivot;
        TurnKind _turn;
        double _yawLeft, _pitchLeft;
        Vector3 _panLeft;
        KeyboardState _lastKeyboard;
        Vector3? _setPivot;
        float _setPivotDepth;

        /// <summary>
        /// Whether every turn pivots about a point set with P (SBFSEM-pytools pivot.js).  It lets go with P or Esc, when the
        /// camera is framed, when the point leaves the view, or when the view moves <see cref="PivotZoomOut"/> times as far
        /// from it.
        /// </summary>
        public bool PivotSet => _setPivot.HasValue;

        /// <summary>
        /// How far along the line of sight what the user looks at is.  Set when the camera is framed; the mouse updates it.
        /// </summary>
        public float ViewDistance
        {
            get => _viewDistance;
            set => _viewDistance = Math.Max(value, MinViewDistance);
        }

        /// <summary>The camera was placed anew, this far from the mesh: drop what is left of a drag.</summary>
        public void Framed(float viewDistance)
        {
            ViewDistance = viewDistance;
            _wheelTarget = null;
            _yawLeft = _pitchLeft = 0;
            _panLeft = Vector3.Zero;
            _setPivot = null;
        }

        /// <param name="camera">Camera to move.</param>
        /// <param name="viewport">View size in pixels.</param>
        /// <param name="verticalFieldOfView">Vertical field of view, in radians.</param>
        /// <param name="settings">Speeds.</param>
        /// <param name="seconds">Time since the last call.</param>
        /// <param name="keyboard">Keys held now.</param>
        /// <param name="mouse">Mouse now, in view pixels.</param>
        /// <param name="displayScale">View pixels per unscaled pixel: 1.5 on a display at 150%.</param>
        /// <param name="surfaceDistance">Distance to the mesh under a pixel, or beside it when the pixel shows none; null when
        /// no mesh is ahead of the camera.</param>
        public void Update(Camera3D camera, Point viewport, float verticalFieldOfView, CameraSettings settings, double seconds,
            KeyboardState keyboard, MouseState mouse, float displayScale, Func<Point, float?> surfaceDistance)
        {
            if (viewport.X <= 0 || viewport.Y <= 0)
                return;

            seconds = Math.Min(seconds, MaxFrameSeconds);
            _sinceWheel += seconds;
            UpdateSetPivot(camera, viewport, (float)Math.Tan(verticalFieldOfView / 2), keyboard, mouse, surfaceDistance);
            if (_haveMouse)
                UpdateFromMouse(camera, viewport, verticalFieldOfView, settings, keyboard, mouse, displayScale, surfaceDistance);
            Glide(camera, seconds);
            _lastMouse = mouse;
            _haveMouse = true;

            UpdateFromKeyboard(camera, settings, seconds, keyboard, () => surfaceDistance(new Point(viewport.X / 2, viewport.Y / 2)));
            _lastKeyboard = keyboard;
        }

        /// <summary>
        /// P puts the turning point on the mesh under the cursor, or lets a set one go; Esc lets it go.  A set point also
        /// lets go when it leaves the view or the view moves far from it.
        /// </summary>
        void UpdateSetPivot(Camera3D camera, Point viewport, float tan, KeyboardState keyboard, MouseState mouse,
            Func<Point, float?> surfaceDistance)
        {
            bool Pressed(Keys key) => keyboard.IsKeyDown(key) && !_lastKeyboard.IsKeyDown(key);
            if (Pressed(Keys.Escape) || (Pressed(Keys.P) && _setPivot.HasValue))
            {
                _setPivot = null;
                return;
            }

            camera.GetAxes(out Vector3 across, out Vector3 up, out Vector3 forward);
            if (Pressed(Keys.P))
            {
                Point cursor = new(mouse.X, mouse.Y);
                bool inView = cursor.X >= 0 && cursor.Y >= 0 && cursor.X < viewport.X && cursor.Y < viewport.Y;
                if (inView && surfaceDistance(cursor) is { } hit)
                {
                    Vector3 point = camera.Position + (RayThrough(camera, viewport, tan, cursor.ToVector2()) * hit);
                    _setPivot = point;
                    _setPivotDepth = Vector3.Dot(point - camera.Position, forward);
                }
                return;
            }

            if (_setPivot is not { } pivot)
                return;
            Vector3 toPivot = pivot - camera.Position;
            float depth = Vector3.Dot(toPivot, forward);
            float halfHeight = tan * depth;
            float halfWidth = halfHeight * viewport.X / viewport.Y;
            bool left = depth <= 0 || Math.Abs(Vector3.Dot(toPivot, across)) > halfWidth || Math.Abs(Vector3.Dot(toPivot, up)) > halfHeight;
            if (left || depth > PivotZoomOut * _setPivotDepth)
                _setPivot = null;
        }

        void UpdateFromMouse(Camera3D camera, Point viewport, float fieldOfView, CameraSettings settings,
            KeyboardState keyboard, MouseState mouse, float displayScale, Func<Point, float?> surfaceDistance)
        {
            Point cursor = new(mouse.X, mouse.Y);
            Vector2 moved = new(mouse.X - _lastMouse.X, mouse.Y - _lastMouse.Y);
            float tan = (float)Math.Tan(fieldOfView / 2);

            static bool PanHeld(MouseState m) => m.MiddleButton == ButtonState.Pressed || m.RightButton == ButtonState.Pressed;
            bool pan = PanHeld(mouse);
            bool turn = mouse.LeftButton == ButtonState.Pressed;
            if (pan && !PanHeld(_lastMouse))
            {
                if (surfaceDistance(cursor) is { } hit)
                {
                    camera.GetAxes(out _, out _, out Vector3 forward);
                    ViewDistance = hit * Vector3.Dot(RayThrough(camera, viewport, tan, cursor.ToVector2()), forward);
                }
            }
            else if (turn && _lastMouse.LeftButton == ButtonState.Released)
            {
                StartTurn(camera, tan, keyboard, () => surfaceDistance(new Point(viewport.X / 2, viewport.Y / 2)));
            }
            else if (pan)
            {
                //World size of a pixel at the grabbed point, so that point stays under the cursor.
                float perPixel = 2 * tan * ViewDistance / viewport.Y * (float)settings.PanSpeed;
                camera.GetAxes(out Vector3 across, out Vector3 up, out _);
                _panLeft += ((up * moved.Y) - (across * moved.X)) * perPixel;
            }
            else if (turn)
            {
                switch (_turn)
                {
                    case TurnKind.Roll:
                        Turn(camera, 0, 0, moved.X * RollRadiansPerPixel / displayScale);
                        break;
                    case TurnKind.PitchOnly:
                        Turn(camera, 0, -moved.Y * OneAxisRadiansPerPixel / displayScale, 0);
                        break;
                    case TurnKind.YawOnly:
                        Turn(camera, -moved.X * OneAxisRadiansPerPixel / displayScale, 0, 0);
                        break;
                    default:
                        double perPixel = MathHelper.ToRadians((float)settings.OrbitDegreesPerHeight) / viewport.Y;
                        _yawLeft -= moved.X * perPixel;
                        _pitchLeft -= moved.Y * perPixel;
                        break;
                }
            }

            float notches = (mouse.ScrollWheelValue - _lastMouse.ScrollWheelValue) / WheelDelta;
            if (notches == 0)
                return;

            //The focused view gets the wheel wherever the cursor is; outside the view it points at nothing.
            if (cursor.X < 0 || cursor.Y < 0 || cursor.X >= viewport.X || cursor.Y >= viewport.Y)
                cursor = new Point(viewport.X / 2, viewport.Y / 2);
            Zoom(camera, RayThrough(camera, viewport, tan, cursor.ToVector2()), settings.ReverseWheel ? -notches : notches,
                 settings.ZoomPercentPerNotch, () => surfaceDistance(cursor));
        }

        /// <summary>
        /// Cover a share of the way to the mesh at the cursor.  With no mesh ahead there is nothing to approach, so the
        /// view distance stays and the camera flies on at the same pace.
        /// </summary>
        void Zoom(Camera3D camera, Vector3 ray, float notches, double percentPerNotch, Func<float?> surfaceDistance)
        {
            //Looking for the surface tests every face, so do it once per turn of the wheel.
            if (_sinceWheel > WheelGestureSeconds)
                _wheelTarget = surfaceDistance() is { } hit ? camera.Position + (ray * hit) : null;
            _sinceWheel = 0;

            float remaining = (float)Math.Pow(1 - (percentPerNotch / 100), notches);
            if (_wheelTarget is { } target)
            {
                //Stop short of the surface, except that the closest view distance steps through it into the cell.
                float distance = Math.Max(Vector3.Distance(camera.Position, target), MinViewDistance);
                camera.Position += Vector3.Normalize(target - camera.Position) * distance * (1 - remaining);
                camera.GetAxes(out _, out _, out Vector3 forward);
                ViewDistance = Vector3.Dot(target - camera.Position, forward);
                if (Vector3.Distance(camera.Position, target) < MinViewDistance)
                    _wheelTarget = null;
                return;
            }

            camera.Position += ray * ViewDistance * (1 - remaining);
            if (notches < 0)
                ViewDistance *= remaining;
        }

        /// <summary>
        /// Choose what a left drag does, from the key held as it starts, and the point it turns about: in the middle of the
        /// view, as far away as what was last pointed at, or as the mesh there when that is plainly somewhere else.  A point set
        /// with P takes the place of all that.
        /// </summary>
        void StartTurn(Camera3D camera, float tan, KeyboardState keyboard, Func<float?> distanceAhead)
        {
            bool Held(Keys left, Keys right) => keyboard.IsKeyDown(left) || keyboard.IsKeyDown(right);
            _turn = Held(Keys.LeftShift, Keys.RightShift) ? TurnKind.Roll
                : Held(Keys.LeftControl, Keys.RightControl) ? TurnKind.PitchOnly
                : Held(Keys.LeftAlt, Keys.RightAlt) ? TurnKind.YawOnly
                : TurnKind.Free;

            if (_setPivot is { } set)
            {
                _pivot = set;
                return;
            }
            if (distanceAhead() is { } ahead && Math.Abs(ViewDistance - ahead) > StaleDepth * tan * ahead)
                ViewDistance = ahead;
            camera.GetAxes(out _, out _, out Vector3 forward);
            _pivot = camera.Position + (forward * ViewDistance);
        }

        /// <summary>Make the share of the drags' remaining moves that is due after <paramref name="seconds"/>.</summary>
        void Glide(Camera3D camera, double seconds)
        {
            double share = 1 - Math.Pow(1 - GlideShare, seconds * GlideFramesPerSecond);

            if (_yawLeft != 0 || _pitchLeft != 0)
            {
                double turnShare = Math.Max(Math.Abs(_yawLeft), Math.Abs(_pitchLeft)) < GlideEnd ? 1 : share;
                double yaw = _yawLeft * turnShare, pitch = _pitchLeft * turnShare;
                _yawLeft -= yaw;
                _pitchLeft -= pitch;
                Turn(camera, yaw, pitch, 0);
            }

            if (_panLeft != Vector3.Zero)
            {
                Vector3 step = _panLeft.Length() < GlideEnd * ViewDistance ? _panLeft : _panLeft * (float)share;
                _panLeft -= step;
                camera.Position += step;
                if (!_setPivot.HasValue)
                    _pivot += step; //A turn still gliding keeps its place on the screen; a set point stays where it is in the mesh.
            }
        }

        void UpdateFromKeyboard(Camera3D camera, CameraSettings settings, double seconds, KeyboardState keyboard, Func<float?> distanceAhead)
        {
            //Ctrl+letter is a command (Ctrl+S saves), not a move.
            if (keyboard.IsKeyDown(Keys.LeftControl) || keyboard.IsKeyDown(Keys.RightControl))
                return;

            float Axis(Keys positive, Keys negative) => (keyboard.IsKeyDown(positive) ? 1 : 0) - (keyboard.IsKeyDown(negative) ? 1 : 0);
            double boost = keyboard.IsKeyDown(Keys.LeftShift) || keyboard.IsKeyDown(Keys.RightShift) ? settings.ShiftMultiplier : 1;

            camera.GetAxes(out Vector3 across, out Vector3 up, out Vector3 forward);
            Vector3 move = (forward * Axis(Keys.W, Keys.S)) + (across * Axis(Keys.D, Keys.A)) + (up * Axis(Keys.E, Keys.C))
                         + (Vector3.UnitZ * Axis(Keys.PageUp, Keys.PageDown));
            float yaw = Axis(Keys.Right, Keys.Left);
            float pitch = Axis(Keys.Up, Keys.Down);

            //Follow the mesh's distance, so the camera slows down as it comes close.  An orbit keeps the one it started with.
            _sinceKeyPace += seconds;
            bool held = move != Vector3.Zero || yaw != 0 || pitch != 0;
            if (held && (!_keysWereHeld || (move != Vector3.Zero && _sinceKeyPace >= KeyPaceSeconds)))
            {
                _sinceKeyPace = 0;
                ViewDistance = distanceAhead() ?? ViewDistance;
            }
            _keysWereHeld = held;

            if (move != Vector3.Zero)
                camera.Position += move * (float)(settings.KeySpeed * boost * ViewDistance * seconds);

            double turn = MathHelper.ToRadians((float)settings.KeyOrbitDegreesPerSecond) * boost * seconds;
            if (yaw != 0 || pitch != 0)
            {
                _pivot = _setPivot ?? camera.Position + (forward * ViewDistance);
                Turn(camera, yaw * turn, -pitch * turn, 0);
            }
        }

        /// <summary>
        /// Turn the camera about the pivot, which keeps its place on the screen: yaw about the screen's up, then pitch about
        /// its right, then roll about the line of sight.  Radians, right-handed.
        /// </summary>
        void Turn(Camera3D camera, double yaw, double pitch, double roll)
        {
            camera.GetAxes(out Vector3 across, out Vector3 up, out Vector3 forward);
            Vector3 toPivot = _pivot - camera.Position;
            Vector3 seen = new(Vector3.Dot(toPivot, across), Vector3.Dot(toPivot, up), Vector3.Dot(toPivot, forward));

            static void Rotate(ref Vector3 a, ref Vector3 b, double angle)
            {
                float cos = (float)Math.Cos(angle), sin = (float)Math.Sin(angle);
                (a, b) = ((a * cos) + (b * sin), (b * cos) - (a * sin));
            }

            Rotate(ref across, ref forward, yaw);
            Rotate(ref forward, ref up, pitch);
            Rotate(ref up, ref across, roll);
            camera.SetAxes(forward, up);

            camera.GetAxes(out across, out up, out forward);
            camera.Position = _pivot - (across * seen.X) - (up * seen.Y) - (forward * seen.Z);
        }

        /// <summary>Unit vector from the camera through a pixel.</summary>
        /// <param name="tan">Tangent of half the vertical field of view.</param>
        internal static Vector3 RayThrough(Camera3D camera, Point viewport, float tan, Vector2 pixel)
        {
            camera.GetAxes(out Vector3 across, out Vector3 up, out Vector3 forward);
            float x = ((2f * pixel.X / viewport.X) - 1) * tan * viewport.X / viewport.Y;
            float y = (1 - (2f * pixel.Y / viewport.Y)) * tan;
            return Vector3.Normalize(forward + (across * x) + (up * y));
        }
    }
}
