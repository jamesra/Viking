using FsCheck;
using Geometry;
using Geometry.JSON;
using GeometryTests.FSCheck;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace GeometryTests
{
    /// <summary>
    /// FsCheck property runs over polygon intersection and corresponding-vertex insertion. <c>PolygonTest</c> runs them
    /// as unit tests; MonogameTestbed runs them with a progress callback so each generated pair is drawn as it is checked.
    /// </summary>
    public static class PolygonIntersectionChecks
    {
        public delegate void OnPolygonIntersectionProgress(Polygon[] polygons, List<Vector2> foundPoints, List<Vector2> expectedPoints);

        /// <summary>The FsCheck configuration for the polygon generator runs: 100 cases, sizes 250-750, fixed seed.</summary>
        public static Configuration GetPolygonGeneratorConfiguration(FsCheck.Random.StdGen seed = null)
        {
            var configuration = Configuration.QuickThrowOnFailure; //The Configuration.QuickThrowOnFailure implementation returned a new instance every time when I first wrote this...
            configuration.MaxNbOfTest = 100;
            configuration.QuietOnSuccess = false;
            configuration.StartSize = 250;
            configuration.EndSize = 750;
            configuration.EveryShrink = (args) =>
            {
                if (args.Length > 0 && args is object[] parameters)
                {
                    string output = $"Shrunk\n";
                    if (args[0] is Tuple<Vector2[], int> paramTuple)
                    {
                        output = $"Shrunk to {paramTuple.Item1.Length} points & {paramTuple.Item2} lines.";
                    }

                    return output;
                }

                return $"Shrunk {args}";
            };
            configuration.Replay = seed ?? Global.StdGenSeed;
            configuration.Name = "TestPolygonGeneratorUnderpinnings";
            return configuration;
        }

        public static void TestPolygonGeneratorUnderpinnings(OnPolygonIntersectionProgress OnProgress = null, FsCheck.Random.StdGen seed = null)
        {
            Arb.Register<Vector2Generators>();

            Global.ResetRollingSeed();

            Prop.ForAll<Polygon, Polygon>((p1, p2) => AssessPolygonIntersectionAndCorrespondancePoints(p1, p2, OnProgress)).Check(GetPolygonGeneratorConfiguration(seed));
        }

        public static Property AssessPolygonIntersectionAndCorrespondancePoints(Polygon p1, Polygon p2, OnPolygonIntersectionProgress OnProgress = null)
        {
            p1 = p1.Clone() as Polygon; //Clone our input shapes so we don't edit them.
            p2 = p2.Clone() as Polygon; //Clone our input shapes so we don't edit them.

            var AllOriginalP1Verts = p1.AllVertices.ToArray();
            var AllOriginalP2Verts = p2.AllVertices.ToArray();

            Polygon p1Copy = p1.Clone() as Polygon;
            Polygon p2Copy = p2.Clone() as Polygon;

            Polygon[] polygons = [p1, p2];

            OnProgress?.Invoke(polygons, [], []);

            //var ExpectedExteriorIntersectionSegments = p1.ExteriorSegments.Intersections(p2.ExteriorSegments, false);

            var ExpectedIntersectionSegments = p1.AllSegments.Intersections(p2.AllSegments, false);

            List<Vector2> ExpectedIntersections = [.. ExpectedIntersectionSegments.Select((i) =>
            {
                i.A.Intersects(i.B, out Vector2 Intersection);
                return Intersection;
            }).Distinct()];

            OnProgress?.Invoke(polygons, [], ExpectedIntersections);

            List<Vector2> Intersections = [];
            try
            {
                Intersections = p1Copy.AddPointsAtIntersections(p2Copy);
            }
            catch (ArgumentException e)
            {
                OnProgress(polygons, Intersections, ExpectedIntersections);
                Task.Delay(50).Wait();
                return false
                    .Label(e.ToString())
                    .Label($"{polygons.ToJArray()}");
            }
            catch (Exception e)
            {
                OnProgress(polygons, Intersections, ExpectedIntersections);
                Task.Delay(50).Wait();
                return false
                    .Label(e.ToString())
                    .Label($"{polygons.ToJArray()}");
            }

            var ExactMissingIntersections = ExpectedIntersections.Where(e => Intersections.Contains(e) == false).ToArray();
            var ExactMissingExpected = Intersections.Where(e => ExpectedIntersections.Contains(e) == false).ToArray();

            var ApproxMissingIntersections = ExactMissingIntersections.Where(i => ExpectedIntersections.Any(e => e == i) == false).ToArray();
            var ApproxMissingExpected = ExactMissingExpected.Where(i => Intersections.Any(e => e == i) == false).ToArray();

            List<Vector2> correspondingIntersections;

            var ExpectedCorrespondingPoints = ExpectedIntersections; //ExpectedIntersections.Where(i => AllOriginalP1Verts.Contains(i) == false).ToList();
            try
            {
                List<IShape2D> shapes =
                [
                    p1.Clone() as IShape2D,
                    p2.Clone() as IShape2D
                ];
                correspondingIntersections = shapes.AddCorrespondingVertices();
            }
            catch (ArgumentException e)
            {
                OnProgress(polygons, Intersections, ExpectedIntersections);
                Task.Delay(50).Wait();
                return false
                    .Label(e.ToString())
                    .Label($"{polygons.ToJArray()}");
            }
            catch (Exception e)
            {
                OnProgress(polygons, Intersections, ExpectedIntersections);
                Task.Delay(50).Wait();
                return false
                    .Label(e.ToString())
                    .Label($"{polygons.ToJArray()}");
            }

            bool IntersectionsInExpected = ApproxMissingIntersections.Length == 0;
            bool ExpectedInIntersections = ApproxMissingExpected.Length == 0;

            //bool CorrespondingCountMatch = correspondingIntersections.Count == ExpectedCorrespondingPoints.Count;
            bool CorrespondingPointsMatchExpected = correspondingIntersections.All(c => ExpectedCorrespondingPoints.Contains(c));

            bool Success = IntersectionsInExpected && ExpectedInIntersections /* && CorrespondingCountMatch */ && CorrespondingPointsMatchExpected;

            if (Success == false && OnProgress != null)
            {
                OnProgress(polygons, Intersections, ExpectedIntersections);
                Task.Delay(500).Wait();
            }

            return IntersectionsInExpected.Label("Polygon intersections all expected")
                    .And(ExpectedInIntersections.Label("Expected intersections all found"))
                    //.And(CorrespondingCountMatch.Label("Number of corresponding points are equal"))
                    .And(CorrespondingPointsMatchExpected.Label("Corresponding point positions match"))
                    .Label($"p1 = {p1.ToJSON()}")
                    .Label($"p2 = {p2.ToJSON()}")
                    .Label($"{polygons.ToJArray()}");
        }
    }
}
