using System;
using System.Linq;

namespace AnnotationService.Types
{
    public static class StructureTypeExtensions
    {
        private static PermittedStructureLink[] PopulateLinks(ConnectomeDataModel.StructureType typeObj)
        {
            if (!(typeObj.SourceOfLinks.Any() || typeObj.TargetOfLinks.Any()))
                return null;

            PermittedStructureLink[] _Links = new PermittedStructureLink[typeObj.SourceOfLinks.Count + typeObj.TargetOfLinks.Count];

            int i = 0;
            foreach (ConnectomeDataModel.PermittedStructureLink link in typeObj.SourceOfLinks)
            {
                _Links[i] = link.Create();
                i++;
            }

            foreach (ConnectomeDataModel.PermittedStructureLink link in typeObj.TargetOfLinks)
            {
                _Links[i] = link.Create();
                i++;
            }

            return _Links;
        }

        public static StructureType Create(this ConnectomeDataModel.StructureType type)
        {
            StructureType st = new()
            {
                ID = type.ID,
                ParentID = type.ParentID,
                Name = type.Name.Trim()
            };


            if (type.Notes != null)
                st.Notes = type.Notes.TrimEnd();
            st.MarkupType = type.MarkupType;

            st.Tags = type.Tags is null ? [] : type.Tags.Split(';');

            st.StructureTags = type.StructureTags is null ? [] : type.StructureTags.Split(';');

            st.Abstract = type.Abstract;
            st.Color = type.Color;
            st.Code = type.Code;
            st.HotKey = type.HotKey.Length > 0 ? type.HotKey[0] : '\0';
            st.PermittedLinks = PopulateLinks(type);
            st.Username = type.Username?.Trim();
            st.Obsolete = type.Obsolete;

            return st;
        }

        public static void Sync(this StructureType st, ConnectomeDataModel.StructureType type)
        {

            type.ParentID = st.ParentID;
            type.Name = st.Name;
            type.Notes = st.Notes;
            type.MarkupType = st.MarkupType;

            // Every tag is kept: the old loops assigned instead of appending, so a save kept only the last tag and emptied
            // the structure tags.
            type.Tags = JoinTags(st.Tags);
            type.StructureTags = JoinTags(st.StructureTags);
            type.Abstract = st.Abstract;
            type.Color = st.Color;
            type.Code = st.Code;
            type.HotKey = st.HotKey.ToString();
        }

        /// <summary>
        /// The stored form of a tag list, read back by <see cref="Create"/> with <c>Split(';')</c>; empty entries are dropped.
        /// </summary>
        internal static string JoinTags(string[] tags) =>
            tags is null ? "" : string.Join(";", tags.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()));

        /// <summary>
        /// True when <paramref name="caller"/> created the type: <c>Username</c> is set when a type is inserted and never
        /// changed afterwards (review q001403/q001984: reviewers and the creator may change a type). On types saved before
        /// this rule it holds the last editor, who counts as the creator.
        /// </summary>
        internal static bool IsCreatedBy(this ConnectomeDataModel.StructureType type, string caller) =>
            !string.IsNullOrWhiteSpace(caller) && type.Username is not null &&
            string.Equals(type.Username.Trim(), caller.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
