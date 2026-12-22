using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;
using Utils;

namespace Geometry.Transforms
{

    public readonly struct TransformParameters
    {
        public readonly string TransformName;
        public readonly double[] FixedParameters;
        public readonly double[] VariableParameters;

        private TransformParameters(string name, double[] fixedParams, double[] variableParams)
        {
            TransformName = name;
            FixedParameters = fixedParams;
            VariableParameters = variableParams;
        }

        /// <summary>
        /// Read parameters from an enumerator of strings and return an array of numbers.  First value is number of values.  Remaining strings are values themselves.
        /// </summary>
        /// <param name="parts">Space delimited string, first value is number of parameters.</param>
        /// <param name="iStart"></param>
        /// <returns></returns>
        private static double[] ReadParameterValues(string[] parts, long iStart)
        {
            if (parts.Length < iStart)
            {
                throw new ArgumentException("Insufficient parameter values in transform string");
            }

            long number_of_params = Convert.ToInt64(parts[iStart]);
            iStart += 1; //Start reading at parameter values

            if (parts.Length < iStart + number_of_params)
            {
                throw new ArgumentException("Insufficient parameter values in transform string");
            }

            double[] parameter_values = new double[number_of_params];

            /*
            Parallel.For(iStart, iStart + number_of_params, i =>
            {
                double val = Convert.ToDouble(parts[i], System.Globalization.CultureInfo.InvariantCulture);
                parameter_values[i - iStart] = val;

                Debug.Assert(!(double.IsInfinity(val) || double.IsNaN(val)));
                if (double.IsInfinity(val) || double.IsNaN(val))
                    throw new ArgumentException("Infinite or NaN found in transform parameters file");
            });
            */

            for (long i = iStart; i < iStart + number_of_params; i++)
            {
                double val = Convert.ToDouble(parts[i], System.Globalization.CultureInfo.InvariantCulture);
                parameter_values[i - iStart] = val;

                Debug.Assert(!(double.IsInfinity(val) || double.IsNaN(val)));
                if (double.IsInfinity(val) || double.IsNaN(val))
                    throw new ArgumentException("Infinite or NaN found in transform parameters file");
            }

            return parameter_values;
        }

        public static TransformParameters Parse(string transform)
        {
            string[] transform_parts = transform.Split([' '], StringSplitOptions.RemoveEmptyEntries);

            var transform_name = transform_parts[0];
            double[] variableParameters = [];
            double[] fixedParameters = [];

            long iWord = 1;

            while (iWord < transform_parts.Length)
            {
                if (transform_parts[iWord].ToLower() == "vp")
                {
                    ++iWord;
                    variableParameters = ReadParameterValues(transform_parts, iWord);
                    iWord += variableParameters.Length + 1;
                }
                else if (transform_parts[iWord].ToLower() == "fp")
                {
                    ++iWord;
                    fixedParameters = ReadParameterValues(transform_parts, iWord);
                    iWord += fixedParameters.Length + 1;
                }
                else
                {
                    iWord++;
                }
            }

            return new TransformParameters(transform_name, fixedParameters, variableParameters);
        }
    }

    public static class TransformFactory
    {
        public static TransformBase TransformFromPoints(MappingVector2[] Points) => null;

        #region Stos Parsing code

        public static async Task<ITransform> ParseStos(string stosfile)
        {
            string filename = System.IO.Path.GetFileNameWithoutExtension(stosfile);

            int pixelSpacing = 1;

            //this.LastModified = System.IO.File.GetCreationTime(stosfile); 

            //Find out if the name ends in a number indicating the pixel spacing
            //Expecting format: ####-####_grid_##.stos
            string[] fileparts = filename.Split(['-', '_']);
            int MappedSection = System.Convert.ToInt32(fileparts[0]);
            int ControlSection = System.Convert.ToInt32(fileparts[1]);

            StosTransformInfo Info = new(ControlSection, MappedSection, System.IO.File.GetLastWriteTimeUtc(stosfile));

            //File format may not contain downsample number, if it does record the value

            if (fileparts.Length >= 4)
            {
                try
                {
                    pixelSpacing = System.Convert.ToInt32(fileparts[3]);
                }
                catch (FormatException)
                {
                    //If the file is not formatted correctly, just ignore the value;
                }
            }

            using Stream transformStream = File.OpenRead(stosfile);
            ITransform transform = await ParseStos(transformStream, Info, pixelSpacing).ConfigureAwait(false);
            return transform;

        }

        /// <summary>
        /// True for HTTP statuses that usually clear on a later attempt (timeout, throttling, a busy or restarting
        /// server or gateway), so a .stos that answers one of them is retried instead of being skipped.
        /// </summary>
        public static bool IsTransientStosStatus(System.Net.HttpStatusCode status)
        {
            return status == System.Net.HttpStatusCode.RequestTimeout
                || status == (System.Net.HttpStatusCode)429
                || status == System.Net.HttpStatusCode.InternalServerError
                || status == System.Net.HttpStatusCode.BadGateway
                || status == System.Net.HttpStatusCode.ServiceUnavailable
                || status == System.Net.HttpStatusCode.GatewayTimeout;
        }

        // One client for every .stos, so its connections are reused. A volume has thousands of small .stos files, and a
        // client per file leaves each connection's port in TIME_WAIT until the machine runs out and refuses connections.
        private static readonly HttpClient StosHttpClient = new();

        public static async Task<ITransform> ParseStos(Uri stosURI, XElement elem, System.Net.NetworkCredential UserCredentials)
        {
            if (elem is null)
                throw new ArgumentNullException(nameof(elem));

            if (stosURI is null)
                throw new ArgumentNullException(nameof(stosURI));

            int pixelSpacing = System.Convert.ToInt32(elem.GetAttributeCaseInsensitive("pixelSpacing").Value);

            int MappedSection = System.Convert.ToInt32(elem.GetAttributeCaseInsensitive("mappedSection").Value);
            int ControlSection = System.Convert.ToInt32(elem.GetAttributeCaseInsensitive("controlSection").Value);

            int nRetries = 5;

            System.Net.HttpStatusCode? lastStatus = null;
            while (nRetries >= 0)
            {
                // Disposed on every path: an unread response keeps its connection out of the pool.
                using HttpResponseMessage response = await StosHttpClient.GetAsync(stosURI, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
                lastStatus = response.StatusCode;
                if (false == response.IsSuccessStatusCode)
                {
                    if (IsTransientStosStatus(response.StatusCode))
                    {
                        nRetries--;
                        Debug.WriteLine($"Failed to load {stosURI} : Delaying for retry");
                        await Task.Delay(Global.GetRandomRequestDelay());
                        continue;
                    }
                    else
                    {
                        Trace.WriteLine($"Failure loading .stos from server: {response.StatusCode}");
                        return null;
                    }
                }

                var lm = response.Content.Headers.LastModified ?? DateTime.MaxValue;
                var lastModified = lm.UtcDateTime;
                StosTransformInfo info = new(ControlSection, MappedSection, lastModified);

#if DEBUG
                Trace.WriteLine($"{stosURI} Modified: {lastModified}");
#endif
                using MemoryStream memStream = new(await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false));
                return await ParseStos(memStream, info, pixelSpacing).ConfigureAwait(false);
            }

            Trace.WriteLine($"Failure loading .stos from server: {lastStatus}");
            return null;



            /*
            System.Net.HttpWebRequest request = System.Net.WebRequest.CreateHttp(stosURI);
            if (stosURI.Scheme.ToLower() == "https")
                request.Credentials = UserCredentials;

            request.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.Revalidate);
            request.AutomaticDecompression = System.Net.DecompressionMethods.Deflate | System.Net.DecompressionMethods.GZip;

            try
            {
                using (var response = await request.GetResponseAsync().ConfigureAwait(false))
                {
                    StosTransformInfo info = null;
                    info = new StosTransformInfo(ControlSection, MappedSection, response.);

#if DEBUG
                    //Trace.WriteLine(stosURI.ToString() + " From Cache: " + response.IsFromCache.ToString() + " Modified: " + info.LastModified.ToString(), "Geometry");
#endif 
                    using (Stream stream = response.GetResponseStream())
                    {
                        return await ParseStos(stream, info, pixelSpacing);
                    }
                }
            }
            catch (System.Net.WebException)
            {
                Trace.WriteLine(stosURI.ToString() + " could not be loaded", "Geometry");
                return null;
            }
            */
        }

        public static async Task<ITransform> ParseStos(Stream stream, StosTransformInfo info, int pixelSpacing)
        {
            string[] lines = await stream.ToLinesAsync(); ;
            string[] controlDims = lines[4].Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            string[] mappedDims = lines[5].Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);

            double ControlLeft = (System.Convert.ToDouble(controlDims[0], System.Globalization.CultureInfo.InvariantCulture) * pixelSpacing);
            double ControlBottom = (System.Convert.ToDouble(controlDims[1], System.Globalization.CultureInfo.InvariantCulture) * pixelSpacing);
            double ControlRight = ControlLeft + (System.Convert.ToDouble(controlDims[2], System.Globalization.CultureInfo.InvariantCulture) * pixelSpacing);
            double ControlTop = ControlBottom + (System.Convert.ToDouble(controlDims[3], System.Globalization.CultureInfo.InvariantCulture) * pixelSpacing);

            double MappedLeft = (int)(System.Convert.ToDouble(mappedDims[0], System.Globalization.CultureInfo.InvariantCulture) * pixelSpacing);
            double MappedBottom = (int)(System.Convert.ToDouble(mappedDims[1], System.Globalization.CultureInfo.InvariantCulture) * pixelSpacing);
            double MappedRight = MappedLeft + (int)(System.Convert.ToDouble(mappedDims[2], System.Globalization.CultureInfo.InvariantCulture) * pixelSpacing);
            double MappedTop = MappedBottom + (int)(System.Convert.ToDouble(mappedDims[3], System.Globalization.CultureInfo.InvariantCulture) * pixelSpacing);

            Rectangle ControlBounds = new(ControlLeft, ControlRight, ControlBottom, ControlTop);
            Rectangle MappedBounds = new(MappedLeft, MappedRight, MappedBottom, MappedTop);

            // ITK stos files can emit "nan"; Convert.ToDouble throws FormatException on .NET Framework.
            if (lines[6].IndexOf("nan", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Trace.WriteLine($"Skipping stos transform containing NaN for {info}", "Geometry");
                return null;
            }

            //Check the parts to make sure they are actually numbers
            TransformParameters transform_parts = TransformParameters.Parse(lines[6]);

            // Fixed parameters may be empty: CenteredSimilarity2DTransform writes "fp 0".
            Debug.Assert(transform_parts.VariableParameters.Length > 0, "StosGridTransform::ParseGridTransform");


            switch (transform_parts.TransformName.ToLower())
            {
                case "gridtransform_double_2_2":
                    //return ParseGridTransform(parts, info, (float)pixelSpacing, iFixedParameters, iVariableParameters, ControlBounds, MappedBounds);
                    return ParseGridTransform(transform_parts, pixelSpacing, info);
                case "fixedcenterofrotationaffinetransform_double_2_2":
                    return ParseFixedCenterOfRotationAffineTransform(transform_parts, info, pixelSpacing);
                case "centeredsimilarity2dtransform_double_2_2":
                    return ParseCenteredSimilarityTransform(transform_parts, info, pixelSpacing);
                case "meshtransform_double_2_2":
                    return ParseMeshTransform(transform_parts, info, pixelSpacing);
                case "rigid2dtransform_double_2_2":
                    return ParseRigidTransform(transform_parts, info, pixelSpacing);
                default:
                    // Includes LegendrePolynomialTransform_double_2_2_1: its old reader (ParsePolyTransform) is single precision,
                    // overwrites the stored centre and has no test, so it stays unsupported (q000969).
                    Trace.TraceError(UnsupportedStosMessage(transform_parts.TransformName, info));
                    return null;
            }

        }

        public static ReadOnlyCollection<MappingVector2> ParseRotateTranslateAffineTransform(string[] parts,
            float pixelSpacing,
            int iFixedParameters,
            int iVariableParameters,
            in Rectangle MappedBounds,
            in Rectangle ControlBounds)
        {

            //Find the dimensions of the grid
            List<MappingVector2> mappings = [];
            /*
            Vector2[] Points = new Vector2[4];
            Vector2[] mappedPoints = new Vector2[4];
            Vector2[] ctrlPoints = new Vector2[4];

            Points[0] = new Vector2(0, 0);
            Points[1] = new Vector2(MappedBounds.Width, 0);
            Points[2] = new Vector2(0, MappedBounds.Height);
            Points[3] = new Vector2(MappedBounds.Width, MappedBounds.Height);

            ctrlPoints[0] = new Vector2(0, 0);
            ctrlPoints[1] = new Vector2(ControlBounds.Width, 0);
            ctrlPoints[2] = new Vector2(0, ControlBounds.Height);
            ctrlPoints[3] = new Vector2(ControlBounds.Width, ControlBounds.Height);

            Matrix mat = Matrix.Identity;
            mat.M11 = System.Convert.ToSingle(parts[iVariableParameters + 2], System.Globalization.CultureInfo.InvariantCulture);
            mat.M12 = System.Convert.ToSingle(parts[iVariableParameters + 3], System.Globalization.CultureInfo.InvariantCulture);
            mat.M21 = System.Convert.ToSingle(parts[iVariableParameters + 4], System.Globalization.CultureInfo.InvariantCulture);
            mat.M22 = System.Convert.ToSingle(parts[iVariableParameters + 5], System.Globalization.CultureInfo.InvariantCulture); 
            
            //Cheating: since the rotation matrix is
            //[cos(t) -sin(t)]
            //[sin(t)  cos(t)]
            //we just take the asin of the parameter to find the rotation value

//            double theta = Math.Acos(System.Convert.ToSingle(parts[iVariableParameters + 2]));

            //Matrix mat = Matrix.CreateRotationZ((float)theta); 

            mappedPoints[0] = Vector2.Transform(Points[0], mat);
            mappedPoints[1] = Vector2.Transform(Points[1], mat);
            mappedPoints[2] = Vector2.Transform(Points[2], mat);
            mappedPoints[3] = Vector2.Transform(Points[3], mat);

            Triangle controlOne = new Triangle(ctrlPoints[0], ctrlPoints[1], ctrlPoints[2]);
            Triangle controlTwo = new Triangle(ctrlPoints[2], ctrlPoints[1], ctrlPoints[3]);
            Triangle mappedOne = new Triangle(mappedPoints[0], mappedPoints[1], mappedPoints[2]);
            Triangle mappedTwo = new Triangle(mappedPoints[2], mappedPoints[1], mappedPoints[3]);

            mappings.Add(new MappingTriangle(controlOne, mappedOne));
            mappings.Add(new MappingTriangle(controlTwo, mappedTwo));
            */
            return new ReadOnlyCollection<MappingVector2>(mappings);
        }

        private static TriangulationTransform ParseGridTransform(TransformParameters transform,
                                                                StosTransformInfo info,
                                                                float pixelSpacing,
                                                                int iFixedParameters,
                                                                int iVariableParameters,
                                                                in Rectangle ControlBounds,
                                                                in Rectangle MappedBounds)
        {
            //Find the dimensions of the grid
            MappingVector2[] mappings;

            float MappedWidth = (float)MappedBounds.Width;
            float MappedHeight = (float)MappedBounds.Height;

            int gridWidth;
            try
            {
                gridWidth = System.Convert.ToInt32(transform.FixedParameters[2]) + 1;
            }
            catch (System.OverflowException)
            {
                try
                {
                    gridWidth = (int)System.Convert.ToDouble(transform.FixedParameters[2], System.Globalization.CultureInfo.InvariantCulture) + 1;
                }
                catch (System.OverflowException e)
                {
                    throw new ArgumentException($"Could not parse value: {transform.FixedParameters[2]}.", e);
                }
            }

            int gridHeight;
            try
            {
                gridHeight = System.Convert.ToInt32(transform.FixedParameters[1]) + 1;
            }
            catch (System.OverflowException)
            {
                try
                {
                    gridHeight = (int)System.Convert.ToDouble(transform.FixedParameters[1], System.Globalization.CultureInfo.InvariantCulture) + 1;
                }
                catch (System.OverflowException e)
                {
                    throw new ArgumentException($"Could not parse value: {transform.FixedParameters[2]}.", e);
                }
            }

            int NumPts = gridHeight * gridWidth;

            mappings = new MappingVector2[gridWidth * gridHeight];
            Vector2[] Points = new Vector2[NumPts];

            int iPoints = iVariableParameters + 2;

            for (int i = 0; i < NumPts; i++)
            {
                Points[i] = new Vector2(
                    transform.VariableParameters[i * 2] * pixelSpacing,
                    transform.VariableParameters[(i * 2) + 1] * pixelSpacing);
            }

            for (int y = 0; y < gridHeight; y++)
            {
                int iYOffset = y * gridWidth;
                for (int x = 0; x < gridWidth; x++)
                {
                    int i = x + iYOffset;
                    Vector2 controlPoint = Points[i];
                    Vector2 mappedPoint = GridTransform.CoordinateFromGridPos(x, y, gridWidth, gridHeight, MappedWidth, MappedHeight);

                    mappings[i] = new MappingVector2(controlPoint, mappedPoint);
                }
            }

            return GridTransform.Create(mappings, MappedBounds, gridWidth, gridHeight, info);
        }

        const uint Dimensions = 3;
        const uint CoefficientsPerDimension = ((Dimensions + 1) * (Dimensions + 2)) / 2;


        static uint index_a(int j, int k) => (uint)(j + ((j + k) * (j + k + 1)) / 2);

        static uint index_b(int j, int k) => CoefficientsPerDimension + index_a(j, k);

        /// <summary>
        /// This code was reverse engineered from original stos polynomial transform source
        /// </summary>
        /// <param name="transform"></param>
        /// <param name="pixelSpacing"></param>
        /// <param name="iFixedParameters"></param>
        /// <param name="iVariableParameters"></param>
        /// <param name="MappedBounds"></param>
        /// <returns></returns>
        public static List<MappingVector2> ParsePolyTransform(TransformParameters transform, float pixelSpacing, int iFixedParameters, int iVariableParameters, in Rectangle MappedBounds)
        {
            List<MappingVector2> mappings = [];

            float MappedWidth = (float)MappedBounds.Width;
            float MappedHeight = (float)MappedBounds.Height;

            int numParams = transform.VariableParameters.Length;

            double uc = transform.FixedParameters[0];
            double vc = transform.FixedParameters[1];
            double xmax = transform.FixedParameters[2];
            double ymax = transform.FixedParameters[3];

            uc = xmax / 2.0;
            vc = ymax / 2.0;

            int gridHeight = 5;
            int gridWidth = 5;

            int NumPts = (int)(gridHeight * gridWidth);

            Vector2[] Points = new Vector2[NumPts];

            for (int iY = 0; iY < gridHeight; iY++)
            {
                for (int iX = 0; iX < gridWidth; iX++)
                {
                    double u = (xmax / (double)(gridWidth - 1)) * (double)iX;
                    double v = (ymax / (double)(gridHeight - 1)) * (double)iY;

                    double A = (u - uc) / xmax;
                    double B = (v - vc) / ymax;

                    //For some reason I am off by a factor of two:
                    A *= 2;
                    B *= 2;

                    double[] P = new double[Dimensions + 1];
                    double[] Q = new double[Dimensions + 1];

                    for (int i = 0; i <= Dimensions; i++)
                    {
                        P[i] = Legendre.P[i](A);
                        Q[i] = Legendre.P[i](B);
                    }

                    double Sa = 0.0;
                    double Sb = 0.0;

                    for (int i = 0; i <= Dimensions; i++)
                    {
                        for (int j = 0; j <= i; j++)
                        {
                            int k = i - j;
                            double PjQk = P[j] * Q[k];
                            Sa += transform.VariableParameters[index_a(j, k)] * PjQk;
                            Sb += transform.VariableParameters[index_b(j, k)] * PjQk;
                        }
                    }



                    Points[(iY * gridWidth) + iX] = new Vector2((xmax * Sa * pixelSpacing), (ymax * Sb * pixelSpacing));
                }
            }

            for (int y = 0; y < gridHeight; y++)
            {
                for (int x = 0; x < gridWidth; x++)
                {
                    int i = x + (y * gridWidth);
                    Vector2 controlPoint = Points[i];
                    Vector2 mappedPoint = GridTransform.CoordinateFromGridPos(x, y, gridWidth, gridHeight, MappedWidth, MappedHeight);

                    mappings.Add(new MappingVector2(controlPoint, mappedPoint));
                }
            }

            return mappings;
        }

        #endregion

        #region .mosaic Parsing code

        private static readonly Regex TileNumberRegex = new(@"[^\d]*(?<number>\d+)[^\.]*(?<ext>\..+)?", RegexOptions.Compiled);
        /// <summary>
        /// Load mosaic from specified file and add it to transforms list using specified key
        /// </summary>
        /// <param name="path"></param>
        /// <param name="mosaic"></param>
        /// <param name="lastModified"></param>
        public static ITransform[] LoadMosaic(string path, string[] mosaic, DateTime lastModified)
        {
            if (mosaic is null)
                throw new ArgumentNullException(nameof(mosaic));

            if (path is null)
                throw new ArgumentNullException(nameof(path));

            int numTiles = 0;
            //           double PixelSpacing; 

            int formatVersion = 0;
            int iTileStart = 3;
            for (int i = 0; i < mosaic.Length; i++)
            {
                string[] parts;
                string line = mosaic[i];
                if (line.StartsWith("format_version_number:"))
                {
                    parts = line.Split(':');
                    formatVersion = System.Convert.ToInt32(parts[1]);
                }
                if (line.StartsWith("number_of_images:"))
                {
                    parts = line.Split(':');
                    numTiles = System.Convert.ToInt32(parts[1]);
                }
                if (line.StartsWith("pixel_spacing:"))
                {
                    parts = line.Split(':');
                    //    PixelSpacing = System.Convert.ToDouble(parts[1]);
                }
                if (line.StartsWith("image:"))
                {
                    iTileStart = i;
                    break;
                }
            }

            //Trace.WriteLine("Loading " + numTiles.ToString() + " tiles", "Geometry");
            ITransform[] tileTransforms = new ITransform[numTiles];

            int iTile = 0;

            if (formatVersion == 0)
            {
                for (int i = iTileStart; i < mosaic.Length; i++)
                {
                    string Transform = mosaic[i];
                    if (string.IsNullOrWhiteSpace(Transform))
                        continue;

                    //Trace.WriteLine(line, "Geometry");

                    //Get the second entry which is the file name
                    string[] transformParts = Transform.Split([' '], 3, StringSplitOptions.RemoveEmptyEntries);

                    string TileFileName = transformParts[1];
                    //Make sure we don't pull in the full path
                    TileFileName = System.IO.Path.GetFileName(TileFileName);

                    string[] TileNameParts = TileFileName.Split(['.'], 3, StringSplitOptions.RemoveEmptyEntries);

                    int iTileNumber = TileNameParts.Length == 3 ? System.Convert.ToInt32(TileNameParts[1]) : System.Convert.ToInt32(TileNameParts[0]);
                    //Viking originally used a format with section.number.png, but Iris may write number.png instead

                    //Crop the tile file name fron the Transform string
                    int iFileName = Transform.IndexOf(TileFileName);
                    Transform = Transform.Remove(0, iFileName + TileFileName.Length);

                    ITransformControlPoints? newTGT = ParseMosaicTileEntry(Transform, null) as ITransformControlPoints;
                    TileTransformInfo info = new(TileFileName, iTileNumber, lastModified, newTGT.MappedBounds.Width, newTGT.MappedBounds.Height);
                    ((ITransformInfo)newTGT).Info = info;

                    //GridTransform newTGT = new GridTransform(path, Transform, new TileTransformInfo(TileFileName, iTileNumber, lastModified));

                    tileTransforms[iTile++] = (ITransform)newTGT;
                    //tileTransforms.Add(newTGT);
                }
            }
            else if (formatVersion == 1)
            {
                for (int i = iTileStart; i < mosaic.Length - 1; i += 3)
                {
                    string TileFileName = mosaic[i + 1];
                    string Transform = mosaic[i + 2];
                    //Trace.WriteLine(line, "Geometry");

                    //Make sure we don't pull in the full path
                    TileFileName = System.IO.Path.GetFileName(TileFileName);

                    var m = TileNumberRegex.Match(TileFileName);
                    if (false == m.Success)
                        throw new FormatException($"Unable to parse tile file name {TileFileName}");

                    string tilenumber = m.Groups["number"].Value;
                    int iTileNumber = 0;
                    try
                    {
                        iTileNumber = System.Convert.ToInt32(tilenumber);
                    }
                    catch (System.FormatException)
                    {
                        iTileNumber = i;
                    }

                    /*
                    string[] TileNameParts = TileFileName.Split(new char[] { '.' }, 3, StringSplitOptions.RemoveEmptyEntries);
                    int iTileNumber = 0;

                    try
                    {
                        //Viking originally used a format with section.number.png, but Iris may write number.png instead
                        if (TileNameParts.Length == 3)
                        {
                            iTileNumber = System.Convert.ToInt32(TileNameParts[1]);
                        }
                        else
                        {
                            iTileNumber = System.Convert.ToInt32(TileNameParts[0]);
                        }
                    }
                    catch (System.FormatException)
                    {
                        iTileNumber = i;
                    }*/


                    //Get the second entry which is the transform 
                    ITransform newTGT = ParseMosaicTileEntry(Transform, null);
                    TileTransformInfo info;
                    if (newTGT is ITransformControlPoints tcp)
                        info = new TileTransformInfo(TileFileName, iTileNumber, lastModified, tcp.MappedBounds.Width, tcp.MappedBounds.Height);
                    else info = newTGT is IContinuousTransform tcont
                        ? new TileTransformInfo(TileFileName, iTileNumber, lastModified, 4080, 4080)
                        : throw new NotImplementedException("Unsupported transform type");

                    if (newTGT is Geometry.ITransformInfo TInfo)
                        TInfo.Info = info;
                    else
                        throw new NotImplementedException(
                            "Transform should implement ITransformInfo if used in mosaics");

                    //string[] transformParts = Transform.Split(new char[] { ' ' }, 3, StringSplitOptions.RemoveEmptyEntries);
                    //TileGridTransform newTGT = new TileGridTransform(path, Transform, new TileTransformInfo(TileFileName, iTileNumber, lastModified));

                    tileTransforms[iTile++] = (ITransform)newTGT;
                    //tileTransforms.Add(newTGT);
                }
            }
            else
            {
                Debug.Assert(false, "Unknown format version in mosaic file");
                return Array.Empty<GridTransform>();
            }

            /*
             * Don't translate mosaics to 0,0 origin because the buildscripts do it automatically and the mosaic to volume transforms are broken by the translation
            Rectangle R = ReferencePointBasedTransform.CalculateControlBounds(tileTransforms as ReferencePointBasedTransform[]);

            
            foreach (TransformBase T in tileTransforms)
            {
                //Adjusting to center here breaks vclume tranformation since volume transforms assume mosaic origin of 0,0
                T.Translate(new Vector2(-R.Left, -R.Bottom));
            }
            */

            //Add transform list to our collection of transforms
            return tileTransforms;
        }


        private static ITransform ParseMosaicTileEntry(string transformString, TransformBasicInfo info)
        {
            TransformParameters transform = TransformParameters.Parse(transformString);

            switch (transform.TransformName)
            {
                case "GridTransform_double_2_2":
                    return ParseGridTransform(transform, info);

                case "LegendrePolynomialTransform_double_2_2_1":
                    return ParsePolyTransform(transform, info);

                case "TranslationTransform_double_2_2":
                    return ParseTranslateTransform(transform, info);

                case "meshtransform_double_2_2":
                    return ParseMeshTransform(transform, info);

                case "MeshTransform_double_2_2":
                    return ParseMeshTransform(transform, info);

                case "Rigid2DTransform_double_2_2":
                    return ParseRigidTransform(transform, info, 1);

                case "CenteredSimilarity2DTransform_double_2_2":
                    return ParseCenteredSimilarityTransform(transform, info, 1);

                case "FixedCenterOfRotationAffineTransform_double_2_2":
                    return ParseFixedCenterOfRotationAffineTransform(transform, info, 1);

                default:
                    Trace.TraceError(UnsupportedStosMessage(transform.TransformName, info));
                    break;
            }

            return null;
        }


        private static ITransform ParsePolyTransform(TransformParameters transform, TransformBasicInfo info)
        {
            //            string filename = System.IO.Path.GetFileName(parts[1]);
            //            string[] fileparts = filename.Split(new char[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
            //            this.Number = System.Convert.ToInt32(fileparts[1]); 

            //Figure out tile size
            int ImageWidth = System.Convert.ToInt32(transform.FixedParameters[2]) * 2;
            int ImageHeight = System.Convert.ToInt32(transform.FixedParameters[3]) * 2;

            //The poly transform parameters dictate the center of the image
            double x = transform.FixedParameters[0] - (ImageWidth / 2.0);
            double y = transform.FixedParameters[1] - (ImageHeight / 2.0);

            Vector2 ctrlBotLeft = new(x, y);
            Vector2 ctrlBotRight = new(x + ImageWidth, y);
            Vector2 ctrlTopLeft = new(x, y + ImageHeight);
            Vector2 ctrlTopRight = new(x + ImageWidth, y + ImageHeight);

            Vector2 mapBotLeft = new(0, 0);
            Vector2 mapBotRight = new(ImageWidth, 0);
            Vector2 mapTopLeft = new(0, ImageHeight);
            Vector2 mapTopRight = new(ImageWidth, ImageHeight);

            MappingVector2 BotLeft = new(ctrlBotLeft, mapBotLeft);
            MappingVector2 BotRight = new(ctrlBotRight, mapBotRight);
            MappingVector2 TopLeft = new(ctrlTopLeft, mapTopLeft);
            MappingVector2 TopRight = new(ctrlTopRight, mapTopRight);

            MappingVector2[] MapPoints = [BotLeft, BotRight, TopLeft, TopRight];

            return new GridTransform(MapPoints, new Rectangle(0, ImageWidth, 0, ImageHeight), 2, 2, info);
        }

        private static ITransform ParseTranslateTransform(TransformParameters transform, TransformBasicInfo info)
        {
            //string filename = System.IO.Path.GetFileName(parts[1]);

            //Figure out tile size if we haven't already
            int ImageWidth = System.Convert.ToInt32(transform.FixedParameters[2]) * 2;
            int ImageHeight = System.Convert.ToInt32(transform.FixedParameters[3]) * 2;

            double x = transform.VariableParameters[0];
            double y = transform.VariableParameters[1];

            Vector2 ctrlBotLeft = new(x, y);
            Vector2 ctrlBotRight = new(x + ImageWidth, y);
            Vector2 ctrlTopLeft = new(x, y + ImageHeight);
            Vector2 ctrlTopRight = new(x + ImageWidth, y + ImageHeight);

            Vector2 mapBotLeft = new(0, 0);
            Vector2 mapBotRight = new(ImageWidth, 0);
            Vector2 mapTopLeft = new(0, ImageHeight);
            Vector2 mapTopRight = new(ImageWidth, ImageHeight);

            MappingVector2 BotLeft = new(ctrlBotLeft, mapBotLeft);
            MappingVector2 BotRight = new(ctrlBotRight, mapBotRight);
            MappingVector2 TopLeft = new(ctrlTopLeft, mapTopLeft);
            MappingVector2 TopRight = new(ctrlTopRight, mapTopRight);

            MappingVector2[] mapPoints = [BotLeft, BotRight, TopLeft, TopRight];

            return new GridTransform(mapPoints, new Rectangle(0, ImageWidth, 0, ImageHeight), 2, 2, info);
        }

        /// <summary>
        /// The message traced when a .stos or a .mosaic tile holds a transform type Viking cannot read; that section (or tile) gets
        /// no transform.
        /// </summary>
        public static string UnsupportedStosMessage(string transformName, TransformBasicInfo info) =>
            (info is TileTransformInfo tile
                ? $"Viking cannot read the transform type {transformName} of tile {tile.TileFileName}; that tile is not placed. "
                : $"Viking cannot read the transform type {transformName} in the registration {info?.ToString() ?? "(unknown sections)"}; that section is not aligned. ") +
            "Viking reads Grid, Mesh, Rigid2D, CenteredSimilarity2D and FixedCenterOfRotationAffine transforms.";

        /// <summary>
        /// <c>CenteredSimilarity2DTransform_double_2_2 vp 6 scale angle cx cy tx ty fp 0</c> (Nornir's rigid with a scale).
        /// The centre and offset are in the registration's downsampled pixels, so they are multiplied by
        /// <paramref name="pixelSpacing"/>, as Grid and Mesh points are; scale and angle do not depend on it (q002095).
        /// </summary>
        private static ITransform ParseCenteredSimilarityTransform(TransformParameters transform, TransformBasicInfo info, double pixelSpacing)
        {
            double[] vp = transform.VariableParameters;
            if (vp.Length < 6)
                throw new ArgumentException($"CenteredSimilarity2DTransform needs 6 variable parameters, found {vp.Length} ({info})");

            return CenteredAffineTransform.FromCenteredSimilarity(vp[0], vp[1],
                new Vector2(vp[2] * pixelSpacing, vp[3] * pixelSpacing), new Vector2(vp[4] * pixelSpacing, vp[5] * pixelSpacing), info);
        }

        /// <summary>
        /// <c>FixedCenterOfRotationAffineTransform_double_2_2 vp 8 a11 a12 a21 a22 tx ty ... fp 2 cx cy</c> (Nornir's flipped
        /// rigid). The offset and centre are multiplied by <paramref name="pixelSpacing"/>; the matrix does not depend on it.
        /// </summary>
        private static ITransform ParseFixedCenterOfRotationAffineTransform(TransformParameters transform, TransformBasicInfo info, double pixelSpacing)
        {
            double[] vp = transform.VariableParameters;
            double[] fp = transform.FixedParameters;
            if (vp.Length < 6 || fp.Length < 2)
                throw new ArgumentException($"FixedCenterOfRotationAffineTransform needs 8 variable and 2 fixed parameters, found {vp.Length} and {fp.Length} ({info})");

            double[] scaled = (double[])vp.Clone();
            scaled[4] *= pixelSpacing;
            scaled[5] *= pixelSpacing;
            return CenteredAffineTransform.FromFixedCenterOfRotationAffine(scaled, new Vector2(fp[0] * pixelSpacing, fp[1] * pixelSpacing), info);
        }

        /// <summary>
        /// <c>Rigid2DTransform_double_2_2 vp 3 angle tx ty fp 2 cx cy</c>. The offset and centre are in the registration's
        /// downsampled pixels, so they are multiplied by <paramref name="pixelSpacing"/>, as Grid and Mesh points are; the
        /// angle does not depend on it (q002095: NasalMonkey 2353-2354 are rigid at spacing 32).
        /// </summary>
        private static ITransform ParseRigidTransform(TransformParameters transform, TransformBasicInfo info, double pixelSpacing)
        {
            var angle = transform.VariableParameters[0];
            Vector2 sourceToTargetOffset =
                new(transform.VariableParameters[1] * pixelSpacing, transform.VariableParameters[2] * pixelSpacing);

            if (angle != 0)
            {
                Vector2 sourceSpaceCenterOfRotation = new(transform.FixedParameters[0] * pixelSpacing, transform.FixedParameters[1] * pixelSpacing);
                return new RigidTransform(sourceToTargetOffset, sourceSpaceCenterOfRotation, angle, info);
            }

            return new RigidNoRotationTransform(sourceToTargetOffset, info);
        }

        private static TriangulationTransform ParseGridTransform(TransformParameters transform, TransformBasicInfo info) => ParseGridTransform(transform, 1, info);

        private static TriangulationTransform ParseGridTransform(TransformParameters transform, double PixelSpacing, TransformBasicInfo info)
        {
            //string filename = System.IO.Path.GetFileName(parts[1]);
            //string[] fileparts = filename.Split(new char[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
            //this.Number = System.Convert.ToInt32(fileparts[1]); 

            int gridWidth = System.Convert.ToInt32(transform.FixedParameters[2] + 1.0);
            int gridHeight = System.Convert.ToInt32(transform.FixedParameters[1] + 1.0);

            int ImageWidth = System.Convert.ToInt32(transform.FixedParameters[5] * PixelSpacing);
            int ImageHeight = System.Convert.ToInt32(transform.FixedParameters[6] * PixelSpacing);

            Rectangle MappedBounds = new(0, ImageWidth, 0, ImageHeight);

            int NumPts = transform.VariableParameters.Length / 2;
            Vector2[] Points = new Vector2[NumPts];

            //           verticies = new VertexPositionNormalTexture[numPts];
            /*
            Double minX = Double.MaxValue;
            Double minY = Double.MaxValue;
            Double maxX = Double.MinValue;
            Double maxY = Double.MinValue;
            */
            //Every number in the array is separated by an empty space in the array
            for (int i = 0; i < NumPts; i++)
            {
                int iPoint = (i * 2);
                double x = transform.VariableParameters[iPoint] * PixelSpacing;
                double y = transform.VariableParameters[iPoint + 1] * PixelSpacing;

                Points[i] = new Vector2(x, y);

                //Trace.WriteLine(x.ToString() + ", " + y.ToString(), "Geometry");
                /*
                if (x < minX)
                    minX = x;
                if (x > maxX)
                    maxX = x;
                if (y < minY)
                    minY = y;
                if (y > maxY)
                    maxY = y;
                */
            }

            //            List<int> indicies = new List<int>();
            MappingVector2[] mapList = new MappingVector2[gridHeight * gridWidth];
            List<int> triangleIndicies = new((gridHeight - 1) * (gridWidth - 1) * 6);

            for (int y = 0; y < gridHeight; y++)
            {
                for (int x = 0; x < gridWidth; x++)
                {
                    int i = x + (y * gridWidth);

                    Vector2 mapPoint = GridTransform.CoordinateFromGridPos(x, y, gridWidth, gridHeight, ImageWidth, ImageHeight);
                    Vector2 ctrlPoint = Points[i];

                    mapList[i] = new MappingVector2(ctrlPoint.Round(Global.TransformSignificantDigits), mapPoint.Round(Global.TransformSignificantDigits));
                }
            }

            int[] triangles = new int[6];

            for (int y = 0; y < gridHeight - 1; y++)
            {
                for (int x = 0; x < gridWidth - 1; x++)
                {
                    int botLeft = x + (y * gridWidth);
                    int botRight = (x + 1) + (y * gridWidth);
                    int topLeft = x + ((y + 1) * gridWidth);
                    int topRight = (x + 1) + ((y + 1) * gridWidth);

                    triangles[0] = botLeft;
                    triangles[1] = botRight;
                    triangles[2] = topLeft;
                    triangles[3] = botRight;
                    triangles[4] = topRight;
                    triangles[5] = topLeft;

                    triangleIndicies.AddRange(triangles);
                }
            }

            return GridTransform.Create(mapList, MappedBounds, gridWidth, gridHeight, info);
        }

        private static DiscreteTransformWithContinuousFallback ParseMeshTransform(TransformParameters transform, TransformBasicInfo info, double PixelSpacing = 1.0)
        {
            int NumVariableParameters = transform.VariableParameters.Length;
            Debug.Assert(NumVariableParameters % 4 == 0);
            int NumPoints = NumVariableParameters / 4;

            double Left = transform.FixedParameters[3] * PixelSpacing;
            double Bottom = transform.FixedParameters[4] * PixelSpacing;
            double ImageWidth = transform.FixedParameters[5] * PixelSpacing;
            double ImageHeight = transform.FixedParameters[6] * PixelSpacing;

            MappingVector2[] Points = new MappingVector2[NumPoints];

            for (int iP = 0; iP < NumPoints; iP++)
            {
                int iOffset = (iP * 4);
                Vector2 Mapped = new((transform.VariableParameters[iOffset] * ImageWidth) + Left,
                                                     (transform.VariableParameters[iOffset + 1] * ImageHeight) + Bottom);
                Vector2 Control = new(transform.VariableParameters[iOffset + 2] * PixelSpacing,
                                                     transform.VariableParameters[iOffset + 3] * PixelSpacing);

                Points[iP] = new MappingVector2(Control.Round(Global.TransformSignificantDigits), Mapped.Round(Global.TransformSignificantDigits));
            }

            MeshTransform discreteTransform = new(Points, info);
            RBFTransform continuousTransform = new(Points, info);

            return new DiscreteTransformWithContinuousFallback(discreteTransform, continuousTransform, info);
        }

        #endregion

    }
}
