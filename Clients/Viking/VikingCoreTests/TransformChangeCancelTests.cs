using System.Reflection;
using System.Runtime.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.Common;
using Viking.UI.Commands;
using Viking.UI.Controls;

namespace VikingCoreTests
{
    /// <summary>
    /// Pins when a volume or section transform change cancels the running command (decision
    /// D-CancelCommandOnTransformChange): only a real change, and only for a non-default command that is still running.
    /// Commands are created uninitialized because their constructor wants a live <see cref="SectionViewerControl"/>.
    /// </summary>
    [TestClass]
    public class TransformChangeCancelTests
    {
        /// <summary>Stands in for any drawing command.</summary>
        private sealed class DrawingCommand : Command
        {
            public DrawingCommand() : base(null!) { }
        }

        private static T Uninitialized<T>() where T : Command => (T)FormatterServices.GetUninitializedObject(typeof(T));

        private static readonly TransformChangedEventArgs Changed = new("Grid", "Translate");

        [TestMethod]
        public void ARunningCommandIsCancelledWhenTheTransformChanges() =>
            Assert.IsTrue(SectionViewerControl.ShouldCancelOnTransformChange(Uninitialized<DrawingCommand>(), Changed));

        [TestMethod]
        public void SwitchingToOrFromNoTransformCancels()
        {
            Assert.IsTrue(SectionViewerControl.ShouldCancelOnTransformChange(Uninitialized<DrawingCommand>(), new TransformChangedEventArgs(null!, "Grid")));
            Assert.IsTrue(SectionViewerControl.ShouldCancelOnTransformChange(Uninitialized<DrawingCommand>(), new TransformChangedEventArgs("Grid", null!)));
        }

        [TestMethod]
        public void AnUnchangedTransformKeepsTheCommand() =>
            Assert.IsFalse(SectionViewerControl.ShouldCancelOnTransformChange(Uninitialized<DrawingCommand>(), new TransformChangedEventArgs("Grid", "Grid")));

        [TestMethod]
        public void TheDefaultCommandIsNeverCancelled() =>
            Assert.IsFalse(SectionViewerControl.ShouldCancelOnTransformChange(Uninitialized<DefaultCommand>(), Changed));

        [TestMethod]
        public void NoCommandOrAFinishedCommandIsLeftAlone()
        {
            Assert.IsFalse(SectionViewerControl.ShouldCancelOnTransformChange(null, Changed));

            DrawingCommand finished = Uninitialized<DrawingCommand>();
            typeof(Command).GetField("_Deactivated", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(finished, true);
            Assert.IsFalse(SectionViewerControl.ShouldCancelOnTransformChange(finished, Changed));
        }
    }
}
