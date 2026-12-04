using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using VikingXNA;

namespace VikingXNAGraphics
{
    /// <summary>
    /// Renders any set of draws (strokes, meshes, quads) into an image and returns it as a texture, reusing one render
    /// target across calls. Draw a group at full strength here and composite the image once at the group's opacity, and
    /// where the group's own parts overlap (an eye's lid crossing its pupil) a pixel blends once instead of darkening
    /// (group opacity, as Skia's saveLayerAlpha or SVG group opacity; user, 2026-12-04).
    /// </summary>
    /// <remarks>
    /// The target has its own depth and stencil buffers, cleared on every call, so the draws see a fresh stencil and the
    /// viewer's layering values are untouched. Binding it mid-frame relies on the viewer's back buffer keeping its
    /// contents (<c>GraphicsDeviceService</c>: <see cref="RenderTargetUsage.PreserveContents"/>); with
    /// <see cref="RenderTargetUsage.DiscardContents"/> MonoGame clears the back buffer when it is bound again.
    /// One instance holds one image: the texture <see cref="Render"/> returns is overwritten by its next call. A cache of
    /// several images would hold several instances.
    /// </remarks>
    public sealed class OffscreenImageRenderer : IDisposable
    {
        private RenderTarget2D target;

        /// <summary>
        /// Clears the target to transparent, runs <paramref name="draw"/> on it (<paramref name="width"/> by
        /// <paramref name="height"/> pixels, viewport covering it all) and returns it. The bound targets, viewport and
        /// blend, depth-stencil and rasterizer states are restored afterwards, also when <paramref name="draw"/> throws.
        /// </summary>
        public Texture2D Render(GraphicsDevice device, int width, int height, Action<GraphicsDevice> draw)
        {
            if (device is null)
                throw new ArgumentNullException(nameof(device));
            if (draw is null)
                throw new ArgumentNullException(nameof(draw));

            width = Math.Max(1, width);
            height = Math.Max(1, height);
            if (target is null || target.IsDisposed || target.Width != width || target.Height != height || !ReferenceEquals(target.GraphicsDevice, device))
            {
                target?.Dispose();
                target = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, DepthFormat.Depth24Stencil8, 0, RenderTargetUsage.DiscardContents);
            }

            RenderTargetBinding[] bound = device.GetRenderTargets();
            Viewport viewport = device.Viewport;
            BlendState blend = device.BlendState;
            DepthStencilState depthStencil = device.DepthStencilState;
            RasterizerState raster = device.RasterizerState;
            try
            {
                device.SetRenderTarget(target);
                device.Clear(ClearOptions.Target | ClearOptions.DepthBuffer | ClearOptions.Stencil, Color.Transparent, 1f, 0);
                draw(device);
            }
            finally
            {
                device.SetRenderTargets(bound);
                device.Viewport = viewport;
                device.BlendState = blend;
                device.DepthStencilState = depthStencil;
                device.RasterizerState = raster;
            }

            return target;
        }

        /// <summary>
        /// Renders <paramref name="strokes"/> through <paramref name="scene"/> into a viewport-sized image, so a pixel of
        /// the image is the pixel of the screen it would have been drawn on.
        /// </summary>
        public Texture2D RenderStrokes(GraphicsDevice device, IScene scene, OverlayStyle style, PolyLineView[] strokes) =>
            Render(device, scene.Viewport.Width, scene.Viewport.Height, d => PolyLineView.Draw(d, scene, style, strokes));

        /// <summary>
        /// Draws <paramref name="vertices"/> (a triangle list) textured with <paramref name="texture"/> over what is drawn:
        /// premultiplied alpha, each vertex's colour a tint (white times an opacity fades it), trilinear filtered, without
        /// depth or stencil. The effect's settings are restored afterwards.
        /// </summary>
        public static void DrawTexturedQuads(GraphicsDevice device, IScene scene, BasicEffect effect, Texture2D texture, IReadOnlyList<VertexPositionColorTexture> vertices)
        {
            if (effect is null || texture is null || vertices is null || vertices.Count < 3)
                return;

            BlendState blend = device.BlendState;
            DepthStencilState depth = device.DepthStencilState;
            RasterizerState raster = device.RasterizerState;
            SamplerState sampler = device.SamplerStates[0];
            bool textureEnabled = effect.TextureEnabled;
            bool vertexColorEnabled = effect.VertexColorEnabled;
            bool lightingEnabled = effect.LightingEnabled;
            Texture2D previousTexture = effect.Texture;
            try
            {
                device.BlendState = BlendState.AlphaBlend;
                device.DepthStencilState = DepthStencilState.None;
                device.RasterizerState = RasterizerState.CullNone;

                effect.SetScene(scene);
                effect.LightingEnabled = false;
                effect.TextureEnabled = true;
                effect.VertexColorEnabled = true;
                effect.Alpha = 1f;
                effect.DiffuseColor = Vector3.One;
                effect.Texture = texture;

                VertexPositionColorTexture[] array = vertices as VertexPositionColorTexture[] ?? [.. vertices];
                foreach (EffectPass pass in effect.CurrentTechnique.Passes)
                {
                    pass.Apply();
                    device.SamplerStates[0] = SamplerState.LinearClamp;
                    device.DrawUserPrimitives(PrimitiveType.TriangleList, array, 0, array.Length / 3);
                }
            }
            finally
            {
                effect.Texture = previousTexture;
                effect.TextureEnabled = textureEnabled;
                effect.VertexColorEnabled = vertexColorEnabled;
                effect.LightingEnabled = lightingEnabled;
                device.BlendState = blend;
                device.DepthStencilState = depth;
                device.RasterizerState = raster;
                device.SamplerStates[0] = sampler;
            }
        }

        public void Dispose()
        {
            target?.Dispose();
            target = null;
        }
    }
}
