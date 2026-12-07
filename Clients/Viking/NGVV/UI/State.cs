using System;
using System.Collections.Generic;
using System.Diagnostics;
using Viking.Common;
using Viking.ViewModels;

namespace Viking.UI
{
    public class State
    {
        public static VikingMain Appwindow;

        public static System.Windows.Forms.Form MdiParent => State.Appwindow;

        /// <summary>
        /// Dispatcher for invoking methods on the main thread. 
        /// </summary>
        public static System.Windows.Threading.Dispatcher MainThreadDispatcher;

        public static Viking.UI.Forms.SectionViewerForm ViewerForm;

        public static void InvalidateViewerControl() => ViewerControl?.Invalidate();

        /// <summary>
        /// The section viewer control for creating commands
        /// 
        /// This is not going in the right direction for supporting multiple viewer controls,
        /// but that is a major rewrite and I needed the extensions to work cleanly.
        /// </summary>
        public static Viking.UI.Controls.SectionViewerControl? ViewerControl => ViewerForm?.SectionControl;

        /// <summary>
        /// The scale bar of a captured figure (image width, image height, downsample → a black bar on transparent, or null when
        /// the volume's scale is unknown). Set by the Measurement extension, which knows the scale; null without it.
        /// </summary>
        public static Func<int, int, double, System.Drawing.Bitmap?>? CaptureScaleBar { get; set; }

        /// <summary>
        /// The length of one volume pixel and its unit (e.g. 2.18, "nm") for a captured figure's description file, or null
        /// when the volume's scale is unknown. Set by the Measurement extension, as <see cref="CaptureScaleBar"/> is.
        /// </summary>
        public static Func<(double Length, string Unit)?>? VolumePixelSize { get; set; }

        public static string CurrentMode = "";



        //Stores userAccessLevel for the profided credentials: Include: Admin, Modify, Read
        public static string[] UserAccessLevel;

        //Current user access level as a single string value
        public static string userAccessLevel = "Exit";

        //User credentials used during authentication
        public static Duende.IdentityModel.Client.TokenResponse? UserBearerToken = null;

        public static System.Net.NetworkCredential UserCredentials = new("anonymous", "connectome");

        public static readonly System.Net.NetworkCredential AnonymousCredentials = new("anonymous", "connectome");

        private static readonly string CacheSubPath = "Cache";
        public static readonly string CachePath = System.Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + "\\Viking\\" + CacheSubPath;

        public static string VolumeCachePath
        {
            get
            {
                if (volume != null)
                {
                    return GetVolumeCachePath(volume.Name);
                }

                throw new InvalidOperationException("Requesting Volume Cache Path before volume.name is available");

            }
        }

        public static string GetVolumeCachePath(string VolumeName) => System.IO.Path.Combine(CachePath, VolumeName);

        /// <summary>The open volume's name; throws before a volume is loaded, as <see cref="VolumeCachePath"/> does.</summary>
        public static string VolumeName =>
            volume?.Name ?? throw new InvalidOperationException("Requesting the volume name before a volume is loaded");

        /// <summary>
        /// The open volume's folder for what the user made (bookmarks, section references), in <c>%APPDATA%\Viking</c>, apart
        /// from the image cache and the install folder (<see cref="Viking.Common.UserDataPaths"/>, q000965).
        /// </summary>
        public static string VolumeUserDataPath => Viking.Common.UserDataPaths.VolumeFolder(VolumeName);

        public static string TextureCachePath => System.IO.Path.Combine(State.VolumeCachePath, TextureCacheFolderName);

        /// <summary>Name of the texture cache folder inside a volume's cache folder.</summary>
        public const string TextureCacheFolderName = "Textures";

        /// <summary>
        /// The texture cache folder of <paramref name="VolumeName"/>. Only this folder may be indexed by the texture cache:
        /// trimming the cache deletes the files it indexed, and the volume folder also holds bookmarks, section references
        /// and annotation user settings (Docs RC, 2026-12-06).
        /// </summary>
        public static string GetTextureCachePath(string VolumeName) => System.IO.Path.Combine(GetVolumeCachePath(VolumeName), TextureCacheFolderName);

        public static void ClearVolumeTextureCache()
        {
            if (System.IO.Directory.Exists(State.TextureCachePath))
            {
                System.IO.Directory.Delete(State.TextureCachePath, true);
                System.IO.Directory.CreateDirectory(State.TextureCachePath);
            }
        }

        static State()
        {

        }

        #region Events

        /// <summary>
        /// Fires when the user asks to show/hide a control type
        /// </summary>
        public static event ViewChangeEventHandler ViewChanged { add { } remove { } }

        #endregion

        #region Drag Drop Code

        public static System.Windows.Forms.MouseButtons DragDropButton;
        private static IUIObject? _DragDropObject;

        public static IUIObject? DragDropObject
        {
            get => _DragDropObject;
            set => _DragDropObject = value;
        }

        /// <summary>
        /// When an image is dragged we want to draw the image relative to where the
        /// image center was when the person started the drag operation. 
        /// </summary>
        public static System.Drawing.Point DragDropOrigin = new(0, 0);
        #endregion 

        #region Selection State

        private static IUIObjectBasic? _SelectedObject;

        /// <summary>
        /// The currently selected object in the UI
        /// </summary>
        public static IUIObjectBasic? SelectedObject
        {
            get => _SelectedObject;
            set
            {
                bool FireEvent = _SelectedObject != value;
                _SelectedObject = value;
                if (FireEvent && ItemSelected != null)
                {
                    Viking.Common.ObjectSelectedEventArgs Args = new(value);
                    ItemSelected(value, Args);
                }
                if (value != null)
                {
                    Trace.WriteLine("Selected Object: " + value.ToString(), "UI");
                }
                else
                {
                    Trace.WriteLine("Selected Object: null", "UI");
                }
            }
        }

        /// <summary>
        /// Fired when an object is selected in the UI
        /// </summary>
        public static event ObjectSelectedEventHandler ItemSelected;

        #endregion


        /// <summary>
        /// If this is true we remember the last transform used for each section and switch to that transform if we display that section
        /// If false we use the transform from the last section we viewed if it is available. 
        /// </summary>
        public static bool UseSectionSpecificTransform = false;

        /// <summary>
        /// Set to true if we want to display the transform mesh used to create the image
        /// </summary>
        public static bool ShowStosMesh = false;

        /// <summary>
        /// Set to true if we want to show the mesh for indi
        /// </summary>
        public static bool ShowTileMesh = false;

        private static VolumeViewModel? _volume = null;

        /// <summary>
        /// The volume currently being viewed
        /// </summary>
        public static VolumeViewModel volume
        {
            get => _volume;
            set => _volume = value;
        }

        /// <summary>
        /// Identity resource name for the open volume (e.g. RC2). Used for SBFSEM-tools deep links.
        /// Falls back to VikingXML volume name when the user opened a URL without the Identity tree.
        /// </summary>
        public static string? IdentityVolumeName { get; set; }

        /// <summary>
        /// URL of the correction service Identity assigned to the open annotation context, or null when none is
        /// assigned (or the volume was opened by URL). Set by the login flow; the server-tree viewer uses it to apply section-correction shims.
        /// </summary>
        public static string? CorrectionServiceUrl { get; set; }

        /// <summary>
        /// Annotation database of the open context; with the active StosGroup it names the correction set to request
        /// from <see cref="CorrectionServiceUrl"/>.
        /// </summary>
        public static string? CorrectionDatabaseName { get; set; }

        /// <summary>
        /// Identity Server URL from this login (launch-exchange or login view). Used to reload
        /// accessible segmentation services mid-session without another login.
        /// </summary>
        public static string? IdentityServerUrl { get; set; }

        /// <summary>
        /// Recent segmentation endpoints for the mid-session picker. Snapshot of user settings at login,
        /// updated when the user selects a server from the Annotation menu.
        /// </summary>
        public static List<string> RecentSegmentationServiceUrls { get; set; } = [];

        /// <summary>
        /// Host writes LastSegmentationServiceUrl and recent history. Null endpoint means None.
        /// Assigned by Viking.exe after a successful login dialog.
        /// </summary>
        public static Action<string?>? PersistSegmentationServiceSelection { get; set; }

        /// <summary>
        /// Volume endpoint URL currently open (normalized at login). Used to match viking:// deep links
        /// for same-volume single-instance activation.
        /// </summary>
        public static string? VolumeUrl { get; set; }

        /// <summary>
        /// Base URL for opening a cell in SBFSEM-tools (default https://sbfsem-tools.com/open).
        /// Used by Identity bounce after auth; the menu opens the bounce URL, not this directly.
        /// </summary>
        public static string SbfsemToolsOpenUrl { get; set; } = "https://sbfsem-tools.com/open";

        /// <summary>
        /// Identity WebManagement bounce URL for Open in SBFSEM-tools
        /// (default https://identity.codepharm.net:4001/SbfsemOpen/Redirect).
        /// </summary>
        public static string SbfsemToolsIdentityBounceUrl { get; set; } = "https://identity.codepharm.net:4001/SbfsemOpen/Redirect";

        /// <summary>
        /// Arguments passed to Viking on startup
        /// </summary>
        public static System.Collections.Specialized.NameValueCollection StartupArguments = [];

        /// <summary>
        /// Jumps the open viewer to a Location ID. Set by the annotation module once its overlay exists; used when a
        /// viking://open?location=... link is handed to a Viking that is already running.
        /// </summary>
        public static Func<long, System.Threading.Tasks.Task>? GoToLocationIdHandler { get; set; }

        /// <summary>
        /// Registered by WebAnnotation to navigate to a Location ID (AskServer). Used by deep-link activation.
        /// </summary>
        public static Action<long>? GoToAnnotationLocation { get; set; }

        /// <summary>
        /// Registered by WebAnnotation to ask auto-polygonize for a location's proposed outline at once, after
        /// <see cref="GoToAnnotationLocation"/> went there. Used by deep links with <c>propose=1</c>.
        /// </summary>
        public static Action<long>? ProposeAnnotationLocation { get; set; }

    }
}
