using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Xml;
using WebAnnotationModel.Objects;

namespace WebAnnotationModel.gRPC.Converters
{
    /// <summary>
    /// Reads the attribute string the server sends with each structure, structure type and location, for the
    /// server-to-client converters and updaters.
    /// </summary>
    internal static class ServerAttributes
    {
        /// <summary>
        /// Parses the server's attribute string as <see cref="ObjAttributeParser.ParseAttributes"/> does. The database
        /// column is SQL <c>xml</c>, which also stores fragments (several root elements) that the parser rejects; such a
        /// string is traced and read as no attributes, so one bad row does not fail the batch or refresh carrying it.
        /// </summary>
        /// <param name="attributes">The server's attribute string; null reads as none.</param>
        /// <param name="kind">What the object is ("structure", "location", ...), for the trace message.</param>
        /// <param name="id">The object's ID, for the trace message.</param>
        public static List<ObjAttribute> Parse(string attributes, string kind, long id)
        {
            try
            {
                return ObjAttributeParser.ParseAttributes(attributes ?? string.Empty);
            }
            catch (XmlException e)
            {
                System.Diagnostics.Trace.WriteLine(
                    $"Ignoring unparsable attributes on {kind} {id}: {e.Message}",
                    "WebAnnotation");
                return new List<ObjAttribute>();
            }
        }

        /// <summary>
        /// Sets a newly converted object's attributes from the server's string (see <see cref="Parse"/>) and waits for
        /// the set to finish, since converters are synchronous.
        /// </summary>
        /// <param name="setAttributes">The object's <c>SetAttributes</c>.</param>
        /// <param name="attributes">The server's attribute string; null reads as none.</param>
        /// <param name="kind">What the object is, for the trace message.</param>
        /// <param name="id">The object's ID, for the trace message.</param>
        public static void Apply(Func<IEnumerable<ObjAttribute>, Task> setAttributes, string attributes, string kind, long id) =>
            setAttributes(Parse(attributes, kind, id)).ConfigureAwait(false).GetAwaiter().GetResult();
    }
}
