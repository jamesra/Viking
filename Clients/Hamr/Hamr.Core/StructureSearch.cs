using AnnotationVizLib.OData;
using Microsoft.OData.Client;
using ODataClient.ConnectomeDataModel;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Hamr.Core
{
    /// <summary>A labelled top-level structure, such as a cell.</summary>
    public sealed record LabelledStructure(ulong ID, string Label, string Type);

    /// <summary>
    /// What a person typed to say which structures to mesh.  The rules are those of the Viking data export page and of
    /// other connectome viewers, so a list that works there works here:
    /// <list type="bullet">
    /// <item><c>180</c>, <c>180-185</c>: IDs and ranges, separated by spaces, commas, semicolons or lines.</item>
    /// <item><c>CBb3</c>: every label that contains the text.</item>
    /// <item><c>CBb?</c>, <c>CB*n</c>: the whole label, where ? is one character and * any number.</item>
    /// <item><c>"CBb3"</c>: exactly that label.</item>
    /// <item><c>/^CBb[34]$/</c>: a regular expression.</item>
    /// </list>
    /// Labels never depend on case, and are separated by commas, semicolons or lines, because they can hold spaces.
    /// </summary>
    public sealed partial class StructureSearch
    {
        readonly List<(string Text, Regex Pattern)> _labels = [];

        StructureSearch() { }

        /// <summary>IDs typed as numbers or ranges.</summary>
        public List<ulong> IDs { get; } = [];

        /// <summary>True when the volume's labels are needed to know which structures are meant.</summary>
        public bool HasLabels => _labels.Count > 0;

        /// <summary>The label searches as typed.</summary>
        public IEnumerable<string> LabelTexts => _labels.Select(l => l.Text);

        /// <exception cref="ArgumentException">An entry cannot be read; the message says which and why.</exception>
        public static StructureSearch Parse(string text)
        {
            StructureSearch search = new();
            foreach (Match entry in EntryPattern().Matches(text ?? ""))
            {
                string typed = entry.Value.Trim();
                if (typed.Length == 0)
                    continue;

                if (IDListPattern().IsMatch(typed))
                    search.IDs.AddRange(MeshingOptions.InputParameterListToIDs(
                        RangeDashPattern().Replace(typed, "-").Split((char[])null, StringSplitOptions.RemoveEmptyEntries), "structure ID", MeshingOptions.MaxWindowRangeLength));
                else if (File.Exists(typed))
                    search.IDs.AddRange(MeshingOptions.InputParameterListToIDs(typed, "structure ID", MeshingOptions.MaxWindowRangeLength));
                else
                    search._labels.Add((typed, LabelPattern(typed)));
            }

            return search;
        }

        /// <summary>The structures whose label fits at least one of the label searches, by label and then ID.</summary>
        public List<LabelledStructure> Match(IEnumerable<LabelledStructure> structures) =>
            [.. structures.Where(s => _labels.Any(l => l.Pattern.IsMatch(s.Label)))
                .OrderBy(s => s.Label, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.ID)];

        /// <summary>The label searches that fit none of <paramref name="structures"/>.</summary>
        public List<string> Unmatched(IReadOnlyCollection<LabelledStructure> structures) =>
            [.. _labels.Where(l => !structures.Any(s => l.Pattern.IsMatch(s.Label))).Select(l => l.Text)];

        /// <summary>
        /// Every top-level structure of the volume that has a label.  Child structures, such as synapses, are meshed with
        /// the cell they belong to and are not searched, as on the export page.
        /// </summary>
        public static Task<List<LabelledStructure>> LoadLabelsAsync(Uri endpoint, CancellationToken cancellationToken = default) => Task.Run(() =>
        {
            Container container = new(endpoint);
            DataServiceQuery<Structure> structures = container.Structures
                .AddQueryOption("$filter", "ParentID eq null and Label ne null").AddQueryOption("$select", "ID,Label,TypeID");
            DataServiceQuery<StructureType> types = container.StructureTypes.AddQueryOption("$select", "ID,Name");

            Dictionary<long, string> typeNames = ODataMorphologyFactory.ExecuteAllPagesWithRetry(container, types, cancellationToken)
                .ToDictionary(t => t.ID, t => t.Name?.Trim());
            return ODataMorphologyFactory.ExecuteAllPagesWithRetry(container, structures, cancellationToken)
                .Where(s => !string.IsNullOrWhiteSpace(s.Label))
                .Select(s => new LabelledStructure((ulong)s.ID, s.Label.Trim(), typeNames.GetValueOrDefault(s.TypeID) ?? ""))
                .ToList();
        }, cancellationToken);

        static Regex LabelPattern(string typed)
        {
            string inner = typed.Length > 2 ? typed[1..^1] : "";
            if (inner.Length > 0 && typed[0] == '/' && typed[^1] == '/')
            {
                try
                {
                    return Compile(inner);
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
                {
                    throw new ArgumentException($"{typed} is not a regular expression Hamr can use: {ex.Message}", ex);
                }
            }

            if (inner.Length > 0 && typed[0] == '"' && typed[^1] == '"')
                return Compile($"^{Regex.Escape(inner.Trim())}$");

            string escaped = Regex.Escape(typed);
            return typed.AsSpan().ContainsAny('*', '?')
                ? Compile($"^{escaped.Replace(@"\*", ".*").Replace(@"\?", ".")}$")
                : Compile(escaped);
        }

        //NonBacktracking keeps the time proportional to the label's length, whatever expression is typed.
        static Regex Compile(string pattern) =>
            new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

        /// <summary>One entry: a /regular expression/ or a "label", which may hold separators, or text up to a separator.</summary>
        [GeneratedRegex("""(?<=^|[,;\n])\s*(?:/(?:\\.|[^/\r\n])+/|"[^"\r\n]+")\s*(?=$|[,;\r\n])|[^,;\r\n]+""")]
        private static partial Regex EntryPattern();

        /// <summary>Numbers and ranges only.  Word processors turn the hyphen of a range into a longer dash.</summary>
        [GeneratedRegex(@"^[0-9]+(?:\s*[-\u2013\u2014]\s*[0-9]+)?(?:\s+[0-9]+(?:\s*[-\u2013\u2014]\s*[0-9]+)?)*$")]
        private static partial Regex IDListPattern();

        [GeneratedRegex(@"\s*[-\u2013\u2014]\s*")]
        private static partial Regex RangeDashPattern();
    }
}
