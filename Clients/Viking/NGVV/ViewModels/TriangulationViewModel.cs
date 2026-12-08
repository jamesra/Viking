using Geometry;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;
using VikingXNA;
using VikingXNAGraphics;
using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace Viking.ViewModels
{
    class TriangulationViewModel : IDisposable
    {
        VertexBuffer? vbMappedMesh = null;
        VertexBuffer? vbControlMesh = null;
        IndexBuffer? ibMesh = null;

        public Color MappedColor = new(255, 242, 0);
        public Color ControlColor = new(0, 255, 0);

        private readonly MappingVector2[] MapPoints;
        private readonly int[] TriangleIndicies;

        public TriangulationViewModel(IControlPointTriangulation Mapping)
        {
            this.MapPoints = Mapping.MapPoints;
            this.TriangleIndicies = Mapping.TriangleIndicies;
        }

        public TriangulationViewModel(MappingVector2[] mapPoints, int[] triangleIndicies)
        {
            this.MapPoints = mapPoints;
            this.TriangleIndicies = triangleIndicies;
        }

        private void CreateMesh(GraphicsDevice graphicsDevice)
        {
            VertexPositionColor[] MappedMeshVerticies = new VertexPositionColor[this.MapPoints.Length];
            VertexPositionColor[] ControlMeshVerticies = new VertexPositionColor[this.MapPoints.Length];

            for (int iVert = 0; iVert < MappedMeshVerticies.Length; iVert++)
            {
                Geometry.Vector2 MappedVect = this.MapPoints[iVert].MappedPoint;
                Geometry.Vector2 ControlVect = this.MapPoints[iVert].ControlPoint;

                MappedMeshVerticies[iVert] = new VertexPositionColor(new Vector3((float)MappedVect.X, (float)MappedVect.Y, (float)0),
                                                               MappedColor);
                ControlMeshVerticies[iVert] = new VertexPositionColor(new Vector3((float)ControlVect.X, (float)ControlVect.Y, (float)0),
                                                              ControlColor);
            }

            List<int> TrianglesAsLines = [];

            for (int i = 0; i < TriangleIndicies.Length; i += 3)
            {
                TrianglesAsLines.Add(TriangleIndicies[i]);
                TrianglesAsLines.Add(TriangleIndicies[i + 1]);
                TrianglesAsLines.Add(TriangleIndicies[i + 1]);
                TrianglesAsLines.Add(TriangleIndicies[i + 2]);
                TrianglesAsLines.Add(TriangleIndicies[i + 2]);
                TrianglesAsLines.Add(TriangleIndicies[i]);
            }


            vbMappedMesh = new VertexBuffer(graphicsDevice, typeof(VertexPositionColor), MappedMeshVerticies.Length, BufferUsage.None);
            vbMappedMesh.SetData<VertexPositionColor>(MappedMeshVerticies);
            vbControlMesh = new VertexBuffer(graphicsDevice, typeof(VertexPositionColor), ControlMeshVerticies.Length, BufferUsage.None);
            vbControlMesh.SetData<VertexPositionColor>(ControlMeshVerticies);
            ibMesh = new IndexBuffer(graphicsDevice, IndexElementSize.ThirtyTwoBits, TrianglesAsLines.Count, BufferUsage.None);
            ibMesh.SetData<int>([.. TrianglesAsLines]);
        }

        public void DrawMesh(GraphicsDevice graphicsDevice, BasicEffect basicEffect)
        {
            if (vbMappedMesh is null || vbMappedMesh.IsDisposed || vbControlMesh is null || vbControlMesh.IsDisposed || ibMesh is null || ibMesh.IsDisposed)
            {
                vbMappedMesh?.Dispose();
                vbMappedMesh = null;
                vbControlMesh?.Dispose();
                vbControlMesh = null;
                ibMesh?.Dispose();
                ibMesh = null;
                CreateMesh(graphicsDevice);
            }

            if (vbMappedMesh == null || vbMappedMesh.VertexCount == 0)
                return;

            basicEffect.Texture = null;
            basicEffect.TextureEnabled = false;
            basicEffect.VertexColorEnabled = true;
            basicEffect.LightingEnabled = false;

            DepthStencilState originalDepthState = graphicsDevice.DepthStencilState;
            DepthStencilState newDepthState = new()
            {
                DepthBufferEnable = false,
                StencilEnable = false
            };

            try
            {
                graphicsDevice.DepthStencilState = newDepthState;

                graphicsDevice.SetVertexBuffer(vbMappedMesh);
                graphicsDevice.Indices = ibMesh;

                foreach (EffectPass pass in basicEffect.CurrentTechnique.Passes)
                {
                    pass.Apply();
                    graphicsDevice.DrawIndexedPrimitives(PrimitiveType.LineList, 0, 0, ibMesh.IndexCount / 2);
                }

                graphicsDevice.SetVertexBuffer(vbControlMesh);

                foreach (EffectPass pass in basicEffect.CurrentTechnique.Passes)
                {
                    pass.Apply();
                    graphicsDevice.DrawIndexedPrimitives(PrimitiveType.LineList, 0, 0, ibMesh.IndexCount / 2);
                }
            }
            finally
            {
                if (originalDepthState != null && !originalDepthState.IsDisposed)
                    graphicsDevice.DepthStencilState = originalDepthState;
                newDepthState?.Dispose();
            }
        }

        LabelView[]? _Labels = null;

        LabelView[] Labels
        {
            get
            {
                _Labels ??= CreateLabels(this.MapPoints);

                return _Labels;
            }
        }

        public static LabelView[] CreateLabels(MappingVector2[] map_points)
        {
            // Each point's number twice: above its control point and below its mapped point. (A "Control Points"/"Mapped
            // Points" legend used to be written into slots n and n+1, over point n/2's labels, at world (15,15) where nobody
            // saw it; Docs RC, 2026-12-06.) "C" and "M" name the set, so the two read apart without their position or the
            // green/yellow mesh colour (Docs RC accessibility, 2026-12-08).
            LabelView[] labels = new LabelView[map_points.Length * 2];

            for (int i = 0; i < map_points.Length; i++)
            {
                LabelView control_label = new(ControlLabel(i), map_points[i].ControlPoint, anchor: Anchor.TopCenter, scaleFontWithScene: true);
                LabelView mapped_label = new(MappedLabel(i), map_points[i].MappedPoint, anchor: Anchor.BottomCenter, scaleFontWithScene: true);

                labels[i * 2] = control_label;
                labels[(i * 2) + 1] = mapped_label;
            }

            return labels;
        }

        /// <summary>The label of point <paramref name="i"/>'s control point (green mesh): "C12".</summary>
        public static string ControlLabel(int i) => "C" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>The label of point <paramref name="i"/>'s mapped point (yellow mesh): "M12".</summary>
        public static string MappedLabel(int i) => "M" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);

        public void DrawLabels(Viking.UI.Controls.SectionViewerControl _Parent, Scene scene) => LabelView.Draw(_Parent.spriteBatch, VikingXNAGraphics.Global.DefaultFont, scene, this.Labels);



        #region IDisposable Members

        public void Dispose()
        {
            lock (this)
            {
                vbMappedMesh?.Dispose();
                vbMappedMesh = null;
                vbControlMesh?.Dispose();
                vbControlMesh = null;
                ibMesh?.Dispose();
                ibMesh = null;

            }
        }

        #endregion
    }
}
