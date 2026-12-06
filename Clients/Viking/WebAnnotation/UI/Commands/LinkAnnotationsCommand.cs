using Geometry;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using RoundLineCode;
using SqlGeometryUtils;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Forms;
using Viking.AnnotationServiceTypes.Interfaces;
using VikingXNAGraphics;
using VikingXNAWinForms;
using WebAnnotation.UI;
using WebAnnotation.ViewModel;
using WebAnnotationModel;

using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace WebAnnotation.UI.Commands
{
    internal class LinkAnnotationsCommand(Viking.UI.Controls.SectionViewerControl parent,
                                           LocationObj existingLoc) : AnnotationCommandBase(parent), Viking.Common.IHelp, Viking.Common.IObservableHelp
    {
        /// <summary>Shown after "Active command" in the help window.</summary>
        public override string Purpose => "Link annotations";

        private readonly LocationObj OriginObj = existingLoc;

        /// <summary>
        /// Where the origin of the line used for rendering UI feedback is
        /// </summary>
        private readonly Geometry.Vector2 OriginPosition = GetOriginForLocation(existingLoc);
        private LocationObj? NearestTarget = null;

        /// <summary>
        /// For UI feedback this records the bounding box of the nearest target as it appears on the screen.
        /// Adjacent locations often do not display exactly where they are located so this is a quick way
        /// of tracking where the user is seeing the adjacent location rendered so we can draw a line to it.
        /// </summary>
        private Geometry.Rectangle NearestTargetBoundingBox = default;

        /// <summary>
        /// The annotation under the mouse when the link to it is refused, and why (<see cref="StructureLinkViewModelBase.LinkRefusal"/>).
        /// The line to it is drawn red with the reason beside it, and releasing over it says why (review q000900, James,
        /// 2026-12-06: refusals used to look like empty space).
        /// </summary>
        private LocationObj? RefusedTarget = null;
        private string? RefusalReason = null;
        private LabelView? refusalLabel = null;

        public Viking.Common.HelpEntry[] Help => [
            Viking.Common.HelpEntry.Text("A red line means that annotation cannot be linked; the reason is shown beside it"),
            Viking.Common.HelpEntry.For(Viking.Common.HelpInput.LeftDrag, "Link locations to indicate morphological connection",
                where: "release over annotation from the same structure"),
            Viking.Common.HelpEntry.For(Viking.Common.HelpInput.LeftDrag,
                "Link structures to indicate relationship connection, for example Pre- & Post- Synaptic densities",
                where: "release over annotation from different structure"),
            .. KeyHelp];

        public ObservableCollection<Viking.Common.HelpEntry> ObservableHelp => new(Help);

        /// <summary>Where the feedback line starts: the middle point of a line or curve as drawn, else the location's volume centre.</summary>
        private static Geometry.Vector2 GetOriginForLocation(LocationObj obj)
        {
            if (obj.VolumeGeometry() is not Viking.VolumeModel.LocationVolumeGeometry geometry)
                return obj.Position;

            return obj.TypeCode switch
            {
                LocationType.OPENCURVE or LocationType.POLYLINE => Midpoint(geometry.Shape.ToPoints()),
                _ => geometry.Center,
            };
        }

        private static Geometry.Vector2 Midpoint(Geometry.Vector2[] array)
        {
            int i = array.Length / 2;
            return array[i];
        }

        public static IViewLocation FindBestLinkCandidate(SectionAnnotationsView sectionView, Geometry.Vector2 WorldPos, LocationObj OriginObj, out Geometry.Rectangle rectBestMatchBBox)
        {
            if (sectionView is null)
            {
                throw new ArgumentNullException(nameof(sectionView));
            }

            if (OriginObj is null)
            {
                throw new ArgumentNullException(nameof(OriginObj));
            }

            rectBestMatchBBox = default;
            List<HitTestResult> listInitialHitTestResults = [.. sectionView.GetAnnotations(WorldPos).Where(ht => ht.obj != null)];
            List<HitTestResult> listHitTestResults = listInitialHitTestResults.ExpandICanvasViewContainers(WorldPos);

            //Find locations that are not equal to our origin location
            listHitTestResults = [.. listHitTestResults.Where(hr =>
            {
                if (hr.obj is not IViewLocation loc)
                {
                    return false;
                }

                return loc.ID != OriginObj.ID && !OriginObj.Links.Contains(loc.ID);
            })];

            IViewLocation? nearestVisible = null;
            HitTestResult BestMatch = listHitTestResults.NearestObjectOnCurrentSectionThenAdjacent((int)OriginObj.Z);
            if (BestMatch?.obj is IViewLocation bestViewLocMatch)
            {
                nearestVisible = bestViewLocMatch;
                rectBestMatchBBox = BestMatch.obj.BoundingBox;
            }

            return nearestVisible;
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="WorldPos"></param>
        /// <param name="candidateBoundingBox">The bounding box of the candidate we selected, used to improve UI feedback</param>
        /// <returns>The identity of the best candidate</returns>
        protected IViewLocation FindBestLinkCandidate(Geometry.Vector2 WorldPos, out Geometry.Rectangle candidateBoundingBox)
        {
            candidateBoundingBox = default;
            SectionAnnotationsView sectionView = AnnotationOverlay.GetAnnotationsForSection(Parent.Section.Number);
            return sectionView is null ? null : FindBestLinkCandidate(sectionView, WorldPos, OriginObj, out candidateBoundingBox);
        }

        protected override void OnMouseMove(object sender, MouseEventArgs e)
        {
            Geometry.Vector2 WorldPos = Parent.ScreenToWorld(e.X, e.Y);

            IViewLocation nearestVisible = FindBestLinkCandidate(WorldPos, out Geometry.Rectangle boundingBox);
            NearestTarget = TrySetTarget(nearestVisible, boundingBox);

            base.OnMouseMove(sender, e);
            Parent.Invalidate();
        }

        /// <summary>
        /// Returns the same object if it is a valid target to create a link against.  Otherwise NULL
        /// </summary>
        /// <param name="NearestTarget"></param>
        /// <returns></returns>
        private LocationObj? TrySetTarget(IViewLocation nearest, in Geometry.Rectangle targetBoundingRect)
        {
            RefusedTarget = null;
            RefusalReason = null;
            if (nearest != null)
            {
                LocationObj nearest_target = Store.Locations[nearest.ID];
                LocationObj result = TrySetTarget(nearest_target);
                NearestTargetBoundingBox = targetBoundingRect;
                return result;
            }

            return null;
        }


        /// <summary>
        /// Returns the same object if it is a valid target to create a link against. Otherwise null, and a refused target
        /// is kept in <see cref="RefusedTarget"/> with its <see cref="RefusalReason"/>.
        /// </summary>
        private LocationObj? TrySetTarget(LocationObj nearest_target)
        {
            if (nearest_target is null)
            {
                return null;
            }

            string? refusal = StructureLinkViewModelBase.LinkRefusal(nearest_target, OriginObj);
            if (refusal is null)
            {
                return nearest_target;
            }

            RefusedTarget = nearest_target;
            RefusalReason = refusal;
            return null;
        }

        protected override void OnMouseUp(object sender, MouseEventArgs e)
        {
            //Figure out if we've clicked another structure and create the structure
            if (e.Button.Left())
            {
                Geometry.Vector2 WorldPos = Parent.ScreenToWorld(e.X, e.Y);

                //Find if we are close enough to a location to "snap" the line to the target
                IViewLocation nearest = FindBestLinkCandidate(WorldPos, out Geometry.Rectangle boundingBox);
                NearestTarget = TrySetTarget(nearest, boundingBox);

                if (NearestTarget is null)
                {
                    string? refusal = RefusedTarget is null ? null : RefusalReason;
                    Deactivated = true;
                    if (refusal is not null)
                    {
                        MessageBox.Show(Parent, "No link was made: " + refusal + ".", "Link refused",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }

                    return;
                }

                if (LocationLinkView.IsValidLocationLinkTarget(NearestTarget, OriginObj))
                {
                    try
                    {
                        Store.LocationLinks.CreateLink(OriginObj.ID, NearestTarget.ID);
                    }
                    catch (Exception except)
                    {
                        ExceptionReport.Show("Could not create link between locations.", except);
                    }
                    finally
                    {
                        Deactivated = true;
                    }
                }
                else if (StructureLinkViewModelBase.IsValidStructureLinkTarget(NearestTarget, OriginObj))
                {
                    try
                    {
                        bool Bidirectional = NearestTarget.Parent.Type.ID == OriginObj.Parent.Type.ID;
                        StructureLinkObj linkStruct = new(OriginObj.ParentID.Value, NearestTarget.ParentID.Value, Bidirectional);
                        linkStruct = Store.StructureLinks.Create(linkStruct);
                    }
                    catch (Exception except)
                    {
                        ExceptionReport.Show("Could not create link between structures.", except);
                    }
                    finally
                    {
                        Deactivated = true;
                    }

                    //HACK: This updates the UI to show the new structure link.  It should be automatic, but force it for now...
                    //sectionAnnotations.AddStructureLinks(OriginObj.Parent);
                    //sectionAnnotations.AddStructureLinks(NearestTarget.Parent);
                }
                else
                {
                    Deactivated = true;
                    return;
                }

                Execute();
            }

            base.OnMouseUp(sender, e);
        }

        protected override void Execute()
        {
            try
            {
            }
            catch (ArgumentOutOfRangeException)
            {
                MessageBox.Show("The chosen point is outside mappable volume space, location not created", "Recoverable Error");
            }

            base.Execute();
        }

        private static readonly Color invalidTarget = new(255,
                                            0,
                                            64,
                                            0.5f);
        private static readonly Color validTarget = new(0,
                                255,
                                0,
                                128);
        private static readonly Color noTarget = new(Color.White.R,
                                    Color.White.G,
                                    Color.White.B,
                                    0.5f);
        private static readonly string? InvalidTargetStyle = null;
        private static readonly string? LocationLinkStyle = null;
        private static readonly string StructureLinkStyle = "AnimatedLinear";

        private double LineRadiusForLocationLink() => OriginObj.Radius / 6.0;
        private double LineRadiusForStructureLink()
        {
            if (NearestTarget is null)
            {
                return OriginObj.Radius;
            }

            return Math.Min(OriginObj.Radius, NearestTarget.Radius);
        }

        public override void OnDraw(GraphicsDevice graphicsDevice, VikingXNA.Scene scene, BasicEffect basicEffect)
        {
            if (oldMouse is null)
            {
                return;
            }

            Vector3 target;
            if (NearestTarget != null || RefusedTarget != null)
            {
                //Snap the line to a nearby target if it exists
                Geometry.Vector2 targetPos = NearestTargetBoundingBox.Center; //GetOriginForLocation(NearestTarget);

                target = new Vector3((float)targetPos.X, (float)targetPos.Y, 0f);
            }
            else
            {
                //Otherwise use the old mouse position
                target = new Vector3((float)oldWorldPosition.X, (float)oldWorldPosition.Y, 0f);
            }

            Color lineColor = noTarget;
            string? lineStyle = null;
            double lineRadius = LineRadiusForLocationLink();
            bool UseLumaLineManager = false;

            if (RefusedTarget != null)
            {
                lineColor = invalidTarget;
                lineStyle = InvalidTargetStyle;
                lineRadius = LineRadiusForLocationLink();
                UseLumaLineManager = true;
            }
            else if (NearestTarget != null)
            {
                if (LocationLinkView.IsValidLocationLinkTarget(NearestTarget, OriginObj))
                {
                    lineColor = validTarget;
                    lineStyle = LocationLinkStyle;
                    lineRadius = LineRadiusForLocationLink();
                    UseLumaLineManager = true;
                }
                else if (StructureLinkViewModelBase.IsValidStructureLinkTarget(NearestTarget, OriginObj))
                {
                    lineColor = validTarget;
                    lineStyle = StructureLinkStyle;
                    lineRadius = LineRadiusForStructureLink();
                    UseLumaLineManager = false;
                }
                else
                {
                    lineColor = invalidTarget;
                    lineStyle = InvalidTargetStyle;
                    lineRadius = LineRadiusForLocationLink();
                    UseLumaLineManager = true;
                }
            }

            RoundLine lineToParent = new((float)OriginPosition.X,
                                                   (float)OriginPosition.Y,
                                                   target.X,
                                                   target.Y);

            float Time = (float)TimeSpan.FromTicks(DateTime.Now.Ticks - DateTime.Today.Ticks).TotalSeconds;
            RoundLineManager lineManager = UseLumaLineManager ? Parent.LumaOverlayLineManager : Parent.LineManager;
            lineColor = UseLumaLineManager ? lineColor.ConvertToHCL() : lineColor;
            lineManager.Draw(lineToParent,
                                    (float)(lineRadius),
                                    lineColor,
                                    basicEffect.View * basicEffect.Projection,
                                    Time,
                                    lineStyle);

            if (RefusedTarget != null && RefusalReason != null)
            {
                // Beside the target, in screen-sized text, so the reason is read where the user is looking.
                refusalLabel ??= new LabelView("", Geometry.Vector2.Zero, Color.White, Alignment.CenterCenter, Anchor.CenterCenter, scaleFontWithScene: true);
                refusalLabel.Text = "Cannot link: " + RefusalReason;
                refusalLabel.FontSize = 16 * scene.Camera.Downsample;
                refusalLabel.Position = new Geometry.Vector2(target.X, target.Y - (24 * scene.Camera.Downsample));
                LabelView.Draw(Parent.spriteBatch, Parent.fontArial, scene, [refusalLabel]);
            }


            base.OnDraw(graphicsDevice, scene, basicEffect);
        }
    }
}
