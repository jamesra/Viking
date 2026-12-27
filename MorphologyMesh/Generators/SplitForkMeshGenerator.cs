using Geometry;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Viking.AnnotationServiceTypes.Interfaces;

namespace MorphologyMesh
{
    /// <summary>
    /// Tiles a fork whose branches do not all lie over the annotation they branch from.
    ///
    /// <see cref="SplitForkPartition"/> divides the forking contour into one part per branch, each part's area
    /// in proportion to the branch it feeds, and every part is joined to its branch as a tube.  Neighbouring tubes share the
    /// points of the cut between them, so the slice is one closed surface.  Those points lie half a section towards the
    /// branches, which keeps the tubes from narrowing to nothing at the fork (James, 2026-12-26).
    ///
    /// Called from <see cref="BajajMeshGenerator.GenerateFaces"/> before the polygon path.
    /// </summary>
    public static class SplitForkMeshGenerator
    {
        /// <returns>True when the slice was tiled and Bajaj must not run. False leaves the mesh untouched.</returns>
        public static bool TryGenerateFaces(BajajGeneratorMesh mesh)
        {
            if (mesh.Topology.IsSplitFork == false)
                return false;

            SliceTopology topology = mesh.Topology;
            int[][] contours = [.. Enumerable.Range(0, topology.Shapes.Length).Select(i => CirclePairMeshGenerator.RingVertexIndices(mesh, i))];
            if (contours.Any(r => r is null))
                return false;

            Dictionary<Vector2, int>[] byPoint = [.. contours.Select(r => r.ToDictionary(v => XY(mesh, v)))];
            Dictionary<(int, int), List<int>> parts = [];
            foreach (((int shape, int partner), List<Vector2> points) in topology.SplitFork.Parts)
                parts[(shape, partner)] = MeshRing(mesh, contours[shape], byPoint[shape], points);

            //Tubes to branches that lie beside their contour go first; the ones after them keep out of their way.
            foreach (((int upper, int lower), List<int> upperPart) in parts
                .OrderBy(p => SliceTopology.OverlapsInterior(topology.Shapes[p.Key.Item1], topology.Shapes[p.Key.Item2])).ThenBy(p => p.Key))
            {
                if (mesh.IsUpperShape[upper] == false || parts.TryGetValue((lower, upper), out List<int> lowerPart) == false)
                    continue;

                bool outlines = topology.ShapeLocationTypes[upper] != LocationType.CIRCLE && topology.ShapeLocationTypes[lower] != LocationType.CIRCLE;
                AddTube(mesh, upperPart, lowerPart, upper, lower, outlines);
                mesh.LoftedPairs.Add((Math.Min(upper, lower), Math.Max(upper, lower)));
            }

            foreach (MorphMeshEdge edge in mesh.MorphEdges.Where(e => e.Type == EdgeType.UNKNOWN))
                edge.Type = EdgeType.SURFACE;

            return true;
        }

        /// <summary>
        /// The mesh vertices of a part.  Points on a cut are created once and shared by the parts on both sides; contour vertices
        /// that another slice added after the contour was divided are picked up between their neighbours.
        /// </summary>
        private static List<int> MeshRing(BajajGeneratorMesh mesh, int[] contour, Dictionary<Vector2, int> byPoint, List<Vector2> points)
        {
            Dictionary<int, int> position = contour.Select((v, i) => (v, i)).ToDictionary(p => p.v, p => p.i);
            List<int> ring = [];
            for (int k = 0; k < points.Count; k++)
            {
                if (byPoint.TryGetValue(points[k], out int vertex) == false)
                    byPoint[points[k]] = vertex = mesh.AddVertex(new MorphMeshVertex(default(MedialAxisIndex), points[k].ToVector3(mesh.SliceCenterZ)));
                ring.Add(vertex);

                if (position.TryGetValue(vertex, out int from) && byPoint.TryGetValue(points[(k + 1) % points.Count], out int next) && position.TryGetValue(next, out int to))
                {
                    for (int i = (from + 1) % contour.Length; i != to; i = (i + 1) % contour.Length)
                        ring.Add(contour[i]);
                }
            }

            return ring;
        }

        /// <summary>One end of a tube: the mesh vertices of its outline, and which of them the tube meets half a section lower or higher.</summary>
        private sealed record TubeEnd(BajajGeneratorMesh Mesh, List<int> Outline, bool[] Drawn)
        {
            public int Count => Outline.Count;

            public Vector3[] Points { get; } =
                [.. Outline.Select((v, i) => Drawn[i] ? XY(Mesh, v).ToVector3(Mesh.SliceCenterZ) : Mesh[v].Position)];

            /// <summary>Triangles of the upright wall between the outline and the points drawn away from it, as (outline?, index) corners.</summary>
            public IEnumerable<(bool OnOutline, int Index)[]> Wall()
            {
                for (int i = 0; i < Count; i++)
                {
                    int j = (i + 1) % Count;
                    if (Drawn[i])
                        yield return [(true, i), (false, i), (false, j)];
                    if (Drawn[j])
                        yield return [(true, i), (false, j), (true, j)];
                }
            }
        }

        /// <summary>
        /// Adds the tube between two parts.  At a branch beside its parent the far side of the branch's outline is first drawn half
        /// a section towards the parent, so the tube keeps its height where it arrives; that is left out at an end where it would
        /// make the tube cut through itself or a tube already there.
        /// </summary>
        /// <param name="outlines">True for two drawn outlines.  Those can differ too much for one band; Bajaj then tiles them.</param>
        private static void AddTube(BajajGeneratorMesh mesh, List<int> upper, List<int> lower, int upperShape, int lowerShape, bool outlines)
        {
            RingLoft.Obstacles others = new(mesh.Faces.Select(f => f.iVerts.Select(v => mesh[v].Position).ToArray()));
            TubeEnd[] plain = [new(mesh, upper, new bool[upper.Count]), new(mesh, lower, new bool[lower.Count])];
            TubeEnd[] drawn = [new(mesh, upper, FarSide(mesh, upper, lower)), new(mesh, lower, FarSide(mesh, lower, upper))];

            TubeEnd[] ends = null;
            List<(bool OnUpper, int Index)[]> band = null;
            int crossing = int.MaxValue;
            foreach (TubeEnd[] choice in new[] { drawn, [drawn[0], plain[1]], [plain[0], drawn[1]], plain })
            {
                //An end without a far side is the same drawn and plain.
                if (choice != plain && choice.All(e => e.Drawn.All(d => d == false)))
                    continue;

                List<(bool OnUpper, int Index)[]> triangles = RingLoft.Band(choice[0].Points, choice[1].Points, others);
                int count = CrossingFaces(Faces(choice, triangles), others);
                if (count < crossing)
                    (ends, band, crossing) = (choice, triangles, count);
                if (crossing == 0)
                    break;
            }

            if (outlines && crossing > 0 && TryAddBajajTube(mesh, upper, lower, upperShape, lowerShape, others, crossing))
                return;

            int[][] vertices = [.. ends.Select(e => e.Outline.Select((v, i) => e.Drawn[i]
                ? mesh.AddVertex(new MorphMeshVertex(default(MedialAxisIndex), e.Points[i]))
                : v).ToArray())];
            for (int side = 0; side < 2; side++)
            {
                foreach ((bool OnOutline, int Index)[] t in ends[side].Wall())
                    AddFace([.. t.Select(c => c.OnOutline ? ends[side].Outline[c.Index] : vertices[side][c.Index])]);
            }

            foreach ((bool OnUpper, int Index)[] t in band)
                AddFace([.. t.Select(c => vertices[c.OnUpper ? 0 : 1][c.Index])]);

            AddSeed(mesh, band.Select(t => t.Select(c => ends[c.OnUpper ? 0 : 1].Points[c.Index]).ToArray()), lowerShape);

            void AddFace(int[] v) => mesh.AddFace(new MorphMeshFace(v[0], v[1], v[2]));
        }

        /// <summary>
        /// A point inside the tube, close behind the middle of its largest triangle.  Further in, the wall of a tube that crosses
        /// this one could lie between them, and the slice would be turned inside out.
        /// </summary>
        private static void AddSeed(BajajGeneratorMesh mesh, IEnumerable<Vector3[]> faces, int lowerShape)
        {
            (Vector3 Middle, Vector3 Normal) = faces.Select(p => ((p[0] + p[1] + p[2]) / 3, Vector3.Cross(p[1] - p[0], p[2] - p[0])))
                .MaxBy(t => Vector3.Dot(t.Item2, t.Item2));
            mesh.AddWindingInteriorSeed(Middle - Vector3.Normalize(Normal) * (SeedDepth * mesh.SliceThickness), lowerShape);
        }

        /// <summary>
        /// Tiles two parts that lie over each other as a slice of their own, with Bajaj, and adds the result when fewer than
        /// <paramref name="crossings"/> of its faces cross another.
        /// </summary>
        private static bool TryAddBajajTube(BajajGeneratorMesh mesh, List<int> upper, List<int> lower, int upperShape, int lowerShape, RingLoft.Obstacles others, int crossings)
        {
            Polygon[] shapes = [Outline(mesh, upper), Outline(mesh, lower)];
            if (SliceTopology.OverlapsInterior(shapes[0], shapes[1]) == false)
                return false;

            BajajGeneratorMesh tube = new(shapes, [mesh.ShapeZ[upperShape], mesh.ShapeZ[lowerShape]], [true, false]);
            try
            {
                BajajMeshGenerator.GeneratePolygonFaces(tube, out _, out _);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
                //The band stays.  It crosses something, but the slice is whole.
                Trace.WriteLine($"Mesh {mesh}: Bajaj could not tile a fork's tube, the band is kept.\n{e}");
                return false;
            }

            tube.RemoveIsolatedNonContourEdges();
            tube.EnsureFacesHaveExternalNormals();
            if (MeshManifoldValidator.Validate(tube) is not { IsValidSliceSurface: true, IsolatedEdges: 0 })
                return false;

            Dictionary<int, int> toMesh = [];
            foreach ((int shape, List<int> ring) in new[] { (0, upper), (1, lower) })
            {
                Dictionary<Vector2, int> at = ring.ToDictionary(v => XY(mesh, v));
                foreach (int v in CirclePairMeshGenerator.RingVertexIndices(tube, shape) ?? [])
                {
                    if (at.TryGetValue(XY(tube, v), out int own))
                        toMesh[v] = own;
                }
            }
            if (toMesh.Count != upper.Count + lower.Count)
                return false;

            Vector3 At(int v) => toMesh.TryGetValue(v, out int own) ? mesh[own].Position : tube[v].Position;
            Vector3[][] faces = [.. tube.Faces.Select(f => f.iVerts.Select(At).ToArray())];
            if (CrossingFaces(faces, others) >= crossings)
                return false;

            foreach (Geometry.Meshing.IFace face in tube.Faces)
            {
                int[] v = [.. face.iVerts.Select(i => toMesh.TryGetValue(i, out int own)
                    ? own
                    : toMesh[i] = mesh.AddVertex(new MorphMeshVertex(default(MedialAxisIndex), tube[i].Position)))];
                mesh.AddFace(new MorphMeshFace(v[0], v[1], v[2]));
            }

            AddSeed(mesh, faces, lowerShape);
            return true;
        }

        /// <summary>
        /// Distance of the winding seed behind its triangle, as a fraction of the section's thickness: 0.07 nm at 70 nm.  Far
        /// more than the ray test's tolerance (1e-9 of the slice's size) and far less than any tube is high.
        /// </summary>
        private const double SeedDepth = 1e-3;

        /// <summary>
        /// The points of an undivided outline on the side that faces away from the outline beside it, without the two extremes.  None
        /// when the outlines lie over each other or the outline has a cut.
        /// </summary>
        private static bool[] FarSide(BajajGeneratorMesh mesh, List<int> ring, List<int> other)
        {
            bool[] far = new bool[ring.Count];
            if (ring.Any(v => mesh[v].Position.Z == mesh.SliceCenterZ) || SliceTopology.OverlapsInterior(Outline(mesh, ring), Outline(mesh, other)))
                return far;

            Vector2 away = Centre(mesh, ring) - Centre(mesh, other), side = new(-away.Y, away.X);
            double[] across = [.. ring.Select(v => Vector2.Dot(XY(mesh, v), side))];
            //Counter-clockwise from the right hand extreme to the left hand one is the far side.
            int end = Array.IndexOf(across, across.Max());
            for (int i = (Array.IndexOf(across, across.Min()) + 1) % ring.Count; i != end; i = (i + 1) % ring.Count)
                far[i] = true;
            return far;
        }

        /// <summary>The triangles of a tube: the walls at its ends and the band between them.</summary>
        private static Vector3[][] Faces(TubeEnd[] ends, List<(bool OnUpper, int Index)[]> band) =>
        [
            .. ends.SelectMany(e => e.Wall().Select(t => t.Select(c => c.OnOutline ? e.Mesh[e.Outline[c.Index]].Position : e.Points[c.Index]).ToArray())),
            .. band.Select(t => t.Select(c => ends[c.OnUpper ? 0 : 1].Points[c.Index]).ToArray()),
        ];

        /// <summary>Faces of a tube that pass through another of its faces or through <paramref name="others"/>.</summary>
        private static int CrossingFaces(Vector3[][] tube, RingLoft.Obstacles others)
        {
            RingLoft.Obstacles itself = new(tube);
            return tube.Count(t => itself.Meet(t[0], t[1], t[2]) || others.Meet(t[0], t[1], t[2]));
        }

        private static Vector2 XY(BajajGeneratorMesh mesh, int vertex) => mesh[vertex].Position.XY();

        private static Vector2 Centre(BajajGeneratorMesh mesh, List<int> ring) => SplitForkCutSearch.Centroid([.. ring.Select(v => XY(mesh, v))]);

        private static Polygon Outline(BajajGeneratorMesh mesh, List<int> ring) => new(SplitForkCutSearch.Closed([.. ring.Select(v => XY(mesh, v))]));
    }
}
