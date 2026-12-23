using System;
using System.Collections.Generic;
using System.Linq;
using Viking.UI.WPF.Models;
using Viking.UI.WPF.ViewModels;

namespace Hamr
{
    /// <summary>One volume Identity lists for the signed-in user, under the organization it belongs to.</summary>
    internal sealed record MeshVolume(string Organization, VolumeInfo Info)
    {
        /// <summary>Shown in the volume list and typed to pick it.</summary>
        public string Name => Info.Name;

        public override string ToString() => Name;

        /// <summary>
        /// The volumes of Identity's organization tree, in its order.  A context without an OData service has no
        /// structures to mesh and is left out.
        /// </summary>
        public static List<MeshVolume> FromTree(IEnumerable<VolumeTreeNode> nodes) => [.. Flatten(nodes, "")];

        static IEnumerable<MeshVolume> Flatten(IEnumerable<VolumeTreeNode> nodes, string organization)
        {
            foreach (VolumeTreeNode node in nodes ?? [])
            {
                if (!string.IsNullOrWhiteSpace(node.Volume?.ODataEndpoint))
                    yield return new MeshVolume(organization, node.Volume);

                foreach (MeshVolume child in Flatten(node.Children, node.Name))
                    yield return child;
            }
        }

        /// <summary>The volume called <paramref name="name"/>, ignoring case; null when it is not in the list.</summary>
        public static MeshVolume Find(IEnumerable<MeshVolume> volumes, string name) =>
            volumes.FirstOrDefault(v => string.Equals(v.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>Point a run at this volume: its OData service, its correction set and its name for Viking links.</summary>
        public void ApplyTo(HamrOptions options)
        {
            options.EndpointParam = Info.ODataEndpoint;
            options.VolumeName = Name;
            if (string.IsNullOrWhiteSpace(options.CorrectionVolume))
                options.CorrectionVolume = Info.AnnotationDatabaseName;
        }
    }
}
