using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Geometry
{
    /// <summary>
    /// The line search grid divides space into a regular grid.  Each line segment defines a rectangle.  If the rectangle intersects
    /// a grid cell a pointer is added to that cell.  When a point is passed in the lines in the cell containing the point and all adjacent cells
    /// are checked for intersection.  The matching line and object are returned
    /// </summary>
    public class LineSearchGrid<T> : IDisposable
    {
        readonly Rectangle Bounds;
        readonly List<LineSegment>[,] _LineGrid;

        readonly Dictionary<LineSegment, T> tableLineToValue;
        readonly Dictionary<T, LineSegment> tableValueToLine;

        readonly double GridWidth;
        readonly double GridHeight;

        readonly int NumGridsX;
        readonly int NumGridsY;

        readonly int EstimatedLinesPerCell;

        /// <summary>
        /// I base the size of the list to allocate based on how large it was the last time a query was run
        /// </summary>
        private int _LastIntersectingLineCount;

        public int Count => tableLineToValue.Count;

        System.Threading.ReaderWriterLockSlim rwLock = new();

        public LineSearchGrid(Rectangle bounds, int EstimatedLineCount)
        {
            if (EstimatedLineCount <= 1)
            {
                EstimatedLineCount = 1000;
            }

            this.Bounds = bounds;
            tableLineToValue = new Dictionary<LineSegment, T>(EstimatedLineCount / 10);
            tableValueToLine = new Dictionary<T, LineSegment>(EstimatedLineCount / 10);

            //Calculate number of grid cells based on num points and boundaries
            double NumGrids = Math.Ceiling(System.Math.Sqrt(EstimatedLineCount));
            int NumGridsEachDimension = (int)Math.Ceiling(Math.Sqrt(NumGrids));

            this.GridWidth = bounds.Width / NumGridsEachDimension;
            this.GridHeight = bounds.Width / NumGridsEachDimension;

            if (GridWidth < GridHeight)
                GridWidth = GridHeight;
            else
                GridHeight = GridWidth;

            NumGridsX = (int)Math.Ceiling(bounds.Width / GridWidth);
            NumGridsY = (int)Math.Ceiling(bounds.Height / GridHeight);

            if (NumGridsX < 0 || NumGridsY < 0)
            {
                throw new ArgumentException("NumGridsX and Y must be positive");
            }

            this.EstimatedLinesPerCell = (int)((double)EstimatedLineCount / NumGrids);
            _LastIntersectingLineCount = this.EstimatedLinesPerCell;

            _LineGrid = new List<LineSegment>[NumGridsX + 1, NumGridsY + 1];
            //Initialize the grid
            for (int iX = 0; iX < NumGridsX + 1; iX++)
            {
                for (int iY = 0; iY < NumGridsY + 1; iY++)
                {
                    _LineGrid[iX, iY] = new List<LineSegment>(this.EstimatedLinesPerCell);
                }
            }
        }

        #region LineSearchGridCoordListEnumerator

        /// <summary>
        /// Enumerates over a range of cells, only returning unique values.
        /// We use these because returning a list would copy a massive amount of memory
        /// </summary>
        /// <typeparam name="T"></typeparam>
        private class LineSearchGridCoordListEnumerator : IEnumerable<LineSegment>, IEnumerator<LineSegment>
        {
            private readonly LineSearchGrid<T> searchGrid;
            private List<LineSegment> currentCell;
            private readonly IEnumerable<Coord> coords;
            private IEnumerator<Coord> coordEnum;
            private int iGridIndex = -1;

            private LineSegment CurrentGridLineSegment;

            /// <summary>
            /// Set to true if the enumerator should take a read lock as it walks the collection
            /// </summary>
            private readonly bool UseLock;

            //Only return unique values
            readonly SortedSet<LineSegment> UniqueLines = [];

            public LineSearchGridCoordListEnumerator(LineSearchGrid<T> SearchGrid, IEnumerable<Coord> Coords, bool uselock = false)
            {
                this.searchGrid = SearchGrid;
                this.coords = Coords;
                this.UseLock = uselock;
                Reset();
            }

            public LineSegment Current
            {
                get
                {
                    Debug.Assert(UniqueLines.Contains(CurrentGridLineSegment) == false);
                    UniqueLines.Add(CurrentGridLineSegment);
                    return CurrentGridLineSegment;
                    /*
                    LineSegment segment = currentCell[iGridIndex];
                    Debug.Assert(UniqueLines.Contains(segment) == false);
                    UniqueLines.Add(segment);
                    return segment;
                     */
                }
            }

            object System.Collections.IEnumerator.Current
            {
                get
                {
                    Debug.Assert(UniqueLines.Contains(CurrentGridLineSegment) == false);
                    UniqueLines.Add(CurrentGridLineSegment);
                    return CurrentGridLineSegment;
                    /*
                    LineSegment segment = currentCell[iGridIndex];
                    Debug.Assert(UniqueLines.Contains(segment) == false);
                    UniqueLines.Add(segment);
                    return segment;
                     */
                }
            }

            public bool MoveNext()
            {
                try
                {
                    if (UseLock)
                        searchGrid.rwLock.EnterReadLock();

                    iGridIndex++;
                    if (currentCell is null)
                    {
                        bool success = coordEnum.MoveNext();
                        if (!success)
                            return false;

                        currentCell = searchGrid._LineGrid[coordEnum.Current.iX, coordEnum.Current.iY];
                    }

                    while (iGridIndex >= currentCell.Count || UniqueLines.Contains(currentCell[iGridIndex]))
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

                    this.CurrentGridLineSegment = currentCell[iGridIndex];
                }
                finally
                {
                    if (UseLock && searchGrid.rwLock.IsReadLockHeld)
                    {
                        searchGrid.rwLock.ExitReadLock();
                    }
                }

                return true;
            }

            public void Reset()
            {
                UniqueLines.Clear();
                iGridIndex = -1; //-1 because MoveNext is called before the first value is read
                coordEnum = coords.GetEnumerator();
            }

            public void Dispose()
            {
                return;
            }

            public IEnumerator<LineSegment> GetEnumerator()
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

        #region LineSearchGridRectangleEnumerator

        /// <summary>
        /// Enumerates over a range of cells, only returning unique values.
        /// We use these because returning a list would copy a massive amount of memory
        /// </summary>
        /// <typeparam name="T"></typeparam>
        private class LineSearchGridRectangleEnumerator : IEnumerable<LineSegment>, IEnumerator<LineSegment>
        {
            private readonly LineSearchGrid<T> searchGrid;
            private List<LineSegment> currentCell;
            private readonly Coord start;
            private readonly Coord end;
            private int iX = 0;
            private int iY = 0;
            private int iGridIndex = -1;

            private LineSegment CurrentGridLineSegment;

            /// <summary>
            /// Set to true if the enumerator should take a read lock as it walks the collection
            /// </summary>
            private readonly bool UseLock;

            //Only return unique values
            readonly SortedSet<LineSegment> UniqueLines = [];

            public LineSearchGridRectangleEnumerator(LineSearchGrid<T> SearchGrid, Coord Start, Coord End, bool uselock = false)
            {
                this.searchGrid = SearchGrid;
                this.start = Start;
                this.end = End;
                this.UseLock = uselock;
                Reset();

            }

            public LineSegment Current
            {
                get
                {
                    Debug.Assert(UniqueLines.Contains(CurrentGridLineSegment) == false);
                    UniqueLines.Add(CurrentGridLineSegment);
                    return CurrentGridLineSegment;
                    /*
                    LineSegment segment = currentCell[iGridIndex];
                    Debug.Assert(UniqueLines.Contains(segment) == false);
                    UniqueLines.Add(segment);
                    return segment;
                     */
                }
            }

            object System.Collections.IEnumerator.Current
            {
                get
                {

                    Debug.Assert(UniqueLines.Contains(CurrentGridLineSegment) == false);
                    UniqueLines.Add(CurrentGridLineSegment);
                    return CurrentGridLineSegment;

                    /*
                    LineSegment segment = currentCell[iGridIndex];
                    Debug.Assert(UniqueLines.Contains(segment) == false);
                    UniqueLines.Add(segment);
                    return segment;
                     */
                }
            }

            public bool MoveNext()
            {
                try
                {
                    if (UseLock)
                        searchGrid.rwLock.EnterReadLock();

                    iGridIndex++;
                    while (iGridIndex >= currentCell.Count || UniqueLines.Contains(currentCell[iGridIndex]))
                    {
                        //Figure out if we are advancing because of a repeat value or grid index rollover
                        if (iGridIndex >= currentCell.Count)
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
                        else //we advanced because of a repeat value, increment iGridIndex
                        {
                            iGridIndex++;
                        }
                    }

                    CurrentGridLineSegment = currentCell[iGridIndex];
                }
                finally
                {
                    if (UseLock && searchGrid.rwLock.IsReadLockHeld)
                    {
                        searchGrid.rwLock.ExitReadLock();
                    }
                }

                return true;
            }

            public void Reset()
            {
                UniqueLines.Clear();
                iX = start.iX;
                iY = start.iY;
                iGridIndex = -1; //-1 because MoveNext is called before the first value is read
                currentCell = searchGrid._LineGrid[iX, iY];
            }

            public void Dispose()
            {
                return;
            }

            public IEnumerator<LineSegment> GetEnumerator()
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

        public void Clear()
        {
            try
            {
                rwLock.EnterWriteLock();

                tableLineToValue.Clear();
                tableValueToLine.Clear();

                for (int iX = 0; iX < NumGridsX + 1; iX++)
                {
                    for (int iY = 0; iY < NumGridsY + 1; iY++)
                    {
                        _LineGrid[iX, iY].Clear();
                    }
                }
            }
            finally
            {
                rwLock.ExitWriteLock();
            }
        }

        public bool Contains(LineSegment line)
        {
            try
            {
                rwLock.EnterReadLock();
                return tableLineToValue.ContainsKey(line);
            }
            finally
            {
                rwLock.ExitReadLock();
            }
        }

        public bool Contains(T key)
        {
            try
            {
                rwLock.EnterReadLock();
                return tableValueToLine.ContainsKey(key);
            }
            finally
            {
                rwLock.ExitReadLock();
            }
        }

        public LineSegment[] Lines => [.. tableLineToValue.Keys];

        public T[] Values => [.. tableValueToLine.Keys];


        /// <summary>
        /// Files <paramref name="line"/> under <paramref name="value"/>. The unchecked add: the caller guarantees that
        /// neither is in the grid yet. A Debug build asserts that. A Release build does not search the cells, so a
        /// repeat is caught only by the lookup tables (<see cref="ArgumentException"/>), after the line has been filed
        /// in its cells a second time. Use <see cref="TryAdd"/> when a line or value may repeat.
        /// </summary>
        public void Add(LineSegment line, T value)
        {
            try
            {
                rwLock.EnterWriteLock();

                Debug.Assert(tableLineToValue.ContainsKey(line) == false);
                /*
                
                if (tableLineToValue.ContainsKey(line))
                {
                    tableLineToValue[line] = value;
                    return;
                }*/

                //Not shared with TryAdd's loop on purpose. TryAdd searches each cell for the line before filing it;
                //here the search is only a Debug.Assert, so a Release build does not scan every cell the line crosses.
                IEnumerable<Coord> coords = GetCoordsForLine(in line);
                foreach (Coord coord in coords)
                {
                    List<LineSegment> lines = _LineGrid[coord.iX, coord.iY];
                    Debug.Assert(lines.Contains(line) == false);
                    lines.Add(line);
                }

                tableLineToValue.Add(line, value);
                tableValueToLine.Add(value, line);
            }
            finally
            {
                rwLock.ExitWriteLock();
            }
        }



        /// <summary>
        /// Files <paramref name="line"/> under <paramref name="value"/> unless either is already in the grid. The
        /// checked add, for data that may repeat (duplicated structure links or location links).
        /// </summary>
        /// <returns>False, with the grid unchanged, when the line or the value is already present.</returns>
        public bool TryAdd(LineSegment line, T value)
        {
            try
            {
                rwLock.EnterUpgradeableReadLock();

                if (tableValueToLine.ContainsKey(value))
                    return false;

                try
                {
                    rwLock.EnterWriteLock();

                    if (tableValueToLine.ContainsKey(value))
                        return false;

                    //This happens when structurelinks or location links are duplicated in the database.f
                    if (tableLineToValue.ContainsKey(line))
                        return false;

                    //Add the line to all cells it belongs in 
                    IEnumerable<Coord> coords = GetCoordsForLine(in line);
                    foreach (Coord coord in coords)
                    {
                        List<LineSegment> lines = _LineGrid[coord.iX, coord.iY];

                        //This happens when structurelinks or location links are duplicated in the database.f
                        bool ContainsLine = lines.Contains(line);
                        Debug.Assert(ContainsLine == false);
                        if (!ContainsLine)
                            lines.Add(line);
                    }

                    Debug.Assert(tableLineToValue.ContainsKey(line) == false);
                    if (!tableLineToValue.ContainsKey(line))
                        tableLineToValue.Add(line, value);

                    tableValueToLine.Add(value, line);
                }
                catch (ArgumentException e)
                {
                    System.Diagnostics.Trace.WriteLine("Exception in LineSearchGrid.TryAdd", e.ToString());
                    return false;
                }
                finally
                {
                    rwLock.ExitWriteLock();
                }
            }
            finally
            {
                rwLock.ExitUpgradeableReadLock();
            }

            return true;

        }

        /// <summary>
        /// Removes <paramref name="line"/> and its value. Use <see cref="TryRemove(LineSegment, out T)"/> when the
        /// line may be absent.
        /// </summary>
        /// <exception cref="KeyNotFoundException">The line is not in the grid. Nothing has been changed.</exception>
        public void Remove(LineSegment line)
        {
            try
            {
                rwLock.EnterWriteLock();

                RemoveLine(in line, tableLineToValue[line]);
            }
            finally
            {
                rwLock.ExitWriteLock();
            }
        }

        public bool TryRemove(LineSegment line, out T value)
        {
            value = default;
            try
            {
                rwLock.EnterUpgradeableReadLock();
                if (!tableLineToValue.ContainsKey(line))
                    return false;

                try
                {
                    rwLock.EnterWriteLock();

                    value = tableLineToValue[line];
                    RemoveLine(in line, value);
                    return true;
                }
                finally
                {
                    rwLock.ExitWriteLock();
                }
            }
            finally
            {
                rwLock.ExitUpgradeableReadLock();
            }
        }

        public bool TryRemove(T value, out LineSegment OldLine)
        {
            try
            {

                rwLock.EnterUpgradeableReadLock();

                bool TableHasValue = tableValueToLine.TryGetValue(value, out OldLine);
                if (!TableHasValue)
                {
                    OldLine = new LineSegment();
                    return false;
                }

                try
                {
                    rwLock.EnterWriteLock();

                    RemoveLine(in OldLine, value);
                    return true;
                }
                finally
                {
                    rwLock.ExitWriteLock();
                }
            }
            finally
            {
                rwLock.ExitUpgradeableReadLock();
            }
        }

        /// <summary>
        /// Removes <paramref name="line"/> from every cell it was filed in and drops its pairing with
        /// <paramref name="value"/> from both lookup tables. Called by <see cref="Remove"/> and both
        /// <c>TryRemove</c> overloads while they hold the write lock. The pair must be present: <see cref="Remove"/>
        /// looks the value up before calling, so a missing line throws before any cell changes.
        /// </summary>
        private void RemoveLine(in LineSegment line, T value)
        {
            foreach (Coord coord in GetCoordsForLine(in line))
            {
                List<LineSegment> lines = _LineGrid[coord.iX, coord.iY];
                Debug.Assert(lines.Contains(line));
                lines.Remove(line);
            }

            bool LineRemove = tableLineToValue.Remove(line);
            bool ValueRemove = tableValueToLine.Remove(value);
            Debug.Assert(LineRemove == ValueRemove);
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

                    if (x < line.A.X || x > line.B.X)
                        continue;

                    double y = m * x + b;

                    if (y < minY || y > maxY)
                        continue;

                    Coord intersect = GetCoord(x, y);

                    if (intersect.iX - 1 >= 0)
                        listCoords.Add(new Coord(intersect.iX - 1, intersect.iY));

                    listCoords.Add(new Coord(intersect.iX, intersect.iY));
                }

                m = line.YSlope;
                b = line.YIntercept;



                for (int iY = iStartY; iY <= iEndY; iY++)
                {
                    double y = (iY * this.GridHeight) + Bounds.Bottom;
                    if (y < minY || y > maxY)
                        continue;

                    double x = m * y + b;

                    if (x < line.A.X || x > line.B.X)
                        continue;

                    Coord intersect = GetCoord(x, y);

                    if (intersect.iY - 1 >= 0)
                        listCoords.Add(new Coord(intersect.iX, intersect.iY - 1));

                    listCoords.Add(new Coord(intersect.iX, intersect.iY));
                }

                listCoords.Add(end);

                return UniqueItems<Coord>(listCoords);
                /*
                listCoords.Sort(); 
    
                
                List<Coord> uniqueCoords = new List<Coord>(listCoords.Count);
                
                //Remove duplicates
                foreach(Coord coord in listCoords)
                {
                    int numUnique = uniqueCoords.Count;
                    if(numUnique == 0)
                        uniqueCoords.Add(coord);
                    else
                    {
                        if(uniqueCoords[numUnique-1] != coord)
                        {
                            uniqueCoords.Add(coord);
                        }
                    }   
                }

                listCoords = uniqueCoords; 
                */
            }

#if DEBUG
            //          listCoords.Sort(); 
#endif

            return listCoords;
        }




        /// <summary>
        /// Returns a list of GridLineSegments that could possible intersect the passed line
        /// Search size, number of cells to search
        /// Border Only, only search cells around the edge
        /// </summary>
        /// <param name="position">Center of the cells to search</param>
        /// <param name="SearchSize">Number of cells to search</param>
        /// <param name="BorderOnly">Only search cells around the edge</param>
        /// <returns></returns>
        private List<LineSegment> GetPotentialIntersections(Vector2 position, int SearchSize, bool BorderOnly)
        {
            Coord coord = GetCoord(position);


            int start_iX = coord.iX - SearchSize;
            int start_iY = coord.iY - SearchSize;
            int end_iX = coord.iX + SearchSize;
            int end_iY = coord.iY + SearchSize;


            if (start_iX < 0)
                start_iX = 0;
            if (start_iY < 0)
                start_iY = 0;
            if (end_iX > NumGridsX)
                end_iX = NumGridsX;
            if (end_iY > NumGridsY)
                end_iY = NumGridsY;

            //            int numCells = (end_iX - start_iX) * (end_iY - start_iY);
            //TODO
            //SortedSet<LineSegment> 
            List<LineSegment> LineList = new(_LastIntersectingLineCount);

            Coord start = new(start_iX, start_iY);
            Coord end = new(end_iX, end_iY);

            if (BorderOnly)
            {
                for (int iX = start.iX; iX <= end.iX; iX++)
                {
                    if (coord.iY - SearchSize >= 0)
                        LineList.AddRange(_LineGrid[iX, start.iY]);

                    if (coord.iY + SearchSize < NumGridsY)
                        LineList.AddRange(_LineGrid[iX, end.iY]);
                }

                for (int iY = start.iY + 1; iY <= end.iY - 1; iY++)
                {
                    if (coord.iX - SearchSize >= 0)
                        LineList.AddRange(_LineGrid[start.iX, iY]);


                    if (coord.iX + SearchSize < NumGridsX)
                        LineList.AddRange(_LineGrid[end.iX, iY]);
                }
            }
            else
            {
                //Add the line to all cells it belongs in 
                for (int iX = start.iX; iX <= end.iX; iX++)
                {
                    for (int iY = start.iY; iY <= end.iY; iY++)
                    {
                        LineList.AddRange(_LineGrid[iX, iY]);
                    }
                }
            }

            _LastIntersectingLineCount = LineList.Count;

            return UniqueItems<LineSegment>(LineList);
        }

        protected List<U> UniqueItems<U>(List<U> LineList)
        {
            //Only return unique values
            List<U> unique_list = new(LineList.Count);
            LineList.Sort();
            U? lastItem = default;
            foreach (U item in LineList)
            {
                if (item.Equals(lastItem))
                    continue;
                else
                {
                    unique_list.Add(item);
                    lastItem = item;
                }
            }

            return unique_list;
        }

        /// <summary>
        /// Returns a list of GridLineSegments that could possible intersect the passed line
        /// </summary>
        /// <param name="line">Line to test for potential intersections</param>
        /// <returns></returns>
        public IEnumerable<LineSegment> GetPotentialIntersections(in LineSegment line) => GetPotentialIntersections(in line, true);

        /// <summary>
        /// Returns a list of GridLineSegments that could possible intersect the passed line
        /// Called internally.  When the spinlock is held set TakeSpinLock to false
        /// </summary>
        /// <param name="line">Line to test for potential intersections</param>
        /// <param name="TakeSpinLock">False when the caller already holds the spinlock</param>
        /// <returns></returns>
        private IEnumerable<LineSegment> GetPotentialIntersections(in LineSegment line, bool TakeSpinLock)
        {
            //If the line doesn't intersect our bounding box then skip the search
            if (!Bounds.Intersects(line.BoundingBox))
                return Array.Empty<LineSegment>();

            try
            {
                if (TakeSpinLock)
                    rwLock.EnterReadLock();

                //                List<LineSegment> LineList = new List<LineSegment>();
                //                Coord start = GetCoord(new Vector2(line.MinX, line.MinY));
                //                Coord end = GetCoord(new Vector2(line.MaxX, line.MaxY));

                IEnumerable<Coord> coords = GetCoordsForLine(in line);
                return new LineSearchGridCoordListEnumerator(this, coords, TakeSpinLock);
            }
            finally
            {
                if (TakeSpinLock)
                    rwLock.ExitReadLock();
            }
        }

        public T this[LineSegment key] => tableLineToValue[key];

        public LineSegment this[T key] => tableValueToLine[key];

        /// <summary>
        /// Returns a list of GridLineSegments that could possible intersect the passed line
        /// </summary>
        /// <param name="line">Line to test for potential intersections</param>
        /// <returns></returns>
        public T[] GetValues(LineSegment line)
        {
            try
            {
                rwLock.EnterReadLock();

                IEnumerable<LineSegment> LineList = GetPotentialIntersections(in line, false);
                List<T> values = [];
                foreach (LineSegment gridLine in LineList)
                {
                    values.Add(tableLineToValue[gridLine]);
                }

                if (LineList is IDisposable ListDispose)
                    ListDispose.Dispose();

                // Trace.WriteLine("Enumerator: " + values.Count.ToString()); 
                return [.. values];
            }
            finally
            {
                rwLock.ExitReadLock();
            }
        }

        /// <summary>
        /// Returns a list of GridLineSegments that could possible intersect the passed line
        /// </summary>
        /// <param name="rect">Rectangle to search</param>
        /// <returns></returns>
        public T[] GetValues(in Rectangle rect)
        {
            try
            {
                Coord start = GetCoord(new Vector2(rect.Left, rect.Bottom));
                Coord end = GetCoord(new Vector2(rect.Right, rect.Top));

                rwLock.EnterReadLock();

                List<T> values = [];
                using (LineSearchGridRectangleEnumerator LineList = new(this, start, end, false))
                {
                    foreach (LineSegment gridLine in LineList)
                    {
                        values.Add(tableLineToValue[gridLine]);
                    }
                }

                // Trace.WriteLine("Enumerator: " + values.Count.ToString()); 
                return [.. values];
            }
            finally
            {
                rwLock.ExitReadLock();
            }
        }

        /// <summary>
        /// Return the object nearest to the passed line
        /// </summary>
        /// <param name="TestLine"></param>
        /// <param name="intersection"></param>
        /// <param name="nearestIntersect"></param>
        /// <returns></returns>
        public T FindNearest(in LineSegment TestLine, out Vector2 intersection, out double nearestIntersect)
        {
            bool LockTaken = false;
            try
            {
                rwLock.EnterReadLock();
                LockTaken = true;

                intersection = default;
                nearestIntersect = double.MaxValue;
                IEnumerable<LineSegment> potentialIntersections = GetPotentialIntersections(in TestLine, false);
                LineSegment BestLine = default;
                foreach (LineSegment l in potentialIntersections)
                {
                    //Build the edge and find out if it intersects
                    if (l.MinX > TestLine.MaxX)
                        continue;
                    if (l.MaxX < TestLine.MinX)
                        continue;
                    if (l.MinY > TestLine.MaxY)
                        continue;
                    if (l.MaxY < TestLine.MinY)
                        continue;

                    bool bIntersected = l.Intersects(in TestLine, out Vector2 intersect_result);
                    double distance = Vector2.Distance(in TestLine.A, in intersect_result);
                    if (distance < nearestIntersect && bIntersected)
                    {
                        nearestIntersect = distance;
                        intersection = intersect_result;
                        BestLine = l;
                    }
                }

                if (potentialIntersections is IDisposable ListDispose)
                    ListDispose.Dispose();

                potentialIntersections = null;

                if (tableLineToValue.TryGetValue(BestLine, out var result))
                    return result;

                return default;
            }
            finally
            {
                if (LockTaken)
                    rwLock.ExitReadLock();
            }
        }


        /// <summary>
        /// Return the object nearest to the passed line
        /// </summary>
        /// <param name="Position">Point to find the nearest object to</param>
        /// <param name="BestIntersection">Point on the nearest object closest to Position</param>
        /// <param name="ClosestDistance">Distance from Position to BestIntersection</param>
        /// <returns></returns>
        public T GetNearest(Vector2 Position, out Vector2 BestIntersection, out double ClosestDistance)
        {
            try
            {
                rwLock.EnterReadLock();

                BestIntersection = default;
                ClosestDistance = double.MaxValue;
                int SearchSize = 1;
                List<LineSegment> potentialIntersections = GetPotentialIntersections(Position, SearchSize, false);

                //Expand search until we've found a line to test
                while (potentialIntersections.Count == 0 &&
                    SearchSize < (GridWidth / 2) &&
                    SearchSize < (GridHeight / 2))
                {
                    SearchSize++;
                    potentialIntersections = GetPotentialIntersections(Position, SearchSize, true);
                }

                LineSegment BestLine = default;
                foreach (LineSegment l in potentialIntersections)
                {
                    double distance = l.DistanceToPoint(in Position, out Vector2 thisIntersection);
                    if (distance < ClosestDistance)
                    {
                        ClosestDistance = distance;
                        BestIntersection = thisIntersection;
                        BestLine = l;
                    }
                }

                if (tableLineToValue.TryGetValue(BestLine, out var result))
                    return result;

                return default;
            }
            finally
            {
                rwLock.ExitReadLock();
            }
        }

        protected virtual void Dispose(bool freeManagedObjectsAlso)
        {
            if (freeManagedObjectsAlso)
            {
                rwLock?.Dispose();
                rwLock = null;
            }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }
    }
}
