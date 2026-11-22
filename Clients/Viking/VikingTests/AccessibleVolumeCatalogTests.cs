using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.Tokens;

namespace VikingTests
{
    /// <summary>
    /// Unit tests for <see cref="AccessibleVolumeCatalog.FindMatch"/>, which maps an open-volume
    /// candidate name to an Identity AccessibleVolumes row via three ordered passes:
    ///   1. Exact case-insensitive match on <see cref="UserResourcePermissions.Name"/>.
    ///   2. Exact case-insensitive match on <see cref="UserResourcePermissions.RegistrationName"/>.
    ///   3. Fuzzy match via <c>ScopePrefixesCollide</c> on Name, RegistrationName, or AnnotationServerName
    ///      (space-vs-hyphen encoding).
    /// Pass order matters: an exact match always beats a fuzzy one, and Name beats RegistrationName.
    /// </summary>
    [TestClass]
    public class AccessibleVolumeCatalogTests
    {
        // ── Pass 2: exact RegistrationName (pre-existing test) ─────────────────────

        [TestMethod]
        public void FindMatch_ByRegistrationName()
        {
            var volumes = new[]
            {
                new UserResourcePermissions
                {
                    Name = "InferiorMonkey",
                    RegistrationName = "6250-6A",
                    AnnotationServerName = "6250-6A",
                    AnnotationEndpoint = "https://example.com/6250/Annotate.svc"
                }
            };

            UserResourcePermissions match = AccessibleVolumeCatalog.FindMatch(volumes, "6250-6A");
            Assert.IsNotNull(match);
            Assert.AreEqual("InferiorMonkey", match.Name);
        }

        // ── Null / empty guard (pre-existing test) ─────────────────────────────────

        [TestMethod]
        public void FindMatch_ReturnsNullWhenNoCandidates()
        {
            Assert.IsNull(AccessibleVolumeCatalog.FindMatch(new UserResourcePermissions[0], "RC1"));
        }

        // ── Pass 1: exact Name ──────────────────────────────────────────────────────

        /// <summary>
        /// Pass 1 returns the row whose <see cref="UserResourcePermissions.Name"/> matches the
        /// candidate (case-insensitive).  Without this pass the loop would continue to pass 2/3 and
        /// could select the wrong volume when multiple rows share a registration name.
        /// </summary>
        [TestMethod]
        public void FindMatch_ByExactName()
        {
            var volumes = new[]
            {
                new UserResourcePermissions
                {
                    Name = "RC1",
                    RegistrationName = "rc1-registered",
                    AnnotationEndpoint = "https://example.com/RC1/Annotate.svc"
                }
            };

            // Lower-case "rc1" must match Name "RC1" via case-insensitive pass 1.
            UserResourcePermissions match = AccessibleVolumeCatalog.FindMatch(volumes, "rc1");
            Assert.IsNotNull(match);
            Assert.AreEqual("RC1", match.Name);
        }

        // ── Pass 3: fuzzy on Name ───────────────────────────────────────────────────

        /// <summary>
        /// Pass 3 uses <c>ScopePrefixesCollide</c> to match a hyphenated candidate against a
        /// space-separated <see cref="UserResourcePermissions.Name"/> (or vice-versa).
        /// Real use: a VikingXML volume "Big-Volume" opening a volume registered as "Big Volume" in Identity.
        /// </summary>
        [TestMethod]
        public void FindMatch_FuzzyOnName()
        {
            var volumes = new[]
            {
                new UserResourcePermissions
                {
                    Name = "Big Volume",
                    AnnotationEndpoint = "https://example.com/BigVolume/Annotate.svc"
                }
            };

            // Pass 1: "Big Volume" != "Big-Volume" (no exact match).
            // Pass 2: no RegistrationName.
            // Pass 3: ScopePrefixesCollide("Big Volume", "Big-Volume") → "Big-Volume" == "Big-Volume" ✓
            UserResourcePermissions match = AccessibleVolumeCatalog.FindMatch(volumes, "Big-Volume");
            Assert.IsNotNull(match);
            Assert.AreEqual("Big Volume", match.Name);
        }

        // ── Pass 3: fuzzy on RegistrationName ──────────────────────────────────────

        /// <summary>
        /// Pass 3 also checks <see cref="UserResourcePermissions.RegistrationName"/> with
        /// <c>ScopePrefixesCollide</c>, so "RC1-Volume" reaches a row whose RegistrationName is
        /// "RC1 Volume" even though pass 2 (exact) rejects it.
        /// </summary>
        [TestMethod]
        public void FindMatch_FuzzyOnRegistrationName()
        {
            var volumes = new[]
            {
                new UserResourcePermissions
                {
                    Name = "RC1",
                    RegistrationName = "RC1 Volume",   // space; pass 2 exact check fails for "RC1-Volume"
                    AnnotationEndpoint = "https://example.com/RC1/Annotate.svc"
                }
            };

            // Pass 1: "RC1" != "RC1-Volume".
            // Pass 2: "RC1 Volume" != "RC1-Volume" (exact fails).
            // Pass 3: ScopePrefixesCollide("RC1 Volume", "RC1-Volume") → "RC1-Volume" == "RC1-Volume" ✓
            UserResourcePermissions match = AccessibleVolumeCatalog.FindMatch(volumes, "RC1-Volume");
            Assert.IsNotNull(match);
            Assert.AreEqual("RC1", match.Name);
        }

        // ── Pass 3: fuzzy on AnnotationServerName ──────────────────────────────────

        /// <summary>
        /// Pass 3 also matches via <see cref="UserResourcePermissions.AnnotationServerName"/> when
        /// both Name and RegistrationName fail.  Real use: a scope-encoded annotation server name
        /// "RC1-Annot" opening a volume whose AnnotationServerName is "RC1 Annot".
        /// </summary>
        [TestMethod]
        public void FindMatch_FuzzyOnAnnotationServerName()
        {
            var volumes = new[]
            {
                new UserResourcePermissions
                {
                    Name = "RC1",
                    AnnotationServerName = "RC1 Annot",  // space; none of passes 1/2 match "RC1-Annot"
                    AnnotationEndpoint = "https://example.com/RC1/Annotate.svc"
                }
            };

            // Pass 1: "RC1" != "RC1-Annot".
            // Pass 2: no RegistrationName.
            // Pass 3: ScopePrefixesCollide("RC1 Annot", "RC1-Annot") → "RC1-Annot" == "RC1-Annot" ✓
            UserResourcePermissions match = AccessibleVolumeCatalog.FindMatch(volumes, "RC1-Annot");
            Assert.IsNotNull(match);
            Assert.AreEqual("RC1", match.Name);
        }

        // ── Null / whitespace guards ────────────────────────────────────────────────

        /// <summary>
        /// A null <paramref name="volumes"/> argument must return null, not throw.
        /// </summary>
        [TestMethod]
        public void FindMatch_NullVolumesReturnsNull()
        {
            Assert.IsNull(AccessibleVolumeCatalog.FindMatch(null, "RC1"));
        }

        /// <summary>
        /// Whitespace-only candidate names are stripped before matching; when all candidates are
        /// whitespace the method returns null rather than matching any volume.
        /// </summary>
        [TestMethod]
        public void FindMatch_WhitespaceOnlyNameReturnsNull()
        {
            var volumes = new[]
            {
                new UserResourcePermissions { Name = "RC1" }
            };

            // All candidate strings are whitespace-only → names array is empty after filtering.
            Assert.IsNull(AccessibleVolumeCatalog.FindMatch(volumes, "   ", "\t", " "));
        }

        // ── Pass ordering ───────────────────────────────────────────────────────────

        /// <summary>
        /// An exact Name match (pass 1) must win over a fuzzy match (pass 3), regardless of list order.
        /// If the passes ran in the wrong order the wrong volume would be selected at login.
        /// </summary>
        [TestMethod]
        public void FindMatch_ExactWinsOverFuzzy()
        {
            // Volume 1 would match via pass 3: ScopePrefixesCollide("RC1 Volume", "RC1-Volume").
            // Volume 2 matches via pass 1: Name == "RC1-Volume" (exact).
            // Even though volume 1 appears first in the list, volume 2 must be returned.
            var volumes = new[]
            {
                new UserResourcePermissions { Id = 1, Name = "RC1 Volume" },   // fuzzy match only
                new UserResourcePermissions { Id = 2, Name = "RC1-Volume" }    // exact pass-1 match
            };

            UserResourcePermissions match = AccessibleVolumeCatalog.FindMatch(volumes, "RC1-Volume");
            Assert.IsNotNull(match);
            Assert.AreEqual(2, match.Id, "Exact Name match (pass 1) should win over fuzzy (pass 3).");
        }

        /// <summary>
        /// Pass 3 matches via AnnotationServerName only when <c>ScopePrefixesCollide</c> returns true;
        /// a non-null AnnotationServerName that does NOT collide with the candidate must not match.
        /// Guards against the logical condition being weakened to <c>||</c> (match anything whose
        /// AnnotationServerName is set) instead of <c>&amp;&amp;</c> (match only when it also collides).
        /// </summary>
        [TestMethod]
        public void FindMatch_NonCollidingAnnotationServerNameDoesNotMatch()
        {
            // Volume has Name "RC1-Extra" and AnnotationServerName "BetaServer".
            // The candidate "RC1-Other" does not collide with either field.
            var volumes = new[]
            {
                new UserResourcePermissions
                {
                    Name = "RC1-Extra",
                    AnnotationServerName = "BetaServer",
                    AnnotationEndpoint = "https://example.com/RC1/Annotate.svc"
                }
            };

            // Pass 1: "RC1-Extra" != "RC1-Other".
            // Pass 2: no RegistrationName.
            // Pass 3: ScopePrefixesCollide("RC1-Extra", "RC1-Other") = false;
            //         ScopePrefixesCollide("BetaServer", "RC1-Other") = false → no match.
            Assert.IsNull(
                AccessibleVolumeCatalog.FindMatch(volumes, "RC1-Other"),
                "A non-colliding AnnotationServerName must not produce a match.");
        }
    }
}
