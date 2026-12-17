using System.Collections.Generic;
using System.Linq;
using VikingXNA;
using VikingXNAGraphics;

namespace MonogameTestbed
{
    /// <summary>One region pass of a slice: its polygon outlines and labels, drawn as 2D overlay lines.</summary>
    class RegionView
    {
        public List<LineSetView> PolygonViews;
        public List<LabelView> LabelViews;

        public bool HasGeometry =>
            PolygonViews is { Count: > 0 } && PolygonViews.Exists(v => v.LineViews is { Count: > 0 });

        public void Draw(IMeshDrawHost window, Scene scene)
        {
            LineView.Draw(window.GraphicsDevice, scene, window.lineManager, [.. PolygonViews.SelectMany(rpv => rpv.LineViews)]);
            DeviceStateManager.SetDepthStencilValue(window.GraphicsDevice, window.GraphicsDevice.DepthStencilState.ReferenceStencil + 1);
            LabelView.Draw(window.spriteBatch, window.fontArial, scene, LabelViews);
            DeviceStateManager.SetDepthStencilValue(window.GraphicsDevice, window.GraphicsDevice.DepthStencilState.ReferenceStencil + 1);
        }
    }
}
