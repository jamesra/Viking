using System.Collections.Generic;
using System.Linq;

namespace Viking.Identity.Server.WebManagement.Models
{
    /// <summary>The menu bar's search: the query and its matches, grouped by type.</summary>
    public class SearchViewModel
    {
        /// <summary>Most matches shown for one type.</summary>
        public const int MaxPerType = 50;

        public string Query { get; set; }

        /// <summary>Groups in the menu's order; only types with matches.</summary>
        public List<SearchResultGroup> Groups { get; } = new List<SearchResultGroup>();

        public int Count => Groups.Sum(g => g.Items.Count);
    }

    public class SearchResultGroup
    {
        /// <summary>Plural glossary name, e.g. "Annotated Volumes".</summary>
        public string Heading { get; set; }

        public string Icon { get; set; }

        /// <summary>True when more than <see cref="SearchViewModel.MaxPerType"/> matched.</summary>
        public bool Truncated { get; set; }

        public List<SearchResult> Items { get; set; } = new List<SearchResult>();
    }

    /// <summary>One match: the object's name and its Details page. A volume has no page of its own; it lists the
    /// annotated volumes that use it.</summary>
    public class SearchResult
    {
        public string Name { get; set; }

        /// <summary>Muted text after the name (a user's user name), or null.</summary>
        public string Subtitle { get; set; }

        public string Controller { get; set; }

        public string Id { get; set; }

        /// <summary>For a volume: the annotated volumes that use it.</summary>
        public List<SearchResult> Children { get; set; }
    }
}
