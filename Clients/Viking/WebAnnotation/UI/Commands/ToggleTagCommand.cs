using System;
using System.Collections.Generic;
using System.ServiceModel;
using WebAnnotationModel;

namespace WebAnnotation.UI.Commands
{
    internal class ToggleStructureTag(Viking.UI.Controls.SectionViewerControl parent,
        StructureObj structure,
        string tag, string value) : Viking.UI.Commands.Command(parent)
    {
        private readonly StructureObj target = structure;
        private readonly string tag = tag;
        private readonly string value = value;

        public override void OnActivate() => Parent.BeginInvoke((Action)Execute);

        protected override void Execute()
        {
            target.ToggleAttribute(tag, value);

            if (!AnnotationOverlay.SaveStructuresWithMessageBoxOnError())
                target.ToggleAttribute(tag, value);

            base.Execute();
        }
    }

    internal class ToggleLocationTag(Viking.UI.Controls.SectionViewerControl parent,
        LocationObj loc,
        string tag, string value) : Viking.UI.Commands.Command(parent)
    {
        private readonly LocationObj target = loc;
        private readonly string tag = tag;
        private readonly string value = value;

        public override void OnActivate() => Parent.BeginInvoke((Action)Execute);

        protected override void Execute()
        {
            target.ToggleAttribute(tag, value);
            if (!AnnotationOverlay.SaveLocationsWithMessageBoxOnError())
                target.ToggleAttribute(tag, value);

            base.Execute();
        }
    }

    /// <summary>A tag hotkey with <c>Values</c>: moves the structure's tag one value along, recording who set it; a failed
    /// save puts the tags back.</summary>
    internal class CycleStructureTag(Viking.UI.Controls.SectionViewerControl parent,
        StructureObj structure,
        string tag, IReadOnlyList<string> values, string owner) : Viking.UI.Commands.Command(parent)
    {
        public override void OnActivate() => Parent.BeginInvoke((Action)Execute);

        protected override void Execute()
        {
            List<ObjAttribute> before = [.. structure.Attributes];
            structure.CycleAttribute(tag, values, owner);

            if (!AnnotationOverlay.SaveStructuresWithMessageBoxOnError())
                structure.Attributes = before;

            base.Execute();
        }
    }

    /// <summary>A tag hotkey with <c>Values</c>: moves the location's tag one value along, recording who set it; a failed
    /// save puts the tags back.</summary>
    internal class CycleLocationTag(Viking.UI.Controls.SectionViewerControl parent,
        LocationObj loc,
        string tag, IReadOnlyList<string> values, string owner) : Viking.UI.Commands.Command(parent)
    {
        public override void OnActivate() => Parent.BeginInvoke((Action)Execute);

        protected override void Execute()
        {
            List<ObjAttribute> before = [.. loc.Attributes];
            loc.CycleAttribute(tag, values, owner);

            if (!AnnotationOverlay.SaveLocationsWithMessageBoxOnError())
                loc.Attributes = before;

            base.Execute();
        }
    }
}
