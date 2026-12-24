using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;

namespace VikingXNA
{
    public class Camera3D : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        private static Vector3 DefaultPositionVector = -Vector3.UnitZ * 5;
        private static Vector3 DefaultLookAtVector = Vector3.Zero;
        private static readonly Vector3 DefaultUpVector = Vector3.UnitZ;
        public static Vector3 DefaultRotationVector = Vector3.Zero;

        private Vector3 _LookAt = new(0, 0, 0);
        private Vector3 _Position = Vector3.Backward;
        private readonly Vector3 _Up = DefaultUpVector;
        private Vector3 _Rotation = Vector3.Zero;

        private float _Pan = MathHelper.ToRadians(0f);
        private float _Tilt = MathHelper.ToRadians(0f);


        /// <summary>
        /// View Matrix is only worth updating when the LookAt parameter changes.
        /// </summary>
        private Matrix _View;
        public Matrix View => _View;

        private void UpdateViewMatrix()
        {
            //Aim from the origin and move there afterwards.  Adding the unit vector to a position of 100,000 nm keeps only
            //two digits of it in single precision, which turned the view in steps of half a degree.
            Vector3 lineOfSight = CalculateLineOfSightUnitVector(Rotation.X, Rotation.Y);
            Vector3 up = lineOfSight == -_Up ? Vector3.UnitY : lineOfSight == _Up ? -Vector3.UnitY : Up;
            _View = Matrix.CreateTranslation(-Position) * Matrix.CreateLookAt(Vector3.Zero, lineOfSight, up)
                  * Matrix.CreateRotationZ(Rotation.Z);
        }

        /// <summary>
        /// Calculate the lookat vector based on the rotation parameters
        /// </summary>
        /// <returns></returns>
        private static Vector3 CalculateLineOfSightUnitVector(float yaw, float pitch)
        {

            Vector3 LineOfSightUnitVector = new(
                (float)(Math.Cos(yaw) * Math.Sin(pitch)),
                (float)(Math.Sin(yaw) * Math.Sin(pitch)),
                (float)(Math.Cos(pitch)));

            LineOfSightUnitVector.Normalize();

            return LineOfSightUnitVector;

        }

        /// <summary>
        /// Recover the rotation parameters that <see cref="CalculateLineOfSightUnitVector"/> would turn back into
        /// <paramref name="v"/>.  These two must stay exact inverses: the view matrix is built from the rotation,
        /// so any mismatch here silently aims the camera somewhere other than the requested LookAt.
        /// </summary>
        private static void CalculateRotationFromLineOfSightUnitVector(Vector3 v, double fallbackYaw, out double yaw, out double pitch)
        {
            v.Normalize();

            pitch = Math.Acos(MathHelper.Clamp(v.Z, -1f, 1f));

            //Looking straight along Z leaves yaw unconstrained, and atan2(0,0) would collapse it to zero
            //rather than leaving the caller's heading alone.
            double sinPitch = Math.Sin(pitch);
            yaw = Math.Abs(sinPitch) < 1e-6 ? fallbackYaw : Math.Atan2(v.Y, v.X);
        }

        public float Pan
        {
            get => MathHelper.ToDegrees(_Pan);
            set
            {
                _Pan = MathHelper.ToRadians(value);
                CallOnPropertyChanged();
            }
        }

        public float Tilt
        {
            get => MathHelper.ToDegrees(_Tilt);
            set
            {
                if (value >= 90)
                    value = 89;
                else if (value <= 0)
                    value = float.Epsilon;

                _Tilt = MathHelper.ToRadians(value);

                CallOnPropertyChanged();

            }
        }

        public Vector3 LookAt
        {
            get => _LookAt;
            set
            {
                if (value == _Position)
                    return;

                _LookAt = value;
                var lineOfSightVector = _LookAt - _Position;

                CalculateRotationFromLineOfSightUnitVector(lineOfSightVector, _Rotation.X, out double yaw, out double pitch);

                //Assigning Rotation rebuilds the view matrix and raises the change notification.
                this.Rotation = new Vector3((float)yaw, (float)pitch, this.Rotation.Z);
            }
        }

        public Vector3 Position
        {
            get => _Position;
            set
            {
                _Position = value;
                UpdateViewMatrix();
                CallOnPropertyChanged();
            }
        }

        public Vector3 Rotation
        {
            get => _Rotation;
            set
            {
                _Rotation = value;
                UpdateViewMatrix();
                CallOnPropertyChanged();
            }
        }

        public double Yaw
        {
            get => Rotation.X;
            set
            {
                if (double.IsNaN(value) || double.IsInfinity(value))
                    return;

                if (value < 0)
                    value += Math.PI * 2;
                else if (value > Math.PI * 2)
                    value -= Math.PI * 2;


                Rotation = new Vector3((float)value, Rotation.Y, Rotation.Z);
            }
        }

        public double Pitch
        {
            get => Rotation.Y;
            set
            {
                if (double.IsNaN(value) || double.IsInfinity(value))
                    return;

                if (value < 0)
                    value += Math.PI * 2;
                else if (value > Math.PI * 2)
                    value -= Math.PI * 2;

                Rotation = new Vector3(Rotation.X, (float)value, Rotation.Z);
            }
        }


        /// <summary>Turn about the line of sight, in radians; positive leans the camera to its right.</summary>
        public double Roll
        {
            get => Rotation.Z;
            set => Rotation = new Vector3(Rotation.X, Rotation.Y, (float)value);
        }

        /// <summary>
        /// Radians <see cref="SetAxes"/> keeps between the line of sight and straight up or down, where yaw is undefined.
        /// Too small to see (a thousandth of a pixel), and several times the spacing of single precision numbers near pi.
        /// </summary>
        const double PoleMargin = 1e-6;

        /// <summary>The screen's right and up and the line of sight, as unit vectors in world space.</summary>
        public void GetAxes(out Vector3 across, out Vector3 up, out Vector3 forward)
        {
            LevelAxes(Yaw, Pitch, out Vector3 levelAcross, out Vector3 levelUp, out forward);
            float cos = (float)Math.Cos(Roll), sin = (float)Math.Sin(Roll);
            across = (levelAcross * cos) - (levelUp * sin);
            up = (levelUp * cos) + (levelAcross * sin);
        }

        /// <summary>Aim along <paramref name="forward"/> with <paramref name="up"/> up on the screen.</summary>
        public void SetAxes(Vector3 forward, Vector3 up)
        {
            double flat = Math.Sqrt(((double)forward.X * forward.X) + ((double)forward.Y * forward.Y));
            double pitch = Math.Min(Math.Max(Math.Atan2(flat, forward.Z), PoleMargin), Math.PI - PoleMargin);
            double yaw = flat < PoleMargin ? Yaw : Math.Atan2(forward.Y, forward.X);

            LevelAxes(yaw, pitch, out Vector3 levelAcross, out Vector3 levelUp, out _);
            Rotation = new Vector3((float)yaw, (float)pitch, (float)Math.Atan2(Vector3.Dot(up, levelAcross), Vector3.Dot(up, levelUp)));
        }

        /// <summary>The axes without roll, where right is level.</summary>
        static void LevelAxes(double yaw, double pitch, out Vector3 across, out Vector3 up, out Vector3 forward)
        {
            forward = CalculateLineOfSightUnitVector((float)yaw, (float)pitch);
            across = new((float)Math.Sin(yaw), -(float)Math.Cos(yaw), 0);
            up = Vector3.Cross(across, forward);
        }

        public Vector3 Up => _Up;

        public Camera3D()
        {
            UpdateViewMatrix();
        }

        protected void CallOnPropertyChanged([CallerMemberName] string propertyName = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
