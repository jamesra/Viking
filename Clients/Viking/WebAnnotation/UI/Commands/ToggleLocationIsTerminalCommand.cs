using System;
using System.Threading.Tasks;
using WebAnnotationModel.Objects;

namespace WebAnnotation.UI.Commands
{
    internal class ToggleLocationIsTerminalCommand(Viking.UI.Controls.SectionViewerControl parent,
                                     LocationObj loc) : Viking.UI.Commands.Command(parent)
    {
        private readonly LocationObj target = loc;

        public override void OnActivate() => Parent.BeginInvoke((Action)Execute);

        protected override void Execute()
        {
            _ = ExecuteAsync();
        }

        /// <summary>
        /// Toggles Terminal and saves; when the save fails the error is shown and the previous value is restored.
        /// </summary>
        async Task ExecuteAsync()
        {
            bool previous = target.Terminal;
            bool previousOffEdge = target.OffEdge;
            target.Terminal = !target.Terminal;
            if (!await AnnotationOverlay.SaveLocationsWithMessageBoxOnError())
            {
                target.Terminal = previous;
            }
            else
            {
                // Ctrl+Z undoes it, as it does the context menu's Terminal toggle (Docs RC 2026-12-06).
                UndoManager.PushLocationFlags("Toggle Terminal", target, previous, previousOffEdge);
            }

            if (!previous && target.Terminal)
            {
                AnnotationOverlay.CurrentOverlay?.PlayFlagFeedback(FlagFeedbackKind.Celebration, target.VolumeCenter());
            }

            base.Execute();
        }
    }
}