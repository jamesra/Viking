using System.ComponentModel;
using System.Windows.Forms;
using Viking.ViewModels;


namespace WebAnnotation.UI.Forms
{
    public partial class PenAnnotationViewForm : Form
    {

        /// <summary>
        /// Currently displayed section
        /// </summary>
        [Browsable(false)]
        public Viking.ViewModels.SectionViewModel Section
        {
            get => SectionView.Section;
            set => SectionView.Section = value;
        }

        public PenAnnotationViewForm()
        {
            InitializeComponent();
        }

        public PenAnnotationViewForm(Viking.ViewModels.SectionViewModel section)
        {
            InitializeComponent();

            SectionView.Section = section;
            MatchMainViewer();
        }

        /// <summary>
        /// Opens on the main viewer's position and zoom instead of the designer's downsample 256, which showed the whole
        /// section (Docs RC, 2026-12-06).
        /// </summary>
        private void MatchMainViewer()
        {
            Viking.UI.Controls.SectionViewerControl? main = Viking.UI.State.ViewerControl;
            if (main is null)
                return;

            SectionView.Camera.LookAt = main.Camera.LookAt;
            SectionView.Camera.Downsample = main.Camera.Downsample;
        }

        /// <summary>
        /// Create a new form or use the existing form and show the specified section
        /// </summary>
        /// <param name="section"></param>
        /// <returns></returns>
        public static PenAnnotationViewForm Show(SectionViewModel section)
        {
            //  SectionViewerForm form = new SectionViewerForm(section);
            //  form.Show();
            PenAnnotationViewForm? form = Global.PenAnnotationForm;
            if (form is null)
            {
                form = new PenAnnotationViewForm(section);
                Global.PenAnnotationForm = form;
            }
            else if (form.IsDisposed)
            {
                form = new PenAnnotationViewForm(section);
                Global.PenAnnotationForm = form;
            }
            else
            {
                form.Section = section;
                form.MatchMainViewer();
            }

            form.WindowState = FormWindowState.Maximized;
            form.Show();

            return form;
        }
    }
}
