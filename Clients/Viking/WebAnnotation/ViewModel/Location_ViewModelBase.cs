using Geometry;
using SqlGeometryUtils;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Viking.Common;
using Viking.Common.UI;
using Viking.VolumeModel;
using WebAnnotationModel;
using Viking.DependencyInjection;
using Viking.Services.Grpc;
using System.Linq;
using Microsoft.Xna.Framework;
using WebAnnotation.View;
using VikingXNAGraphics;
using WebAnnotation.UI.Commands.Segmentation;
using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace WebAnnotation.ViewModel
{
    public class Location_ViewModelBase : Viking.Objects.UIObjBase, IEqualityComparer<Location_ViewModelBase>, IEqualityComparer<LocationObj>, System.Windows.IWeakEventListener, IContextMenu
    {
        public readonly LocationObj modelObj;

        public Location_ViewModelBase(long LocationID)
        {
            modelObj = Store.Locations.GetObjectByID(LocationID);
            if (modelObj is null)
            {
                throw new ArgumentException($"Could not load location {LocationID} from store");
            }
        }

        [Column("ID")]
        public long ID => modelObj.ID;

        public override string ToString() => modelObj.ToString();

        public override int GetHashCode() => modelObj.GetHashCode();

        public override bool Equals(object obj)
        {
            Location_ViewModelBase? LocObj = obj as Location_ViewModelBase;
            if (LocObj != null)
            {
                return modelObj.Equals(LocObj.modelObj);
            }

            LocationObj? LocObj2 = obj as LocationObj;
            if (LocObj2 != null)
            {
                return modelObj.Equals(LocObj2);
            }

            return false;
        }

        public static bool operator ==(Location_ViewModelBase? A, object? B)
        {
            if (System.Object.ReferenceEquals(A, B))
            {
                return true;
            }

            if (A is not null)
            {
                return A.Equals(B);
            }

            return false;
        }

        public static bool operator !=(Location_ViewModelBase? A, object? B)
        {
            if (System.Object.ReferenceEquals(A, B))
            {
                return false;
            }

            if (A is not null)
            {
                return !A.Equals(B);
            }

            return true;
        }

        public string Label
        {
            get
            {
                if (Parent is null)
                {
                    return "";
                }

                if (Parent.Type is null)
                {
                    return "";
                }

                return Parent.Type.Code + " " + Parent.ID.ToString();
            }
        }

        public long? ParentID => modelObj.ParentID;

        private Structure? _Parent = null;

        private void ResetParentCache() => _Parent = null;

        public Structure Parent
        {
            get
            {
                if (modelObj.Parent is null)
                {
                    return null;
                }

                _Parent ??= new Structure(modelObj.Parent);

                return _Parent;
            }
        }
        /*
        #region Weak Events
        private object EventsLock = new object();
        private bool EventsRegistered = false;
        internal void RegisterForLocationEvents()
        {
            if (EventsRegistered)
                return;

            lock (EventsLock)
            {
                if (EventsRegistered)
                    return;

                NotifyPropertyChangedEventManager.AddListener(this.modelObj, this);

                if (this.modelObj.Parent is null)
                {
                    Action<long> GetParent = delegate(long ParentID)
                    {
                        StructureObj parent = Store.Structures.GetObjectByID(ParentID, true);
                        if (parent != null)
                            NotifyPropertyChangedEventManager.AddListener(this.modelObj.Parent, this);
                    };

                    System.Threading.Tasks.Task.Run(() => GetParent(this.modelObj.ParentID.Value));
                    //AnnotationOverlay.CurrentOverlay.Parent.BeginInvoke(GetParent, new object[] { this.modelObj.ParentID.Value });
                }
                else
                    NotifyPropertyChangedEventManager.AddListener(this.modelObj.Parent, this);

                EventsRegistered = true;
            }
        }

        internal void DeregisterForLocationEvents()
        {
            if (!EventsRegistered)
                return;

            lock (EventsLock)
            {
                if (!EventsRegistered)
                    return;

                NotifyPropertyChangedEventManager.RemoveListener(this.modelObj, this);
                NotifyPropertyChangedEventManager.RemoveListener(this.modelObj.Parent, this);

                EventsRegistered = false;
            }
        }
        #endregion
        */
        #region IUIObject Members

        public override void Delete()
        {
            // The last location takes its structure with it (CheckForOrphan), so it needs the structure delete's rights check.
            if (ParentID.HasValue
                && Store.Structures.GetObjectByID(ParentID.Value, false) is StructureObj structure
                && !StructureDeletePrompt.MayDelete(structure.Username, Viking.UI.State.UserCredentials?.UserName, VolumeAccessRoles.HasReviewAccess())
                && Store.Structures.NumberOfLocations(structure.ID) is not > 1)
            {
                string name = StructureDeletePrompt.Name(structure.Type?.Name, structure.ID, structure.Label);
                MessageBox.Show(StructureDeletePrompt.LastLocationRefusalMessage(name, structure.Username), "Delete location",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            Store.Locations.Remove(modelObj);
            if (!AnnotationOverlay.SaveLocationsWithMessageBoxOnError())
                return; // the location is still on the server, so its structure is not empty

            if (ParentID.HasValue)
            {
                long parentID = ParentID.Value;
                AnnotationOverlay.SaveWithMessageBoxOnError(() => Store.Structures.CheckForOrphan(parentID), () => Store.Structures.LastSaveFault);
            }
        }

        public new event PropertyChangedEventHandler ValueChanged
        {
            add => modelObj.PropertyChanged += value;
            remove => modelObj.PropertyChanged -= value;
        }

        protected ContextMenuStrip _AddExportMenus(ContextMenuStrip menu)
        {
            if (Global.Export != null)
            {
                ToolStripMenuItem menuExport = new("Export");

                _AddExportToTulipURL(menuExport);

                menu.Items.Add(menuExport);
            }

            return menu;
        }

        private void _AddExportToTulipURL(ToolStripMenuItem menu)
        {
            ToolStripMenuItem menuTulipURL = new("Tulip URL");
            ToolStripMenuItem menuMorphology = new("Morphology");
            menuMorphology.Click += ContextMenu_ExportMorphology;

            menuTulipURL.DropDownItems.Add(menuMorphology);
            _AddExportToTulipNetwork(menuTulipURL);
            menu.DropDownItems.Add(menuTulipURL);
        }

        private void _AddExportToTulipNetwork(ToolStripMenuItem menu)
        {
            ToolStripMenuItem menuNetwork = new("Network")
            {
                Tag = new long?() //Tag contains the number of hops
            };
            menuNetwork.Click += ContextMenu_ExportNetwork;

            ToolStripMenuItem menuOneHop = new("1 degree of separation")
            {
                Tag = new long?(1)
            };
            menuOneHop.Click += ContextMenu_ExportNetwork;
            ToolStripMenuItem menuTwoHop = new("2 degrees of separation")
            {
                Tag = new long?(2)
            };
            menuTwoHop.Click += ContextMenu_ExportNetwork;
            ToolStripMenuItem menuThreeHop = new("3 degrees of separation")
            {
                Tag = new long?(3)
            };
            menuThreeHop.Click += ContextMenu_ExportNetwork;
            ToolStripMenuItem menuAllHop = new("All connected")
            {
                Tag = new long?()
            };
            menuAllHop.Click += ContextMenu_ExportNetwork;

            menu.DropDownItems.Add(menuNetwork);

            menuNetwork.DropDownItems.Add(menuOneHop);
            menuNetwork.DropDownItems.Add(menuTwoHop);
            menuNetwork.DropDownItems.Add(menuThreeHop);
            menuNetwork.DropDownItems.Add(menuAllHop);
        }

        protected ContextMenuStrip _AddTerminalOffEdgeMenus(ContextMenuStrip menu)
        {
            ToolStripMenuItem menuExtensible = new("Terminal");
            menuExtensible.Click += ContextMenu_OnTerminal;
            ToolStripMenuItem menuOffEdge = new("Off Edge");
            menuOffEdge.Click += ContextMenu_OnOffEdge;

            menuExtensible.Checked = modelObj.Terminal;
            menuOffEdge.Checked = modelObj.OffEdge;

            menu.Items.Add(menuExtensible);
            menu.Items.Add(menuOffEdge);

            return menu;
        }

        /// <summary>Starts a new group of items: a separator, unless the menu is empty or already ends with one.</summary>
        protected static void _AddGroupSeparator(ContextMenuStrip menu)
        {
            if (menu.Items.Count > 0 && menu.Items[menu.Items.Count - 1] is not ToolStripSeparator)
                menu.Items.Add(new ToolStripSeparator());
        }

        protected ContextMenuStrip _AddDeleteMenu(ContextMenuStrip menu)
        {
            _AddGroupSeparator(menu);
            ToolStripMenuItem menuDelete = new("Delete");
            menuDelete.Click += ContextMenu_OnDelete;

            menu.Items.Add(menuDelete);

            return menu;
        }

        protected ContextMenuStrip _AddCopyLocationIDMenu(ContextMenuStrip menu)
        {
            ToolStripMenuItem menuCopyLocationID = new($"Copy Location ID: {ID}");
            menuCopyLocationID.Click += ContextMenu_CopyLocationID;
            menu.Items.Add(menuCopyLocationID);

            return menu;
        }

        /// <summary>
        /// "Change Parent..." for a structure that has a parent or whose type needs one: starts
        /// <see cref="UI.Commands.LinkStructureToParentCommand"/> in Change Parent mode, which saves the new parent (review
        /// q000901, James, 2026-12-06). Before, a wrong parent could only be fixed by deleting the structure.
        /// </summary>
        protected ContextMenuStrip _AddChangeParentMenu(ContextMenuStrip menu)
        {
            StructureObj? structure = modelObj.Parent;
            if (structure is null || (!structure.ParentID.HasValue && structure.Type?.ParentID is null))
                return menu;

            ToolStripMenuItem menuChangeParent = new("Change Parent...")
            {
                ToolTipText = "Pick another structure as this structure's parent. Its locations, links and notes are kept."
            };
            menuChangeParent.Click += (_, _) =>
            {
                Viking.UI.Controls.SectionViewerControl? viewer = AnnotationOverlay.CurrentOverlay?.Parent;
                if (viewer is not null)
                    viewer.CommandQueue.EnqueueCommand(new UI.Commands.LinkStructureToParentCommand(viewer, structure, modelObj, reparent: true));
            };
            menu.Items.Add(menuChangeParent);

            // Remove Parent (review q001066, James, 2026-12-07): only for a type that needs no parent, so the type tree holds.
            if (structure.ParentID.HasValue && structure.Type?.ParentID is null)
            {
                ToolStripMenuItem menuRemoveParent = new("Remove Parent")
                {
                    ToolTipText = "Make this structure top-level. Its locations, links and notes are kept."
                };
                menuRemoveParent.Click += (_, _) => RemoveParent(structure);
                menu.Items.Add(menuRemoveParent);
            }

            return menu;
        }

        /// <summary>
        /// Remove Parent: asks, then saves <paramref name="structure"/> with no parent. Asks first because a top-level structure of
        /// a type that needs no parent has no Change Parent item, so Viking cannot put the parent back.
        /// </summary>
        private static void RemoveParent(StructureObj structure)
        {
            long? oldParentID = structure.ParentID;
            string name = StructureDeletePrompt.Name(structure.Type?.Name, structure.ID, structure.Label);
            if (MessageBox.Show($"Make {name} top-level, removing its parent #{oldParentID}?\n\nViking has no command to put the parent back.",
                    "Remove Parent", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            structure.Parent = null;
            Exception? ex = StructureDeletePrompt.SaveFailure(Store.Structures.Save, () => Store.Structures.LastSaveFault);
            if (ex is null)
            {
                System.Diagnostics.Trace.WriteLine($"Structure {structure.ID}: parent {oldParentID} removed", "WebAnnotation");
                return;
            }

            MessageBox.Show(
                $"The server did not confirm removing the parent of structure {structure.ID}, so it was probably not changed (it is #{oldParentID}).\n\n" +
                "Check your network connection and that you may edit this structure, then try again.\n\n" + $"Details:\n{ex}",
                "Parent not removed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        protected ContextMenuStrip _AddOpenInSbfsemToolsMenu(ContextMenuStrip menu)
        {
            long? cellId = SbfsemToolsLauncher.GetRootStructureIdForLocation(modelObj);
            if (cellId.HasValue)
                SbfsemToolsLauncher.AddOpenMenuItem(menu, cellId.Value, ID);

            return menu;
        }

        protected void _AddConvertShapeMenus(ContextMenuStrip menu)
        {
            ToolStripMenuItem menuShape = new("Change Shape");

            // No "Curve" item: converting a location to an open curve was never implemented (clicking it did nothing),
            // so it stays hidden until it is (improvement-loop decision D-ChangeShapeCurveStub, 2026-10-29).

            if (TypeCode != Viking.AnnotationServiceTypes.Interfaces.LocationType.CIRCLE)
            {
                ToolStripMenuItem menuCircle = new("Circle")
                {
                    Tag = Viking.AnnotationServiceTypes.Interfaces.LocationType.CIRCLE
                };
                menuCircle.Click += ContextMenu_ConvertShape;
                menuShape.DropDownItems.Add(menuCircle);
            }

            // Manual conversion needs no segmentation service or review role, so every annotator with write access gets it.
            if (TypeCode == Viking.AnnotationServiceTypes.Interfaces.LocationType.CIRCLE)
            {
                ToolStripMenuItem menuConvertCircle = new("Convert to Polygon");
                menuConvertCircle.Click += ContextMenu_ConvertCircleToPolygon;
                menuShape.DropDownItems.Add(menuConvertCircle);
            }

            // Add segmentation option for circles
            if (TypeCode == Viking.AnnotationServiceTypes.Interfaces.LocationType.CIRCLE &&
                Global.IsSegmentationServiceAvailable)
            {
                ToolStripMenuItem menuSegmentCircle = new("Segment to Polygon...");
                menuSegmentCircle.Click += ContextMenu_SegmentCircleToPolygon;
                menuShape.DropDownItems.Add(menuSegmentCircle);
            }

            // Add segmentation option for circles
            if ((TypeCode == Viking.AnnotationServiceTypes.Interfaces.LocationType.CURVEPOLYGON ||
                TypeCode == Viking.AnnotationServiceTypes.Interfaces.LocationType.POLYGON) &&
                Global.IsSegmentationServiceAvailable)
            {
                // Resegmenting starts by growing or shrinking the polygon's mask (dilate/erode), then paints from the result.
                ToolStripMenuItem menuSegmentPoly = new("Resegment...");
                menuSegmentPoly.Click += ContextMenu_ResegmentPolygon;
                menuShape.DropDownItems.Add(menuSegmentPoly);
            }

            menu.Items.Add(menuShape);
        }

        protected void _AddSimplifyPolygonMenus(ContextMenuStrip menu)
        {
            if (TypeCode == Viking.AnnotationServiceTypes.Interfaces.LocationType.POLYGON ||
                TypeCode == Viking.AnnotationServiceTypes.Interfaces.LocationType.CURVEPOLYGON)
            {
                ToolStripMenuItem menuSimplify = new("Simplify Shape")
                {
                    Tag = new int?()
                };
                menuSimplify.Click += ContextMenu_SimplifyPolygon;
                menu.Items.Add(menuSimplify);
            }
        }

        protected void _AddRandomColorMenu(ContextMenuStrip menu)
        {
            if (TypeCode == Viking.AnnotationServiceTypes.Interfaces.LocationType.POLYGON ||
                TypeCode == Viking.AnnotationServiceTypes.Interfaces.LocationType.CURVEPOLYGON)
            {
                ToolStripMenuItem menuRandomColor = new("Random Color");
                menuRandomColor.Click += ContextMenu_RandomColor;
                menu.Items.Add(menuRandomColor);
            }
        }

        /// <summary>
        /// The location's right-click menu, the same on the canvas and in the structure's location list, in groups (review
        /// q001265): what it is (Properties, Copy ID); how it connects (parent, links); its ends (Terminal, Off Edge,
        /// unmarked terminals); its shape; other tools (Export, sbfsem-tools); Delete.
        /// </summary>
        public override ContextMenuStrip ContextMenu
        {
            get
            {
                ContextMenuStrip menu = new();
                ToolStripMenuItem propertiesItem = new("Properties");
                propertiesItem.Click += ContextMenu_OnProperties;
                menu.Items.Add(propertiesItem);
                _AddCopyLocationIDMenu(menu);

                _AddGroupSeparator(menu);
                _AddChangeParentMenu(menu);
                LocationLinksMenu.Add(menu, modelObj);

                _AddGroupSeparator(menu);
                _AddTerminalOffEdgeMenus(menu);
                Parent?.ContextMenu_AddUnverifiedBranchTerminals(menu);

                _AddGroupSeparator(menu);
                _AddConvertShapeMenus(menu);
                _AddSimplifyPolygonMenus(menu);
                _AddRandomColorMenu(menu);

                _AddGroupSeparator(menu);
                _AddExportMenus(menu);
                _AddOpenInSbfsemToolsMenu(menu);

                _AddDeleteMenu(menu);

                return menu;
            }
        }

        public override Image SmallThumbnail => throw new NotImplementedException();

        public override string ToolTip => modelObj.Label;

        public override void Save() => AnnotationOverlay.SaveLocationsWithMessageBoxOnError();

        #endregion


        protected void ContextMenu_OnProperties(object sender, EventArgs e) => Viking.UI.Forms.PropertySheetForm.Show(Parent);

        protected void ContextMenu_OnTerminal(object sender, EventArgs e)
        {
            bool oldTerminal = modelObj.Terminal;
            bool oldOffEdge = modelObj.OffEdge;
            modelObj.Terminal = !modelObj.Terminal;
            if (AnnotationOverlay.SaveLocationsWithMessageBoxOnError())
            {
                UndoManager.PushLocationFlags("Toggle Terminal", modelObj, oldTerminal, oldOffEdge);
                if (modelObj.Terminal)
                    AnnotationOverlay.CurrentOverlay?.PlayFlagFeedback(UI.FlagFeedbackKind.Celebration, modelObj.VolumeCenter());
            }
            else
            {
                modelObj.Terminal = oldTerminal;
            }
        }

        protected void ContextMenu_CopyLocationID(object sender, EventArgs e) => System.Windows.Forms.Clipboard.SetText(ID.ToString());

        protected void ContextMenu_ExportMorphology(object sender, EventArgs e)
        {
            if (!ParentID.HasValue) return;
            Global.Export.OpenMorphology(ParentID.Value);
        }

        protected void ContextMenu_ExportNetwork(object sender, EventArgs e)
        {
            ToolStripMenuItem? item = sender as ToolStripMenuItem;
            long? hops = item.Tag as long?;

            Global.Export.OpenNetwork(ParentID.Value, hops);
        }

        /// <summary>Saves the location store for Change Shape; tests replace it.</summary>
        internal static Func<bool> SaveShapeChange = AnnotationOverlay.SaveLocationsWithMessageBoxOnError;

        protected void ContextMenu_ConvertShape(object sender, EventArgs e)
        {
            ToolStripMenuItem? item = sender as ToolStripMenuItem;
            Viking.AnnotationServiceTypes.Interfaces.LocationType targetShape = (Viking.AnnotationServiceTypes.Interfaces.LocationType)item.Tag;

            switch (targetShape)
            {
                case Viking.AnnotationServiceTypes.Interfaces.LocationType.CIRCLE:
                    {
                        // The circle is the old shape's mosaic centre and equal-area mosaic radius; the forward owner draws it.
                        Viking.VolumeModel.IVolumeToSectionTransform? transform = LocationVolumeGeometryExtensions.Provider()?.GetSectionToVolumeTransform((int)Math.Round(this.modelObj.Z));
                        if (transform is null)
                            break;

                        Geometry.Vector2 mosaicCenter = this.modelObj.Position;
                        double mosaicRadius = this.modelObj.Radius;
                        Microsoft.SqlServer.Types.SqlGeometry oldShape = this.modelObj.MosaicShape;
                        Viking.AnnotationServiceTypes.Interfaces.LocationType oldType = this.modelObj.TypeCode;
                        double? oldWidth = this.modelObj.StoredWidth;
                        this.modelObj.TypeCode = Viking.AnnotationServiceTypes.Interfaces.LocationType.CIRCLE;
                        // A circle has no width (LocationTypeExtensions.HasWidth): a line or curve's width must go, or the
                        // server faults the save. Failure and undo put it back.
                        this.modelObj.Width = null;
                        if (!LocationActions.UpdateCircleLocationFromMosaicNoSaveCallback(this.modelObj, transform, mosaicCenter, mosaicRadius))
                        {
                            this.modelObj.TypeCode = oldType;
                            this.modelObj.Width = oldWidth;
                            LocationActions.ShowUnmappedEdit(Viking.UI.State.ViewerForm, "The circle could not be mapped onto the volume.", "Could not change shape");
                            break;
                        }

                        // Saved at once and undoable, as every other shape change is; undo gives a line or curve its width back.
                        if (SaveShapeChange())
                        {
                            if (oldShape is not null)
                                UndoManager.PushLocationShape("Convert to Circle", this.modelObj, transform, oldShape, oldType, oldWidth);
                        }
                        else
                        {
                            this.modelObj.TypeCode = oldType;
                            this.modelObj.Width = oldWidth;
                            if (oldShape is not null)
                                this.modelObj.SetShapeFromGeometryInSection(transform, oldShape);
                        }
                    }
                    break;
            }
        }

        /// <summary>
        /// Simplify the shape by removing vertices: the exterior when the menu item's tag is null, else the hole it names.
        /// </summary>
        public void ContextMenu_SimplifyPolygon(object sender, EventArgs e)
        {
            int? innerPoly = (sender as ToolStripMenuItem)?.Tag as int?;
            SaveMosaicPolygonEdit("Could not simplify polygon", transform => TrySimplifyPolygon(modelObj, innerPoly, transform));
        }

        /// <summary>
        /// Removes the hole the menu item's tag names.
        /// </summary>
        public void ContextMenu_RemoveInnerPolygon(object sender, EventArgs e)
        {
            if ((sender as ToolStripMenuItem)?.Tag is not int innerPoly)
            {
                Trace.WriteLine($"No inner polygon parameter provided");
                return;
            }

            SaveMosaicPolygonEdit("Could not remove hole", transform => TryRemoveInnerPolygon(modelObj, innerPoly, transform));
        }

        /// <summary>
        /// Runs a mosaic-space polygon edit under the open volume's transform for this location's section and saves it; a
        /// shape the owner refuses is reported to the user and the location keeps its shape.
        /// </summary>
        private void SaveMosaicPolygonEdit(string caption, Func<Viking.VolumeModel.IVolumeToSectionTransform, bool> edit)
        {
            Viking.VolumeModel.IVolumeToSectionTransform? transform = LocationVolumeGeometryExtensions.Provider()?.GetSectionToVolumeTransform((int)Math.Round(this.modelObj.Z));
            if (transform is null)
                return;

            try
            {
                if (edit(transform))
                    AnnotationOverlay.SaveLocationsWithMessageBoxOnError();
            }
            catch (ArgumentException ex)
            {
                LocationActions.ShowUnmappedEdit(Viking.UI.State.ViewerForm, ex.Message, caption);
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"{caption}: {ex}");
            }
        }

        /// <summary>
        /// Simplifies the exterior ring (<paramref name="innerPoly"/> null) or one hole of a polygon location and saves the
        /// mosaic shape through the owner (<see cref="Viking.VolumeModel.LocationObjExtensions.SetShapeFromGeometryInSection"/>),
        /// which derives the stored volume shape again.
        /// </summary>
        /// <returns>False when there is no such hole.</returns>
        /// <exception cref="ArgumentException">The simplified shape is not valid or does not map; the location is unchanged.</exception>
        internal static bool TrySimplifyPolygon(LocationObj location, int? innerPoly, Viking.VolumeModel.IVolumeToSectionTransform transform)
        {
            Polygon poly = location.MosaicShape.ToPolygon();
            if (!innerPoly.HasValue)
            {
                Polygon outer_poly = new(poly.ExteriorRing);
                poly.ExteriorRing = outer_poly.Simplify(Global.PenSimplifyThreshold).ExteriorRing;
            }
            else
            {
                if (innerPoly.Value >= poly.InteriorRings.Count)
                {
                    Trace.WriteLine($"Inner polygon {innerPoly.Value} does not exist");
                    return false;
                }

                Polygon inner_poly = poly.InteriorPolygons[innerPoly.Value];
                poly.ReplaceInteriorRing(innerPoly.Value, inner_poly.Simplify(Global.PenSimplifyThreshold / 2.0));
            }

            location.SetShapeFromGeometryInSection(transform, poly.ToSqlGeometry());
            return true;
        }

        /// <summary>
        /// Removes one hole of a polygon location and saves the mosaic shape through the owner, which derives the stored volume
        /// shape again.
        /// </summary>
        /// <returns>False when there is no such hole.</returns>
        /// <exception cref="ArgumentException">The shape is not valid or does not map; the location is unchanged.</exception>
        internal static bool TryRemoveInnerPolygon(LocationObj location, int innerPoly, Viking.VolumeModel.IVolumeToSectionTransform transform)
        {
            Polygon poly = location.MosaicShape.ToPolygon();
            if (innerPoly >= poly.InteriorRings.Count)
            {
                Trace.WriteLine($"Inner polygon {innerPoly} does not exist");
                return false;
            }

            poly.RemoveInteriorRing(innerPoly);
            location.SetShapeFromGeometryInSection(transform, poly.ToSqlGeometry());
            return true;
        }

        /// <summary>
        /// Number of vertices in the polygon that replaces a circle in <see cref="ContextMenu_ConvertCircleToPolygon"/>.
        /// </summary>
        private const int ManualCirclePolygonVertexCount = 24;

        /// <summary>
        /// Replaces this circle with a polygon that traces its outline, with no segmentation service involved.
        /// The ring is built in mosaic space, mapped to volume space, and saved through
        /// <see cref="LocationShapeUpdate.ApplyVolumePolygon"/> like Segment to Polygon, so the user can then
        /// reshape it with the normal polygon vertex tools. Runs on the UI thread from the Change Shape menu.
        /// </summary>
        protected void ContextMenu_ConvertCircleToPolygon(object sender, EventArgs e)
        {
            try
            {
                var parent = AnnotationOverlay.CurrentOverlay?.Parent;
                if (parent?.Section is null)
                {
                    MessageBox.Show("There is no open section viewer to convert in.", "Convert to Polygon", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                Geometry.Vector2[]? volumeRing = TryGetCircleVolumeRing(parent);
                if (volumeRing is null)
                {
                    MessageBox.Show("This circle could not be mapped onto the volume.", "Convert to Polygon", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                UpdateLocationShapeFromVolumePolygon(new Polygon(volumeRing), "Convert to Polygon");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error converting circle to polygon: {ex.Message}");
                MessageBox.Show($"Failed to convert to polygon: {ex.Message}",
                    "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// This circle's outline as a closed ring of <see cref="ManualCirclePolygonVertexCount"/> corners built in mosaic space and
        /// mapped to volume space; null when any corner cannot be mapped.
        /// </summary>
        private Geometry.Vector2[]? TryGetCircleVolumeRing(Viking.UI.Controls.SectionViewerControl parent)
        {
            Circle mosaicCircle = GetCircleFromLocation();
            Geometry.Vector2[] mosaicRing = new Geometry.Vector2[ManualCirclePolygonVertexCount + 1];
            for (int i = 0; i < ManualCirclePolygonVertexCount; i++)
            {
                double angle = 2.0 * Math.PI * i / ManualCirclePolygonVertexCount;
                mosaicRing[i] = new Geometry.Vector2(
                    mosaicCircle.Center.X + mosaicCircle.Radius * Math.Cos(angle),
                    mosaicCircle.Center.Y + mosaicCircle.Radius * Math.Sin(angle));
            }

            mosaicRing[ManualCirclePolygonVertexCount] = mosaicRing[0];

            IReadOnlyList<Geometry.Vector2> volumeRing = CircleSegmentationPrompts.ToVolumePoints(
                mosaicRing,
                parent.Section.ActiveSectionToVolumeTransform);
            return volumeRing.Count == mosaicRing.Length ? volumeRing.ToArray() : null;
        }

        /// <summary>
        /// Segment to Polygon for a circle: starts <see cref="SegmentationPaintCommand"/> with the circle's disc painted as foreground,
        /// so its result is shown before the user touches anything.
        /// </summary>
        protected void ContextMenu_SegmentCircleToPolygon(object sender, EventArgs e)
        {
            try
            {
                var parent = AnnotationOverlay.CurrentOverlay?.Parent;
                if (parent is null)
                {
                    MessageBox.Show("There is no open section viewer to segment in.", "Segment", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                Geometry.Vector2[]? volumeRing = TryGetCircleVolumeRing(parent);
                if (volumeRing is null)
                {
                    MessageBox.Show("This circle could not be mapped onto the volume.", "Segment", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                void callback(Polygon outputPolygon)
                {
                    UpdateLocationShapeFromVolumePolygon(outputPolygon, "Segment to Polygon");
                }

                var channelManager = ServiceLocator.GetRequiredService<IGrpcChannelManager>();
                parent.CurrentCommand = new SegmentationPaintCommand(parent, callback, channelManager, seedRings: [volumeRing],
                    cellStructureId: ParentID);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error launching segmentation: {ex.Message}");
                MessageBox.Show($"Failed to launch segmentation: {ex.Message}",
                    "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>Raster pixels left free around a polygon when it is rasterized for dilate/erode.</summary>
        private const int EditMaskMarginPixels = 128;

        /// <summary>
        /// Resegment: rasterizes this polygon and starts <see cref="SegmentationMaskEditCommand"/> on it so the starting mask can
        /// be grown and shrunk with the wheel; the polygon's outline is drawn dashed beside it, and a label and buttons on the
        /// canvas say how to go on (nothing is sent to the server until the mask is accepted, which a tester took for a stalled
        /// request, #ai-requests 2026-11-18). When the user accepts the edited mask (unchanged is fine) it is sent to the
        /// segmentation server as the starting mask by a new <see cref="SegmentationPaintCommand"/>, where it can be painted
        /// further; only an accepted result changes this location. Cancelling the edit changes nothing.
        /// </summary>
        protected void ContextMenu_ResegmentPolygon(object sender, EventArgs e)
        {
            try
            {
                var parent = AnnotationOverlay.CurrentOverlay?.Parent;
                if (parent is null)
                {
                    MessageBox.Show("There is no open section viewer.", "Edit mask", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                RasterMask? mask = ResegmentMask(modelObj, parent, out List<Geometry.Vector2[]> volumeRings, out string? problem);
                if (mask is null)
                {
                    MessageBox.Show(problem, "Edit mask", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                parent.CurrentCommand = new SegmentationMaskEditCommand(parent, mask, edited =>
                {
                    if (edited is null)
                    {
                        Trace.WriteLine("Mask edit cancelled");
                        return;
                    }

                    Trace.WriteLine($"Mask edit accepted at downsample {edited.Downsample}: {edited.Pixels.Count(p => p != 0)} pixels");

                    // The edit command finishes itself right after this callback returns, so start the next one afterwards.
                    parent.BeginInvoke(() => SubmitEditedMask(parent, edited, volumeRings));
                }, originalOutline: volumeRings);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error launching mask edit: {ex.Message}");
                SegmentationDiag.Log($"EditMask failed: {ex}");
                MessageBox.Show($"Failed to launch mask edit: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// The mask Resegment starts from: <paramref name="location"/>'s polygon as the forward owner draws it (its control
        /// polygon, holes included), rasterized at the view's resolution. Null with <paramref name="problem"/> set when the
        /// polygon cannot be mapped or is too small. <paramref name="volumeRings"/> is the polygon, volume space.
        /// </summary>
        internal static RasterMask? ResegmentMask(LocationObj location, Viking.UI.Controls.SectionViewerControl parent,
            out List<Geometry.Vector2[]> volumeRings, out string? problem)
        {
            volumeRings = [];
            problem = null;
            LocationVolumeGeometry? geometry = null;
            try
            {
                geometry = LocationVolumeGeometry.For(location, parent.Section.ActiveSectionToVolumeTransform);
            }
            catch (ArgumentException)
            {
            }

            if (geometry is null || !geometry.IsExact)
            {
                problem = "This polygon could not be mapped onto the volume.";
                return null;
            }

            Polygon volumePolygon = geometry.ControlPolygon();
            volumeRings = [volumePolygon.ExteriorRing, .. volumePolygon.InteriorRings];

            // The raster has the resolution of the view (a mosaic pixel is at least one volume unit), whatever the segmentation tile level.
            int downsample = Math.Max(1, (int)Math.Ceiling(parent.Camera?.Downsample ?? parent.Downsample));

            // The raster is edited in memory and drawn as one texture, so only the GPU limits it: a polygon too big for the
            // texture is downsampled until it fits. The server's limits apply when the mask is sent (SubmitEditedMask).
            Geometry.Rectangle polygonBounds = RasterMask.BoundsOf(volumeRings[0]);
            SegmentationDiag.Log($"EditMask start ds={downsample} polygon={polygonBounds.Width:0}x{polygonBounds.Height:0} maxTexture={parent.MaxTextureSide}");
            RasterMask? mask = RasterMask.FromRings(
                volumeRings, downsample, marginPixels: EditMaskMarginPixels, maxRasterSide: parent.MaxTextureSide);
            SegmentationDiag.Log(mask is null
                ? "EditMask raster is null: the polygon covers no pixel centre"
                : $"EditMask raster {mask.Width}x{mask.Height} scale={mask.Scale}");

            if (mask is null)
                problem = "This polygon is too small to make a mask.";
            return mask;
        }

        /// <summary>
        /// Starts a <see cref="SegmentationPaintCommand"/> seeded with <paramref name="edited"/>, which sends it to the
        /// segmentation server as the starting mask. Until the server's outline arrives (or the request fails or is cancelled)
        /// that command shows the accepted mask dimmed with <paramref name="originalRings"/> dashed, a
        /// <see cref="ResegmentPendingView"/> it owns, while the status bar's Seg chip shows the request busy. The user accepts or
        /// declines the resulting segmentation; accepting replaces this location's shape, declining leaves it as it was.
        /// </summary>
        /// <param name="originalRings">The polygon Resegment started from, volume space, as the forward owner gave it.</param>
        private void SubmitEditedMask(Viking.UI.Controls.SectionViewerControl parent, RasterMask edited, IReadOnlyList<Geometry.Vector2[]> originalRings)
        {
            try
            {
                SegmentationSeed? seed = SegmentationSeed.FromMask(edited);
                if (seed is null || !edited.TryGetSetWorldBounds(out Geometry.Rectangle setBounds))
                {
                    MessageBox.Show("The edited mask is empty, so there is nothing to segment from.", "Edit mask", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                if (!Global.IsSegmentationServiceAvailable)
                {
                    MessageBox.Show("There is no segmentation service to send the edited mask to.", "Edit mask", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                // The mask reaches the server as grid tiles, and the server accepts at most MaxForegroundTiles of them.
                long spanned = SegmentationMaskTiles.TilesSpanned(setBounds, edited.Downsample);
                if (spanned > SegmentationMaskTiles.MaxForegroundTiles)
                {
                    MessageBox.Show(
                        $"The edited mask spans {spanned} tiles. The segmentation server accepts a mask of at most {SegmentationMaskTiles.MaxForegroundTiles} tiles (about {(int)Math.Sqrt(SegmentationMaskTiles.MaxForegroundTiles) * SegmentationTileGrid.TileSize} pixels across).",
                        "Edit mask", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                // The bitmap itself is the foreground mask, painted onto the canvas and segmented at once.
                var channelManager = ServiceLocator.GetRequiredService<IGrpcChannelManager>();
                parent.CurrentCommand = new SegmentationPaintCommand(
                    parent, polygon => UpdateLocationShapeFromVolumePolygon(polygon, "Resegment"), channelManager, seedMask: edited,
                    pendingPreview: new ResegmentPendingView(edited, originalRings), cellStructureId: ParentID);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error submitting edited mask: {ex.Message}");
                MessageBox.Show($"Failed to segment the edited mask: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// Extract Circle geometry from a circle location
        /// </summary>
        private Circle GetCircleFromLocation()
        {
            if (modelObj.TypeCode != Viking.AnnotationServiceTypes.Interfaces.LocationType.CIRCLE)
            {
                throw new InvalidOperationException("Location is not a circle");
            }

            Geometry.Vector2 center = modelObj.Position;
            double radius = modelObj.Radius;

            return new Circle(center, radius);
        }

        /// <summary>
        /// Update the location's shape from the segmented polygon and save: clipped against other cells and undoable as
        /// <paramref name="undoDescription"/>.
        /// </summary>
        private void UpdateLocationShapeFromVolumePolygon(Polygon volume_poly, string undoDescription)
        {
            Viking.UI.Controls.SectionViewerControl parent = AnnotationOverlay.CurrentOverlay.Parent;
            if (LocationShapeUpdate.ApplyVolumePolygon(modelObj, volume_poly, parent, undoDescription: undoDescription))
            {
                // An accepted manual polygon merges into overlapping annotations of the same structure, as auto-segmentation accept does.
                WebAnnotation.UI.AutoPolygonize.SameStructureMerge.MergeOverlappingSiblings(modelObj, parent);
            }
        }

        protected void ContextMenu_OnOffEdge(object sender, EventArgs e)
        {
            bool oldTerminal = modelObj.Terminal;
            bool oldOffEdge = modelObj.OffEdge;
            modelObj.OffEdge = !modelObj.OffEdge;
            if (AnnotationOverlay.SaveLocationsWithMessageBoxOnError())
            {
                UndoManager.PushLocationFlags("Toggle OffEdge", modelObj, oldTerminal, oldOffEdge);
                if (modelObj.OffEdge)
                    AnnotationOverlay.CurrentOverlay?.PlayFlagFeedback(UI.FlagFeedbackKind.Frown, modelObj.VolumeCenter());
            }
            else
            {
                modelObj.OffEdge = oldOffEdge;
            }
        }

        protected void ContextMenu_OnDelete(object sender, EventArgs e) => Delete();

        protected void ContextMenu_RandomColor(object sender, EventArgs e)
        {
            try
            {
                var overlay = AnnotationOverlay.CurrentOverlay;
                if (overlay is null)
                    return;

                var sectionView = AnnotationOverlay.GetAnnotationsForSection((int)modelObj.Z);
                if (sectionView is null)
                    return;

                if (sectionView.TryGetLocation(modelObj.ID, out LocationCanvasView locView))
                {
                    if (locView is LocationPolygonView polygonView)
                    {
                        // Generate random color while preserving alpha
                        float currentAlpha = polygonView.Color.GetAlpha();
                        Microsoft.Xna.Framework.Color newColor = Microsoft.Xna.Framework.Color.Black.Random().SetAlpha(currentAlpha);
                        polygonView.Color = newColor;

                        // Invalidate to trigger redraw
                        overlay.Parent?.Invalidate();
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error setting random color: {ex.Message}");
            }
        }


        public bool Equals(Location_ViewModelBase x, Location_ViewModelBase y)
        {
            if (x is null && y is null)
            {
                return true;
            }

            if (x is null || y is null)
            {
                return false;
            }

            return x.ID == y.ID;
        }

        public int GetHashCode(Location_ViewModelBase obj)
        {
            if (obj is null)
            {
                throw new ArgumentNullException("obj", "GetHashCode");
            }

            return obj.modelObj.GetHashCode();
        }

        public bool Equals(LocationObj x, LocationObj y)
        {
            if (x is null && y is null)
            {
                return true;
            }

            if (x is null || y is null)
            {
                return false;
            }

            return x.ID == y.ID;
        }

        public int GetHashCode(LocationObj obj) => obj.GetHashCode();

        #region WeakEvents

        public bool ReceiveWeakEvent(Type managerType, object sender, EventArgs e)
        {
            if (e is PropertyChangedEventArgs PropertyChangedArgs)
            {
                StructureObj? structObj = sender as StructureObj;
                if (structObj != null && structObj.ID == modelObj.ParentID)
                {
                    OnParentPropertyChanged(sender, PropertyChangedArgs);
                }
                else
                {
                    OnObjPropertyChanged(sender, PropertyChangedArgs);
                }

                return true;
            }

            if (e is System.Collections.Specialized.NotifyCollectionChangedEventArgs CollectionChangeArgs)
            {
                OnLinksChanged(sender, CollectionChangeArgs);
                return true;
            }

            Debug.Fail("Weak Event not handled");
            return false;
        }

        protected virtual void OnParentPropertyChanged(object o, PropertyChangedEventArgs args)
        {
            ResetParentCache();
            return;
        }

        protected virtual void OnObjPropertyChanged(object o, PropertyChangedEventArgs args)
        {
            return;
        }

        protected virtual void OnLinksChanged(object o, NotifyCollectionChangedEventArgs args)
        {
            return;
        }
        #endregion


        #region Properties



        [Column("X")]
        public double X => modelObj.Position.X;

        [Column("Y")]
        public double Y => modelObj.Position.Y;

        /// <summary>
        /// This is readonly because changing it would break a datastructure in location store
        /// and also would require update of X,Y to the section space of the different section
        /// </summary>
        [Column("Z")]
        public double Z => modelObj.Z;

        [Column("Last Editor")]
        public string Username => modelObj.Username;

        [Column("Modified")]
        public DateTime LastModified => modelObj.LastModified;

        /// <summary>
        /// VolumeX is the x position in volume space. It only exists to inform the database of an estimate of the locations position in volume space.
        /// We want the database to have this value so data processing tools don't need to implement the transforms
        /// It should not be used by the viewer since the viewer can calculate the value.*/
        /// </summary>
        /// 
        [Column("VolumeX")]
        public double VolumeX => modelObj.VolumePosition.X;

        /// <summary>
        /// VolumeY is the y position in volume space. It only exists to inform the database of an estimate of the locations position in volume space.
        /// We want the database to have this value so data processing tools don't need to implement the transforms
        /// It should not be used by the viewer since the viewer can calculate the value.*/
        /// </summary>
        /// 
        [Column("VolumeY")]
        public double VolumeY => modelObj.VolumePosition.Y;



        [Column("Width")]
        public double Width => modelObj.Width ?? 0;

        [Column("Radius")]
        public double Radius => modelObj.Radius;


        [Column("TypeCode")]
        public Viking.AnnotationServiceTypes.Interfaces.LocationType TypeCode => modelObj.TypeCode;

        public bool IsTerminal => modelObj.Terminal;

        /// <summary>
        /// This column is set to true when the location has one link and is not marked as terminal.  It means the
        /// Location is a dead-end and the user did not mark it as a dead end, which means it may actually continue
        /// and the user was distracted
        /// </summary>
        /// 
        [Column("IsUnverifiedTerminal")]
        public bool IsUnverifiedTerminal => modelObj.IsUnverifiedTerminal;

        /// <summary>
        /// This is readonly because changing it would break a datastructure in location store
        /// and also would require update of X,Y to the section space of the different section
        /// </summary>
        /// 

        [Column("Section")]
        public int Section => modelObj.Section;

        /// <summary>
        /// Return true if the locations volume position has been calculated
        /// </summary>
        public bool VolumePositionHasBeenCalculated => modelObj.VolumePositionHasBeenCalculated;

        #endregion

    }
}
