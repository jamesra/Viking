using System;

namespace Hamr.Core
{
    /// <summary>
    /// Process-wide setup a meshing run needs before the first structure is meshed.
    /// </summary>
    public static class MeshRuntime
    {
        /// <summary>
        /// Leave one core for the UI thread in MathNet's parallel loops, and use the native MKL provider when it is
        /// installed.  Call once at start-up: the provider choice changes floating-point results slightly, so every
        /// app that meshes must make the same one for their meshes to match.
        /// </summary>
        public static void InitializeNumerics()
        {
            MathNet.Numerics.Control.MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1);
            Geometry.Global.TryUseNativeMKL();
        }
    }
}
