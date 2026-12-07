using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Viking.Common
{
    /// <summary>
    /// File names and the description file of a captured figure (Capture Screen, Export Frames). The image takes exactly the
    /// name the user typed; a capture split into a grid names its tiles <c>name_r1c1.png</c> (row 1 is the top row). Where
    /// the image came from is written to <c>name.txt</c> beside it, not into the file name (q000960, 2026-12-07).
    /// </summary>
    public static class CaptureFiles
    {
        /// <summary>
        /// The PNG for tile (<paramref name="col"/>, <paramref name="row"/>) of <paramref name="plan"/>; row 0 is the lowest
        /// Y, the bottom of the image, so it is the last row in the name.
        /// </summary>
        public static string TileFileName(string filename, FrameExportPlan plan, int col, int row)
        {
            string folder = Path.GetDirectoryName(filename) ?? "";
            string name = Path.GetFileNameWithoutExtension(filename);
            if (plan.NumTilesX == 1 && plan.NumTilesY == 1)
                return Path.Combine(folder, name + ".png");

            int rowFromTop = plan.NumTilesY - row;
            return Path.Combine(folder, $"{name}_r{rowFromTop}c{col + 1}.png");
        }

        /// <summary>The description file written beside the image: <c>name.txt</c>.</summary>
        public static string DescriptionFileName(string filename) =>
            Path.Combine(Path.GetDirectoryName(filename) ?? "", Path.GetFileNameWithoutExtension(filename) + ".txt");

        /// <summary>
        /// The description of a capture: section, centre and size in volume pixels, image size, downsample and pixel size.
        /// Numbers use the invariant culture so scripts can read them anywhere. <paramref name="volumePixelSize"/> is the
        /// length of one volume pixel (e.g. 2.18 nm) and its unit, or null when the volume's scale is unknown.
        /// </summary>
        public static string Description(string filename, FrameExportPlan plan, double centerX, double centerY, double width,
            double height, int z, double downsample, (double Length, string Unit)? volumePixelSize)
        {
            static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

            StringBuilder text = new();
            text.AppendLine("Image:\t" + Path.GetFileNameWithoutExtension(filename) +
                            (plan.NumTilesX == 1 && plan.NumTilesY == 1 ? ".png" : $"_r<row>c<column>.png ({plan.NumTilesY} rows x {plan.NumTilesX} columns, row 1 at the top)"));
            text.AppendLine("Section (Z):\t" + z.ToString(CultureInfo.InvariantCulture));
            text.AppendLine("Center X, Y (volume pixels):\t" + N(centerX) + ", " + N(centerY));
            text.AppendLine("Width, Height (volume pixels):\t" + N(width) + ", " + N(height));
            text.AppendLine("Image size (pixels):\t" + plan.FinalImageWidth.ToString(CultureInfo.InvariantCulture) + " x " +
                            plan.FinalImageHeight.ToString(CultureInfo.InvariantCulture));
            text.AppendLine("Downsample:\t" + N(downsample));
            if (volumePixelSize is { } size)
                text.AppendLine($"Image pixel size:\t{N(size.Length * downsample)} {size.Unit} (volume pixel {N(size.Length)} {size.Unit})");
            else
                text.AppendLine("Image pixel size:\tunknown (the volume has no scale)");
            return text.ToString();
        }
    }
}
