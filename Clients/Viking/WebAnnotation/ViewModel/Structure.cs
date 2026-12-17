using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Viking.Common;
using Viking.Common.UI;
using WebAnnotationModel;
using WebAnnotationModel.Objects;

namespace WebAnnotation.ViewModel
{
    public class Structure(StructureObj data) : Viking.Objects.UIObjBase, IEquatable<Structure>, IEqualityComparer<Structure>
        , IContextMenu
    {
        public StructureObj modelObj = data;

        public override string ToString() => modelObj.ToString();

        public override int GetHashCode() => modelObj.GetHashCode();

        public override bool Equals(object obj)
        {
            if (obj is Structure Obj)
            {
                return modelObj.Equals(Obj.modelObj);
            }

            StructureObj? Obj2 = obj as StructureObj;
            if (Obj2 != null)
            {
                return modelObj.Equals(Obj2);
            }

            return false;
        }

        public Structure Parent
        {
            get
            {
                if (modelObj.Parent is null)
                {
                    return null;
                }

                return new Structure(modelObj.Parent);
            }
        }

        [Column("Label")]
        public string InfoLabel
        {
            get => modelObj.Label;
            set => modelObj.Label = value;
        }

        //        [Column("ID")] This is covered by the ToString method in UI's
        public long ID => modelObj.ID;

        [Column("ParentID")]
        public long? ParentID => modelObj.ParentID;

        [Column("Last Editor")]
        public string Username => modelObj.Username;

        [Column("Num Links")]
        public int NumLinks => modelObj.NumLinks;


        [Column("Verified")]
        public bool Verified
        {
            get => modelObj.Verified;
            set => modelObj.Verified = value;
        }

        [Column("Confidence")]
        public double Confidence
        {
            get => modelObj.Confidence;
            set => modelObj.Confidence = value;
        }

        [Column("Attributes")]
        public IEnumerable<ObjAttribute> Attributes
        {
            get => modelObj.Attributes;
            set => _ = modelObj.EditAttributes(value);
        }

        [Column("Notes")]
        public string Notes
        {
            get => modelObj.Notes;
            set => modelObj.Notes = value;
        }

        [Column("Type")]
        public StructureType Type => new(modelObj.Type);



        public static Task ToggleAttribute(StructureObj structObj, string tag)
        {
            return structObj.ToggleAttribute(tag);
        }

        /// <summary>
        /// Navigation heuristic: radius-weighted volume mean, then nearest location. Not a morphology centroid. Cache-only; use GetCenterAsync to include the server.
        /// </summary>
        public LocationObj Center => CenterFromLocations(Store.Locations.GetLocalObjectsForStructure(ID));

        public async System.Threading.Tasks.Task<LocationObj> GetCenterAsync()
        {
            var locations = await Store.Locations.GetStructureLocations(ID, QueryTargets.Server);
            return CenterFromLocations(locations?.ToArray() ?? []);
        }

        static LocationObj CenterFromLocations(LocationObj[] locations)
        {
                if (locations != null && locations.Length > 0)
                {
                    double sumX = 0;
                    double sumY = 0;
                    double sumZ = 0;
                    double sumRadiusSquared = 0;
                    foreach (LocationObj loc in locations)
                    {
                        double RadiusSquared = loc.Radius * loc.Radius;
                        sumX += loc.VolumePosition.X * RadiusSquared;
                        sumY += loc.VolumePosition.Y * RadiusSquared;
                        sumZ += loc.Z * RadiusSquared;
                        sumRadiusSquared += RadiusSquared;
                    }

                    sumX /= sumRadiusSquared;
                    sumY /= sumRadiusSquared;
                    sumZ /= sumRadiusSquared;

                    double meanX = (sumX) * Global.Scale.X;
                    double meanY = (sumY) * Global.Scale.Y;
                    double meanZ = (sumZ) * Global.Scale.Z;

                    Geometry.Vector3 MeanPosition = new(meanX, meanY, meanZ);

                    double minDistance = double.MaxValue;
                    int iClosest = 0;
                    for (int iLoc = 0; iLoc < locations.Length; iLoc++)
                    {
                        Geometry.Vector3 locPosition = new(locations[iLoc].VolumePosition.X * Global.Scale.X,
                                                                                    locations[iLoc].VolumePosition.Y * Global.Scale.Y,
                                                                                    locations[iLoc].Z * Global.Scale.Z);

                        double distance = Geometry.Vector3.Distance(MeanPosition, locPosition);
                        if (distance < minDistance)
                        {
                            iClosest = iLoc;
                            minDistance = distance;
                        }
                    }

                    return locations[iClosest];
                }

                return null;
        }

        #region IUIObject Members : IUIObject

        public new event PropertyChangedEventHandler ValueChanged
        {
            add => modelObj.PropertyChanged += value;
            remove => modelObj.PropertyChanged -= value;
        }

        public override ContextMenuStrip ContextMenu
        {
            get
            {
                // Grouped like a location's menu (review q001265): Properties; appearance; other tools; Delete.
                ContextMenuStrip menu = new();
                ToolStripMenuItem propertiesItem = new("Properties");
                propertiesItem.Click += ContextMenu_OnProperties;
                menu.Items.Add(propertiesItem);

                // Only cells draw with a color of their own; other structures use their type's color.
                if (modelObj.TypeID == 1)
                {
                    menu.Items.Add(new ToolStripSeparator());
                    ToolStripMenuItem newColorItem = new("New Color")
                    {
                        ToolTipText = "Gives this cell a new random display color. Only changes what you see; it is not saved."
                    };
                    newColorItem.Click += ContextMenu_OnNewColor;
                    menu.Items.Add(newColorItem);
                }

                int toolsStart = menu.Items.Count;
                if (Global.Export != null)
                {
                    ToolStripMenuItem exportItem = new("Export Morphology To Tulip");
                    exportItem.Click += ContextMenu_OnMorphology;
                    menu.Items.Add(exportItem);
                }

                long? cellId = SbfsemToolsLauncher.GetRootStructureId(modelObj);
                if (cellId.HasValue)
                    SbfsemToolsLauncher.AddOpenMenuItem(menu, cellId.Value, locationId: null);

                if (menu.Items.Count > toolsStart)
                    menu.Items.Insert(toolsStart, new ToolStripSeparator());

                menu.Items.Add(new ToolStripSeparator());
                ToolStripMenuItem deleteItem = new("Delete");
                deleteItem.Click += ContextMenu_OnDelete;
                menu.Items.Add(deleteItem);

                return menu;
            }
        }


        public override void Save() => _ = SaveAsync();

        async Task SaveAsync()
        {
            await AnnotationOverlay.SaveStructuresWithMessageBoxOnError();
        }

        public override Viking.UI.Controls.GenericTreeNode CreateNode() => new Viking.UI.Controls.GenericTreeNode(this);

        public override Type[] AssignableParentTypes => [typeof(StructureObj)];

        public System.Threading.Tasks.Task<long[]> UnfinishedBranches() => Store.Structures.GetUnfinishedBranches(ID);

        #endregion

        protected void ContextMenu_OnMorphology(object sender, EventArgs e) => Global.Export.OpenMorphology(ID);


        protected void ContextMenu_OnProperties(object sender, EventArgs e) => Viking.UI.Forms.PropertySheetForm.Show(this);

        protected void ContextMenu_OnDelete(object sender, EventArgs e) => Delete();

        protected void ContextMenu_OnNewColor(object sender, EventArgs e) => WebAnnotation.UI.StructureColors.NewColor(modelObj);

        public ContextMenuStrip ContextMenu_AddUnverifiedBranchTerminals(ContextMenuStrip menu)
        {
            ToolStripMenuItem menuUnverifiedBranchTerminals = new("Unmarked process terminals");
            menuUnverifiedBranchTerminals.DropDownOpening += OnDropDownOpeningUnverifiedBranchTerminals;
            menu.Items.Add(menuUnverifiedBranchTerminals);


            return menu;
        }

        private async void OnDropDownOpeningUnverifiedBranchTerminals(object sender, EventArgs e)
        {
            ToolStripMenuItem? menuUnverifiedBranchTerminals = sender as ToolStripMenuItem;
            menuUnverifiedBranchTerminals.DropDownItems.Clear();
            bool HasMenuItems = await PopulateUnverifiedBranchTerminalsContextMenuAsync(menuUnverifiedBranchTerminals);

            menuUnverifiedBranchTerminals.Enabled = HasMenuItems;
        }

        protected async System.Threading.Tasks.Task<bool> PopulateUnverifiedBranchTerminalsContextMenuAsync(ToolStripMenuItem rootMenuItem)
        {
            WebAnnotationModel.LocationPositionOnly[] LocationArray = await Store.Structures.GetUnfinishedBranchesWithPosition(ID);

            Dictionary<double, List<WebAnnotationModel.LocationPositionOnly>> dictSectionToLocations = MapLocationsToSections(LocationArray);

            List<double> levels = [.. dictSectionToLocations.Keys];
            levels.Sort();
            foreach (double level in levels)
            {
                ToolStripMenuItem levelMenus = BuildContextMenusForLevel((long)level, dictSectionToLocations[level]);
                rootMenuItem.DropDownItems.Add(levelMenus);
            }

            return levels.Count > 0;
        }

        private string _LocationToString(WebAnnotationModel.LocationPositionOnly loc) => "Radius: " + loc.Radius.ToString("F1") + " X: " + loc.Position.X.ToString("F0") + " Y: " + loc.Position.Y.ToString("F0");

        private ToolStripMenuItem BuildContextMenusForLevel(long level, List<WebAnnotationModel.LocationPositionOnly> listObjs)
        {
            ToolStripMenuItem? rootMenuItem = null;
            if (listObjs.Count == 1)
            {
                WebAnnotationModel.LocationPositionOnly locObj = listObjs[0];
                //For a single item do not create a submenu
                string locString = _LocationToString(locObj);
                rootMenuItem = new ToolStripMenuItem(level.ToString("D4") + " - " + locString)
                {
                    Tag = locObj.ID
                };
                rootMenuItem.Click += ContextMenu_SelectUnbranchedLocation;
            }
            else
            {
                rootMenuItem = new ToolStripMenuItem(level.ToString("D4"));
                foreach (WebAnnotationModel.LocationPositionOnly locObj in listObjs)
                {
                    string locString = _LocationToString(locObj);
                    ToolStripMenuItem subItem = new(locString)
                    {
                        Tag = locObj.ID
                    };
                    subItem.Click += ContextMenu_SelectUnbranchedLocation;
                    rootMenuItem.DropDownItems.Add(subItem);
                }
            }

            return rootMenuItem;
        }

        private Dictionary<double, List<WebAnnotationModel.LocationPositionOnly>> MapLocationsToSections(IEnumerable<WebAnnotationModel.LocationPositionOnly> locations)
        {
            Dictionary<double, List<WebAnnotationModel.LocationPositionOnly>> dictSectionToLocations = [];
            foreach (WebAnnotationModel.LocationPositionOnly loc in locations)
            {
                if (!dictSectionToLocations.ContainsKey(loc.Position.Z))
                {
                    dictSectionToLocations[loc.Position.Z] = [];
                }

                dictSectionToLocations[loc.Position.Z].Add(loc);
            }

            return dictSectionToLocations;
        }

        protected async void ContextMenu_SelectUnbranchedLocation(object sender, EventArgs e)
        {
            ToolStripMenuItem? menu = sender as ToolStripMenuItem;
            long locationID = (long)menu.Tag;

            LocationObj loc = await Store.Locations.GetObjectByID(locationID);

            AnnotationOverlay.GoToLocation(loc);
        }

        /// <summary>
        /// Deletes this structure on the server now, from the context menu's Delete (D-StructureDeleteSave, port of Net4.8
        /// c901c89a/044d94a9). The server also deletes every location of the structure, and every structure under it at all
        /// levels with their locations, so the user confirms a question naming the structure, its location count and its
        /// child structure count (D-DeepDeleteScope), and a user who is not the structure's user also needs Review access
        /// (<see cref="StructureDeletePrompt"/>). Nothing is sent when either count cannot be read. A failed save shows
        /// the server's fault and leaves no delete pending; before, Remove only queued the delete for the next structure save.
        /// </summary>
        public override void Delete() => _ = DeleteAsync();

        async Task DeleteAsync()
        {
            long locationCount;
            long childStructureCount;
            try
            {
                locationCount = await Store.Structures.NumberOfLocations(ID);
                childStructureCount = await Store.Structures.NumberOfDescendantStructures(ID);
            }
            catch (Exception e)
            {
                AnnotationOverlay.ShowFaultExceptionMsgBox(e);
                return;
            }

            string name = StructureDeletePrompt.Name(modelObj.Type?.Name, ID, modelObj.Label);
            if (!StructureDeletePrompt.MayDelete(Username, Viking.UI.State.UserCredentials?.UserName, VolumeAccessRoles.HasReviewAccess()))
            {
                MessageBox.Show(StructureDeletePrompt.RefusalMessage(name, Username), "Delete structure", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (MessageBox.Show(StructureDeletePrompt.Question(name, locationCount, childStructureCount), "Delete structure",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                return;
            }

            Viking.AnnotationServiceTypes.Interfaces.DBACTION originalAction = modelObj.DBAction;
            await Store.Structures.Remove(modelObj);
            Exception? failure = await StructureDeletePrompt.SaveFailure(Store.Structures.Save, () => Store.Structures.LastSaveFault);
            if (failure is null)
                return;

            // The store puts a failed save's objects back in its pending set; without this the DELETE would ride along with
            // the next structure save.
            modelObj.DBAction = originalAction;
            AnnotationOverlay.ShowFaultExceptionMsgBox(failure);
        }

        bool IEquatable<Structure>.Equals(Structure other) => modelObj.ID == other.modelObj.ID;

        public bool Equals(Structure x, Structure y) => x.modelObj.ID == y.modelObj.ID;

        public int GetHashCode(Structure obj) => obj.modelObj.GetHashCode();
    }
}
