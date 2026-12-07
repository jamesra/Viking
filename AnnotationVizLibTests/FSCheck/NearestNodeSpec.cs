using AnnotationVizLib;
using FsCheck;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnitsAndScale;
using Viking.AnnotationServiceTypes.Interfaces;
using TestLocation = AnnotationVizLibTests.MorphologyJSONViewTests.TestLocation;

namespace AnnotationVizLibTests.FSCheck
{
    /// <summary>
    /// Property: <see cref="MorphologyGraph.NearestNode(MorphologyGraph, out double)"/>, which attaches each child
    /// structure (synapse) to a cell node, gives the same node and distance as comparing every node of the cell, ties
    /// included. The search visits nodes in Z order and stops early; this pins it to the full scan it replaced.
    /// </summary>
    [TestClass]
    public class NearestNodeSpec
    {
        const double SectionZ = 90.0;

        static IScale TestScale => new Scale(new AxisUnits(1, "nm"), new AxisUnits(1, "nm"), new AxisUnits(SectionZ, "nm"));

        [TestMethod]
        public void NearestNode_MatchesFullScan() =>
            CurveFitCheck.Run(
                Prop.ForAll(Arb.From(GenCase()), c =>
                {
                    (MorphologyGraph cell, MorphologyGraph child) = Build(c);
                    ulong found = cell.NearestNode(child, out double distance);
                    ulong expected = FullScan(cell, child, out double expectedDistance);
                    return found == expected && distance == expectedDistance;
                }),
                nameof(NearestNode_MatchesFullScan));

        /// <summary>The algorithm before the Z-ordered search: every cell node, in key order, strict improvement only.</summary>
        static ulong FullScan(MorphologyGraph cell, MorphologyGraph child, out double min_distance)
        {
            min_distance = double.MaxValue;
            ulong nearest = ulong.MaxValue;
            foreach (MorphologyNode childNode in child.Nodes.Values)
            {
                double nodeMin = double.MaxValue;
                ulong nodeNearest = ulong.MaxValue;
                foreach (ulong key in cell.Nodes.Keys.OrderBy(k => k))
                {
                    MorphologyNode node = cell.Nodes[key];
                    double dz = Math.Abs(childNode.Z - node.Z);
                    double xy = childNode.Geometry.STDistance(node.Geometry).Value;
                    double d = Math.Sqrt((xy * xy) + (dz * dz));
                    if (d < nodeMin)
                    {
                        nodeMin = d;
                        nodeNearest = key;
                    }
                }

                if (nodeMin < min_distance)
                {
                    min_distance = nodeMin;
                    nearest = nodeNearest;
                }
            }

            return nearest;
        }

        /// <summary>Squares on a coarse grid so equal distances (ties) and overlaps occur often.</summary>
        static Gen<(int X, int Y, int Section)[][]> GenCase() =>
            from cellCount in Gen.Choose(1, 40)
            from childCount in Gen.Choose(1, 4)
            from cell in Gen.ArrayOf(cellCount, GenSquare())
            from child in Gen.ArrayOf(childCount, GenSquare())
            select new[] { cell, child };

        static Gen<(int X, int Y, int Section)> GenSquare() =>
            from x in Gen.Choose(-6, 6)
            from y in Gen.Choose(-6, 6)
            from section in Gen.Choose(0, 8)
            select (x * 50, y * 50, section);

        static (MorphologyGraph Cell, MorphologyGraph Child) Build((int X, int Y, int Section)[][] c)
        {
            MorphologyGraph cell = new(10, TestScale);
            ulong id = 1;
            foreach ((int x, int y, int section) in c[0])
            {
                cell.AddNode(new MorphologyNode(id, Square(id, 10, x, y, section), cell));
                id++;
            }

            MorphologyGraph child = new(99, TestScale);
            foreach ((int x, int y, int section) in c[1])
            {
                child.AddNode(new MorphologyNode(id, Square(id, 99, x, y, section), child));
                id++;
            }

            return (cell, child);
        }

        static TestLocation Square(ulong id, ulong parentId, double cx, double cy, int section) => new()
        {
            ID = id,
            ParentID = parentId,
            UnscaledZ = section,
            Z = section * SectionZ,
            TypeCode = LocationType.POLYGON,
            VolumeGeometryWKT = string.Format(CultureInfo.InvariantCulture,
                "POLYGON(({0} {1}, {2} {1}, {2} {3}, {0} {3}, {0} {1}))", cx - 50, cy - 50, cx + 50, cy + 50)
        };
    }
}
