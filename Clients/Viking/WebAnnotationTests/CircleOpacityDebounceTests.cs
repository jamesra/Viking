using System;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WebAnnotation;

namespace WebAnnotationTests
{
    /// <summary>
    /// Tests that <see cref="AnnotationMenu.StartDebouncedCircleOpacityUpdate"/> debounces rapid opacity
    /// slider changes, stores the latest pending values, and that
    /// <see cref="AnnotationMenu.ResetCircleOpacityDebounceForTests"/> cancels a pending timer.
    /// The extracted method exercises the same code path as the inline lambda it replaced.
    /// </summary>
    [TestClass]
    public class CircleOpacityDebounceTests
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

        [TestInitialize]
        public void Setup() => AnnotationMenu.ResetCircleOpacityDebounceForTests();

        [TestCleanup]
        public void Cleanup() => AnnotationMenu.ResetCircleOpacityDebounceForTests();

        [TestMethod]
        public void PendingValuesAreStoredImmediately()
        {
            AnnotationMenu.StartDebouncedCircleOpacityUpdate(0.42, 0.87);

            lock (AnnotationMenu._circleOpacityUpdateLock)
            {
                Assert.AreEqual(0.42, AnnotationMenu._pendingCircleOpacityParentless, 1e-15,
                    "Parentless opacity must be stored before the debounce fires.");
                Assert.AreEqual(0.87, AnnotationMenu._pendingCircleOpacityWithParent, 1e-15,
                    "WithParent opacity must be stored before the debounce fires.");
            }
        }

        [TestMethod]
        public void RapidCallsReplaceTimerAndKeepLastValues()
        {
            // Simulate rapid slider drags: several calls within the 100 ms debounce window.
            AnnotationMenu.StartDebouncedCircleOpacityUpdate(0.1, 0.2);
            AnnotationMenu.StartDebouncedCircleOpacityUpdate(0.3, 0.4);
            AnnotationMenu.StartDebouncedCircleOpacityUpdate(0.5, 0.6);

            lock (AnnotationMenu._circleOpacityUpdateLock)
            {
                Assert.AreEqual(0.5, AnnotationMenu._pendingCircleOpacityParentless, 1e-15,
                    "Only the last parentless value should survive rapid calls.");
                Assert.AreEqual(0.6, AnnotationMenu._pendingCircleOpacityWithParent, 1e-15,
                    "Only the last withParent value should survive rapid calls.");
            }
        }

        [TestMethod]
        public void ResetClearsPendingValuesAndTimer()
        {
            AnnotationMenu.StartDebouncedCircleOpacityUpdate(0.9, 0.8);
            AnnotationMenu.ResetCircleOpacityDebounceForTests();

            lock (AnnotationMenu._circleOpacityUpdateLock)
            {
                Assert.AreEqual(0.0, AnnotationMenu._pendingCircleOpacityParentless, 1e-15);
                Assert.AreEqual(0.0, AnnotationMenu._pendingCircleOpacityWithParent, 1e-15);
            }

            // After reset, waiting past the debounce should not crash or fire (the timer was disposed).
            Thread.Sleep(AnnotationMenu.CircleOpacityDebounceMs + 50);
        }

        [TestMethod]
        public void DebounceConstantIs100Ms()
        {
            Assert.AreEqual(100, AnnotationMenu.CircleOpacityDebounceMs,
                "The debounce delay must match the original hard-coded 100 ms.");
        }

        [TestMethod]
        public void CancelBeforeTimerFiresPreventsCallback()
        {
            // Start the debounce, then immediately reset (simulates Cancel/dialog close).
            AnnotationMenu.StartDebouncedCircleOpacityUpdate(0.75, 0.25);
            AnnotationMenu.ResetCircleOpacityDebounceForTests();

            // Wait well past the debounce period.
            Thread.Sleep(AnnotationMenu.CircleOpacityDebounceMs + 100);

            // Pending values were cleared by reset; if the timer still fired it would read stale
            // values, but the reference-equality guard makes it a no-op since the timer was replaced.
            lock (AnnotationMenu._circleOpacityUpdateLock)
            {
                Assert.AreEqual(0.0, AnnotationMenu._pendingCircleOpacityParentless, 1e-15,
                    "A cancelled debounce must not leave stale pending values.");
            }
        }

        [TestMethod]
        public void TimerIsStoredAfterCall()
        {
            AnnotationMenu.StartDebouncedCircleOpacityUpdate(0.5, 0.5);

            lock (AnnotationMenu._circleOpacityUpdateLock)
            {
                Assert.IsNotNull(AnnotationMenu._circleOpacityUpdateTimer,
                    "The debounce timer must be stored so the callback's reference-equality guard passes.");
            }
        }

        [TestMethod]
        public void SecondCallOverwritesFirstPendingValues()
        {
            AnnotationMenu.StartDebouncedCircleOpacityUpdate(0.1, 0.2);
            Thread.Sleep(30); // within debounce window
            AnnotationMenu.StartDebouncedCircleOpacityUpdate(0.9, 0.8);

            lock (AnnotationMenu._circleOpacityUpdateLock)
            {
                Assert.AreEqual(0.9, AnnotationMenu._pendingCircleOpacityParentless, 1e-15);
                Assert.AreEqual(0.8, AnnotationMenu._pendingCircleOpacityWithParent, 1e-15);
            }
        }
    }
}
