using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using WebAnnotation.ViewModel;

namespace WebAnnotationTests
{
    /// <summary>
    /// Pins that a failed annotation save is shown (false return or exception), and what closing Viking does with changes
    /// the server has not confirmed: one retry, then ask, No keeps Viking open (Docs RC, 2026-12-07). Mirrors the Net4.8 tests.
    /// </summary>
    [TestClass]
    public class UnsavedChangesTests
    {
        [TestMethod]
        public async Task SaveOrShow_Success_ShowsNothing()
        {
            int shown = 0;
            Assert.IsTrue(await UnsavedChanges.SaveOrShow(() => Task.FromResult(true), () => new InvalidOperationException("stale"), _ => shown++));
            Assert.AreEqual(0, shown);
        }

        [TestMethod]
        public async Task SaveOrShow_FalseReturn_ShowsLastSaveFault()
        {
            Exception fault = new InvalidOperationException("refused");
            Exception? shown = null;
            Assert.IsFalse(await UnsavedChanges.SaveOrShow(() => Task.FromResult(false), () => fault, e => shown = e));
            Assert.AreSame(fault, shown);
        }

        [TestMethod]
        public async Task SaveOrShow_FalseReturnWithoutFault_StillShows()
        {
            Exception? shown = null;
            Assert.IsFalse(await UnsavedChanges.SaveOrShow(() => Task.FromResult(false), () => null, e => shown = e));
            Assert.IsNotNull(shown);
        }

        [TestMethod]
        public async Task SaveOrShow_AnyException_IsShown()
        {
            TimeoutException thrown = new("network down");
            Exception? shown = null;
            Assert.IsFalse(await UnsavedChanges.SaveOrShow(() => throw thrown, () => null, e => shown = e));
            Assert.AreSame(thrown, shown);
        }

        [TestMethod]
        public void MayClose_NothingPending_ClosesWithoutSavingOrAsking()
        {
            bool saved = false, asked = false;
            Assert.IsTrue(UnsavedChanges.MayClose(() => [0, 0, 0, 0], () => saved = true, _ => asked = true));
            Assert.IsFalse(saved);
            Assert.IsFalse(asked);
        }

        [TestMethod]
        public void MayClose_RetrySucceeds_ClosesWithoutAsking()
        {
            int pending = 3;
            bool asked = false;
            Assert.IsTrue(UnsavedChanges.MayClose(() => [pending], () => pending = 0, _ => asked = true));
            Assert.IsFalse(asked);
        }

        [DataTestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void MayClose_RetryFails_AsksWithTotalAndReturnsAnswer(bool answer)
        {
            string? question = null;
            bool result = UnsavedChanges.MayClose(() => new List<int> { 2, 1, 0, 0 }, () => throw new TimeoutException(), q =>
            {
                question = q;
                return answer;
            });
            Assert.AreEqual(answer, result);
            Assert.AreEqual("3 changes could not be saved. Close anyway and lose them?", question);
        }

        [TestMethod]
        public void CloseQuestion_Singular() =>
            Assert.AreEqual("1 change could not be saved. Close anyway and lose it?", UnsavedChanges.CloseQuestion(1));
    }
}
