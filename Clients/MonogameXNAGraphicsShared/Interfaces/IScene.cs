using Geometry;
using Microsoft.Xna.Framework;
using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace VikingXNA
{
    public interface IScene
    {
        Matrix Projection { get; }
        Matrix World { get; }
        Matrix View { get; }

        Matrix ViewProj { get; }

        Matrix WorldViewProj { get; }

        Microsoft.Xna.Framework.Graphics.Viewport Viewport { get; }
    }
}
