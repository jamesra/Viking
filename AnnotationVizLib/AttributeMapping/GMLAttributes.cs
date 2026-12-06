using System.Collections.Generic;

namespace AnnotationVizLib
{
    public struct GMLAttribute(string type, string d)
    {
        public string Type = type;
        public string Default = d;
    }
    public static class GMLAttributes
    {
        public static SortedDictionary<string, GMLAttribute> GMLTypeForAttribute = new()
        {
            {"Label", new GMLAttribute("string", null) },
            {"Radius", new GMLAttribute("double","0")},
            {"NumLinkedStructures", new GMLAttribute("int", null)},
            {"LocationID", new GMLAttribute("long",null)},
            {"ParentID", new GMLAttribute("long",null)},
            {"edgeType", new GMLAttribute("string",null) },
            {"Area", new GMLAttribute("double", null) },
            {"Volume", new GMLAttribute("double", null) },
            {"MaxDimension", new GMLAttribute("int", null) },
            {"MinZ", new GMLAttribute("double", null) },
            {"MaxZ", new GMLAttribute("double", null) },
            {"TotalSourceArea", new GMLAttribute("double", null) },
            {"TotalTargetArea", new GMLAttribute("double", null) }
        };
    }
}
