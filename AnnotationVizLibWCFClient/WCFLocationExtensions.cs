using AnnotationService.Types;
using System.Collections.Generic;
using System.Linq;

namespace AnnotationVizLib.WCFClient
{
    static class WCFLocationExtensions
    {
        public static List<ObjAttribute> Attributes(this Location loc) => ObjAttribute.Parse(loc.AttributesXml, "location", loc.ID);

        /// <summary>
        /// True when the location carries the varicosity cap tag. Viking writes "Varicosity Cap"; the misspelling
        /// "Vericosity Cap" is still accepted for any older tags.
        /// </summary>
        public static bool IsVericosityCap(this Location loc)
        {
            List<ObjAttribute> attribs = loc.Attributes();
            return attribs.Any(a => a.Name == "Varicosity Cap" || a.Name == "Vericosity Cap");
        }

        public static bool IsUntraceable(this Location loc)
        {
            List<ObjAttribute> attribs = loc.Attributes();
            return attribs.Any(a => a.Name == "Untraceable");
        }

    }
}
