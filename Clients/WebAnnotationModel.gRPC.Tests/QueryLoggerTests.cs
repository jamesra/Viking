using System;
using System.Diagnostics;
using System.Text;
using NUnit.Framework;
using WebAnnotationModel.gRPC;

namespace WebAnnotationModel.gRPC.Tests
{
    /// <summary>
    /// <see cref="QueryLogger"/>: every <c>LogQuery</c> overload writes one Trace entry naming the query, the number of
    /// objects returned and the query/parse (and events) times. The non-section overloads once used format indices that
    /// were out of range, so they threw <see cref="FormatException"/> on every call.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class QueryLoggerTests
    {
        private sealed class CaptureListener : TraceListener
        {
            private readonly StringBuilder text = new();
            public string Text => text.ToString();
            public override void Write(string message) => text.Append(message);
            public override void WriteLine(string message) => text.AppendLine(message);
        }

        private CaptureListener listener;
        private readonly DateTime start = new(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);

        [SetUp]
        public void Setup()
        {
            listener = new CaptureListener();
            Trace.Listeners.Add(listener);
        }

        [TearDown]
        public void TearDown()
        {
            Trace.Listeners.Remove(listener);
            listener.Dispose();
        }

        [Test]
        public void NonSectionLogQuery_NamesQueryAndCountWithQueryAndParseTimes()
        {
            new QueryLogger().LogQuery("Locations", 42, start, start.AddSeconds(2), start.AddSeconds(5));

            string text = listener.Text;
            Assert.That(text, Does.Contain("Finished Locations query, 42 returned"));
            Assert.That(text, Does.Contain("Query time: 2 (sec)"));
            Assert.That(text, Does.Contain("Parse time: 3 (sec)"));
            Assert.That(text, Does.Not.Contain("Events"));
        }

        [Test]
        public void NonSectionLogQuery_WithEvents_AddsEventsTime()
        {
            new QueryLogger().LogQuery("Structures", 7, start, start.AddSeconds(1), start.AddSeconds(3), start.AddSeconds(7));

            string text = listener.Text;
            Assert.That(text, Does.Contain("Finished Structures query, 7 returned"));
            Assert.That(text, Does.Contain("Query time: 1 (sec)"));
            Assert.That(text, Does.Contain("Parse time: 2 (sec)"));
            Assert.That(text, Does.Contain("Events Time: 4 (sec)"));
        }

        [Test]
        public void SectionLogQuery_NamesSectionQueryAndCount()
        {
            new QueryLogger().LogQuery("Locations", 12, 5, start, start.AddSeconds(2), start.AddSeconds(3));

            string text = listener.Text;
            Assert.That(text, Does.Contain("Sxn 12 finished Locations query, 5 returned"));
            Assert.That(text, Does.Contain("Query time: 2 (sec)"));
            Assert.That(text, Does.Contain("Parse time: 1 (sec)"));
        }

        [Test]
        public void SectionLogQuery_WithEvents_AddsEventsTime()
        {
            new QueryLogger().LogQuery("Locations", 12, 5, start, start.AddSeconds(2), start.AddSeconds(3), start.AddSeconds(8));

            string text = listener.Text;
            Assert.That(text, Does.Contain("Sxn 12 finished Locations query, 5 returned"));
            Assert.That(text, Does.Contain("Events Time: 5 (sec)"));
        }
    }
}
