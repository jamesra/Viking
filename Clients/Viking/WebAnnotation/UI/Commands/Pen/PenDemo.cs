#nullable enable

using System;
using System.Collections.Generic;
using Viking.Demo;
using Viking.UI.Controls;

namespace WebAnnotation.UI.Commands
{
    /// <summary>
    /// The clip recorder's <c>pen</c> step (<see cref="Viking.UI.State.PenForRecording"/>): the stroke command a pen touch
    /// in empty space starts, fed the clip's points, then the choice buttons the overlay builds from the stroke. No
    /// button is pressed, so nothing is changed or saved.
    /// </summary>
    internal sealed class PenDemo : IPenDemo
    {
        private readonly SectionViewerControl parent;
        private readonly AnnotationOverlayPenFreeDrawCommandV2 stroke;
        private ActionSelectionCanvasControl? choices;
        private bool disposed;

        private PenDemo(SectionViewerControl parent, AnnotationOverlayPenFreeDrawCommandV2 stroke)
        {
            this.parent = parent;
            this.stroke = stroke;
        }

        public static IPenDemo Start(AnnotationOverlay overlay, SectionViewerControl parent, Geometry.Vector2 origin)
        {
            PenDemo demo = new(parent, overlay.StartPenPathForDemo(origin));
            demo.AddPoint(origin);
            return demo;
        }

        public void AddPoint(Geometry.Vector2 point)
        {
            if (choices is not null)
                throw new InvalidOperationException("the stroke is already finished");
            stroke.AddPointForDemo(point);
            parent.Invalidate();
        }

        public IReadOnlyList<string> Finish()
        {
            stroke.CompleteForDemo();
            choices = parent.CurrentCommand as ActionSelectionCanvasControl
                ?? throw new InvalidOperationException("the stroke offered no choices (it needs at least two points)");
            return choices.ChoicesForDemo;
        }

        public void Highlight(string label)
        {
            ActionSelectionCanvasControl shown = choices ?? throw new InvalidOperationException("the stroke is not finished");
            if (!shown.HighlightForDemo(label))
                throw new InvalidOperationException($"no choice is captioned \"{label}\"; the choices are: {string.Join("; ", shown.ChoicesForDemo)}");
        }

        public void Keep()
        {
            if (!WebAnnotationModel.RecordingWrites.KeepInMemory)
                throw new InvalidOperationException("keep needs record mode's in-memory saves, which are off");
            (choices ?? throw new InvalidOperationException("the stroke is not finished")).ExecuteForDemo();
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            if (ReferenceEquals(parent.CurrentCommand, choices) || ReferenceEquals(parent.CurrentCommand, stroke))
                parent.CurrentCommand?.CancelCommand();
        }
    }
}
