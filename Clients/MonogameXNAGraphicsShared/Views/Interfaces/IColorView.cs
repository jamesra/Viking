using Microsoft.Xna.Framework;
using System;
using System.Threading.Tasks;

namespace VikingXNAGraphics
{
    /// <summary>
    /// An interface for views that have a color which can be adjusted
    /// </summary>
    public interface IColorView
    {
        Color Color { get; set; }
        float Alpha { get; set; }
    }
}
