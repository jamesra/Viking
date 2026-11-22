using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Threading;
using System.Threading.Tasks;
using Viking.Common;

namespace VikingTests
{
    /// <summary>
    /// Unit tests for <see cref="TaskChaining.TryAsync"/>, exercising the fault-isolation
    /// contract used by <c>SectionViewerControl</c>'s adjacent-section texture preload.
    /// Bug pattern: a single discarded <c>Task.Run</c> lambda that awaits two sections in
    /// sequence skips the second when the first throws; per-section fault isolation fixes this.
    /// </summary>
    [TestClass]
    public class SectionViewerControlAdjacentPreloadTests
    {
        // ── Normal path ────────────────────────────────────────────────────────────

        [TestMethod]
        public async Task NormalCompletion_CallsAction()
        {
            bool called = false;
            await TaskChaining.TryAsync(
                action: () => { called = true; return Task.CompletedTask; });
            Assert.IsTrue(called, "The action must be called on normal completion.");
        }

        // ── Non-cancellation exceptions are swallowed ──────────────────────────────

        [TestMethod]
        public async Task NonCancelException_IsSwallowed()
        {
            // A throw inside the action must not propagate so the next sequential preload is not skipped.
            await TaskChaining.TryAsync(
                action: () => Task.FromException(new InvalidOperationException("missing section data")));
            // Reaching here means the exception was swallowed.
        }

        [TestMethod]
        public async Task NonCancelException_InvokesOnError()
        {
            Exception? caught = null;
            await TaskChaining.TryAsync(
                action: () => Task.FromException(new InvalidOperationException("boom")),
                onError: ex => caught = ex);
            Assert.IsNotNull(caught);
            Assert.IsInstanceOfType(caught, typeof(InvalidOperationException));
        }

        // ── OperationCanceledException propagates ──────────────────────────────────

        [TestMethod]
        public async Task OperationCanceled_Propagates()
        {
            // Cancellation is intentional; it must surface so callers can observe the abort.
            // Task.FromCanceled raises TaskCanceledException (a subclass of OperationCanceledException);
            // use a manual catch so the base-type contract is verified rather than the exact subtype.
            bool threw = false;
            try
            {
                await TaskChaining.TryAsync(
                    action: () => Task.FromCanceled(new CancellationToken(canceled: true)));
            }
            catch (OperationCanceledException)
            {
                threw = true;
            }
            Assert.IsTrue(threw, "OperationCanceledException (or subclass) must propagate.");
        }

        // ── Core bug-fix scenario: second section must run when first throws ───────

        [TestMethod]
        public async Task BothSectionsAttempted_WhenFirstThrowsNonOCE()
        {
            // Reproduces the original defect: in the Section setter's Task.Run lambda the two
            // adjacent-section preloads ran sequentially.  If the above section threw, the lambda
            // exited and the below section was never preloaded.  After the fix each preload is
            // wrapped by TaskChaining.TryAsync so a non-OCE fault is swallowed and execution
            // continues to the next section.
            bool secondRan = false;

            await TaskChaining.TryAsync(
                action: () => Task.FromException(new InvalidOperationException("above section failed")));

            await TaskChaining.TryAsync(
                action: () => { secondRan = true; return Task.CompletedTask; });

            Assert.IsTrue(secondRan,
                "Below-section preload must run even when above-section preload throws a non-cancellation exception.");
        }
    }
}
