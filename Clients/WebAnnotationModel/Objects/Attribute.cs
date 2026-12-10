using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace WebAnnotationModel
{

    public class ObjAttribute : Object, IComparable<ObjAttribute>, IComparable<String>, IEquatable<String>
    {
        public string Name { get; set; }
        public string Value { get; set; }

        /// <summary>
        /// Who set the tag to its value, stored as the optional <c>Owner</c> XML attribute (James, #ai 2026-12-08: an optional
        /// attribute, not a new column); null when not recorded. Cycling tags (<see cref="AttributeExtensions.CycleAttribute"/>)
        /// record it; readers that only know Name and Value ignore it.
        /// </summary>
        public string Owner { get; set; }

        public ObjAttribute()
        {
            this.Name = "";
            this.Value = "";
        }

        public ObjAttribute(string Name, string Value)
        {
            this.Name = Name;
            this.Value = Value;
        }

        public override string ToString()
        {
            string Name = this.Name.Trim();

            if (null == this.Value)
                return Name;

            string Value = this.Value.Trim();

            if (this.Value.Trim().Length == 0)
                return Name;

            return Name + ": " + Value;
        }

        public static string ToXml(IEnumerable<ObjAttribute> attributes)
        {
            if (attributes.Count() == 0)
            {
                return null;
            }

            StringBuilder sbuilder = new();
            using (System.Xml.XmlWriter xwriter = XmlWriter.Create(sbuilder))
            {
                xwriter.WriteStartElement("Structure");

                foreach (ObjAttribute attrib in attributes)
                {
                    xwriter.WriteStartElement("Attrib");

                    xwriter.WriteAttributeString("Name", attrib.Name);
                    if (attrib.Value != null)
                    {
                        if (attrib.Value.Length > 0)
                        {
                            xwriter.WriteAttributeString("Value", attrib.Value);
                        }
                    }

                    if (!string.IsNullOrEmpty(attrib.Owner))
                        xwriter.WriteAttributeString("Owner", attrib.Owner);

                    xwriter.WriteEndElement();
                }

                xwriter.WriteEndElement();
            }

            return sbuilder.ToString();
        }

        /// <summary>
        /// The legacy version of this function returned semicolon delimited strings.  The new version returns XML.
        /// </summary>
        /// <param name="serverXml"></param>
        /// <returns></returns>
        /// <remarks>
        /// The Tags column is SQL xml, which also stores fragments and text (RC1 location 591402 holds ";"). Tags that cannot
        /// be read are treated as no tags and traced once per object, so one bad row cannot fail drawing or a refresh
        /// (same rule as AnnotationVizLib's ObjAttribute.Parse, Viking dev 9b2ffc1b).
        /// </remarks>
        public static List<ObjAttribute> Parse(string serverXml, string kind = null, long? id = null)
        {
            if (serverXml is null)
                return [];

            try
            {
                return serverXml.StartsWith("<")
                    ? ObjAttribute.FromXml(serverXml)
                    : ObjAttribute.TagStringsToList(serverXml.Split(';'));
            }
            catch (System.Xml.XmlException e)
            {
                string who = id.HasValue ? $"{kind ?? "object"} {id.Value}" : (kind ?? "an object without an ID");
                if (LoggedUnreadable.TryAdd(who, 0))
                    System.Diagnostics.Trace.TraceWarning($"Ignoring unreadable tags on {who}: {e.Message}");
                return [];
            }
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> LoggedUnreadable = new();

        private static List<ObjAttribute> FromXml(string XMLString)
        {
            System.Xml.Linq.XDocument doc = System.Xml.Linq.XDocument.Load(new StringReader(XMLString));

            XElement structureElem = doc.Element("Structure");
            if (structureElem is null)
                return [];

            return ObjAttribute.ElementToAttribs(structureElem);

        }

        private static List<ObjAttribute> ElementToAttribs(XElement structureElem)
        {
            List<ObjAttribute> listAttrib = [];
            foreach (XElement attribElem in structureElem.Elements("Attrib"))
            {
                XAttribute nameAttr = attribElem.Attribute("Name");
                if (nameAttr is null || string.IsNullOrEmpty(nameAttr.Value))
                    continue;

                ObjAttribute a = new()
                {
                    Name = nameAttr.Value
                };
                if (attribElem.Attribute("Value") != null)
                {
                    a.Value = attribElem.Attribute("Value").Value;
                }

                a.Owner = attribElem.Attribute("Owner")?.Value;

                listAttrib.Add(a);
            }

            listAttrib.Sort();

            return listAttrib;
        }

        public static List<ObjAttribute> TagStringsToList(IEnumerable<string> tags)
        {
            if (tags is null)
                return [];

            List<ObjAttribute> listTags = [];

            foreach (string tagString in tags)
            {
                ObjAttribute tag = new();
                string trimmedTag = tagString.Trim();
                string key = trimmedTag;

                //Do not include empty keys
                if (key.Length == 0)
                    continue;

                string value = "";
                int iEquals = trimmedTag.IndexOf("=");
                if (iEquals >= 0)
                {
                    key = trimmedTag.Substring(0, iEquals);
                    value = trimmedTag.Substring(iEquals + 1);

                    tag.Name = key.Trim();
                    tag.Value = value.Trim();
                }
                else
                {
                    tag.Name = key;
                    tag.Value = value;
                }

                listTags.Add(tag);
            }

            listTags.Sort();

            return listTags;
        }

        public int CompareTo(ObjAttribute other)
        {
            int compval = String.Compare(this.Name, other.Name);
            if (compval == 0)
                return String.Compare(this.Value, other.Value);
            else
                return compval;
        }

        public int CompareTo(string other) => String.Compare(this.Name, other);

        public static bool operator ==(ObjAttribute A, ObjAttribute B)
        {
            bool ANull = A is null;
            bool BNull = B is null;
            if (ANull && BNull)
                return true;
            if (ANull || BNull)
                return false;

            return String.Compare(A.Name, B.Name) == 0;
        }

        public static bool operator !=(ObjAttribute A, ObjAttribute B)
        {
            bool ANull = A is null;
            bool BNull = B is null;
            if (ANull && BNull)
                return false;
            if (ANull || BNull)
                return true;

            return String.Compare(A.Name, B.Name) != 0;
        }

        public override bool Equals(object obj)
        {
            if (obj is String s)
                return this.Name == s;

            if (obj is not ObjAttribute Other)
                return false;

            return Other.Name == this.Name;
        }

        public bool Equals(string other) => this.Name == other;

        public override int GetHashCode() => this.Name.GetHashCode();
    }

}
