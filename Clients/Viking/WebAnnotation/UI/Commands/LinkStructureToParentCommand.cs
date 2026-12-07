using Geometry;
using Microsoft.Xna.Framework.Graphics;
using RoundLineCode;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Forms;
using Viking.UI;
using VikingXNAGraphics;
using VikingXNAWinForms;
using WebAnnotation.View;
using WebAnnotationModel;

namespace WebAnnotation.UI.Commands
{
    /// <summary>
    /// Created after a location for a new structure has been determined, but we
    /// have to choose a parent for the new structure. 
    /// </summary>
    internal class LinkStructureToParentCommand : AnnotationCommandBase, Viking.Common.IObservableHelp, Viking.Common.IHelp
    {
        /// <summary>Shown after "Active command" in the help window.</summary>
        public override string Purpose => "Set parent structure";

        /// <summary>
        /// New Locations position in world space
        /// </summary>
        private Geometry.Vector2 transformedPos;

        /// <summary>The volume radius of the location being linked, drawn while it has no view.</summary>
        private readonly double transformedRadius;
        private readonly StructureObj putativeStruct;
        private readonly LocationObj putativeLoc;
        private LocationObj? nearestParent;
        private readonly LocationCanvasView locView;
        private Microsoft.Xna.Framework.Color linecolor;
        private CurveLabel? labelView = null;

        /// <summary>
        /// True for Change Parent on a saved structure: choosing saves the new parent at once. False when the structure is
        /// new and its creator saves it.
        /// </summary>
        private readonly bool reparent;

        /// <summary>
        /// The location under the mouse whose structure cannot be the parent, and why (<see cref="ParentStructureRule"/>);
        /// the line to it is drawn red with the reason beside it.
        /// </summary>
        private LocationObj? refusedParent;
        private string? refusal;
        private LabelView? refusalLabel;

        private static readonly Microsoft.Xna.Framework.Color RefusedLineColor = new(255, 0, 64, 128);

        public Viking.Common.HelpEntry[] Help => [
            Viking.Common.HelpEntry.Text("Only a structure of the right type can be the parent; a red line shows why another cannot"),
            Viking.Common.HelpEntry.For(Viking.Common.HelpInput.LeftDrag, "Set annotation's parent structure", where: "release over parent structure annotation"),
            Viking.Common.HelpEntry.For(Viking.Common.HelpInput.PenContact, "Set annotation's parent structure", where: "on parent structure annotation"),
            .. KeyHelp];

        public ObservableCollection<Viking.Common.HelpEntry> ObservableHelp => new(Help);

        public LinkStructureToParentCommand(Viking.UI.Controls.SectionViewerControl parent,
                                               StructureObj structure,
                                               LocationObj location)
            : base(parent)
        {

            putativeStruct = structure;
            putativeLoc = location;

            StructureTypeObj LocType = putativeStruct.Type;
            linecolor = LocType != null ? LocType.Color.ToXNAColor(0.5f) : Microsoft.Xna.Framework.Color.Green;

            //Transform the location position to the correct coordinates
            Viking.VolumeModel.LocationVolumeGeometry geometry = Viking.VolumeModel.LocationVolumeGeometry.For(putativeLoc, parent.Section.ActiveSectionToVolumeTransform);
            transformedPos = geometry.Center;
            transformedRadius = geometry.Radius;

            parent.Cursor = Cursors.Cross;

            double textHeight = location.Radius * 2;

            locView = AnnotationViewFactory.Create(putativeLoc, parent.Section.ActiveSectionToVolumeTransform);

        }

        /// <summary>Change Parent: picks a new parent for the saved <paramref name="structure"/> and saves it.</summary>
        public LinkStructureToParentCommand(Viking.UI.Controls.SectionViewerControl parent,
                                               StructureObj structure,
                                               LocationObj location,
                                               bool reparent)
            : this(parent, structure, location)
        {
            this.reparent = reparent;
        }

        protected LocationCanvasView NearestLocationToMouse(Geometry.Vector2 WorldPos)
        {
            List<HitTestResult> listHitTestResults = Overlay.GetAnnotations(WorldPos);

            //Find locations that are not equal to our origin location
            listHitTestResults = [.. listHitTestResults.Where(hr =>
            {
                if (hr.obj is not LocationCanvasView loc)
                {
                    return false;
                }

                return loc.ID != putativeLoc.ID && loc.ParentID != putativeStruct.ID;
            })];

            LocationCanvasView? nearestVisible = null;
            HitTestResult BestMatch = listHitTestResults.NearestObjectOnCurrentSectionThenAdjacent((int)putativeLoc.Z);
            if (BestMatch != null)
            {
                nearestVisible = BestMatch.obj as LocationCanvasView;
            }

            return nearestVisible;
        }

        protected override void OnMouseMove(object sender, MouseEventArgs e)
        {
            HandleInputMovement(e.X, e.Y);

            base.OnMouseMove(sender, e);

            Parent.Invalidate();
        }

        protected override void OnMouseDown(object sender, MouseEventArgs e)
        {
            //Figure out if we've clicked another structure and create the structure
            if (e.Button.Left())
            {
                if (HandleInputSelection(e.X, e.Y) == false)
                {
                    return;
                }
            }

            base.OnMouseDown(sender, e);
        }

        protected override void OnPenMove(object sender, PenEventArgs e)
        {
            HandleInputMovement(e.X, e.Y);

            base.OnPenMove(sender, e);

            Parent.Invalidate();
        }

        protected override void OnPenContact(object sender, PenEventArgs e)
        {
            //Figure out if we've clicked another structure and create the structure
            if (e.Erase == false)
            {
                if (HandleInputSelection(e.X, e.Y) == false)
                {
                    return;
                }
            }

            base.OnPenContact(sender, e);
        }

        protected void HandleInputMovement(int X, int Y)
        {
            Geometry.Vector2 WorldPos = Parent.ScreenToWorld(X, Y);
            LocationCanvasView nearest = NearestLocationToMouse(WorldPos);
            SetCandidate(nearest != null ? Store.Locations[nearest.ID] : null);
        }

        /// <summary>Sets <see cref="nearestParent"/> when its structure may be the parent, else <see cref="refusedParent"/> and <see cref="refusal"/>.</summary>
        private void SetCandidate(LocationObj? candidate)
        {
            nearestParent = null;
            refusedParent = null;
            refusal = null;
            if (candidate?.Parent is not StructureObj candidateStruct)
                return;

            string? why = ParentStructureRule.Refusal(putativeStruct, candidateStruct);
            if (why is null)
            {
                nearestParent = candidate;
            }
            else
            {
                refusedParent = candidate;
                refusal = why;
            }
        }

        protected bool HandleInputSelection(int X, int Y)
        {
            Geometry.Vector2 WorldPos = Parent.ScreenToWorld(X, Y);

            /*Check to see if we clicked a location*/
            LocationCanvasView loc = NearestLocationToMouse(WorldPos);
            if (loc is null)
            {
                return false;
            }

            SetCandidate(Store.Locations[loc.ID]);
            if (nearestParent?.Parent is not StructureObj newParent)
            {
                // Refused: say why and let the user choose again.
                if (refusal is not null)
                    MessageBox.Show(Parent, "That structure cannot be the parent: " + refusal + ".", "Parent refused", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }

            if (reparent)
            {
                Deactivated = true;
                if (putativeStruct.ParentID != newParent.ID)
                    SaveNewParent(newParent);
                return true;
            }

            putativeStruct.Parent = newParent;

            Deactivated = true;
            return true;
        }

        /// <summary>Change Parent: sets and saves the new parent, telling the user when the server does not confirm it.</summary>
        private void SaveNewParent(StructureObj newParent)
        {
            long? oldParentID = putativeStruct.ParentID;
            putativeStruct.Parent = newParent;
            // The structure store reports a failure by returning false (LastSaveFault), not by throwing.
            System.Exception ex = ViewModel.StructureDeletePrompt.SaveFailure(Store.Structures.Save, () => Store.Structures.LastSaveFault);
            if (ex is null)
            {
                System.Diagnostics.Trace.WriteLine($"Structure {putativeStruct.ID}: parent changed from {oldParentID} to {newParent.ID}", "WebAnnotation");
            }
            else
            {
                MessageBox.Show(Parent,
                    $"The server did not confirm the new parent of structure {putativeStruct.ID}, so it was probably not changed (it was #{oldParentID}).\n\n" +
                    "Check your network connection and that you may edit this structure, then try again.\n\n" + $"Details:\n{ex}",
                    "Parent not changed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        public override void OnDraw(GraphicsDevice graphicsDevice, VikingXNA.Scene scene, BasicEffect basicEffect)
        {
            if (oldMouse is null)
            {
                return;
            }

            if (locView != null)
            {
                LocationObjRenderer.DrawCanvasView(new LocationCanvasView[] { locView }, graphicsDevice, basicEffect, Parent.AnnotationOverlayEffect, Parent.LumaOverlayLineManager, Parent.LumaOverlayCurveManager, scene, (int)locView.Z);
            }
            else
            {
                GlobalPrimitives.DrawCircle(graphicsDevice, basicEffect, transformedPos, transformedRadius, linecolor);
            }

            Geometry.Vector2 target;
            if ((nearestParent ?? refusedParent) is LocationObj snapTo)
            {
                //Snap the line to a nearby target if it exists
                target = snapTo.VolumeCenter();
            }
            else
            {
                //Otherwise use the old mouse position
                target = oldWorldPosition;
            }

            bool refused = refusedParent is not null && refusal is not null;
            LineView line = new(transformedPos, target, 16.0, refused ? RefusedLineColor : Microsoft.Xna.Framework.Color.White, LineStyle.Tubular);

            RoundLineManager lineManager = VikingXNAGraphics.DeviceEffectsStore<LumaOverlayRoundLineManager>.TryGet(graphicsDevice);
            if (lineManager is null)
            {
                return;
            }

            if (labelView is null)
            {
                labelView = new CurveLabel(reparent ? "Select New Parent" : "Select Parent Structure",new Geometry.Vector2[] { transformedPos, target }, Microsoft.Xna.Framework.Color.Black, false, lineWidth: line.LineWidth, numInterpolations: 0);
            }
            else
            {
                labelView.ControlPoints = transformedPos.X < target.X ? [transformedPos, target] : [target, transformedPos];
            }

            labelView.Draw(graphicsDevice, scene.ViewProj, Parent.spriteBatch, Parent.fontArial, Parent.CurveManager);

            LineView.Draw(graphicsDevice, scene, lineManager, [line]);

            if (refused)
            {
                // Beside the refused parent, in screen-sized text, where the user is looking.
                refusalLabel ??= new LabelView("", Geometry.Vector2.Zero, Microsoft.Xna.Framework.Color.White, Alignment.CenterCenter, Anchor.CenterCenter, scaleFontWithScene: true);
                refusalLabel.Text = "Cannot be the parent: " + refusal;
                refusalLabel.FontSize = 16 * scene.Camera.Downsample;
                refusalLabel.Position = new Geometry.Vector2(target.X, target.Y - (24 * scene.Camera.Downsample));
                LabelView.Draw(Parent.spriteBatch, Parent.fontArial, scene, [refusalLabel]);
            }

            base.OnDraw(graphicsDevice, scene, basicEffect);
        }
    }
}
