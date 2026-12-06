using Microsoft.Xna.Framework;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Threading;
using Viking.Common;
using Viking.UI;
using Viking.UI.Forms;
using Viking.ViewModels;
using Viking.VolumeModel;

namespace Viking
{
    public partial class VikingMain : Form
    {

        public VikingMain()
        {
            InitializeComponent();

            TabsModules.TabCategory = TABCATEGORY.ACTION;
        }


        /// <summary>
        /// I only have this in case Asynch file IO completes, in which case I want the screen to refresh
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void timer_Tick(object sender, EventArgs e)
        {
            //this.Refresh();
        }

        private void VikingMain_FormClosed(object sender, FormClosedEventArgs e)
        {
            CacheCleaningTimer.Enabled = false;
            Global.PrintAllocatedTextures();
            Global.PrintAllocatedTextureReaders();
        }

        private void CacheCleaningTimer_Tick(object sender, EventArgs e)
        {
            //Fire off a thread to clean the disk

            Global.TextureCache.ReduceCacheFootprint(null);
            Global.TileViewModelCache.ReduceCacheFootprint(null);
            Viking.VolumeModel.Global.TileCache.ReduceCacheFootprint(null);

            //ThreadPool.QueueUserWorkItem(Global.TextureCache.ReduceCacheFootprint, null);
            //ThreadPool.QueueUserWorkItem(, Global.TileViewModelCache.ReduceCacheFootprint, null);
            //ThreadPool.QueueUserWorkItem(Viking.VolumeModel.Global.TileCache.ReduceCacheFootprint, null);

            Viking.UI.State.volume?.ReduceCacheFootprint(null!); // null is valid parameter for this method


            /*
            if (DiskCleanupThread is null)
            {
                DiskCleanupThread = CreateThread("Disk Texture Cleanup", new ThreadStart(Global.TextureCache.ReduceCacheFootprint));
                DiskCleanupThread.Start(); 
            }
            else
            {
                if (DiskCleanupThread.IsAlive == false)
                {
                    DiskCleanupThread = CreateThread("Disk Texture Cleanup", new ThreadStart(Global.TextureCache.ReduceCacheFootprint)); 
                    DiskCleanupThread.Start(); 
                }
            }
            
            
            //Fire off a thread to clean tiles
            if (TileViewModelThread is null)
            {
                TileViewModelThread = CreateThread("TileViewModel Cleanup", new ThreadStart(Global.TileViewModelCache.ReduceCacheFootprint));
                TileViewModelThread.Start();
            }
            else
            {
                if (TileViewModelThread.IsAlive == false)
                {
                    TileViewModelThread = CreateThread("TileViewModel Cleanup", new ThreadStart(Global.TileViewModelCache.ReduceCacheFootprint));
                    TileViewModelThread.Start();
                }
            }
            
            
            //Fire off a thread to clean tiles
            if (TileThread is null)
            {
                TileThread = CreateThread("Tile Cleanup", new ThreadStart(Viking.VolumeModel.Global.TileCache.ReduceCacheFootprint));
                TileThread.Start();
            }
            else
            {
                if (TileThread.IsAlive == false)
                {
                    TileThread = CreateThread("Tile Cleanup", new ThreadStart(Viking.VolumeModel.Global.TileCache.ReduceCacheFootprint));
                    TileThread.Start();
                }
            }
             */

        }


        /// <summary>
        /// Load the first section by default
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void VikingMain_Load(object sender, EventArgs e)
        {
            TextureRequestQueue.StartWorkers();
            _ = PendingTextureQueue.PostPump(500); //Start the queue to load textures
            PendingTextureQueue.StartSortTimer();

            if (UI.State.volume is null)
            {
                return;
            }

            bool GestureConfigured = GestureSupport.ConfigureDefaultGestures(this.Handle);
            Trace.WriteLine($"Gesture support configuration: {(GestureConfigured ? "Successful" : "Failed")} ");

            //bool RegisteredTouch = Touch.RegisterTouchWindow(this.Handle, TouchRegisterOptions.None);

            //
            //bool RegisteredTouchHitTesting = Touch.RegisterTouchHitTestingWindow(this.Handle, TouchHitTesting.Client);

            //Calling EnableMouseInPointer routes mouse inpt to WM_POINT* events.  It was simpler to only have pen inputs send those events.  
            //However, for some reason setting MouseInPointer allowed the pen buttons to properly set the SecondButtonUp/Down flags in the pointer state.
            //
            bool MouseInPointerEnabled = WinMsgInput.EnableMouseInPointer(true);

            this.Text = UI.State.volume.Name + " — Viking " + AboutBox.AssemblyVersion;

            /* PORT
            if (UI.State.volume.Sections is null)
                return;

            if (UI.State.volume.Sections.Length == 0)
                return;
             */

            SectionViewModel DefaultSection = UI.State.volume.SectionViewModels[UI.State.volume.DefaultSectionNumber];

            SectionViewerForm SectionViewer = SectionViewerForm.Show(DefaultSection);

            // A clip recording places the view itself; the centring below finishes later on its own and moved the camera
            // in the middle of a clip (a whole-section view after a step, or the wrong cell after a zoom).
            bool UseDefaultPosition = !UI.State.DemoMode;

            //Check if we have startup arguments to send us to a specific location
            if (UI.State.StartupArguments != null)
            {
                try
                {
                    // Location ID is applied by AnnotationOverlay after the store is ready.
                    // Do not recenter on the default section or the later camera jump overwrites it.
                    if (!string.IsNullOrWhiteSpace(UI.State.StartupArguments["Location"]))
                        UseDefaultPosition = false;

                    string strX = UI.State.StartupArguments["X"];
                    string strY = UI.State.StartupArguments["Y"];
                    string strZ = UI.State.StartupArguments["Z"];

                    if (string.IsNullOrWhiteSpace(UI.State.StartupArguments["Location"])
                        && strX != null && strY != null && strZ != null)
                    {
                        UseDefaultPosition = false;
                        float X = System.Convert.ToSingle(strX, System.Globalization.CultureInfo.InvariantCulture);
                        float Y = System.Convert.ToSingle(strY, System.Globalization.CultureInfo.InvariantCulture);
                        int Z = System.Convert.ToInt32(strZ, System.Globalization.CultureInfo.InvariantCulture);

                        SectionViewer.GoToLocation(new Vector2(X, Y), Z, false);
                    }
                }
                catch (Exception)
                {
                    //Oh well, just go to the default

                    Trace.WriteLine("Unable to restore view position from application settings.");
                    UseDefaultPosition = true;
                }
            }

            //Adjust the downsample level
            try
            {
                string strDownsample = UI.State.StartupArguments["DS"];
                if (strDownsample != null)
                {
                    float Downsample = System.Convert.ToSingle(strDownsample, System.Globalization.CultureInfo.InvariantCulture);
                    SectionViewer.CameraDownsample = Downsample;
                }
                else
                {
                    SectionViewer.CameraDownsample = 32;
                }
            }
            catch (Exception)
            {
                Trace.WriteLine("Unable to restore downsample level from application settings.");
            }

            if (UseDefaultPosition)
            {
                Task.Run(async () =>
                    {
                        //default to centering the viewer on startup 
                        MappingBase map = Viking.UI.State.volume.GetTileMapping(
                            Viking.UI.State.volume.DefaultVolumeTransform, DefaultSection.Number, null, null);

                        if (map != null)
                        {
                            if (map.Initialized == false)
                                await map.Initialize(CancellationToken.None);

                            Geometry.Vector2 Center = map.ControlBounds.Center;
                            await State.MainThreadDispatcher.BeginInvoke(new Action(() =>
                            {
                                var CameraDownsample = Math.Max(map.ControlBounds.Width / SectionViewer.Width,
                                    map.ControlBounds.Height / SectionViewer.Height);
                                SectionViewer.GoToLocation(new Vector2((float)Center.X, (float)Center.Y),
                                    DefaultSection.Number, true, CameraDownsample);
                            }));
                        }
                    }
                );
            }
        }


        private void vikingHomepageToolStripMenuItem_Click(object sender, EventArgs e)
        {
            using System.Diagnostics.Process WebBrowser = new();
            WebBrowser.StartInfo.FileName = "http://connectomes.utah.edu/";
            WebBrowser.Start();
        }

        private void changeLogToolStripMenuItem_Click(object sender, EventArgs e) => ChangelogStartup.Show();

        /// <summary>Opens the command help window (as F1 in the viewer does); nothing happens before a viewer is open.</summary>
        private void commandHelpWindowToolStripMenuItem_Click(object sender, EventArgs e) => Viking.UI.State.ViewerControl?.ShowHelpWindow();

        /// <summary>Shows the change log the first time this version starts, once the main window is up.</summary>
        private void VikingMain_Shown(object sender, EventArgs e)
        {
            if (!UI.State.DemoMode)
                ChangelogStartup.ShowIfFirstRunOfVersion();
        }

        private void versionInfoToolStripMenuItem_Click(object sender, EventArgs e)
        {
            using AboutBox aboutBox = new();
            aboutBox.ShowDialog();

            return;
        }
    }
}
