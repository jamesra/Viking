
/* Unmerged change from project 'Monographics'
Before:
using System;
After:
using Geometry;
using Microsoft.Xna.Framework;
using System;
*/
using
/* Unmerged change from project 'Monographics'
Before:
using System.Threading.Tasks;
using Geometry;
using Microsoft.Xna.Framework;
After:
using System.Threading.Tasks;
*/
Geometry;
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
