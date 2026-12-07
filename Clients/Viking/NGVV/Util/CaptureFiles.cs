using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Viking.Common
{
    /// <summary>
    /// File names and the description file of a captured figure (Capture Screen, Export Frames). The image takes exactly the
    /// name the user typed (<c>.png</c>, or <c>.tif</c>/<c>.tiff</c>); a capture split into a grid names its tiles <c>name_r1c1.png</c> (row 1 is the top row). Where
    /// the image came from is written to <c>name.txt</c> beside it, not into the file name (q000960, 2026-12-07).
    /// </summary>
    public static class CaptureFiles
    {
        /// <summary>
        /// Largest width or height saved as one image without asking. A larger capture offers "Save as a single image",
        /// unchecked by default, and otherwise is saved as a grid of tiles (review q000961, James, 2026-12-07).
        /// </summary>
        public const int SingleImageMaxPixels = 16384;

        /// <summary>True when <paramref name="filename"/> ends in <c>.tif</c> or <c>.tiff</c>; every other name is saved as PNG.</summary>
        public static bool IsTiff(string filename)
        {
            string extension = Path.GetExtension(filename);
            return extension.Equals(".tif", StringComparison.OrdinalIgnoreCase) || extension.Equals(".tiff", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The extension images are saved with: the typed <c>.tif</c> or <c>.tiff</c>, otherwise <c>.png</c>.</summary>
        public static string ImageExtension(string filename) => IsTiff(filename) ? Path.GetExtension(filename) : ".png";

        /// <summary>True when a capture of this many output pixels may be saved either way, so the dialog shows "Save as a single image".</summary>
        public static bool OffersSingleImageChoice(int width, int height) => width > SingleImageMaxPixels || height > SingleImageMaxPixels;

        /// <summary>
        /// True when <paramref name="plan"/> is saved as one image: it is one tile, it fits <see cref="SingleImageMaxPixels"/>,
        /// or the user checked "Save as a single image" (<paramref name="singleImageRequested"/>).
        /// </summary>
        public static bool WritesSingleImage(FrameExportPlan plan, bool singleImageRequested) =>
            (plan.NumTilesX == 1 && plan.NumTilesY == 1) || singleImageRequested ||
            !OffersSingleImageChoice(plan.FinalImageWidth, plan.FinalImageHeight);

        /// <summary>The one image of a capture: the typed name, with <see cref="ImageExtension"/>.</summary>
        public static string SingleImageFileName(string filename) =>
            Path.Combine(Path.GetDirectoryName(filename) ?? "", Path.GetFileNameWithoutExtension(filename) + ImageExtension(filename));

        /// <summary>
        /// The file for tile (<paramref name="col"/>, <paramref name="row"/>) of <paramref name="plan"/> when it is saved as a
        /// grid; row 0 is the lowest Y, the bottom of the image, so it is the last row in the name. A one-tile plan is the
        /// typed name.
        /// </summary>
        public static string TileFileName(string filename, FrameExportPlan plan, int col, int row)
        {
            if (plan.NumTilesX == 1 && plan.NumTilesY == 1)
                return SingleImageFileName(filename);

            string folder = Path.GetDirectoryName(filename) ?? "";
            string name = Path.GetFileNameWithoutExtension(filename);
            int rowFromTop = plan.NumTilesY - row;
            return Path.Combine(folder, $"{name}_r{rowFromTop}c{col + 1}{ImageExtension(filename)}");
        }

        /// <summary>The description file written beside the image: <c>name.txt</c>.</summary>
        public static string DescriptionFileName(string filename) =>
            Path.Combine(Path.GetDirectoryName(filename) ?? "", Path.GetFileNameWithoutExtension(filename) + ".txt");

        /// <summary>
        /// The description of a capture: section, centre and size in volume pixels, image size, downsample and pixel size.
        /// Numbers use the invariant culture so scripts can read them anywhere. <paramref name="volumePixelSize"/> is the
        /// length of one volume pixel (e.g. 2.18 nm) and its unit, or null when the volume's scale is unknown.
        /// <paramref name="singleImage"/> is <see cref="WritesSingleImage"/>.
        /// </summary>
        public static string Description(string filename, FrameExportPlan plan, double centerX, double centerY, double width,
            double height, int z, double downsample, (double Length, string Unit)? volumePixelSize, bool singleImage)
        {
            static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

            string extension = ImageExtension(filename);
            StringBuilder text = new();
            text.AppendLine("Image:\t" + Path.GetFileNameWithoutExtension(filename) +
                            (singleImage ? extension : $"_r<row>c<column>{extension} ({plan.NumTilesY} rows x {plan.NumTilesX} columns, row 1 at the top)"));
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
