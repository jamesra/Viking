using System.Collections.Generic;
using FsCheck;
using NUnit.Framework;
using Viking.AnnotationServiceTypes.Interfaces;
using WebAnnotationModel.Objects;

namespace WebAnnotationModel.gRPC.Tests
{
    /// <summary>
    /// Pins that <see cref="StructureObj.Notes"/> is an edit only when the text changes, as Verified and Confidence are:
    /// the structure Properties dialog assigns Notes on every OK or Apply, and a no-op assignment must not queue the
    /// structure for Save (the gRPC service stamps the saver as Last Editor on every update).
    /// </summary>
    [TestFixture]
    public class StructureNotesEditTests
    {
        /// <summary>A structure as a load leaves it in the store: the given notes, DBAction NONE.</summary>
        private static StructureObj Loaded(string notes) =>
            new StructureObj(40, 1) { Notes = notes, DBAction = DBACTION.NONE };

        private static Arbitrary<string> Notes() =>
            Gen.OneOf(Gen.Constant<string>(null), Gen.Constant(string.Empty), Arb.Default.String().Generator).ToArbitrary();

        [TestCase(null)]
        [TestCase("")]
        [TestCase("Some notes")]
        public void SameNotes_IsNotAnEdit(string notes)
        {
            StructureObj obj = Loaded(notes);
            var changing = new List<string>();
            var changed = new List<string>();
            obj.PropertyChanging += (s, e) => changing.Add(e.PropertyName);
            obj.PropertyChanged += (s, e) => changed.Add(e.PropertyName);

            obj.Notes = notes == null ? null : new string(notes.ToCharArray());

            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));
            Assert.That(changing, Is.Empty, "no changing event for an unchanged value");
            Assert.That(changed, Is.Empty, "no change event for an unchanged value");
        }

        [Test]
        public void DifferentNotes_QueuesTheStructureForSave()
        {
            StructureObj obj = Loaded("Some notes");
            var notesWhenChanging = new List<string>();
            var changed = new List<string>();
            obj.PropertyChanging += (s, e) =>
            {
                if (e.PropertyName == nameof(StructureObj.Notes))
                    notesWhenChanging.Add(obj.Notes);
            };
            obj.PropertyChanged += (s, e) => changed.Add(e.PropertyName);

            obj.Notes = "Other notes";

            Assert.That(obj.Notes, Is.EqualTo("Other notes"));
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.UPDATE));
            Assert.That(notesWhenChanging, Is.EqualTo(new[] { "Some notes" }),
                "the changing event is raised once, while the old notes are still readable");
            Assert.That(changed, Does.Contain(nameof(StructureObj.Notes)));
        }

        [Test]
        public void AssignedNotes_IsAnEditExactlyWhenTheTextDiffers()
        {
            Prop.ForAll(Notes(), Notes(), (before, after) =>
                {
                    StructureObj obj = Loaded(before);
                    obj.Notes = after;
                    DBACTION expected = string.Equals(before, after) ? DBACTION.NONE : DBACTION.UPDATE;
                    return obj.Notes == after && obj.DBAction == expected;
                })
                .QuickCheckThrowOnFailure();
        }
    }
}
