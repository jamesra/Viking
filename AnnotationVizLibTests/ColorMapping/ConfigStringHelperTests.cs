using AnnotationVizLib;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;

namespace AnnotationVizLibTests.ColorMapping
{
    /// <summary>
    /// Tests for <see cref="ConfigStringHelper"/>: the three parsing helpers used by
    /// <see cref="ColorMapWithImages"/> and <see cref="ColorMapWithLong"/> to skip
    /// comment and header lines and to convert 0–1 floating-point channel strings to
    /// 0–255 byte values.
    /// </summary>
    [TestClass]
    public class ConfigStringHelperTests
    {
        // ── StartsWithNumber ──────────────────────────────────────────────────

        [TestMethod]
        public void StartsWithNumber_EmptyString_ReturnsFalse()
        {
            Assert.IsFalse(ConfigStringHelper.StartsWithNumber(""));
        }

        [TestMethod]
        public void StartsWithNumber_DigitFirst_ReturnsTrue()
        {
            // A typical data line from a ColorMapWithLong config: starts with the structure key.
            Assert.IsTrue(ConfigStringHelper.StartsWithNumber("35 1.0 0.0 0.2 1.0"));
        }

        [TestMethod]
        public void StartsWithNumber_LetterFirst_ReturnsFalse()
        {
            // Header or comment lines like "Red 1.0 0.0 0.0" must be rejected.
            Assert.IsFalse(ConfigStringHelper.StartsWithNumber("Red 1.0 0.0 0.0"));
        }

        [TestMethod]
        public void StartsWithNumber_LeadingWhitespaceWithDigit_ReturnsTrue()
        {
            // Trim() removes leading (and trailing) whitespace before testing the first character.
            Assert.IsTrue(ConfigStringHelper.StartsWithNumber("   7 0.5 0.5 0.5 1.0"));
        }

        // ── StartsWithComment ─────────────────────────────────────────────────

        [TestMethod]
        public void StartsWithComment_EmptyString_ReturnsFalse()
        {
            Assert.IsFalse(ConfigStringHelper.StartsWithComment(""));
        }

        [TestMethod]
        public void StartsWithComment_PercentFirst_ReturnsTrue()
        {
            Assert.IsTrue(ConfigStringHelper.StartsWithComment("% this is a comment"));
        }

        [TestMethod]
        public void StartsWithComment_NonPercent_ReturnsFalse()
        {
            Assert.IsFalse(ConfigStringHelper.StartsWithComment("35 1.0 0.0 0.2 1.0"));
        }

        [TestMethod]
        public void StartsWithComment_LeadingWhitespaceWithPercent_ReturnsTrue()
        {
            // TrimStart() removes leading whitespace before testing the first character.
            Assert.IsTrue(ConfigStringHelper.StartsWithComment("   % indented comment"));
        }

        [TestMethod]
        public void StartsWithComment_AllWhitespace_ReturnsFalse()
        {
            // A non-empty string that trims to empty must not be treated as a comment.
            Assert.IsFalse(ConfigStringHelper.StartsWithComment("   "));
        }

        // ── NormalizedStringToByte ────────────────────────────────────────────

        [TestMethod]
        public void NormalizedStringToByte_Zero_ReturnsZero()
        {
            Assert.AreEqual(0, ConfigStringHelper.NormalizedStringToByte("0.0"));
        }

        [TestMethod]
        public void NormalizedStringToByte_Half_Returns127()
        {
            // Math.Floor(0.5 * 255) = Math.Floor(127.5) = 127; confirms Floor (not Round or Ceiling).
            Assert.AreEqual(127, ConfigStringHelper.NormalizedStringToByte("0.5"));
        }

        [TestMethod]
        public void NormalizedStringToByte_One_Returns255()
        {
            // 1.0 is an inclusive upper bound: must not throw and must return 255.
            Assert.AreEqual(255, ConfigStringHelper.NormalizedStringToByte("1.0"));
        }

        [TestMethod]
        public void NormalizedStringToByte_BelowZero_ThrowsArgumentExceptionWithMessage()
        {
            // The message is logged by callers (ColorMapWithLong, ColorMapWithImages) via Trace.WriteLine,
            // so it must be non-empty and must describe the valid range.
            ArgumentException ex = Assert.ThrowsException<ArgumentException>(
                () => ConfigStringHelper.NormalizedStringToByte("-0.1"));
            StringAssert.Contains(ex.Message, "0");
            StringAssert.Contains(ex.Message, "1");
        }

        [TestMethod]
        public void NormalizedStringToByte_AboveOne_ThrowsArgumentExceptionWithMessage()
        {
            ArgumentException ex = Assert.ThrowsException<ArgumentException>(
                () => ConfigStringHelper.NormalizedStringToByte("1.1"));
            StringAssert.Contains(ex.Message, "0");
            StringAssert.Contains(ex.Message, "1");
        }
    }
}
