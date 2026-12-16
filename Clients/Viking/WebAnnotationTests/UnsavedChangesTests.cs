using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.ServiceModel;
using WebAnnotation.ViewModel;

namespace WebAnnotationTests
{
    /// <summary>
    /// Pins that a failed annotation save is shown (false return or exception), and what closing Viking does with changes
    /// the server has not confirmed: one retry, then ask, No keeps Viking open (Docs RC, 2026-12-07).
    /// </summary>
    [TestClass]
    public class UnsavedChangesTests
    {
        [TestMethod]
        public void SaveOrShow_Success_ShowsNothing()
        {
            int shown = 0;
            Assert.IsTrue(UnsavedChanges.SaveOrShow(() => true, () => new FaultException("stale"), _ => shown++));
            Assert.AreEqual(0, shown);
        }

        [TestMethod]
        public void SaveOrShow_FalseReturn_ShowsLastSaveFault()
        {
            FaultException fault = new("refused");
            Exception? shown = null;
            Assert.IsFalse(UnsavedChanges.SaveOrShow(() => false, () => fault, e => shown = e));
            Assert.AreSame(fault, shown);
        }

        [TestMethod]
        public void SaveOrShow_FalseReturnWithoutFault_StillShows()
        {
            Exception? shown = null;
            Assert.IsFalse(UnsavedChanges.SaveOrShow(() => false, () => null, e => shown = e));
            Assert.IsNotNull(shown);
        }

        [TestMethod]
        public void SaveOrShow_AnyException_IsShown()
        {
            CommunicationException thrown = new("network down");
            Exception? shown = null;
            Assert.IsFalse(UnsavedChanges.SaveOrShow(() => throw thrown, () => null, e => shown = e));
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

        private static readonly DateTime T0 = new(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);

        /// <summary>Decision record 0015: the banner shows at the first failure, then at most once every 2.5 minutes.</summary>
        [TestMethod]
        public void SaveFailureReminder_Interval_IsTwoAndAHalfMinutes() =>
            Assert.AreEqual(TimeSpan.FromSeconds(150), SaveFailureReminder.Interval);

        [TestMethod]
        public void SaveFailureReminder_FirstFailure_Shows() =>
            Assert.IsTrue(new SaveFailureReminder().ShouldShow(T0));

        [TestMethod]
        public void SaveFailureReminder_FailuresWithinInterval_DoNotShow()
        {
            SaveFailureReminder reminder = new();
            reminder.ShouldShow(T0);
            Assert.IsFalse(reminder.ShouldShow(T0));
            Assert.IsFalse(reminder.ShouldShow(T0 + SaveFailureReminder.Interval - TimeSpan.FromTicks(1)));
        }

        [TestMethod]
        public void SaveFailureReminder_FailureAtInterval_ShowsAndRestartsInterval()
        {
            SaveFailureReminder reminder = new();
            reminder.ShouldShow(T0);
            DateTime again = T0 + SaveFailureReminder.Interval;
            Assert.IsTrue(reminder.ShouldShow(again));
            Assert.IsFalse(reminder.ShouldShow(again + TimeSpan.FromMinutes(1)), "the interval restarts at each showing");
        }

        /// <summary>A failure that did not show must not restart the interval, or steady failures would never remind.</summary>
        [TestMethod]
        public void SaveFailureReminder_SteadyFailures_RemindEveryInterval()
        {
            SaveFailureReminder reminder = new();
            int shown = 0;
            for (int second = 0; second < 600; second += 10)
                shown += reminder.ShouldShow(T0 + TimeSpan.FromSeconds(second)) ? 1 : 0;
            Assert.AreEqual(4, shown, "at 0, 150, 300 and 450 s");
        }

        [TestMethod]
        public void SaveFailureReminder_AfterReset_ShowsAtOnce()
        {
            SaveFailureReminder reminder = new();
            reminder.ShouldShow(T0);
            reminder.Reset();
            Assert.IsTrue(reminder.ShouldShow(T0 + TimeSpan.FromSeconds(1)));
        }

        [TestMethod]
        public void SaveFailureReminder_ClockSetBack_Shows()
        {
            SaveFailureReminder reminder = new();
            reminder.ShouldShow(T0);
            Assert.IsTrue(reminder.ShouldShow(T0 - TimeSpan.FromMinutes(1)));
        }
    }
}
