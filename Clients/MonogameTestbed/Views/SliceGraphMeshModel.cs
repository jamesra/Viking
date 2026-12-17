using Hamr.Core;
using Microsoft.Xna.Framework;
using MorphologyMesh;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using VikingXNAGraphics;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace MonogameTestbed
{
    /// <summary>
    /// GPU side of a <see cref="CompositeMeshModel"/>: the assembly (merge, normals, winding) happens in the base
    /// class; this keeps a <see cref="VertexPositionNormalColor"/> copy of it for drawing.
    /// Merges append into growable working buffers; a throttled (~25 Hz) snapshot is published to
    /// <see cref="model"/> so Draw can read without holding <see cref="ModelLock"/>.
    /// </summary>
    public class SliceGraphMeshModel : CompositeMeshModel, IColorView
    {
        /// <summary>Minimum time between live publishes during assembly (~25 Hz).</summary>
        static readonly long PublishIntervalTicks = Stopwatch.Frequency / 25;

        /// <summary>
        /// Published GPU-facing model. Arrays are swapped atomically on publish; do not mutate in place
        /// from the draw thread. Color edits go through <see cref="EditWorkingVertexColors"/>.
        /// </summary>
        public MeshModel<VertexPositionNormalColor> model = new();

        readonly List<VertexPositionNormalColor> _workingVerts = [];
        readonly List<int> _workingEdges = [];
        long _lastPublishTimestamp;
        int _publishDirty;

        public ReaderWriterLockSlim ModelLock = new();

        private Color _color = Color.CornflowerBlue;
        public Color Color
        {
            get => _color;
            set
            {
                if (value == _color)
                    return;

                _color = value;
                try
                {
                    ModelLock.EnterWriteLock();
                    for (int i = 0; i < _workingVerts.Count; i++)
                    {
                        VertexPositionNormalColor v = _workingVerts[i];
                        v.Color = value;
                        _workingVerts[i] = v;
                    }

                    PublishUnlocked(force: true);
                }
                finally
                {
                    ModelLock.ExitWriteLock();
                }
            }
        }

        public float Alpha
        {
            get => Color.GetAlpha();
            set => Color = Color.SetAlpha(value);
        }

        /// <summary>
        /// Slice mesh render model. Vertices are in volume coordinates; keep model transform at origin
        /// so live view and exported geometry share the same placement.
        /// </summary>
        public SliceGraphMeshModel()
        {
        }

        /// <summary>Bake structure color at construction so leaf merges never recolor every vertex later.</summary>
        public SliceGraphMeshModel(Color color)
        {
            _color = color;
        }

        protected override void OnGeometryAppended(IReadOnlyList<MorphMeshVertex> newVertices, int[] newFaceVertexIndices, int[] meshToGlobal)
        {
            List<VertexPositionNormalColor> modelVerts = new(newVertices.Count);
            foreach (MorphMeshVertex vertex in newVertices)
                modelVerts.Add(new VertexPositionNormalColor(vertex.Position.ToXNAVector3(), Vector3.Zero, Color));

            UpdateModel(modelVerts, newFaceVertexIndices, meshToGlobal);
        }

        /// <summary>
        /// Rebuild the published arrays from the finalized composite: the winding pass reversed faces and the
        /// normals were recalculated.
        /// </summary>
        protected override void OnCompositeFinalized()
        {
            //Build the published arrays outside the lock, then swap once.
            int[] newEdges = [.. composite.Faces.SelectMany(f => f.iVerts)];
            VertexPositionNormalColor[] newVerts = new VertexPositionNormalColor[composite.Vertices.Count];
            for (int i = 0; i < newVerts.Length; i++)
            {
                MorphMeshVertex cv = composite[i];
                Color color = i < _workingVerts.Count ? _workingVerts[i].Color : _color;
                newVerts[i] = new VertexPositionNormalColor(
                    cv.Position.ToXNAVector3(),
                    cv.Normal.ToXNAVector3(),
                    color);
            }

            try
            {
                ModelLock.EnterWriteLock();

                _workingVerts.Clear();
                _workingVerts.AddRange(newVerts);
                _workingEdges.Clear();
                _workingEdges.AddRange(newEdges);
                PublishUnlocked(force: true);
            }
            finally
            {
                ModelLock.ExitWriteLock();
            }
        }

        /// <summary>
        /// Update working buffers from a merge or additional slice. Thread safe. Publishes at most ~25 Hz
        /// unless this is the first geometry for the model.
        /// </summary>
        private void UpdateModel(ICollection<VertexPositionNormalColor> modelVerts, int[] NewModelEdges, int[] mesh_to_global = null)
        {
            try
            {
                ModelLock.EnterWriteLock();

                if (modelVerts.Count > 0)
                    _workingVerts.AddRange(modelVerts);

                if (mesh_to_global is not null)
                {
                    for (int i = 0; i < mesh_to_global.Length; i++)
                    {
                        int iVert = mesh_to_global[i];
                        if ((uint)iVert >= (uint)_workingVerts.Count)
                            continue;

                        VertexPositionNormalColor v = _workingVerts[iVert];
                        v.Normal = composite[iVert].Normal.ToXNAVector3();
                        _workingVerts[iVert] = v;
                    }
                }

                if (NewModelEdges is { Length: > 0 })
                    _workingEdges.AddRange(NewModelEdges);

                Volatile.Write(ref _publishDirty, 1);
                PublishUnlocked(force: false);
            }
            finally
            {
                ModelLock.ExitWriteLock();
            }
        }

        /// <summary>
        /// Swap immutable arrays onto <see cref="model"/> for the draw thread. Caller must hold the write lock.
        /// </summary>
        void PublishUnlocked(bool force)
        {
            if (!force && Volatile.Read(ref _publishDirty) == 0)
                return;

            long now = Stopwatch.GetTimestamp();
            if (!force && _lastPublishTimestamp != 0 && (now - _lastPublishTimestamp) < PublishIntervalTicks)
                return;

            if (_workingVerts.Count == 0 || _workingEdges.Count == 0)
            {
                Volatile.Write(ref _publishDirty, 0);
                return;
            }

            VertexPositionNormalColor[] verts = [.. _workingVerts];
            int[] edges = [.. _workingEdges];
            model.Vertices = verts;
            model.Edges = edges;
            _lastPublishTimestamp = now;
            Volatile.Write(ref _publishDirty, 0);
        }

        /// <summary>
        /// Force a publish of the current working buffers (e.g. root finalize already did; exposed for callers
        /// that need the latest geometry before Draw).
        /// </summary>
        public void PublishNow()
        {
            try
            {
                ModelLock.EnterWriteLock();
                PublishUnlocked(force: true);
            }
            finally
            {
                ModelLock.ExitWriteLock();
            }
        }

        /// <summary>
        /// Mutate working vertex colors under the write lock and force-publish. Used for slice selection highlight.
        /// </summary>
        public bool EditWorkingVertexColors(Func<IReadOnlyList<VertexPositionNormalColor>, Color[]> edit)
        {
            try
            {
                ModelLock.EnterWriteLock();
                if (_workingVerts.Count == 0)
                    return false;

                Color[] next = edit(_workingVerts);
                if (next is null || next.Length != _workingVerts.Count)
                    return false;

                for (int i = 0; i < _workingVerts.Count; i++)
                {
                    VertexPositionNormalColor v = _workingVerts[i];
                    v.Color = next[i];
                    _workingVerts[i] = v;
                }

                PublishUnlocked(force: true);
                return true;
            }
            finally
            {
                ModelLock.ExitWriteLock();
            }
        }
    }
}
