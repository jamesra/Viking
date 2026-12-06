using System;
using System.ServiceModel;
using WebAnnotationModel;

namespace WebAnnotation.UI.Commands
{
    internal class ToggleLocationIsTerminalCommand(Viking.UI.Controls.SectionViewerControl parent,
                                     LocationObj loc) : Viking.UI.Commands.Command(parent)
    {
        private readonly LocationObj target = loc;

        public override void OnActivate() => Parent.BeginInvoke((Action)delegate () { Execute(); });

        protected override void Execute()
        {
            bool previous = target.Terminal;
            bool previousOffEdge = target.OffEdge;
            target.Terminal = !target.Terminal;
            try
            {
                Store.Locations.Save();
                // Ctrl+Z undoes it, as it does the context menu's Terminal toggle (Docs RC 2026-12-06).
                UndoManager.PushLocationFlags("Toggle Terminal", target, previous, previousOffEdge);
                if (target.Terminal)
                    AnnotationOverlay.CurrentOverlay?.PlayFlagFeedback(FlagFeedbackKind.Celebration, target.VolumeCenter());
            }
            catch (FaultException ex)
            {
                AnnotationOverlay.ShowFaultExceptionMsgBox(ex);
                target.Terminal = previous;
            }

            base.Execute();
        }
    }
}
