using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Geometry
{
    public readonly struct LineSegmentPair(LineSegment mapline, LineSegment ctrlline) : IComparable, IComparable<LineSegmentPair>
    {
        public readonly LineSegment mapLine = mapline;
        public readonly LineSegment ctrlLine = ctrlline;

        public override bool Equals(object obj)
        {
            if (obj is LineSegmentPair p)
                return this == p;

            return false;
        }

        public override int GetHashCode() => GeometryHashCode.Combine(mapLine.GetHashCode(), ctrlLine.GetHashCode());

        public int CompareTo(object obj)
        {
            if (obj is LineSegmentPair other)
                return CompareTo(other);

            throw new ArgumentException(
                $"Attempting to compare {nameof(LineSegmentPair)} to unknown type {obj.GetType()}");
        }

        public int CompareTo(LineSegmentPair other)
        {
            int result = mapLine.CompareTo(other.mapLine);
            if (result == 0)
                result = ctrlLine.CompareTo(other.ctrlLine);

            return result;
        }

        public static bool operator ==(in LineSegmentPair A, in LineSegmentPair B) => (A.mapLine == B.mapLine) && (A.ctrlLine == B.ctrlLine);

        public static bool operator !=(in LineSegmentPair A, in LineSegmentPair B) => !((A.mapLine == B.mapLine) && (A.ctrlLine == B.ctrlLine));
    }

    /// <summary>
    /// The line search grid divides space into a regular grid.  Each line segment defines a rectangle.  If the rectangle intersects
    /// a grid cell a pointer is added to that cell.  When a point is passed in the lines in the cell containing the point and all adjacent cells
    /// are checked for intersection.
    /// </summary>
    public class PairedLineSearchGrid
    {
        #region PairedLineSearchGridCoordListEnumerator

        /// <summary>
        /// Enumerates over a range of cells, only returning unique values.
        /// We use these because returning a list would copy a massive amount of memory
        /// </summary>
        /// <typeparam name="T"></typeparam>
        private class PairedLineSearchGridCoordListEnumerator : IEnumerable<LineSegmentPair>, IEnumerator<LineSegmentPair>
        {
            private readonly PairedLineSearchGrid searchGrid;
            private List<LineSegmentPair> currentCell;
            private readonly IEnumerable<Coord> coords;
            private IEnumerator<Coord> coordEnum;
            private int iGridIndex = -1;

            //Only return unique values
            //           SortedSet<LineSegmentPair> UniqueLines = new SortedSet<LineSegmentPair>();

            public PairedLineSearchGridCoordListEnumerator(PairedLineSearchGrid SearchGrid, IEnumerable<Coord> Coords)
            {
                this.searchGrid = SearchGrid;
                this.coords = Coords;
                Reset();
            }

            public LineSegmentPair Current
            {
                get
                {
                    LineSegmentPair segment = currentCell[iGridIndex];
                    //                   Debug.Assert(UniqueLines.Contains(segment) == false);
                    //                   UniqueLines.Add(segment);
                    return segment;
                }
            }

            object System.Collections.IEnumerator.Current
            {
                get
                {
                    LineSegmentPair segment = currentCell[iGridIndex];
                    //                    Debug.Assert(UniqueLines.Contains(segment) == false);
                    //                    UniqueLines.Add(segment);
                    return segment;
                }
            }

            public bool MoveNext()
            {
                iGridIndex++;
                if (currentCell is null)
                {
                    bool success = coordEnum.MoveNext();
                    if (!success)
                        return false;

                    currentCell = searchGrid._LineGrid[coordEnum.Current.iX, coordEnum.Current.iY];
                }

                while (iGridIndex >= currentCell.Count)// || UniqueLines.Contains(currentCell[iGridIndex]))
                {
                    //Figure out if we are advancing because of a repeat value or grid index rollover
                    if (iGridIndex >= currentCell.Count)
                    {
                        iGridIndex = 0;
                        bool success = coordEnum.MoveNext();
                        if (!success)
                            return false;

                        currentCell = searchGrid._LineGrid[coordEnum.Current.iX, coordEnum.Current.iY];

                    }
                    else //we advanced because of a repeat value, increment iGridIndex
                    {
                        iGridIndex++;
                    }
                }

                return true;
            }

            public void Reset()
            {
                //              UniqueLines.Clear();
                iGridIndex = -1; //-1 because MoveNext is called before the first value is read
                coordEnum = coords.GetEnumerator();
            }

            public void Dispose()
            {
                return;
            }

            public IEnumerator<LineSegmentPair> GetEnumerator()
            {
                this.Reset();
                return this;
            }

            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()
            {
                this.Reset();
                return this;
            }
        }

        #endregion

        #region PairedLineSearchGridEnumerator
        /*
        private class PairedLineSearchGridRectangleEnumerator : IEnumerable<LineSegmentPair>, IEnumerator<LineSegmentPair>
        {
            private PairedLineSearchGrid searchGrid;
            private List<LineSegmentPair> currentCell;
            private Coord start;
            private Coord end;
            private int iX = 0;
            private int iY = 0; 
            private int iGridIndex = -1;

            //Only return unique values
 //           SortedSet<LineSegmentPair> UniqueLines = new SortedSet<LineSegmentPair>();

            public PairedLineSearchGridRectangleEnumerator(PairedLineSearchGrid SearchGrid, Coord Start, Coord End)
            {
                this.searchGrid = SearchGrid; 
                this.start = Start;
                this.end = End;
                Reset(); 
            }

            public LineSegmentPair Current
            {
                get {
                    LineSegmentPair segment = currentCell[iGridIndex]; 
//                    UniqueLines.Add(segment);
                    return segment;
                }
            }
            
            object System.Collections.IEnumerator.Current
            {
                get
                {
                    LineSegmentPair segment = currentCell[iGridIndex];
//                    UniqueLines.Add(segment);
                    return segment;
                }
            }
            
            public bool MoveNext()
            {
                iGridIndex++;
                while (iGridIndex >= currentCell.Count)// || UniqueLines.Contains(currentCell[iGridIndex]))
                {
                    iGridIndex = 0;
                    iX++;
                    if (iX > end.iX)
                    {
                        iX = start.iX;
                        iY++;
                        if (iY > end.iY)
                        {
                            return false;
                        }
                        else
                        {
                            currentCell = searchGrid._LineGrid[iX, iY];
                        }
                    }
                    else
                    {
                        currentCell = searchGrid._LineGrid[iX, iY];
                    }
                }

                return true; 
            }
            
            public void Reset()
            {
 //               UniqueLines.Clear();
                iX = start.iX;
                iY = start.iY;
                iGridIndex = -1; //-1 because MoveNext is called before the first value is read
                currentCell = searchGrid._LineGrid[iX, iY];
            }

            public void Dispose()
            {
                return; 
            }

            public IEnumerator<LineSegmentPair> GetEnumerator()
            {
                return this; 
            }

            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()
            {
                return this; 
            }
        }
        */
        #endregion

        readonly Rectangle Bounds;
        readonly List<LineSegmentPair>[,] _LineGrid;

        readonly double GridWidth;
        readonly double GridHeight;

        readonly int NumGridsX;
        readonly int NumGridsY;

        readonly int EstimatedLinesPerCell;


        public PairedLineSearchGrid(MappingVector2[] _mapPoints, Rectangle bounds, List<int>[] edges)
        {
            if (_mapPoints is null)
                throw new ArgumentNullException(nameof(_mapPoints));

            if (edges is null)
                throw new ArgumentNullException(nameof(edges));

            this.Bounds = bounds;

            int numPoints = _mapPoints.Length;
            if (numPoints == 0)
                numPoints = 1;

            //Calculate number of grid cells based on num points and boundaries
            double NumGrids = Math.Ceiling(System.Math.Sqrt(numPoints));

            int NumGridsEachDimension = (int)Math.Ceiling(Math.Sqrt(NumGrids));

            this.GridWidth = bounds.Width / NumGridsEachDimension;
            this.GridHeight = bounds.Width / NumGridsEachDimension;

            if (GridWidth < GridHeight)
                GridWidth = GridHeight;
            else
                GridHeight = GridWidth;

            if (GridWidth < 1)
                GridWidth = 1;
            if (GridHeight < 1)
                GridHeight = 1;

            NumGridsX = (int)Math.Ceiling(bounds.Width / GridWidth);
            NumGridsY = (int)Math.Ceiling(bounds.Height / GridHeight);

            this.EstimatedLinesPerCell = (int)(numPoints / NumGrids);

            _LineGrid = new List<LineSegmentPair>[NumGridsX + 1, NumGridsY + 1];
            //Initialize the grid
            for (int iX = 0; iX < NumGridsX + 1; iX++)
            {
                for (int iY = 0; iY < NumGridsY + 1; iY++)
                {
                    _LineGrid[iX, iY] = new List<LineSegmentPair>(this.EstimatedLinesPerCell);
                }
            }

            //Populate the grid by adding each intersecting LineSegment to the proper cells
            for (int iPoint = 0; iPoint < edges.Length; iPoint++)
            {
                //Get the list of edges
                List<int> edgeList = edges[iPoint];

                for (int iEdge = 0; iEdge < edgeList.Count; iEdge++)
                {
                    int iEdgePoint = edgeList[iEdge];
                    if (iEdgePoint <= iPoint) //We would have tested this point already so skip it
                        continue;

                    if (Vector2.DistanceSquared(in _mapPoints[iPoint].MappedPoint, in _mapPoints[iEdgePoint].MappedPoint) <= Global.EpsilonSquared)
                    {
                        Debug.Fail("Map points are equal");
                        continue;
                    }

                    if (Vector2.DistanceSquared(in _mapPoints[iPoint].ControlPoint, in _mapPoints[iEdgePoint].ControlPoint) <= Global.EpsilonSquared)
                    {
                        Debug.Fail("Control points are equal");
                        continue;
                    }

                    //Build the edge and find out if it intersects
                    try
                    {
                        LineSegment mapLine = new(_mapPoints[iPoint].MappedPoint, _mapPoints[iEdgePoint].MappedPoint);
                        LineSegment ctrlLine = new(_mapPoints[iPoint].ControlPoint, _mapPoints[iEdgePoint].ControlPoint);

                        LineSegmentPair pair = new(mapline: mapLine, ctrlline: ctrlLine);

                        IEnumerable<Coord> Coords = GetCoordsForLine(in mapLine);
                        foreach (Coord coord in Coords)
                        {
                            _LineGrid[coord.iX, coord.iY].Add(pair);
                        }
                    }
                    catch (ArgumentException e)
                    {
                        Trace.WriteLine("Error creating LineSegment\n" + e.ToString());
                        continue;
                    }





                }
            }
        }

        private Coord GetCoord(Vector2 position) => GetCoord(position.X, position.Y);

        private Coord GetCoord(double x, double y)
        {
            int iX = (int)((x - Bounds.Left) / this.GridWidth);
            int iY = (int)((y - Bounds.Bottom) / this.GridHeight);
            if (iX < 0)
                iX = 0;
            if (iY < 0)
                iY = 0;
            if (iX > NumGridsX)
                iX = NumGridsX;
            if (iY > NumGridsY)
                iY = NumGridsY;

            return new Coord(iX, iY);
        }


        /// <summary>
        /// The grid cells <paramref name="line"/> passes through, in either direction: its end cells plus the cells on
        /// both sides of each grid line it crosses. Used both to file mesh edges and to pick the cells a query searches,
        /// so a cell missing here hides an edge from <see cref="GetPotentialIntersections"/>.
        /// </summary>
        private IEnumerable<Coord> GetCoordsForLine(in LineSegment line)
        {
            Coord start;
            Coord end;
            if (line.A.X < line.B.X)
            {
                start = GetCoord(line.A);
                end = GetCoord(line.B);
            }
            else
            {
                start = GetCoord(line.B);
                end = GetCoord(line.A);
            }

            //Find the min indicies so loops function
            int iStartX = Math.Min(start.iX, end.iX);
            int iStartY = Math.Min(start.iY, end.iY);
            int iEndX = Math.Max(start.iX, end.iX);
            int iEndY = Math.Max(start.iY, end.iY);

            List<Coord> listCoords = new(Math.Abs(end.iX - start.iX) * Math.Abs(end.iY - start.iY));
            if (start.iX == end.iX)
            {

                for (int iY = iStartY; iY <= iEndY; iY++)
                {
                    listCoords.Add(new Coord(start.iX, iY));
                }
            }
            else if (start.iY == end.iY)
            {
                for (int iX = iStartX; iX <= iEndX; iX++)
                {
                    listCoords.Add(new Coord(iX, start.iY));
                }
            }
            else
            {
                //Figure out the line function
                double m = line.Slope;
                double b = line.Intercept;

                listCoords.Add(start);

                double minX = Math.Min(line.A.X, line.B.X);
                double maxX = Math.Max(line.A.X, line.B.X);
                double minY = Math.Min(line.A.Y, line.B.Y);
                double maxY = Math.Max(line.A.Y, line.B.Y);

                //Add the line to all cells it belongs in 
                for (int iX = iStartX; iX <= iEndX; iX++)
                {
                    double x = ((iX) * this.GridWidth) + Bounds.Left;

                    //LineSegment does not order its endpoints, so A may be right of B
                    if (x < minX || x > maxX)
                        continue;

                    double y = m * x + b;

                    if (y < minY || y > maxY)
                        continue;

                    //The columns either side of grid line iX, by index. GetCoord(x, y).iX can be iX - 1 instead: x was built
                    //from iX, and (x - Bounds.Left) / GridWidth rounds to just under iX on some grid lines
                    int row = GetCoord(x, y).iY;

                    if (iX - 1 >= 0)
                        listCoords.Add(new Coord(iX - 1, row));

                    listCoords.Add(new Coord(iX, row));
                }

                m = line.YSlope;
                b = line.YIntercept;



                for (int iY = iStartY; iY <= iEndY; iY++)
                {
                    double y = (iY * this.GridHeight) + Bounds.Bottom;
                    if (y < minY || y > maxY)
                        continue;

                    double x = m * y + b;

                    if (x < minX || x > maxX)
                        continue;

                    //The rows either side of grid line iY, by index, for the same reason as the columns above
                    int column = GetCoord(x, y).iX;

                    if (iY - 1 >= 0)
                        listCoords.Add(new Coord(column, iY - 1));

                    listCoords.Add(new Coord(column, iY));
                }

                listCoords.Add(end);
                listCoords.Sort();

                List<Coord> uniqueCoords = new(listCoords.Count);

                //Remove duplicates
                foreach (Coord coord in listCoords)
                {
                    int numUnique = uniqueCoords.Count;
                    if (numUnique == 0)
                        uniqueCoords.Add(coord);
                    else
                    {
                        if (uniqueCoords[numUnique - 1] != coord)
                        {
                            uniqueCoords.Add(coord);
                        }
                    }
                }

                listCoords = uniqueCoords;
            }

#if DEBUG
            //          listCoords.Sort(); 
#endif

            return listCoords;
        }


        /// <summary>
        /// Returns a list of GridLineSegments that could possible intersect the passed line
        /// </summary>
        /// <param name="line">Line to test for potential intersections</param>
        /// <returns></returns>
        public IEnumerable<LineSegmentPair> GetPotentialIntersections(in LineSegment line)
        {
            //     List<LineSegmentPair> LineList;
            //Coord start = GetCoord(new Vector2(line.MinX, line.MinY));
            //Coord end = GetCoord(new Vector2(line.MaxX, line.MaxY));

            //No sense testing if it doesn't intersect our boundary
            if (this.Bounds.Intersects(line.BoundingBox) == false)
            {
                return Array.Empty<LineSegmentPair>();
            }

            return new PairedLineSearchGridCoordListEnumerator(this, GetCoordsForLine(in line));

        }
    }
}
