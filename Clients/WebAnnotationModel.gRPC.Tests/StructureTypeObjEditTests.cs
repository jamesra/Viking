using System.Collections.Generic;
using System.Reflection;
using FsCheck;
using NUnit.Framework;
using Viking.AnnotationServiceTypes.Interfaces;
using WebAnnotationModel.Objects;

namespace WebAnnotationModel.gRPC.Tests
{
    /// <summary>
    /// Pins that every editable <see cref="StructureTypeObj"/> field is an edit only when its value changes, as ParentID
    /// and Color already were: the structure type Properties dialog assigns Name, Code, Notes and Color on every OK, and
    /// a no-op assignment must not queue the type for Save. Runs without a server.
    /// </summary>
    [TestFixture]
    public class StructureTypeObjEditTests
    {
        private const int LoadedShapes = 3;

        /// <summary>A structure type as a load leaves it in the store: every field set, DBAction NONE.</summary>
        private static StructureTypeObj Loaded()
        {
            var obj = new StructureTypeObj(7)
            {
                Name = "Name",
                Code = "C",
                Notes = "Notes",
                Color = 0xFF0000FFu,
                Abstract = true,
                AllowedShapes = LoadedShapes,
            };
            obj.DBAction = DBACTION.NONE;
            return obj;
        }

        /// <summary>
        /// Assigns <paramref name="field"/> on <paramref name="obj"/> the loaded value when <paramref name="same"/> is
        /// true, otherwise a different one. Uses constants, not the getter, so a broken getter cannot hide the setter.
        /// </summary>
        private static void Assign(StructureTypeObj obj, string field, bool same)
        {
            switch (field)
            {
                case nameof(StructureTypeObj.Name): obj.Name = same ? new string("Name".ToCharArray()) : "Other"; break;
                case nameof(StructureTypeObj.Code): obj.Code = same ? new string("C".ToCharArray()) : "D"; break;
                case nameof(StructureTypeObj.Notes): obj.Notes = same ? new string("Notes".ToCharArray()) : "Other"; break;
                case nameof(StructureTypeObj.Abstract): obj.Abstract = same; break;
                case nameof(StructureTypeObj.AllowedShapes): obj.AllowedShapes = same ? LoadedShapes : LoadedShapes + 1; break;
                default: Assert.Fail($"no case for {field}"); break;
            }
        }

        [TestCase(nameof(StructureTypeObj.Name))]
        [TestCase(nameof(StructureTypeObj.Code))]
        [TestCase(nameof(StructureTypeObj.Notes))]
        [TestCase(nameof(StructureTypeObj.Abstract))]
        [TestCase(nameof(StructureTypeObj.AllowedShapes))]
        public void SameValue_IsNotAnEdit(string field)
        {
            StructureTypeObj obj = Loaded();
            var changing = new List<string>();
            var changed = new List<string>();
            obj.PropertyChanging += (s, e) => changing.Add(e.PropertyName);
            obj.PropertyChanged += (s, e) => changed.Add(e.PropertyName);

            Assign(obj, field, same: true);

            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));
            Assert.That(changing, Is.Empty, "no changing event for an unchanged value");
            Assert.That(changed, Is.Empty, "no change event for an unchanged value");
        }

        [TestCase(nameof(StructureTypeObj.Name))]
        [TestCase(nameof(StructureTypeObj.Code))]
        [TestCase(nameof(StructureTypeObj.Notes))]
        [TestCase(nameof(StructureTypeObj.Abstract))]
        [TestCase(nameof(StructureTypeObj.AllowedShapes))]
        public void ChangedValue_QueuesTheTypeForSave(string field)
        {
            StructureTypeObj obj = Loaded();
            var changed = new List<string>();
            obj.PropertyChanged += (s, e) => changed.Add(e.PropertyName);
            PropertyInfo property = typeof(StructureTypeObj).GetProperty(field);
            object before = property.GetValue(obj);

            Assign(obj, field, same: false);

            Assert.That(property.GetValue(obj), Is.Not.EqualTo(before), "the new value is stored");
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.UPDATE));
            Assert.That(changed, Does.Contain(field));
        }

        /// <summary>
        /// The AllowedShapes getter returns what was assigned, through the class and through
        /// <see cref="IStructureTypeReadOnly"/> (it used to read itself and overflow the stack), and an assignment is an
        /// edit exactly when the mask differs.
        /// </summary>
        [Test]
        public void AllowedShapes_RoundTrips()
        {
            Prop.ForAll<int, int>((before, after) =>
                {
                    var obj = new StructureTypeObj(7) { AllowedShapes = before };
                    obj.DBAction = DBACTION.NONE;
                    obj.AllowedShapes = after;
                    DBACTION expected = before == after ? DBACTION.NONE : DBACTION.UPDATE;
                    return obj.AllowedShapes == after
                           && ((IStructureTypeReadOnly)obj).AllowedShapes == after
                           && obj.DBAction == expected;
                })
                .QuickCheckThrowOnFailure();
        }
    }
}
