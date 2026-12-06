using FsCheck;
using Geometry;
using Geometry.JSON;
using Geometry.Meshing;
using GeometryTests.FSCheck;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GeometryTests.Algorithms
{
    public static class FSCheckMeshExtensions
    {
        /// <summary>
        /// A helper function to add .Classify calls to a property according to size
        /// </summary>
        /// <param name="prop"></param>
        /// <param name="nVerts"></param>
        /// <returns></returns>
        public static Property ClassifyMeshSize(this Property prop, int nVerts)
        {

            return prop.Classify(nVerts <= 3, "Trivial")
               .Classify(nVerts > 3 && nVerts <= 10, "3 - 10 Verts")
               .Classify(nVerts > 10 && nVerts <= 32, "11 - 32 Verts")
               .Classify(nVerts > 32 && nVerts <= 64, "33 - 64 Verts")
               .Classify(nVerts > 64 && nVerts <= 128, "65 - 128 Verts")
               .Classify(nVerts > 128 && nVerts <= 256, "129 - 256 Verts")
               .Classify(nVerts > 256 && nVerts <= 512, "257 - 512 Verts")
               .Classify(nVerts > 512 && nVerts <= 1024, "513 - 1024 Verts")
               .Classify(nVerts > 1024, "1024+ Verts");
        }

        /// <summary>
        /// A helper function to add .Classify calls to a property according to size
        /// </summary>
        /// <param name="prop"></param>
        /// <param name="nVerts"></param>
        /// <returns></returns>
        public static Property ClassifySize(this Property prop, int nVerts, string Label = "")
        {

            return prop.Classify(nVerts == 0, Label + " 0")
               .Classify(nVerts > 0 && nVerts <= 3, Label + "1-3")
               .Classify(nVerts > 3 && nVerts <= 10, Label + "3 - 10")
               .Classify(nVerts > 10 && nVerts <= 32, Label + "11 - 32")
               .Classify(nVerts > 32 && nVerts <= 64, Label + "33 - 64")
               .Classify(nVerts > 64 && nVerts <= 128, Label + "65 - 128")
               .Classify(nVerts > 128 && nVerts <= 256, Label + "129 - 256")
               .Classify(nVerts > 256 && nVerts <= 512, Label + "257 - 512")
               .Classify(nVerts > 512 && nVerts <= 1024, Label + "513 - 1024")
               .Classify(nVerts > 1024, Label + "1024+");
        }
    }

    public static class TriangulationValidation
    {
        public static Property ValidatePolygonTriangulation(this Polygon p, IReadOnlyMesh2D<IVertex2D> mesh, List<IEdgeKey> expectedConstrainedEdges)
        {
            bool edgesIntersect = mesh.AnyMeshEdgesIntersect();
            bool facesCCW = mesh.AreTriangulatedFacesCCW();
            bool facesColinear = mesh.AreTriangulatedFacesColinear();
            bool facesAreTriangles = mesh.AreFacesTriangles();
            bool[] meshHasConstrainedEdges = DelaunayChecks.MeshContainsEdges(mesh, expectedConstrainedEdges);
            bool meshHasAllConstrainedEdges = meshHasConstrainedEdges.All(b => b);
            bool[] meshConstrainedEdgesHaveOneFace = DelaunayChecks.MeshEdgeFaceCount(mesh, expectedConstrainedEdges, 1);
            bool meshConstrainedEdgesAllHaveOneFace = meshConstrainedEdgesHaveOneFace.All(b => b);

            bool pass = (edgesIntersect == false) && facesCCW && (facesColinear == false) && facesAreTriangles && meshHasAllConstrainedEdges && meshConstrainedEdgesAllHaveOneFace;

            return ((edgesIntersect == false).Label("Edges intersect"))
                    .And(facesCCW.Label("Face is clockwise"))
                    .And((facesColinear == false).Label("Face is colinear"))
                    .And(facesAreTriangles.Label("Face is not a triangle"))
                    .And(DelaunayChecks.MeshContainsEdgesProperty(mesh, expectedConstrainedEdges))
                    .And(DelaunayChecks.MeshEdgeFaceCountProperty(mesh, expectedConstrainedEdges, 1))
                    .ClassifySize(p.TotalUniqueVertices, "Unique Verts:")
                    .Label(p.ToJSON());
        }
    }

    /// <summary>
    /// FsCheck property runs over the Delaunay and constrained Delaunay triangulators. <c>DelaunayTest</c> runs them as
    /// unit tests; MonogameTestbed runs them with a progress callback so each generated case is drawn as it is checked.
    /// </summary>
    public static class DelaunayChecks
    {
        /// <summary>Checks that every generated <see cref="TriangulationMesh{VERTEX}"/> is a valid Delaunay triangulation.</summary>
        public static void CheckGeneratedMeshesAreDelaunay()
        {
            //A second pass implementation that generates entire meshes as random parameters and not sets of points that I must convert to meshes
            GeometryArbitraries.Register();
            GeometryMeshingArbitraries.Register();

            var configuration = Configuration.QuickThrowOnFailure;
            configuration.MaxNbOfTest = 100;
            configuration.QuietOnSuccess = false;
            configuration.StartSize = 10;
            configuration.Replay = Global.StdGenSeed;

            //Prop.ForAll<TriangulationMesh<Vertex2D>>((mesh) => IsDelaunay(mesh)).Check(configuration);
            Prop.ForAll<TriangulationMesh<IVertex2D>>((mesh) => DelaunayChecks.IsDelaunay(mesh)).Check(configuration);

        }

        /// <summary>Runs <see cref="ConstrainedDelaunaySpec"/> over generated <see cref="ConstrainedDelaunayModel"/>s.</summary>
        public static void CheckConstrainedDelaunayWithArbModel()
        {
            GeometryArbitraries.Register();
            GeometryMeshingArbitraries.Register();

            var configuration = Configuration.QuickThrowOnFailure;
            configuration.MaxNbOfTest = 500;
            configuration.QuietOnSuccess = false;
            configuration.StartSize = 1;

            Prop.ForAll<ConstrainedDelaunayModel>((model) =>
            {
                var model_configuration = Configuration.QuickThrowOnFailure;
                model_configuration.MaxNbOfTest = 1;
                model_configuration.QuietOnSuccess = true;
                model_configuration.StartSize = model.ConstraintEdges.Count / 2; //Set the number of edges so the correct number of Commands are generated

                ConstrainedDelaunaySpec spec = new(model);
                Property spec_prop = spec.ToProperty();
                //spec_prop.Check(model_configuration);
                return spec_prop;

            }).Check(configuration);

            /*
            Prop.ForAll<ConstrainedDelaunayModel>((model) =>
            {
                var model_configuration = Configuration.VerboseThrowOnFailure;
                model_configuration.MaxNbOfTest = 1;
                model_configuration.QuietOnSuccess = false;
                model_configuration.StartSize = model.ConstraintEdges.Count / 2; //Set the number of edges so the correct number of Commands are generated

                new ConstrainedDelaunaySpec(model).ToProperty().Check(model_configuration);
            }).Check(configuration);
            */
            //Prop.ForAll<ushort, ushort>((nVerts, nEdges) => new ConstrainedDelaunaySpec(nVerts, nEdges).ToProperty().QuickCheckThrowOnFailure()).QuickCheckThrowOnFailure();
            //Prop.ForAll<ushort>((nVerts) => new ConstrainedDelaunaySpec(nVerts, nVerts / 2).ToProperty().QuickCheck()).Check(configuration);
            //Prop.ForAll<TriangulationMesh<Vertex2D>>((mesh) => new ConstrainedDelaunaySpec(mesh).ToProperty().QuickCheck()).Check(configuration);
            //Prop.ForAll<ushort>((nVerts) => new ConstrainedDelaunaySpec(nVerts, nVerts / 2).ToProperty().QuickCheckThrowOnFailure()).QuickCheckThrowOnFailure();
            //Prop.ForAll<ushort, ushort>((nVerts, nEdges) => new ConstrainedDelaunaySpec(nVerts < nEdges ? nEdges : nVerts, nEdges < nVerts ? nEdges : nVerts)).QuickCheck();
            //Prop.ForAll<ushort, ushort>((nVerts,nEdges) => ).QuickCheck();
            /*
            Prop.ForAll<Vector2[],int[]>((mesh, edges) => SplitFunc(mesh, edges.Distinct().ToArray())
                .When( IsValidConstrainedDelaunayInput(points, edges))
                .Classify(AllPointsColinear(points), "Colinear"))
                .Check(new Configuration { Replay = FsCheck.Random.StdGen.NewStdGen(1279530810, 296702734), Runner = Config.QuickThrowOnFailure.Runner });
            */
            //new ConstrainedDelaunaySpec(16, 16 / 2).ToProperty().Check(new Configuration { Replay = FsCheck.Random.StdGen.NewStdGen(1616214556, 296703506), Runner = Config.QuickThrowOnFailure.Runner });
        }

        public static bool[] MeshEdgeFaceCount(IReadOnlyMesh<IVertex> mesh, IReadOnlyList<IEdgeKey> edges, int nFaces) => [.. edges.Select(e => mesh.Contains(e) && mesh[e].Faces.Count == nFaces)];

        public static Property MeshEdgeFaceCountProperty(IReadOnlyMesh<IVertex> mesh, IReadOnlyList<IEdgeKey> edges, int nFaces)
        {
            var hasEdges = edges.Select(e => (mesh.Contains(e) && mesh[e].Faces.Count == nFaces).Label(string.Format("Edge {0} has {1} face needs {2}", e, mesh.Contains(e) ? mesh[e].Faces.Count : -1, nFaces))).ToArray();
            return hasEdges.Aggregate((a, b) => a.And(b));
        }

        public static bool[] MeshContainsEdges(IReadOnlyMesh<IVertex> mesh, IReadOnlyList<IEdgeKey> edges) => [.. edges.Select(e => mesh.Contains(e))];

        public static Property MeshContainsEdgesProperty(IReadOnlyMesh<IVertex> mesh, IReadOnlyList<IEdgeKey> edges)
        {
            var hasEdges = edges.Select(e => mesh.Contains(e).Label(string.Format("Has Edge {0}", e))).ToArray();
            return hasEdges.Aggregate((a, b) => a.And(b));
        }

        public static Property IsDelaunay(TriangulationMesh<IVertex2D> mesh)
        {
            //System.Diagnostics.Trace.WriteLine(string.Format("{0}", mesh));
            bool edgesIntersect = mesh.AnyMeshEdgesIntersect();
            Property facesDelaunay = mesh.AreTriangulatedFacesDelaunay(out bool facesDelaunayResult);
            bool facesCCW = mesh.AreTriangulatedFacesCCW();
            bool facesColinear = mesh.AreTriangulatedFacesColinear();
            bool vertEdges = mesh.AreTriangulatedVertexEdgesValid() || mesh.Vertices.Count < 3;
            bool facesAreTriangles = mesh.AreFacesTriangles();
            bool success = (edgesIntersect == false) && facesDelaunayResult && facesCCW && vertEdges && facesAreTriangles;

            if (success == false)
                System.Threading.Thread.Sleep(200); //Sleep to allow screent to update

            int nVerts = mesh.Vertices.Count;
            return (edgesIntersect == false).Label("Edges intersect")
               .And(facesDelaunay)//.Label("Faces not Delaunay"))
               .And(facesCCW.Label("Faces Clockwise"))
               .And((facesColinear == false).Label("Faces colinear"))
               .And(facesAreTriangles.Label("Faces aren't triangles"))
               .And(vertEdges.Label("Verts with 0 or 1 edges"))
               .ClassifyMeshSize(nVerts)
               .Label(mesh.ToJSON());
        }

        public static void TriangulatePolygonTest(TriangulationMesh<IVertex2D<PolygonIndex>>.ProgressUpdate OnProgress = null)
        {
            GeometryArbitraries.Register();

            var configuration = Configuration.QuickThrowOnFailure;
            configuration.MaxNbOfTest = 200;
            configuration.QuietOnSuccess = false;
            configuration.StartSize = 10;
            configuration.Replay = Global.StdGenSeed;

            Prop.ForAll<Polygon>(p =>
            {
                try
                {
                    var mesh = TriangulatePoly(p, out List<IEdgeKey> expectedConstrainedEdges, OnProgress);
                    return p.ValidatePolygonTriangulation(mesh, expectedConstrainedEdges);
                }
                catch (Exception e)
                {
                    return (false.Label(p.ToJSON()))
                            .Label(e.ToString())
                            .ClassifySize(p.TotalUniqueVertices, "Unique Verts:");
                }
            }).Check(configuration);// QuickCheckThrowOnFailure();
        }


        public static TriangulationMesh<IVertex2D<PolygonIndex>> TriangulatePoly(Polygon p, out List<IEdgeKey> expectedConstrainedEdges, TriangulationMesh<IVertex2D<PolygonIndex>>.ProgressUpdate OnProgress = null)
        {
            expectedConstrainedEdges = [];

            p = p.Translate(-p.Centroid);
            //var mesh = p.Triangulate(p.ExteriorRing.Distinct().Select(p => new Vertex2D(p)).ToArray(),null,OnProgress);
            var mesh = p.Triangulate(0, OnProgress); // Geometry.Meshing.MeshExtensions.Triangulate(p, 0, OnProgress);//p.ExteriorRing.Select(t => new Vertex2D(t)).ToArray(), OnProgress);

            var PosToVert = mesh.Vertices.ToQuadTree(v => v.Position);

            foreach (LineSegment s in p.AllSegments)
            {
                EdgeKey key = new(PosToVert[s.A].Index, PosToVert[s.B].Index);
                expectedConstrainedEdges.Add(key);
            }

            return mesh;
        }

        public static void TriangulatePolygonTestWithInteriorPoints(TriangulationMesh<IVertex2D<int>>.ProgressUpdate OnProgress = null)
        {
            GeometryArbitraries.Register();

            var configuration = Configuration.QuickThrowOnFailure;
            configuration.MaxNbOfTest = 300;
            configuration.QuietOnSuccess = false;
            configuration.StartSize = 2;
            configuration.Replay = Global.StdGenSeed;

            Prop.ForAll<Polygon, Vector2[]>((p, interior) =>
            {
                Vector2 pCentroid = p.Centroid;
                p = p.Translate(-pCentroid);

                interior = [.. interior.Select(i => i - pCentroid)];

                Vector2[] qualifiedPoints = [.. interior.Where(i => p.GetRelation(i) == ShapeRelation.Contained)];

                //var mesh = p.Triangulate(p.ExteriorRing.Distinct().Select(p => new Vertex2D(p)).ToArray(),null,OnProgress);
                var mesh = Geometry.Meshing.MeshExtensions.Triangulate([.. p.ExteriorRing.Distinct().Select((t, i) => new Vertex2D(i, t))],
                    [.. qualifiedPoints.Select((x, i) => new Vertex2D(i, x))],
                    OnProgress);

                if (mesh.Vertices.Count != (p.ExteriorRing.Length - 1) + qualifiedPoints.Length)
                    return false.Label("Mesh did not contain all verticies")
                            .ClassifyMeshSize((p.ExteriorRing.Length - 1) + qualifiedPoints.Length)
                            .Label(p.ToJSON());

                Dictionary<Vector2, IVertex2D<int>> PosToVert = mesh.Vertices.ToDictionary(v => v.Position);
                List<IEdgeKey> expectedConstrainedEdges = [];

                //This test has false negative failures because when a corresponding edge perfectly intersects a vertex it is broken
                //into two halves and the test does not capture that event.

                foreach (LineSegment s in p.ExteriorSegments)
                {
                    if (PosToVert.ContainsKey(s.A) == false)
                        return false.Label(string.Format("PosToVert does not contain {0}", s.A))
                            .ClassifyMeshSize(mesh.Vertices.Count);
                    if (PosToVert.ContainsKey(s.B) == false)
                        return false.Label(string.Format("PosToVert does not contain {0}", s.B))
                            .ClassifyMeshSize(mesh.Vertices.Count);

                    EdgeKey key = new(PosToVert[s.A].Index, PosToVert[s.B].Index);
                    expectedConstrainedEdges.Add(key);
                }


                return p.ValidatePolygonTriangulation(mesh, expectedConstrainedEdges);
            }).Check(configuration);//.VerboseCheckThrowOnFailure();

        }
    }
}
