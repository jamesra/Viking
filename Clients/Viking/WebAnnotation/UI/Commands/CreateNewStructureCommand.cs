using System;

using WebAnnotationModel;

namespace WebAnnotation.UI.Commands
{
    /// <summary>
    /// This command takes a structureObj and LocationObj defined by other commands and commits them to the database
    /// </summary>
    internal class CreateNewStructureCommand(Viking.UI.Controls.SectionViewerControl parent,
                                           StructureObj structure,
                                           LocationObj location) : AnnotationCommandBase(parent)
    {
        /// <summary>Shown after "Active command" in the help window.</summary>
        public override string Purpose => "Create structure";

        private readonly StructureObj newStruct = structure;
        private readonly LocationObj newLoc = location;

        public override void OnActivate() => Parent.BeginInvoke((Action)delegate () { Execute(); });

        protected override void Execute()
        {
            //Create the new structure
            if (Store.Structures.Create(newStruct, newLoc, out LocationObj unused) is null)
            {
                // The store only logged the failure; the new structure is not on the server and is removed from the screen.
                AnnotationOverlay.ShowFaultExceptionMsgBox(Store.Structures.LastSaveFault ?? new InvalidOperationException("The server did not create the structure."));
            }
            else if (unused != null)
            {
                Global.LastEditedAnnotationID = unused.ID;
            }

            base.Execute();
        }
    }
}
