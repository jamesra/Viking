using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WebAnnotation;

namespace WebAnnotationTests
{
    /// <summary>
    /// Tests that <see cref="AnnotationMenu.StartDebouncedCircleOpacityUpdate"/> debounces rapid opacity
    /// slider changes into one preview pass with the latest values, that a timer callback which was already
    /// queued when a newer change or a cancel arrived starts no pass, and that
    /// <see cref="AnnotationMenu.ResetCircleOpacityDebounceForTests"/> cancels a pending timer.
    /// Every test replaces <see cref="AnnotationMenu.CircleOpacityPreviewPass"/> with a recorder, so a fired
    /// debounce is observed here and never reaches the annotation overlay.
    /// </summary>
    [TestClass]
    public class CircleOpacityDebounceTests
    {
        /// <summary>Longest wait for a pass that must start; generous because the timer and the pass use the thread pool.</summary>
        private static readonly TimeSpan PassTimeout = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Wait in milliseconds after which a pass that has not started is taken as not coming: three debounce
        /// periods. A loaded machine can only make these checks miss a late pass, never fail a correct one.
        /// </summary>
        private const int SettleMs = AnnotationMenu.CircleOpacityDebounceMs * 3;

        private Action<double, double, CancellationToken> _savedPass = null!;
        private PassRecorder _recorder = null!;

        /// <summary>Stands in for the circle preview pass and records each call; called on thread-pool threads.</summary>
        private sealed class PassRecorder
        {
            private readonly ConcurrentQueue<(double Parentless, double WithParent, CancellationToken Token, TimeSpan At)> _passes = new();
            private readonly SemaphoreSlim _started = new(0);
            private readonly Stopwatch _clock = Stopwatch.StartNew();

            /// <summary>Time since this recorder was created; a pass's <c>At</c> is on the same clock.</summary>
            public TimeSpan Now => _clock.Elapsed;

            /// <summary>Every pass started so far, oldest first.</summary>
            public (double Parentless, double WithParent, CancellationToken Token, TimeSpan At)[] Passes => _passes.ToArray();

            public void Run(double parentless, double withParent, CancellationToken token)
            {
                _passes.Enqueue((parentless, withParent, token, _clock.Elapsed));
                _started.Release();
            }

            /// <summary>Waits for one more pass to start. False when none started within <see cref="PassTimeout"/>.</summary>
            public bool WaitForPass() => _started.Wait(PassTimeout);
        }

        [TestInitialize]
        public void Setup()
        {
            AnnotationMenu.ResetCircleOpacityDebounceForTests();
            _savedPass = AnnotationMenu.CircleOpacityPreviewPass;
            _recorder = new PassRecorder();
            AnnotationMenu.CircleOpacityPreviewPass = _recorder.Run;
        }

        [TestCleanup]
        public void Cleanup()
        {
            AnnotationMenu.ResetCircleOpacityDebounceForTests();
            AnnotationMenu.CircleOpacityPreviewPass = _savedPass;
        }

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
                Assert.IsNull(AnnotationMenu._circleOpacityUpdateTimer);
            }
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

            Thread.Sleep(SettleMs);

            Assert.AreEqual(0, _recorder.Passes.Length, "A debounce cancelled before its timer fires must not start a pass.");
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

        [TestMethod]
        public void FiredDebounceRunsOnePassWithTheStoredValues()
        {
            TimeSpan called = _recorder.Now;
            AnnotationMenu.StartDebouncedCircleOpacityUpdate(0.42, 0.87);

            Assert.IsTrue(_recorder.WaitForPass(), "The debounce timer must start a preview pass.");
            Thread.Sleep(SettleMs);

            var passes = _recorder.Passes;
            Assert.AreEqual(1, passes.Length, "The timer is one-shot: one slider change starts one pass.");
            Assert.AreEqual(0.42, passes[0].Parentless, 1e-15);
            Assert.AreEqual(0.87, passes[0].WithParent, 1e-15);
            Assert.IsFalse(passes[0].Token.IsCancellationRequested, "A pass nothing replaced keeps a live token.");

            // Half the delay: a timer may fire a clock tick (about 16 ms) early, and a pass that skipped the
            // debounce starts within a few milliseconds.
            double waitedMs = (passes[0].At - called).TotalMilliseconds;
            Assert.IsTrue(waitedMs >= AnnotationMenu.CircleOpacityDebounceMs / 2.0,
                $"The pass must wait for the debounce delay; it started after {waitedMs:F1} ms.");
        }

        [TestMethod]
        public void RapidCallsRunOnePassWithTheLastValues()
        {
            // Timer callbacks take this lock first, so holding it keeps a slow test run from letting an
            // earlier timer fire between the calls.
            lock (AnnotationMenu._circleOpacityUpdateLock)
            {
                AnnotationMenu.StartDebouncedCircleOpacityUpdate(0.1, 0.2);
                AnnotationMenu.StartDebouncedCircleOpacityUpdate(0.3, 0.4);
                AnnotationMenu.StartDebouncedCircleOpacityUpdate(0.5, 0.6);
            }

            Assert.IsTrue(_recorder.WaitForPass(), "The last call's timer must start a preview pass.");
            Thread.Sleep(SettleMs);

            var passes = _recorder.Passes;
            Assert.AreEqual(1, passes.Length, "Calls inside the debounce window collapse into one pass.");
            Assert.AreEqual(0.5, passes[0].Parentless, 1e-15);
            Assert.AreEqual(0.6, passes[0].WithParent, 1e-15);
        }

        /// <summary>
        /// The reference-equality guard: the first timer fires while the lock is held, so its callback is already
        /// running (blocked on the lock) when the second call disposes and replaces it. Disposing cannot stop that
        /// callback; the guard must.
        /// </summary>
        [TestMethod]
        public void CallbackQueuedBeforeANewerCallStartsNoPass()
        {
            lock (AnnotationMenu._circleOpacityUpdateLock)
            {
                AnnotationMenu.StartDebouncedCircleOpacityUpdate(0.1, 0.2);
                Thread.Sleep(SettleMs);
                AnnotationMenu.StartDebouncedCircleOpacityUpdate(0.9, 0.8);
            }

            Assert.IsTrue(_recorder.WaitForPass(), "The newer call's timer must start a preview pass.");
            Thread.Sleep(SettleMs);

            var passes = _recorder.Passes;
            Assert.AreEqual(1, passes.Length, "The replaced timer's queued callback must not start a second pass.");
            Assert.AreEqual(0.9, passes[0].Parentless, 1e-15);
            Assert.AreEqual(0.8, passes[0].WithParent, 1e-15);
        }

        /// <summary>
        /// The guard on Cancel: the timer fires while the lock is held, then the debounce is stopped (timer set to
        /// null, as Cancel does) before the blocked callback gets the lock.
        /// </summary>
        [TestMethod]
        public void CallbackQueuedBeforeCancelStartsNoPass()
        {
            lock (AnnotationMenu._circleOpacityUpdateLock)
            {
                AnnotationMenu.StartDebouncedCircleOpacityUpdate(0.75, 0.25);
                Thread.Sleep(SettleMs);
                AnnotationMenu.ResetCircleOpacityDebounceForTests();
            }

            Thread.Sleep(SettleMs);

            Assert.AreEqual(0, _recorder.Passes.Length, "A callback queued before the cancel must not start a pass.");
        }

        [TestMethod]
        public void NextPassCancelsThePreviousPassToken()
        {
            AnnotationMenu.StartDebouncedCircleOpacityUpdate(0.1, 0.2);
            Assert.IsTrue(_recorder.WaitForPass(), "The first call's timer must start a preview pass.");
            CancellationToken first = _recorder.Passes[0].Token;
            Assert.IsFalse(first.IsCancellationRequested);

            AnnotationMenu.StartDebouncedCircleOpacityUpdate(0.3, 0.4);
            Assert.IsTrue(_recorder.WaitForPass(), "The second call's timer must start a preview pass.");

            var passes = _recorder.Passes;
            Assert.AreEqual(2, passes.Length);
            Assert.IsTrue(first.IsCancellationRequested, "Starting a pass cancels the one before it.");
            Assert.IsFalse(passes[1].Token.IsCancellationRequested);
            Assert.AreEqual(0.3, passes[1].Parentless, 1e-15);
            Assert.AreEqual(0.4, passes[1].WithParent, 1e-15);
        }
    }
}
