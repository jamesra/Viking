using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using Viking.AnnotationServiceTypes.Interfaces;
using WebAnnotation;
using WebAnnotation.UI.Commands;
using WebAnnotation.View;
using WebAnnotationModel.Objects;
using WebAnnotationTests.Tools;

namespace WebAnnotationTests.Commands
{
    /// <summary>
    /// <see cref="LinkStructureToParentCommand.NearestParentCandidate"/> picks the parent under the mouse, and treats the
    /// null the overlay returns while a section's annotations load as no hit instead of throwing on mouse move.
    /// </summary>
    [TestClass]
    public class LinkStructureToParentCandidateTests
    {
        private const int Section = 10;
        private const long LinkedLocationID = 1;
        private const long LinkedStructureID = 50;

        /// <summary>Views need a font for their labels; the geometry tests' setup supplies one without content.</summary>
        private readonly LocationVolumeGeometryTests content = new();

        [TestInitialize]
        public void BuildViewsWithoutContent() => content.BuildViewsWithoutContent();

        [TestCleanup]
        public void RestoreContent() => content.RestoreContent();

        [TestMethod]
        public void NullHitsWhileTheSectionLoadsMeanNoCandidate() =>
            Assert.IsNull(LinkStructureToParentCommand.NearestParentCandidate(null, LinkedLocationID, LinkedStructureID, Section));

        [TestMethod]
        public void NoHitsMeanNoCandidate() =>
            Assert.IsNull(LinkStructureToParentCommand.NearestParentCandidate([], LinkedLocationID, LinkedStructureID, Section));

        [TestMethod]
        public void AnotherStructuresLocationIsTheCandidate()
        {
            LocationCanvasView other = View(id: 2, parentID: 60);

            LocationCanvasView? found = LinkStructureToParentCommand.NearestParentCandidate([Hit(other)], LinkedLocationID, LinkedStructureID, Section);

            Assert.AreSame(other, found);
        }

        [TestMethod]
        public void TheLinkedLocationAndItsOwnStructureAreSkipped()
        {
            LocationCanvasView self = View(id: LinkedLocationID, parentID: 60);
            LocationCanvasView sibling = View(id: 3, parentID: LinkedStructureID);
            LocationCanvasView other = View(id: 4, parentID: 60);

            Assert.IsNull(LinkStructureToParentCommand.NearestParentCandidate([Hit(self), Hit(sibling)], LinkedLocationID, LinkedStructureID, Section),
                "the location being linked and its own structure's locations are never the parent");
            Assert.AreSame(other, LinkStructureToParentCommand.NearestParentCandidate([Hit(self, 0.1), Hit(sibling, 0.2), Hit(other, 0.9)], LinkedLocationID, LinkedStructureID, Section));
        }

        [TestMethod]
        public void ALocationOnTheLinkedSectionBeatsACloserOneOnAnAdjacentSection()
        {
            LocationCanvasView onSection = View(id: 5, parentID: 60);
            LocationCanvasView adjacent = View(id: 6, parentID: 60);

            LocationCanvasView? found = LinkStructureToParentCommand.NearestParentCandidate(
                [Hit(adjacent, 0.1, Section + 1), Hit(onSection, 0.9)], LinkedLocationID, LinkedStructureID, Section);

            Assert.AreSame(onSection, found, "the section number given is the one whose locations win");
        }

        private static HitTestResult Hit(LocationCanvasView view, double distance = 0.5, int section = Section) => new(view, section, 0, distance);

        private static LocationCanvasView View(long id, long parentID)
        {
            LocationObj location = LocationVolumeGeometryTests.NewLocation(LocationType.CIRCLE, new Circle(new Vector2(2000, 3000), 120), id: id, section: Section);
            LocationCanvasView view = AnnotationViewFactory.Create(location, new ScaleTransform(1, new Vector2(0, 0)));
            location.ParentID = parentID; // set after the view is built, so building it does not look the parent up in the store
            return view;
        }
    }
}
