using Geometry;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using VikingXNA;
using VikingXNAGraphics;
using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace Viking.ViewModels
{
    /// <summary>
    /// Draws a section-to-volume transform's mesh over the image: the source mesh (mapped points, on the section's own mosaic)
    /// and the target mesh (control points, in the volume), each with its points and their numbers.
    /// </summary>
    class TriangulationViewModel
    {
        /// <summary>Opacity of the mesh lines, so the image shows through them (James, 2026-12-23).</summary>
        internal const float LineOpacity = 0.33f;

        /// <summary>Side of the square drawn at each mesh point, in screen pixels. Chosen by eye, cosmetic.</summary>
        internal const double PointSizeInPixels = 6;

        /// <summary>Source mesh: yellow.</summary>
        private static readonly Color MappedColor = new(255, 242, 0);

        /// <summary>Target mesh: green.</summary>
        private static readonly Color ControlColor = new(0, 255, 0);

        /// <summary>One view per transform, so its lines and labels are worked out once and dropped with the transform.</summary>
        private static readonly ConditionalWeakTable<IControlPointTriangulation, TriangulationViewModel> Views = new();

        private readonly Mesh source;
        private readonly Mesh target;
        private readonly int[] lines;

        /// <summary>One side of the transform: its points, its lines' vertices and its point numbers.</summary>
        private sealed class Mesh(Geometry.Vector2[] points, Color color, Func<int, string> label, Anchor anchor)
        {
            private LabelView[]? labels;

            public readonly Geometry.Vector2[] Points = points;
            public readonly Color Color = color;

            public readonly VertexPositionColor[] LineVerts =
                [.. points.Select(p => new VertexPositionColor(new Vector3((float)p.X, (float)p.Y, 0), color * LineOpacity))];

            /// <summary>Fully opaque. Made on first use, because a label needs the loaded font.</summary>
            public LabelView[] Labels => labels ??=
                [.. Points.Select((p, i) => new LabelView(label(i), p, anchor: anchor, scaleFontWithScene: true) { Color = Color.Black })];
        }

        private TriangulationViewModel(IControlPointTriangulation mapping)
        {
            // "C" and "M" name the set, so the two read apart without their position or the green/yellow mesh colour (Docs RC
            // accessibility, 2026-12-08). A control number sits above its point and a mapped number below.
            source = new Mesh([.. mapping.MapPoints.Select(p => p.MappedPoint)], MappedColor, MappedLabel, Anchor.BottomCenter);
            target = new Mesh([.. mapping.MapPoints.Select(p => p.ControlPoint)], ControlColor, ControlLabel, Anchor.TopCenter);
            lines = EdgeLines(source.Points, mapping.TriangleIndicies);
        }

        /// <summary>The view of <paramref name="mapping"/>'s mesh, made on first use.</summary>
        public static TriangulationViewModel For(IControlPointTriangulation mapping) =>
            Views.GetValue(mapping, static m => new TriangulationViewModel(m));

        private IEnumerable<Mesh> Shown(bool showSource, bool showTarget)
        {
            if (showSource)
                yield return source;
            if (showTarget)
                yield return target;
        }

        /// <summary>
        /// How far a corner may lie from a perfect rectangle, as a fraction of the diagonal, and still count as a grid cell.
        /// PROVISIONAL: allows for rounded grid coordinates; the grid stos fixtures give the same lines at 1e-5 and 1e-2.
        /// </summary>
        private const double RectangleTolerance = 1e-3;

        /// <summary>
        /// The mesh's edges as a line list. Each edge is listed once: a shared edge drawn twice would be more opaque than
        /// <see cref="LineOpacity"/>. The diagonal of a grid cell is left out, so a grid shows as squares (James, 2026-12-23).
        /// A cell is recognised by its shape on the source side, where grid points are evenly spaced, because a transform
        /// composed from several grids is no longer a <see cref="Geometry.Transforms.GridTransform"/>.
        /// </summary>
        internal static int[] EdgeLines(Geometry.Vector2[] sourcePoints, int[] triangleIndicies)
        {
            // Each edge with the corners opposite it: one on the mesh's border, two inside.
            Dictionary<(int A, int B), List<int>> edges = [];
            for (int i = 0; i < triangleIndicies.Length; i += 3)
            {
                (int a, int b, int c) = (triangleIndicies[i], triangleIndicies[i + 1], triangleIndicies[i + 2]);
                AddEdge(a, b, c);
                AddEdge(b, c, a);
                AddEdge(c, a, b);
            }

            return [.. edges.Where(e => !IsCellDiagonal(e.Key.A, e.Key.B, e.Value)).SelectMany(e => new[] { e.Key.A, e.Key.B })];

            void AddEdge(int a, int b, int opposite)
            {
                (int, int) key = (Math.Min(a, b), Math.Max(a, b));
                if (!edges.TryGetValue(key, out List<int>? corners))
                    edges[key] = corners = [];
                corners.Add(opposite);
            }

            bool IsCellDiagonal(int a, int b, List<int> corners)
            {
                if (corners.Count != 2)
                    return false;

                Geometry.Vector2 pa = sourcePoints[a], pb = sourcePoints[b];
                Geometry.Vector2 corner1 = new(pa.X, pb.Y), corner2 = new(pb.X, pa.Y);
                Geometry.Vector2 c = sourcePoints[corners[0]], d = sourcePoints[corners[1]];
                double tolerance = Geometry.Vector2.Distance(pa, pb) * RectangleTolerance;
                return (Near(c, corner1) && Near(d, corner2)) || (Near(c, corner2) && Near(d, corner1));

                bool Near(Geometry.Vector2 p, Geometry.Vector2 q) => Geometry.Vector2.Distance(p, q) <= tolerance;
            }
        }

        /// <summary>Two triangles for a square of side <paramref name="size"/> centred on each point.</summary>
        internal static VertexPositionColor[] PointSquares(Geometry.Vector2[] points, double size, Color color)
        {
            double half = size / 2;
            VertexPositionColor[] verts = new VertexPositionColor[points.Length * 6];
            for (int i = 0; i < points.Length; i++)
            {
                VertexPositionColor Corner(int x, int y) =>
                    new(new Vector3((float)(points[i].X + (x * half)), (float)(points[i].Y + (y * half)), 0), color);

                verts[i * 6] = verts[(i * 6) + 3] = Corner(-1, -1);
                verts[(i * 6) + 1] = Corner(-1, 1);
                verts[(i * 6) + 2] = verts[(i * 6) + 4] = Corner(1, 1);
                verts[(i * 6) + 5] = Corner(1, -1);
            }

            return verts;
        }

        /// <summary>Draws the chosen meshes: see-through lines, then opaque points over them.</summary>
        public void DrawMesh(GraphicsDevice graphicsDevice, BasicEffect basicEffect, Scene scene, bool showSource, bool showTarget)
        {
            Mesh[] meshes = [.. Shown(showSource, showTarget)];
            if (meshes.Length == 0 || source.Points.Length == 0)
                return;

            basicEffect.Texture = null;
            basicEffect.TextureEnabled = false;
            basicEffect.VertexColorEnabled = true;
            basicEffect.LightingEnabled = false;

            DepthStencilState originalDepthState = graphicsDevice.DepthStencilState;
            BlendState originalBlendState = graphicsDevice.BlendState;
            RasterizerState originalRasterizerState = graphicsDevice.RasterizerState;

            try
            {
                graphicsDevice.DepthStencilState = DepthStencilState.None;
                graphicsDevice.BlendState = BlendState.AlphaBlend; // premultiplied, so the colour is scaled by the opacity below
                graphicsDevice.RasterizerState = RasterizerState.CullNone;

                double pointSize = PointSizeInPixels * scene.ScreenPixelSizeInVolume;

                foreach (EffectPass pass in basicEffect.CurrentTechnique.Passes)
                {
                    pass.Apply();

                    if (lines.Length > 0)
                    {
                        foreach (Mesh mesh in meshes)
                            graphicsDevice.DrawUserIndexedPrimitives(PrimitiveType.LineList, mesh.LineVerts, 0, mesh.LineVerts.Length, lines, 0, lines.Length / 2);
                    }

                    foreach (Mesh mesh in meshes)
                    {
                        VertexPositionColor[] squares = PointSquares(mesh.Points, pointSize, mesh.Color);
                        graphicsDevice.DrawUserPrimitives(PrimitiveType.TriangleList, squares, 0, squares.Length / 3);
                    }
                }
            }
            finally
            {
                graphicsDevice.DepthStencilState = originalDepthState;
                graphicsDevice.BlendState = originalBlendState;
                graphicsDevice.RasterizerState = originalRasterizerState;
            }
        }

        /// <summary>The label of point <paramref name="i"/>'s control point (green mesh): "C12".</summary>
        public static string ControlLabel(int i) => "C" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>The label of point <paramref name="i"/>'s mapped point (yellow mesh): "M12".</summary>
        public static string MappedLabel(int i) => "M" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Draws the point numbers of the chosen meshes.</summary>
        public void DrawLabels(Viking.UI.Controls.SectionViewerControl _Parent, Scene scene, bool showSource, bool showTarget)
        {
            foreach (Mesh mesh in Shown(showSource, showTarget))
                LabelView.Draw(_Parent.spriteBatch, VikingXNAGraphics.Global.DefaultFont, scene, mesh.Labels);
        }
    }
}
