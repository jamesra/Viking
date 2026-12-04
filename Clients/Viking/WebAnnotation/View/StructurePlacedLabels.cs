using Geometry;
using Microsoft.Xna.Framework;
using System.Collections.Generic;
using System.Linq;
using VikingXNAGraphics;
using WebAnnotationModel;

namespace WebAnnotation.View
{
    /// <summary>
    /// Renders labels for a Structure along a run of a polygon, one row per <see cref="LabelPlacement.RowCenters"/> entry,
    /// rotated with the run. Built in two steps so the rows <see cref="LabelLayout.Fit(LabelContent, double)"/> measured are the rows placed:
    /// construct, pass <see cref="Content"/> to the layout, then <see cref="Place"/> the result.
    /// </summary>
    public class StructurePlacedLabels : StructureLabelsBase
    {
        private readonly IReadOnlyList<(LabelRowKind Kind, string Text, double Scale)> LabelRows;
        private LabelPlacement Placement;

        public override double DefaultFontSize => Placement.FontSize;

        protected override double IDLineWidth => Placement.MaxLineWidth;

        public StructurePlacedLabels(LocationObj obj, bool ShowAttributeLabels = true) : base(obj, ShowAttributeLabels)
        {
            LabelRows = Rows(obj, ShowAttributeLabels, eyeRow: WebAnnotation.Global.AnnotationSettings.PenHideButtonsEnabled);
        }

        private (Geometry.Vector2 Center, double Radius)? eyeSpot;

        /// <inheritdoc />
        internal override (Geometry.Vector2 Center, double Radius)? EyeRowSpot => eyeSpot;

        /// <summary>
        /// What the label must hold: its rows measured in the default font (the eye row is as wide as the eye), and the
        /// counts of links to sections above and below.
        /// </summary>
        public LabelContent Content(int upCount, int downCount) =>
            new([.. LabelRows.Select(r => new LabelRow(
                r.Kind == LabelRowKind.Eye ? 2 * EyeRowRadiusFraction : LabelMetrics.UnitWidth(r.Text), r.Scale))], upCount, downCount);

        /// <summary>The eye's centre and radius in a placement of <see cref="Content"/>: its row's centre, sized to the row.</summary>
        internal (Geometry.Vector2 Center, double Radius)? EyeSpotIn(LabelPlacement placement)
        {
            for (int i = 0; i < LabelRows.Count; i++)
            {
                if (LabelRows[i].Kind == LabelRowKind.Eye)
                    return (placement.RowCenters[i], placement.FontSize * LabelRows[i].Scale * EyeRowRadiusFraction);
            }

            return null;
        }

        /// <summary>Creates the row views at a run placement that <see cref="LabelLayout.Fit(LabelContent, double)"/> made from <see cref="Content"/>.</summary>
        public void Place(LabelPlacement placement)
        {
            Placement = placement;
            StructureLabelView = null;
            StructureAttributeView = null;
            ParentStructureLabelView = null;
            eyeSpot = EyeSpotIn(placement);

            for (int i = 0; i < LabelRows.Count; i++)
            {
                if (LabelRows[i].Kind == LabelRowKind.Eye)
                    continue;

                LabelView view = new(LabelRows[i].Text, placement.RowCenters[i], fontSize: DefaultFontSize * LabelRows[i].Scale)
                {
                    Outlined = true,
                    Rotation = (float)placement.Angle,
                    MaxLineWidth = placement.MaxLineWidth
                };

                switch (LabelRows[i].Kind)
                {
                    case LabelRowKind.StructureLabel:
                        StructureLabelView = view;
                        break;
                    case LabelRowKind.Tags:
                        StructureAttributeView = view;
                        break;
                    case LabelRowKind.ID:
                        view._Color = IDColor;
                        StructureIDLabelView = view;
                        break;
                    case LabelRowKind.Parent:
                        view._Color = Color.Red;
                        ParentStructureLabelView = view;
                        break;
                }
            }

            RecordTargets();
        }
    }
}
