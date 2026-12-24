using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using System;
using VikingXNA;

namespace Hamr
{
    /// <summary>
    /// Moves the 3D camera around a mesh: the wheel zooms toward what is under the cursor, a middle drag pans, a right
    /// drag orbits around the point it started on, and the keys fly.  The left button only selects.  Every speed follows <see cref="ViewDistance"/>, because a
    /// mesh spans from a few nanometres to hundreds of micrometres and no fixed step suits both.
    /// </summary>
    internal sealed class MeshCameraControls
    {
        /// <summary>Closest view distance, in nm: keeps the speeds above zero at a surface.  Chosen by eye, a vesicle or two.</summary>
        internal const float MinViewDistance = 100f;

        /// <summary>Wheel notches closer together than this are one gesture and keep its target.  Chosen by eye.</summary>
        const double WheelGestureSeconds = 0.4;

        /// <summary>How often a held movement key looks up how far away the mesh is.  Chosen by eye.</summary>
        const double KeyPaceSeconds = 0.2;

        /// <summary>Longest frame a held key is credited with, so a stall does not throw the camera.</summary>
        const double MaxFrameSeconds = 0.1;

        /// <summary>What one wheel notch reports (Win32 WHEEL_DELTA).</summary>
        const float WheelDelta = 120f;

        /// <summary>Radians kept between the line of sight and straight up or down, where left and right are undefined.</summary>
        const double PoleMargin = 0.01;

        float _viewDistance = MinViewDistance;
        MouseState _lastMouse;
        bool _haveMouse;
        Vector3? _wheelTarget;
        double _sinceWheel = double.MaxValue;
        double _sinceKeyPace = double.MaxValue;
        bool _keysWereHeld;
        Vector3 _pivot;

        /// <summary>Distance to what the user looks at.  Set when the camera is framed; the mouse updates it.</summary>
        public float ViewDistance
        {
            get => _viewDistance;
            set => _viewDistance = Math.Max(value, MinViewDistance);
        }

        /// <param name="camera">Camera to move.</param>
        /// <param name="viewport">View size in pixels.</param>
        /// <param name="verticalFieldOfView">Vertical field of view, in radians.</param>
        /// <param name="settings">Speeds.</param>
        /// <param name="seconds">Time since the last call.</param>
        /// <param name="keyboard">Keys held now.</param>
        /// <param name="mouse">Mouse now, in view pixels.</param>
        /// <param name="surfaceDistance">Distance to the mesh under a pixel, or beside it when the pixel shows none; null when
        /// no mesh is ahead of the camera.</param>
        public void Update(Camera3D camera, Point viewport, float verticalFieldOfView, CameraSettings settings, double seconds,
            KeyboardState keyboard, MouseState mouse, Func<Point, float?> surfaceDistance)
        {
            if (viewport.X <= 0 || viewport.Y <= 0)
                return;

            seconds = Math.Min(seconds, MaxFrameSeconds);
            _sinceWheel += seconds;
            if (_haveMouse)
                UpdateFromMouse(camera, viewport, verticalFieldOfView, settings, mouse, surfaceDistance);
            _lastMouse = mouse;
            _haveMouse = true;

            UpdateFromKeyboard(camera, settings, seconds, keyboard, () => surfaceDistance(new Point(viewport.X / 2, viewport.Y / 2)));
        }

        void UpdateFromMouse(Camera3D camera, Point viewport, float fieldOfView, CameraSettings settings, MouseState mouse,
            Func<Point, float?> surfaceDistance)
        {
            Point cursor = new(mouse.X, mouse.Y);
            Vector2 moved = new(mouse.X - _lastMouse.X, mouse.Y - _lastMouse.Y);
            float tan = (float)Math.Tan(fieldOfView / 2);

            bool middle = mouse.MiddleButton == ButtonState.Pressed;
            bool right = mouse.RightButton == ButtonState.Pressed;
            bool pressed = (middle && _lastMouse.MiddleButton == ButtonState.Released)
                        || (right && _lastMouse.RightButton == ButtonState.Released);
            if (pressed)
            {
                Vector3 ray = RayThrough(camera, viewport, tan, cursor.ToVector2());
                if (surfaceDistance(cursor) is { } hit)
                {
                    _pivot = camera.Position + (ray * hit);
                    ViewDistance = hit;
                }
                else
                {
                    Basis(camera, out _, out _, out Vector3 forward);
                    _pivot = camera.Position + (forward * ViewDistance);
                }
            }
            else if (middle)
            {
                //World size of a pixel at the grabbed point, so that point stays under the cursor.
                float perPixel = 2 * tan * ViewDistance / viewport.Y * (float)settings.PanSpeed;
                Basis(camera, out Vector3 across, out Vector3 up, out _);
                camera.Position += ((up * moved.Y) - (across * moved.X)) * perPixel;
            }
            else if (right)
            {
                double perPixel = MathHelper.ToRadians((float)settings.OrbitDegreesPerWidth) / viewport.X;
                Orbit(camera, _pivot, -moved.X * perPixel, moved.Y * perPixel);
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

            if (_wheelTarget is { } target)
            {
                ViewDistance = Vector3.Distance(camera.Position, target);
                ray = Vector3.Normalize(target - camera.Position);
            }

            float remaining = (float)Math.Pow(1 - (percentPerNotch / 100), notches);
            float step = ViewDistance * (1 - remaining);
            //Stop short of the surface, except that the closest view distance steps through it into the cell.
            camera.Position += ray * step;
            if (_wheelTarget is { } reached && Vector3.Distance(camera.Position, reached) < MinViewDistance)
                _wheelTarget = null;
            if (_wheelTarget is not null || notches < 0)
                ViewDistance *= remaining;
        }

        void UpdateFromKeyboard(Camera3D camera, CameraSettings settings, double seconds, KeyboardState keyboard, Func<float?> distanceAhead)
        {
            //Ctrl+letter is a command (Ctrl+S saves), not a move.
            if (keyboard.IsKeyDown(Keys.LeftControl) || keyboard.IsKeyDown(Keys.RightControl))
                return;

            float Axis(Keys positive, Keys negative) => (keyboard.IsKeyDown(positive) ? 1 : 0) - (keyboard.IsKeyDown(negative) ? 1 : 0);
            double boost = keyboard.IsKeyDown(Keys.LeftShift) || keyboard.IsKeyDown(Keys.RightShift) ? settings.ShiftMultiplier : 1;

            Basis(camera, out Vector3 across, out Vector3 up, out Vector3 forward);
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
                Orbit(camera, camera.Position + (forward * ViewDistance), yaw * turn, pitch * turn);
        }

        /// <summary>Turn the camera about <paramref name="pivot"/>, which keeps its place on the screen.</summary>
        static void Orbit(Camera3D camera, Vector3 pivot, double yaw, double pitch)
        {
            Basis(camera, out Vector3 across, out Vector3 up, out Vector3 forward);
            Vector3 toPivot = pivot - camera.Position;
            Vector3 seen = new(Vector3.Dot(toPivot, across), Vector3.Dot(toPivot, up), Vector3.Dot(toPivot, forward));

            camera.Yaw += yaw;
            camera.Pitch = Math.Clamp(camera.Pitch + pitch, PoleMargin, Math.PI - PoleMargin);

            Basis(camera, out across, out up, out forward);
            camera.Position = pivot - (across * seen.X) - (up * seen.Y) - (forward * seen.Z);
        }

        /// <summary>The camera's axes in world space.  Pitch is measured from straight up, as <see cref="Camera3D"/> does.</summary>
        static void Basis(Camera3D camera, out Vector3 across, out Vector3 up, out Vector3 forward)
        {
            double yaw = camera.Yaw, pitch = camera.Pitch;
            forward = new((float)(Math.Cos(yaw) * Math.Sin(pitch)), (float)(Math.Sin(yaw) * Math.Sin(pitch)), (float)Math.Cos(pitch));
            across = new((float)Math.Sin(yaw), -(float)Math.Cos(yaw), 0);
            up = Vector3.Cross(across, forward);
        }

        /// <summary>Unit vector from the camera through a pixel.</summary>
        /// <param name="tan">Tangent of half the vertical field of view.</param>
        internal static Vector3 RayThrough(Camera3D camera, Point viewport, float tan, Vector2 pixel)
        {
            Basis(camera, out Vector3 across, out Vector3 up, out Vector3 forward);
            float x = ((2f * pixel.X / viewport.X) - 1) * tan * viewport.X / viewport.Y;
            float y = (1 - (2f * pixel.Y / viewport.Y)) * tan;
            return Vector3.Normalize(forward + (across * x) + (up * y));
        }
    }
}
