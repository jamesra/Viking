using Microsoft.Xna.Framework.Graphics;
using RoundCurve;
using RoundLineCode;
using VikingXNA;
using VikingXNAGraphics;

namespace MonogameTestbed
{
    /// <summary>
    /// The device and shared drawing resources a view draws with.  MonoTestbed implements it, and so does Hamr's
    /// scene host, so the views in this Shared folder (linked into Hamr) draw in either app.
    /// </summary>
    public interface IMeshDrawHost
    {
        GraphicsDevice GraphicsDevice { get; }

        /// <summary>The 2D scene (camera and viewport) for overlay views.</summary>
        Scene Scene { get; }

        BasicEffect basicEffect { get; }

        RoundLineManager lineManager { get; }

        CurveManager curveManager { get; }

        SpriteBatch spriteBatch { get; }

        SpriteFont fontArial { get; }

        /// <summary>A 1x1 white texture for solid HUD rectangles.</summary>
        Texture2D WhitePixel { get; }

        /// <summary>Pixels a menu strip drawn over the viewport occupies at the top; 0 when there is none.</summary>
        int MenuBarHeight { get; }

        /// <summary>True while the app has keyboard focus; input is ignored otherwise.</summary>
        bool IsActive { get; }
    }
}
