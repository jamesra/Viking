using Geometry;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using VikingXNA;
using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace VikingXNAGraphics
{
    public class TextureCircleView(Texture2D texture, Circle circle, Color color, BuiltinTexture icon = BuiltinTexture.None) : CircleView(circle, color)
    {
        public Texture2D Texture = texture;

        /// <summary>Texture layer index for instanced circle drawing (BuiltinTexture ordinal).</summary>
        public BuiltinTexture Icon { get; } = icon;

        public static TextureCircleView CreateUpArrow(Circle circle, Color color) => new(GlobalPrimitives.UpArrowTexture, circle, color, BuiltinTexture.UpArrow);

        public static TextureCircleView CreateDownArrow(Circle circle, Color color) => new(GlobalPrimitives.DownArrowTexture, circle, color, BuiltinTexture.DownArrow);

        /// <summary>
        /// The border drawn round every arrow marker: the outline color the label outline preference gives labels (white when it is off),
        /// so arrows stand out from the image as labels do. Read each time arrows are drawn, so it follows the preference.
        /// </summary>
        public static Color ArrowBorderColor()
        {
            LabelOutlineStyle style = LabelView.OutlineStyleAccessor();
            return LabelView.OutlineColors(Color.Black, style == LabelOutlineStyle.Off ? LabelOutlineStyle.BlackTextWhiteOutline : style).Outline;
        }

        /// <summary>
        /// The <see cref="MarkerOutlineMap"/> drawn in place of an arrow texture, so every arrow (overlapped link markers, adjacent
        /// locations, adjacent polyline points) gets the contrasting border; null for any other texture or before the host built them.
        /// </summary>
        internal static Texture2D OutlinedArrow(Texture2D texture)
        {
            if (texture is null)
                return null;
            if (texture == GlobalPrimitives.UpArrowTexture)
                return GlobalPrimitives.UpArrowOutlinedTexture;
            if (texture == GlobalPrimitives.DownArrowTexture)
                return GlobalPrimitives.DownArrowOutlinedTexture;
            return null;
        }

        public static TextureCircleView CreatePlusCircle(Circle circle, Color color) => new(GlobalPrimitives.PlusTexture, circle, color, BuiltinTexture.Plus);

        public static TextureCircleView CreateMinusCircle(Circle circle, Color color) => new(GlobalPrimitives.MinusTexture, circle, color, BuiltinTexture.Minus);

        public static TextureCircleView CreateCircle(Circle circle, Color color) => new(GlobalPrimitives.CircleTexture, circle, color, BuiltinTexture.Circle);

        public static TextureCircleView CreateChainCircle(Circle circle, Color color) => new(GlobalPrimitives.ChainTexture, circle, color, BuiltinTexture.Chain);

        public static TextureCircleView CreateConnectCircle(Circle circle, Color color) => new(GlobalPrimitives.ConnectTexture, circle, color, BuiltinTexture.Connect);

        public static TextureCircleView CreateXCircle(Circle circle, Color color) => new(GlobalPrimitives.CircleXTexture, circle, color, BuiltinTexture.X);

        public new static void SetupGraphicsDevice(GraphicsDevice device, OverlayShaderEffect overlayEffect)
        {
            //Note one still needs to set the texture for the effect before rendering after calling this method
            //DeviceStateManager.SaveDeviceState(device);
            //DeviceStateManager.SetRenderStateForShapes(device);
            //DeviceStateManager.SetRasterizerStateForShapes(device);
        }


        public new static void RestoreGraphicsDevice(GraphicsDevice graphicsDevice, OverlayShaderEffect overlayEffect)
        {
            //DeviceStateManager.RestoreDeviceState(graphicsDevice); 
        }

        public static void Draw(GraphicsDevice device,
                          VikingXNA.IScene scene,
                          OverlayShaderEffect overlayEffect,
                          TextureCircleView[] listToDraw)
        {
            if (listToDraw.Length == 0)
                return;

            //var rstate = new RasterizerState();
            //rstate.CullMode = CullMode.None;
            //device.RasterizerState = rstate; 

            TextureCircleView.SetupGraphicsDevice(device, overlayEffect);

            device.Indices = GlobalPrimitives.GetUnitCircleIndexBuffer(device);
            device.SetVertexBuffer(GlobalPrimitives.GetUnitCircleVertexBuffer(device));

            //overlayEffect.Technique = OverlayShaderEffect.Techniques.CircleSingleColorTextureLumaOverlayEffect;
            var textureGroups = listToDraw.GroupBy(l => l.Texture);
            foreach (var textureGroup in textureGroups)
            {
                TextureCircleView[] views = [.. textureGroup];

                // An arrow is drawn from its outlined map; an older compiled shader without the technique draws it plain
                Texture2D outlined = OutlinedArrow(textureGroup.Key);
                if (outlined is not null && overlayEffect.HasTechnique(OverlayShaderEffect.Techniques.CircleSingleColorTextureLumaOutlinedOverlayEffect))
                {
                    overlayEffect.AnnotationTexture = outlined;
                    overlayEffect.Technique = OverlayShaderEffect.Techniques.CircleSingleColorTextureLumaOutlinedOverlayEffect;
                    overlayEffect.SetMarkerBorder(ArrowBorderColor(), LabelOutlineEffect.OutlineWidth, LabelOutlineEffect.OutlineBlur);
                }
                else
                {
                    overlayEffect.AnnotationTexture = textureGroup.Key;
                    overlayEffect.Technique = OverlayShaderEffect.Techniques.CircleSingleColorTextureLumaOverlayEffect;
                }

                foreach (TextureCircleView cv in textureGroup)
                {
                    overlayEffect.AnnotationColorHSL = cv.HSLColor;
                    overlayEffect.WorldViewProjMatrix = (cv.ModelMatrix * scene.World) * scene.ViewProj;
                    overlayEffect.InputLumaAlphaValue = 0f;
                    /*
                    int[] indicies;
                    VertexPositionColorTexture[] VertArray = AggregatePrimitives(views, out indicies);
                    */
                    foreach (EffectPass pass in overlayEffect.CurrentTechnique.Passes)
                    {
                        pass.Apply();

                        device.DrawIndexedPrimitives(PrimitiveType.TriangleList,
                            0,
                            0,
                            2);

                        /*device.DrawUserIndexedPrimitives<VertexPositionColorTexture>(PrimitiveType.TriangleList,
                                                                                             VertArray,
                                                                                             0,
                                                                                             VertArray.Length,
                                                                                             indicies,
                                                                                             0,
                                                                                             indicies.Length / 3);
                                                                                             */
                    }
                }
            }

            TextureCircleView.RestoreGraphicsDevice(device, overlayEffect);
        }

        public override void Draw(GraphicsDevice device, IScene scene, OverlayStyle Overlay)
        {
            CircleView.Draw(device, scene, Overlay, [this]);
        }
    }


    /// <summary>
    /// A circle drawn by the procedural <see cref="OverlayShaderEffect.Techniques.CircleRingOverlayEffect"/>:
    /// a band over the outer quarter of the radius (dark over bright tissue, light over dark) that fades to clear over the next eighth, so the image
    /// under a polygon vertex stays visible. Needs no texture. Drawn through <see cref="OverlayShaderEffect"/>
    /// by the overlay-effect overload of <see cref="CircleView.Draw(GraphicsDevice, IScene, OverlayShaderEffect, CircleView[])"/>
    /// whatever the overlay style; the BasicEffect overload falls back to a flat disc.
    /// </summary>
    public class RingCircleView(Circle circle, Color color) : CircleView(circle, color)
    {
        /// <summary>
        /// Overrides <see cref="OverlayShaderEffect.RingSolidStart"/> (radius fraction where the opaque band begins) for
        /// this ring only. Null keeps the effect's value, which polygon vertices use.
        /// </summary>
        public float? SolidStart { get; set; }

        /// <summary>Overrides <see cref="OverlayShaderEffect.RingFadeStart"/> for this ring only. Null keeps the effect's value.</summary>
        public float? FadeStart { get; set; }

        /// <summary>
        /// Draws the rings with <paramref name="overlayEffect"/>. Changes the effect's technique and the device's
        /// vertex/index buffers; call on the render thread.
        /// </summary>
        public static void Draw(GraphicsDevice device, IScene scene, OverlayShaderEffect overlayEffect, RingCircleView[] listToDraw)
        {
            if (listToDraw.Length == 0)
                return;

            device.Indices = GlobalPrimitives.GetUnitCircleIndexBuffer(device);
            device.SetVertexBuffer(GlobalPrimitives.GetUnitCircleVertexBuffer(device));
            overlayEffect.Technique = OverlayShaderEffect.Techniques.CircleRingOverlayEffect;

            // The band parameters are shared effect state, so put back what the polygon vertices expect.
            float defaultSolidStart = overlayEffect.RingSolidStart;
            float defaultFadeStart = overlayEffect.RingFadeStart;
            try
            {
                Matrix worldViewProj = scene.World * scene.ViewProj;
                foreach (RingCircleView cv in listToDraw)
                {
                    overlayEffect.RingSolidStart = cv.SolidStart ?? defaultSolidStart;
                    overlayEffect.RingFadeStart = cv.FadeStart ?? defaultFadeStart;
                    overlayEffect.AnnotationColorHSL = cv.HSLColor;
                    overlayEffect.WorldViewProjMatrix = cv.ModelMatrix * worldViewProj;

                    foreach (EffectPass pass in overlayEffect.CurrentTechnique.Passes)
                    {
                        pass.Apply();
                        device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, 2);
                    }
                }
            }
            finally
            {
                overlayEffect.RingSolidStart = defaultSolidStart;
                overlayEffect.RingFadeStart = defaultFadeStart;
            }
        }
    }


    public class CircleView : IColorView, IViewPosition2D, IRenderable
    {
        #region static

        private static readonly object BasicEffectCacheLock = new();
        private static readonly Dictionary<GraphicsDevice, BasicEffect> BasicEffectCache = [];
        private static readonly object BufferCacheLock = new();
        private static readonly Dictionary<GraphicsDevice, (VertexBuffer vb, IndexBuffer ib, int vertexCapacity, int indexCapacity)> BufferCache = [];

        internal static BasicEffect GetOrCreateBasicEffect(GraphicsDevice device)
        {
            if (device == null || device.IsDisposed)
                return null;
            lock (BasicEffectCacheLock)
            {
                if (BasicEffectCache.TryGetValue(device, out var effect) && effect != null && !effect.IsDisposed)
                    return effect;
                BasicEffectCache.Remove(device);
                var newEffect = new BasicEffect(device);
                BasicEffectCache[device] = newEffect;
                return newEffect;
            }
        }

        /// <summary>
        /// Drops cached BasicEffect and circle GPU buffers after a device reset.
        /// Called from GraphicsDeviceService.ClearDeviceDependentCaches.
        /// </summary>
        public static void ClearDeviceDependentCaches()
        {
            lock (BasicEffectCacheLock)
            {
                BasicEffectCache.Clear();
            }
            lock (BufferCacheLock)
            {
                BufferCache.Clear();
            }
        }

        private static void GetOrCreateCircleBuffers(GraphicsDevice device, int vertexCount, int indexCount,
            out VertexBuffer vb, out IndexBuffer ib)
        {
            vb = null;
            ib = null;
            if (device == null || device.IsDisposed || vertexCount <= 0 || indexCount <= 0)
                return;
            lock (BufferCacheLock)
            {
                if (BufferCache.TryGetValue(device, out var cached) && cached.vb != null && !cached.vb.IsDisposed
                    && cached.vertexCapacity >= vertexCount && cached.indexCapacity >= indexCount)
                {
                    vb = cached.vb;
                    ib = cached.ib;
                    return;
                }
                cached.vb?.Dispose();
                cached.ib?.Dispose();
                vb = new VertexBuffer(device, typeof(VertexPositionColorTexture), Math.Max(vertexCount, 256), BufferUsage.None);
                ib = new IndexBuffer(device, IndexElementSize.ThirtyTwoBits, Math.Max(indexCount, 384), BufferUsage.None);
                BufferCache[device] = (vb, ib, vb.VertexCount, ib.IndexCount);
            }
        }

        //static double BeginFadeCutoff = 0.1;
        static readonly double InvisibleCutoff = 1.5f;

        /// <summary>
        /// Optional accessor function to get the current smallest rendered size setting.
        /// If null, the smallest rendered size check is skipped.
        /// </summary>
        public static Func<double> SmallestRenderedSizeAccessor { get; set; }

        /// <summary>
        /// Return true if a circle with the given radius and center would be visible if rendered into the scene.
        /// </summary>
        /// <param name="radius">Circle radius in world coordinates</param>
        /// <param name="center">Circle center in world coordinates</param>
        /// <param name="scene">Scene to check visibility against</param>
        /// <returns>True if the circle would be visible</returns>
        public static bool IsCircleVisible(double radius, Geometry.Vector2 center, VikingXNA.Scene scene)
        {
            Circle circle = new(center, radius);

            // Check if circle intersects visible world bounds
            if (!scene.VisibleWorldBounds.Intersects(circle))
                return false;

            // Check the existing InvisibleCutoff ratio logic
            double maxDimension = Math.Max(scene.VisibleWorldBounds.Width, scene.VisibleWorldBounds.Height);
            double LocToScreenRatio = radius * 2.0 / maxDimension;
            if (LocToScreenRatio > InvisibleCutoff)
                return false;

            // Smallest rendered size is in on-screen pixels, as for polygons (LocationCanvasView.IsPolygonVisible).
            if (SmallestRenderedSizeAccessor != null)
            {
                double smallestRenderedSize = SmallestRenderedSizeAccessor();
                double screenDiameter = radius * 2.0 / scene.Camera.Downsample;
                if (screenDiameter < smallestRenderedSize)
                    return false;
            }

            return true;
        }

        #endregion

        protected Matrix ModelMatrix = Matrix.Identity;


        private Circle _Circle;
        public Circle Circle
        {
            get => _Circle;
            set
            {
                ClearCachedData();
                _Circle = value;
                UpdateModelMatrix();
            }
        }

        public Geometry.Vector2 VolumePosition => _Circle.Center;

        public double Radius => _Circle.Radius;

        public float Alpha
        {
            get => _Color.GetAlpha();
            set => Color = this._Color.SetAlpha(value);
        }


        private Microsoft.Xna.Framework.Color _Color;
        public Microsoft.Xna.Framework.Color Color
        {
            get => _Color;
            set
            {
                _Color = value;
                _HSLColor = value.ConvertToHCL();
                ClearCachedData();
            }
        }

        private Microsoft.Xna.Framework.Color _HSLColor;
        public Microsoft.Xna.Framework.Color HSLColor => _HSLColor;

        /// <summary>
        /// Called when we have changed a property that affects rendering
        /// </summary>
        public void ClearCachedData() { }

        /// <summary>
        /// Return true if the circle would be visible if rendered into the scene
        /// </summary>
        /// <param name="scene"></param>
        /// <returns></returns>
        public bool IsVisible(VikingXNA.Scene scene) => IsCircleVisible(Radius, VolumePosition, scene);

        public CircleView(Circle circle, Color color)
        {
            this.Circle = circle;
            this.Color = color;

            UpdateModelMatrix();
            //this.ModelMatrix = Matrix.CreateTranslation(circle.Center.ToXNAVector3(0)) * Matrix.CreateScale((float)circle.Radius);
        }

        private void UpdateModelMatrix()
        {
            this.ModelMatrix = Matrix.CreateScale((float)_Circle.Radius,
                                                  (float)_Circle.Radius,
                                                  1f) * Matrix.CreateTranslation(_Circle.Center.ToXNAVector3(0));
        }

        #region Render Code

        Geometry.Vector2 IViewPosition2D.Position
        {
            get => this.VolumePosition;

            set => Circle = new Circle(value, this.Radius);
        }

        public static void SetupGraphicsDevice(GraphicsDevice device, OverlayShaderEffect overlayEffect)
        {
            DeviceStateManager.SaveDeviceState(device);

            if (overlayEffect != null)
            {
                //overlayEffect.AnnotateWithCircle((float)0.05, 0.5f);
            }
        }

        public static void RestoreGraphicsDevice(GraphicsDevice graphicsDevice, OverlayShaderEffect overlayEffect) => DeviceStateManager.RestoreDeviceState(graphicsDevice);

        /// <summary>
        /// Draw all circles (solid and textured) in one or more instanced draw calls using CircleInstancedEffect.
        /// </summary>
        public static void Draw(GraphicsDevice device,
            VikingXNA.IScene scene,
            CircleInstancedEffect instancedEffect,
            CircleView[] listToDraw,
            Vector2? renderTargetSize = null,
            Texture2D backgroundTexture = null,
            float inputLumaAlpha = 0f)
        {
            if (listToDraw == null || listToDraw.Length == 0)
                return;

            Matrix viewProj = scene.World * scene.ViewProj;
            Vector2 rtSize = renderTargetSize ?? new Vector2(device.Viewport.Width, device.Viewport.Height);

            var circleData = new Vector4[CircleInstancedEffect.MaxInstancesPerBatch];
            var circleColors = new Vector4[CircleInstancedEffect.MaxInstancesPerBatch];
            int maxBatch = CircleInstancedEffect.MaxInstancesPerBatch;

            for (int chunkStart = 0; chunkStart < listToDraw.Length; chunkStart += maxBatch)
            {
                int count = Math.Min(maxBatch, listToDraw.Length - chunkStart);
                for (int i = 0; i < count; i++)
                {
                    CircleView cv = listToDraw[chunkStart + i];
                    circleData[i] = new Vector4((float)cv.Circle.Center.X, (float)cv.Circle.Center.Y, (float)cv.Circle.Radius,
                        cv is TextureCircleView tcv ? (float)(int)tcv.Icon : 0f);
                    circleColors[i] = cv.HSLColor.ToVector4();
                }
                instancedEffect.Draw(viewProj, rtSize, backgroundTexture, inputLumaAlpha, circleData, circleColors, count);
            }
        }

        public static void Draw(GraphicsDevice device,
                          VikingXNA.IScene scene,
                          OverlayShaderEffect overlayEffect,
                          CircleView[] listToDraw)
        {
            if (listToDraw.Length == 0)
                return;

            // Rings switch the effect technique, so they are drawn last.
            RingCircleView[] arrayRingCircles = [.. listToDraw.OfType<RingCircleView>()];
            listToDraw = [.. listToDraw.Where(c => c is not RingCircleView)];

            device.Indices = GlobalPrimitives.GetUnitCircleIndexBuffer(device);
            device.SetVertexBuffer(GlobalPrimitives.GetUnitCircleVertexBuffer(device));

            //Draw textured circles in the array
            TextureCircleView[] arrayTextureCircles = [.. listToDraw.Select(c => c as TextureCircleView).Where(c => c as TextureCircleView != null)];
            TextureCircleView.Draw(device, scene, overlayEffect, arrayTextureCircles);

            //Draw untextured circles in the array
            listToDraw = [.. listToDraw.Where(c => c as TextureCircleView is null)];
            if (listToDraw.Length == 0)
            {
                RingCircleView.Draw(device, scene, overlayEffect, arrayRingCircles);
                return;
            }

            CircleView[] arraySolidCircles = [.. listToDraw.Where(c => c as TextureCircleView is null)];

            Matrix worldViewProj = scene.World * scene.ViewProj;
            foreach (CircleView cv in arraySolidCircles)
            {
                overlayEffect.AnnotationColorHSL = cv.HSLColor;
                overlayEffect.WorldViewProjMatrix = cv.ModelMatrix * worldViewProj;
                overlayEffect.InputLumaAlphaValue = 0f;

                foreach (EffectPass pass in overlayEffect.CurrentTechnique.Passes)
                {
                    pass.Apply();

                    device.DrawIndexedPrimitives(PrimitiveType.TriangleList,
                            0,
                            0,
                            2);
                }
            }

            RingCircleView.Draw(device, scene, overlayEffect, arrayRingCircles);
            //CircleView.RestoreGraphicsDevice(device, overlayEffect);
        }


        static OverlayShaderEffect.Techniques GetTechnique(OverlayStyle style)
        {
            return style switch
            {
                OverlayStyle.Alpha => OverlayShaderEffect.Techniques.CircleSingleColorAlphaOverlayEffect,
                OverlayStyle.Luma => OverlayShaderEffect.Techniques.CircleSingleColorLumaOverlayEffect,
                _ => throw new NotImplementedException("GetTechnique: Unknown Overlay Style " + style.ToString()),
            };
        }


        public static void Draw(GraphicsDevice device, IScene scene, OverlayStyle Overlay, IRenderable[] items)
        {
            CircleView[] allCircles = [.. items.Select(i => i as CircleView).Where(i => i != null)];
            if (allCircles.Length == 0)
                return;

            var instancedEffect = VikingXNAGraphics.DeviceEffectsStore<CircleInstancedEffect>.TryGet(device);
            if (instancedEffect != null)
            {
                instancedEffect.SetTechnique(Overlay);
                Vector2 rtSize = new Vector2(device.Viewport.Width, device.Viewport.Height);
                Texture2D backgroundTexture = null;
                float inputLumaAlpha = 0f;
                var overlayEffect = VikingXNAGraphics.DeviceEffectsStore<OverlayShaderEffect>.TryGet(device);
                if (overlayEffect != null)
                {
                    if (Overlay == OverlayStyle.Luma)
                    {
                        inputLumaAlpha = overlayEffect.InputLumaAlphaValue;
                        if (overlayEffect.effect?.Parameters["BackgroundTexture"] != null)
                        {
                            try { backgroundTexture = overlayEffect.effect.Parameters["BackgroundTexture"].GetValueTexture2D(); } catch (Exception ex) { Trace.WriteLine($"CircleView: BackgroundTexture read failed: {ex}", "CircleView"); }
                        }
                    }
                }
                // Rings use the procedural CircleRingOverlayEffect technique of OverlayShaderEffect, which the
                // instanced shader does not implement, so they are drawn separately and last.
                RingCircleView[] ringCircles = [.. allCircles.OfType<RingCircleView>()];
                CircleView[] instancedCircles = ringCircles.Length == 0 ? allCircles : [.. allCircles.Where(c => c is not RingCircleView)];

                // Arrows with an outlined map take their contrasting border from an OverlayShaderEffect technique the
                // instanced shader does not implement, so they are drawn there instead.
                TextureCircleView[] outlinedArrows = overlayEffect != null && overlayEffect.HasTechnique(OverlayShaderEffect.Techniques.CircleSingleColorTextureLumaOutlinedOverlayEffect)
                    ? [.. instancedCircles.OfType<TextureCircleView>().Where(t => TextureCircleView.OutlinedArrow(t.Texture) is not null)]
                    : [];
                if (outlinedArrows.Length > 0)
                    instancedCircles = [.. instancedCircles.Where(c => !outlinedArrows.Contains(c))];

                if (instancedCircles.Length > 0)
                    CircleView.Draw(device, scene, instancedEffect, instancedCircles, rtSize, backgroundTexture, inputLumaAlpha);

                if (outlinedArrows.Length > 0)
                    TextureCircleView.Draw(device, scene, overlayEffect, outlinedArrows);

                if (ringCircles.Length > 0 && overlayEffect != null)
                    RingCircleView.Draw(device, scene, overlayEffect, ringCircles);
                return;
            }

            OverlayShaderEffect overlayEffectFallback = VikingXNAGraphics.DeviceEffectsStore<OverlayShaderEffect>.TryGet(device);
            if (overlayEffectFallback != null)
            {
                overlayEffectFallback.Technique = GetTechnique(Overlay);
                CircleView.Draw(device, scene, overlayEffectFallback, allCircles);
            }
        }

        public virtual void DrawBatch(GraphicsDevice device, IScene scene, OverlayStyle Overlay, IRenderable[] items) => CircleView.Draw(device, scene, Overlay, items);

        public virtual void Draw(GraphicsDevice device, IScene scene, OverlayStyle Overlay) => CircleView.Draw(device, scene, Overlay, [this]);

        #endregion
    }
}
