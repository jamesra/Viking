using SIMeasurement;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Xml.Linq;
using Viking.Common;
using Viking.ViewModels;

namespace MeasurementExtension
{
    public class Global : IInitExtensions
    {
        internal static double _UnitsPerPixel = 1;
        public static double UnitsPerPixel => _UnitsPerPixel;

        internal static SILengthUnits _UnitOfMeasure;
        public static SILengthUnits UnitOfMeasure => _UnitOfMeasure;

        /// <summary>
        /// True once the volume's Scale element was read or the user set a scale (Set Scale). Until then UnitsPerPixel is
        /// 1 with no real unit, so the scale bar is hidden and measurements are shown in pixels.
        /// </summary>
        internal static bool _ScaleKnown;
        public static bool ScaleKnown => _ScaleKnown;

        public static LengthMeasurement PixelWidth => new(Global.UnitOfMeasure, Global.UnitsPerPixel);

        #region IInitExtensions Members

        /// <summary>
        /// Returns true if the extension should be loaded
        /// </summary>
        /// <param name="provider"></param>
        /// <returns></returns>
        bool IInitExtensions.Initialize(IServiceProvider provider)
        {
            //This code will fetch the scale of the images from the webserver
            //If the scale can't be found we won't
            VolumeViewModel volume = Viking.UI.State.volume;

            if (volume is null)
                return false;

            Viking.UI.State.CaptureScaleBar = CaptureScaleBar.Create;
            Viking.UI.State.VolumePixelSize = () => ScaleKnown ? (UnitsPerPixel, UnitOfMeasure.ToString()) : null;

            if (GetScaleFromXML(volume.VolumeElement))
                return true;

            //See if we can load the about.xml file, this is for legacy support and can be removed after VikinkXML files have been regenerated with latest
            //CreateXML updates from 11/1/10

            Uri MappingURI = new(volume.Host + "/About.xml");
            // Use Task.Run to avoid blocking the thread pool when called from synchronous context
            var xmlMapping = Task.Run(async () => await GetXMLFromUriAsync(MappingURI).ConfigureAwait(false)).GetAwaiter().GetResult();

            //See if we can locate a scale tag
            GetScaleFromAboutXML(xmlMapping);

            //Even if we couldn't load the default values, the user can set them.  Go ahead and load up.
            //If this module could not function we should return false which would tell Viking to unload it
            return true;

        }

        private static async Task<XDocument?> GetXMLFromUriAsync(Uri uri)
        {
            using HttpClient httpClient = HttpClientFactory.CreateClient(uri, Viking.UI.State.UserCredentials, "Measurement");
            try
            {
                var response = await httpClient.GetAsync(uri).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();

                var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                return ParseXMLOrNull(content);
            }
            catch (HttpRequestException)
            {
                Trace.WriteLine("Could not locate WebAnnotationMapping.XML, disabling WebAnnotations.", "Measurement");
                return null;
            }
        }

        /// <summary>
        /// Parses a fetched About.xml body. A server can answer with a body that is not XML (an HTML error page),
        /// so this returns null rather than throwing.
        /// </summary>
        internal static XDocument? ParseXMLOrNull(string content)
        {
            try
            {
                return XDocument.Parse(content);
            }
            catch (System.Xml.XmlException e)
            {
                Trace.WriteLine($"About.xml is not XML: {e.Message}", "Measurement");
                return null;
            }
        }

        /// <summary>
        /// Reads the scale from the legacy About.xml fallback. A missing or unreadable document leaves the scale as it
        /// was (unknown until the user sets one), so measurements stay in pixels instead of aborting extension start.
        /// </summary>
        /// <returns>True when the document's Volume element held a usable Scale.</returns>
        internal static bool GetScaleFromAboutXML(XDocument? aboutXml)
        {
            if (aboutXml is null)
                return false;

            return GetScaleFromXML(Viking.VolumeModel.Volume.GetVolumeElement(aboutXml));
        }

        /// <summary>
        /// Reads the volume scale from a Volume element's Scale child into <see cref="_UnitsPerPixel"/> and
        /// <see cref="_UnitOfMeasure"/>. UnitsPerPixel is server XML, so it is parsed with the invariant
        /// culture; a current culture that uses ',' as the decimal separator would otherwise misread '0.0025'.
        /// </summary>
        /// <returns>True when both attributes were present and the unit is a known SI length unit.</returns>
        internal static bool GetScaleFromXML(XElement elem)
        {

            //Examine the XML document and determine the scale

            //Fetch the name if we know it
            switch (elem.Name.LocalName)
            {
                case "Volume":
                    IEnumerable<XElement> MappingElements = elem.Elements().Where(e => e.Name.LocalName == "Scale");

                    if (MappingElements.Count() == 0)
                        break;

                    XElement MappingElement = MappingElements.First();

                    XAttribute EndpointAttribute = MappingElement.Attribute("UnitsPerPixel");
                    if (EndpointAttribute is null)
                        break;

                    Global._UnitsPerPixel = double.Parse(EndpointAttribute.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture);

                    EndpointAttribute = MappingElement.Attribute("UnitsOfMeasure");
                    if (EndpointAttribute is null)
                        break;

                    try
                    {
                        Global._UnitOfMeasure = (SIMeasurement.SILengthUnits)Enum.Parse(typeof(SIMeasurement.SILengthUnits), EndpointAttribute.Value);
                        Global._ScaleKnown = true;
                    }
                    catch (ArgumentNullException)
                    {
                        Trace.WriteLine("Null unit of measure", "Measurement");
                        return false;
                    }
                    catch (ArgumentException)
                    {
                        Trace.WriteLine(string.Format("Non SI unit of measure {0}, disabling WebAnnotations.", EndpointAttribute.Value), "Measurement");
                        return false;
                    }
                    catch (OverflowException)
                    {
                        Trace.WriteLine(string.Format("{0} is outside the range of the underlying type of SI Length Units", EndpointAttribute.Value), "Measurement");
                        return false;
                    }

                    return true;

                default:
                    break;
            }

            //Even if we couldn't load the default values, the user can set them.  Go ahead and load up.
            //If this module could not function we should return false which would tell Viking to unload it
            return false;
        }


        #endregion
    }
}

