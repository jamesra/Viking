using Geometry;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Windows.Forms;
using VikingXNAGraphics;
using VikingXNAWinForms;

namespace Viking.UI
{
    /// <summary>
    /// The edit <see cref="PenInputHelper.ApplyVertexAction"/> applies to the path being drawn.
    /// <see cref="PenInputHelper.GetActionForFullResolutionPath"/> chooses ADD, REPLACE or NONE for a pen move.
    /// </summary>
    public enum PathVertexAction
    {
        REMOVE, //Remove the newest vertex
        REPLACE, //Replace the newest vertex
        NONE,
        ADD, //Append a new vertex
        CUT_ERASE //Remove the vertex nearest the input and every vertex placed after it
    };


    /// <summary>
    /// Collection-changed arguments for a pen path edit that also carry the pen state at the time of the change.
    /// Mirrors every <see cref="NotifyCollectionChangedEventArgs"/> constructor with a leading <c>penState</c>.
    /// </summary>
    public class PenPathChangedEventArgs : NotifyCollectionChangedEventArgs
    {
        readonly PenEventArgs PenState;

        public PenPathChangedEventArgs(PenEventArgs penState, NotifyCollectionChangedAction action) : base(action)
        {
            PenState = penState;
        }

        public PenPathChangedEventArgs(PenEventArgs penState, NotifyCollectionChangedAction action, object changedItem) : base(action, changedItem)
        {
            PenState = penState;
        }

        public PenPathChangedEventArgs(PenEventArgs penState, NotifyCollectionChangedAction action, IList changedItems) : base(action, changedItems)
        {
            PenState = penState;
        }

        public PenPathChangedEventArgs(PenEventArgs penState, NotifyCollectionChangedAction action, object changedItem, int index) : base(action, changedItem, index)
        {
            PenState = penState;
        }

        public PenPathChangedEventArgs(PenEventArgs penState, NotifyCollectionChangedAction action, IList changedItems, int startingIndex) : base(action, changedItems, startingIndex)
        {
            PenState = penState;
        }

        public PenPathChangedEventArgs(PenEventArgs penState, NotifyCollectionChangedAction action, object newItem, object oldItem) : base(action, newItem, oldItem)
        {
            PenState = penState;
        }

        public PenPathChangedEventArgs(PenEventArgs penState, NotifyCollectionChangedAction action, IList newItems, IList oldItems) : base(action, newItems, oldItems)
        {
            PenState = penState;
        }

        public PenPathChangedEventArgs(PenEventArgs penState, NotifyCollectionChangedAction action, object newItem, object oldItem, int index) : base(action, newItem, oldItem, index)
        {
            PenState = penState;
        }

        public PenPathChangedEventArgs(PenEventArgs penState, NotifyCollectionChangedAction action, IList newItems, IList oldItems, int startingIndex) : base(action, newItems, oldItems, startingIndex)
        {
            PenState = penState;
        }

        public PenPathChangedEventArgs(PenEventArgs penState, NotifyCollectionChangedAction action, object changedItem, int index, int oldIndex) : base(action, changedItem, index, oldIndex)
        {
            PenState = penState;
        }

        public PenPathChangedEventArgs(PenEventArgs penState, NotifyCollectionChangedAction action, IList changedItems, int index, int oldIndex) : base(action, changedItems, index, oldIndex)
        {
            PenState = penState;
        }
    }

    public delegate void PenPathChangedEventHandler(object sender, PenPathChangedEventArgs e);


    /// <summary>
    /// Builds a freehand path in world coordinates from mouse and pen events on a <see cref="Viking.UI.Controls.SectionViewerControl"/>.
    /// Raises collection-changed, loop and completion events as the path grows, is erased, or is finished.
    /// </summary>
    /// <remarks>
    /// Not thread safe: all members must be used on the UI thread that raises the viewer's input events.
    /// The live constructor subscribes to the viewer's events; the owner must call <see cref="UnsubscribeEvents"/>
    /// when done or the viewer keeps this helper alive.
    /// </remarks>
    public class PenInputHelper : System.Collections.Specialized.INotifyCollectionChanged
    {
        /// <summary>
        /// When the user attempts to place the pen cursor on the shape they have drawn to complete it, how many screen pixels the have to be within to succeed
        /// </summary>
        public static double completionDistance = 50;

        /// <summary>
        /// When the pen loses contact with the surface, the maximum distance the user can resume appending from the end of the path when the 
        /// pen contacts the surface again.  Prevents the user from accidentally attempting to click something and drawing a crazy shape.
        /// 
        /// If set to NULL positive infinity is used so any touch resumes the drawing.
        /// </summary>
        public static double? resumeDistance = 50;

        /// <summary>
        /// When the pen regains contact with the surface, the distance beyond which input can be safely assumed to not relate to the path being drawn.  This allows the user of the PenInputHelper to perform other tasks
        /// with that input without conflicting with the pen input helper.
        /// </summary>
        public static double interactDistance = 50;

        /// <summary>
        /// When set to true this property informs callers that the PenInputHelper will all ignore pen input until the pen is removed from the surface and touches within the interact distance.  
        /// 
        /// This allows other UI interactions to occur without affecting our path.
        /// </summary>
        public bool IgnoringThisPenContact { get; private set; }

        /// <summary>
        /// Optional test of a screen point (viewer pixels). Input on a point it blocks is not part of the stroke, so
        /// on-screen buttons over the viewer can be pressed without extending the path. A helper built on a viewer starts
        /// with the viewer's <see cref="CanvasButtonLayer.IsScreenPointBlocked"/>, so every canvas button blocks it.
        /// </summary>
        public Func<int, int, bool> IsScreenPointBlocked { get; set; }

        public Path path = new();

        private double PointIntervalOnDrag => Parent.Downsample * 4.0;

        public bool PenIsComplete;

        readonly Viking.UI.Controls.SectionViewerControl Parent;
        // Vector2[] Verticies;

        public bool CanPathSelfIntersect = false;


        /// <summary>
        /// Set to true if the pen leaves contact with the surface.  If true, the next pen move action in contact with the surface must ensure the pen is in range before continuing the path
        /// </summary>
        private bool MustCheckResumeDistance = false;


        /// <summary>
        /// Largest distance, in volume pixels, the simplified path may drift from the stroke, whatever the zoom. A cell
        /// membrane is only a few volume pixels thick, so a tolerance that grew with the downsample let a stroke drawn zoomed
        /// out bulge off the membrane by more than its width.
        /// </summary>
        public const double MaxSimplifiedPathToleranceInVolumePixels = 2.0;

        private double _SimplifiedPathToleranceInPixels = 1.0;
        /// <summary>
        /// How far the simplified path may drift from the stroke, in volume pixels, before the
        /// <see cref="MaxSimplifiedPathToleranceInVolumePixels"/> cap (see <see cref="SimplifiedPathTolerance"/>).
        /// </summary>
        public double SimplifiedPathToleranceInPixels
        {
            get => _SimplifiedPathToleranceInPixels;
            set
            {
                if (value != _SimplifiedPathToleranceInPixels)
                {
                    _SimplifiedPathToleranceInPixels = value;
                    UpdatePathTolerance();
                }
            }
        }

        /// <summary>The tolerance the path is simplified with, in volume pixels.</summary>
        public double SimplifiedPathTolerance => path.SimplifiedPathTolerance;

        private void UpdatePathTolerance() => path.SimplifiedPathTolerance = Math.Min(_SimplifiedPathToleranceInPixels, MaxSimplifiedPathToleranceInVolumePixels);

        /// <summary>
        /// The user has stopped drawing
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="Path"></param>
        public delegate void OnPathCompleteEventHandler(object sender, Vector2[] Path);
        public event OnPathCompleteEventHandler OnPathCompleted;

        /// <summary>
        /// Raised when the left button is released with fewer than two points in the path, so the stroke can never
        /// complete. Without it the owning command stays current with nothing to finish it. The owner should end
        /// the command. Raised on the UI thread from the viewer's MouseUp.
        /// </summary>
        public event EventHandler OnPathAbandoned;

        public event System.Collections.Specialized.NotifyCollectionChangedEventHandler OnPathChanged
        {
            add => path.OnPathChanged += value;
            remove => path.OnPathChanged -= value;
        }

        event NotifyCollectionChangedEventHandler System.Collections.Specialized.INotifyCollectionChanged.CollectionChanged
        {
            add => path.OnPathChanged += value;
            remove => path.OnPathChanged -= value;
        }

        public event Path.LoopChangedEventHandler OnPathLoop
        {
            add => path.OnLoopChanged += value;
            remove => path.OnLoopChanged -= value;
        }

        /// <summary>
        /// The path has been extended
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="segment"></param>
        public delegate void OnProposedNextSegmentChangedHandler(object sender, LineSegment? segment);
        public event OnProposedNextSegmentChangedHandler OnProposedNextSegmentChanged;

        public delegate bool CanControlPointBePlacedDelegate(Vector2 position);

        /// <summary>
        /// Users of PenInputHelper can override this function to control which points can be added to the path.
        /// Returning false prevents the point from being added
        /// </summary>
        public CanControlPointBePlacedDelegate CanControlPointBePlaced = ControlPointCanAlwaysBePlaced;

        /// <summary>
        /// Default implementation for CanControlPointBePlaced delegate that always allows placing control points
        /// </summary>
        /// <param name="p"></param>
        /// <returns></returns>
        private static bool ControlPointCanAlwaysBePlaced(Vector2 p) => true;


        /// <summary>
        /// The path has self-intersected itself
        /// </summary>
        //public delegate void OnPathClosedHandler(object sender, LineSegment? segment);
        //public event OnPathClosedHandler OnPathClosed;
        public List<Vector2> Points => path.Points;

        public Vector2[] SimplifiedPath => path.SimplifiedPath;

        public Vector2? LastPenPosition;

        public uint NumCurveInterpolations
        {
            get;
        }

        public LineSegment NewestSegent
        {
            get
            {
                int count = Points.Count;
                return new LineSegment(Points[Points.Count - 1], Points[Points.Count - 2]);
            }
        }

        public LineSegment? ProposedNextSegment
        {
            get
            {
                if (Points.Count == 0)
                    return new LineSegment?();

                if (LastPenPosition.HasValue && LastPenPosition.Value != Points.Last())
                {
                    return new LineSegment(Points.Last(), LastPenPosition.Value);
                }

                return new LineSegment?();
            }
        }

        /// <summary>
        /// Segments are ordered so that A is the newer control point and B is the older control point in the path
        /// </summary>
        public IReadOnlyList<LineSegment> Segments => path.Segments;


        /// <summary>
        /// Returns the line segments composing the first loop described by the path, or null if no self-intersection exists
        /// </summary>
        public Vector2[] Loop => path.Loop;


        /// <summary>
        /// Returns the line segments composing the first loop described by the path, or null if no self-intersection exists
        /// </summary>
        public LineSegment[] LoopSegments => path.LoopSegments;


        /// <summary>
        /// Returns the line segments composing the first loop described by the path, or null if no self-intersection exists
        /// </summary>
        public Vector2[] SimplifiedFirstLoop => path.SimplifiedFirstLoop;


        /// <summary>
        /// Returns the line segments composing the first loop described by the path, or null if no self-intersection exists
        /// </summary>
        public LineSegment[] SimplifiedLoopSegments => path.SimplifiedLoopSegments;

        public static int _NextID = 0;
        public int ID;

        private void AssignID()
        {
            this.ID = _NextID;
            _NextID++;
        }

        /// <summary>
        /// This constructor is used for test cases. Default tolerance matches the
        /// WebAnnotation Pen Simplify Threshold preference default (4 screen pixels).
        /// </summary>
        /// <param name="simplifiedPathToleranceInPixels">Max screen-pixel drift from the stroke.</param>
        internal PenInputHelper(double simplifiedPathToleranceInPixels = 4.0)
        {
            AssignID();
            PenIsComplete = false;
            NumCurveInterpolations = Geometry.Global.NumCurveInterpolationPoints(false);
        }

        /// <summary>
        /// Live pen input. Pass the annotation Pen Simplify Threshold so stroke simplify
        /// matches context-menu Simplify Shape and saved mask contours.
        /// </summary>
        /// <param name="Parent">Viewer that owns mouse/pen events and camera scale.</param>
        /// <param name="simplifiedPathToleranceInPixels">Max screen-pixel drift from the stroke.</param>
        public PenInputHelper(Viking.UI.Controls.SectionViewerControl Parent, double simplifiedPathToleranceInPixels = 4.0) : this()
        {
            this.Parent = Parent;
            IsScreenPointBlocked = Parent.ButtonLayer.IsScreenPointBlocked;

            Parent.MouseMove += this.OnMouseMove;
            Parent.MouseUp += this.OnMouseUp;
            Parent.Camera.PropertyChanged += this.OnCameraPropertyChanged;

            Parent.OnPenEnterRange += OnPenEnterRange;
            Parent.OnPenLeaveRange += OnPenLeaveRange;
            Parent.OnPenContact += OnPenContact;
            Parent.OnPenLeaveContact += OnPenLeaveContact;
            Parent.OnPenMove += OnPenMove;

            this.SimplifiedPathToleranceInPixels = simplifiedPathToleranceInPixels;
            if (Global.TracePenEvents)
                System.Diagnostics.Trace.WriteLine(string.Format("PenInputHelper {0} Subscribed to events", this.ID));
        }

        /// <summary>
        /// Detaches this helper from the viewer's mouse, camera and pen events. Call when the owning command ends.
        /// </summary>
        public void UnsubscribeEvents()
        {
            Parent.MouseMove -= this.OnMouseMove;
            Parent.MouseUp -= this.OnMouseUp;
            Parent.Camera.PropertyChanged -= this.OnCameraPropertyChanged;

            Parent.OnPenEnterRange -= OnPenEnterRange;
            Parent.OnPenLeaveRange -= OnPenLeaveRange;
            Parent.OnPenContact -= OnPenContact;
            Parent.OnPenLeaveContact -= OnPenLeaveContact;
            Parent.OnPenMove -= OnPenMove;

            if (Global.TracePenEvents)
                System.Diagnostics.Trace.WriteLine(string.Format("PenInputHelper {0} Unsubscribed from events", this.ID));
        }

        public void Push(Vector2 p)
        {
            path.Push(p);

            //Make sure we have the right number of segments for points in the path
            System.Diagnostics.Debug.Assert(Segments.Count == this.Points.Count - 1);
        }

        public Vector2 Pop()
        {
            Vector2 p = path.Pop();

            //Make sure we have the right number of segments for points in the path; popping the last point leaves none of either
            System.Diagnostics.Debug.Assert(Segments.Count == Math.Max(0, this.Points.Count - 1));
            return p;
        }

        public Vector2 Peek() => this.path.Peek();

        public bool HasSelfIntersection => path.HasSelfIntersection;

        private void FireOnProposedNextSegmentChanged(LineSegment? line) => this.OnProposedNextSegmentChanged?.Invoke(this, line);

        private void OnCameraPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(Parent.Camera.Downsample))
            {
                UpdatePathTolerance();
                //this.path.SimplifiedPathTolerance = (Parent.Camera.Downsample < 1 ? 1 : Parent.Camera.Downsample) * SimplifiedPathToleranceInPixels; //Adjust our tolerance to match the camera's downsample level times a multiplier that lets simplified path drift by almost imperceptable amounts
            }
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (IsScreenPointBlocked?.Invoke(e.X, e.Y) == true)
                return;

            Vector2 cursor_position = Parent.ScreenToWorld(e.X, e.Y);

            bool EraseButtonDown = e.Button.Middle(); ;

            //Don't report miniscule changes in distance
            if (LastPenPosition.HasValue && Vector2.DistanceSquared(cursor_position, LastPenPosition) < Geometry.Global.EpsilonSquared)
            {
                return;
            }

            if (EraseButtonDown && Points.Count > 1)
            {
                LineSegment testLine = new(this.LastPenPosition, cursor_position);
                EraseAlongLine(testLine);
                /*
                double delete_distance = Parent.Scene.Camera.Downsample * 20.0;
                
                int iDeletePoint = Points.FindIndex(v => Vector2.Distance(v, cursor_position) < delete_distance);

                if (iDeletePoint >= 0)
                {
                    double distance = Vector2.Distance(Points[iDeletePoint], cursor_position);
                    ApplyVertexAction(VERTEXACTION.CUT_ERASE, cursor_position);
                    if (distance > 0)
                    {
                        ApplyVertexAction(VERTEXACTION.ADD, cursor_position);
                    }
                }                 
                */
            }
            else if (e.Button.LeftOnly())
            {
                PathVertexAction vertex_action = GetActionForFullResolutionPath(cursor_position);
                ApplyVertexAction(vertex_action, cursor_position);
            }

            LastPenPosition = cursor_position;
        }

        /// <summary>
        /// Add, Remove, or Replace the current path
        /// </summary>
        /// <param name="action">ADD: Adds the input to the currrent path
        ///                      REPLACE: Replaces the newest vertex in the path with the input
        ///                      REMOVE: Removes the most recently placed vertex; input is ignored
        ///                      CUT_ERASE: Removes the path vertex nearest the input and every vertex placed after it
        ///                      (<see cref="Geometry.Path.Erase(Vector2)"/> erases from that vertex through the newest)
        ///                      NONE: Does nothing</param>
        /// <param name="input">World position for ADD, REPLACE and CUT_ERASE; required (null throws) for those actions.</param>
        /// <exception cref="ArgumentException">The action is not a defined <see cref="PathVertexAction"/>.</exception>
        public void ApplyVertexAction(PathVertexAction action, Vector2? input)
        {
            switch (action)
            {
                case PathVertexAction.NONE:
                    break;
                case PathVertexAction.ADD:
                    if (this.CanControlPointBePlaced(input.Value))
                    {
                        this.Push(input.Value);
                        this.FireOnProposedNextSegmentChanged(this.ProposedNextSegment);
                    }
                    break;
                case PathVertexAction.REPLACE:
                    path.Replace(input.Value);
                    this.FireOnProposedNextSegmentChanged(this.ProposedNextSegment);
                    break;
                case PathVertexAction.REMOVE:
                    Vector2 removed = this.Pop();
                    this.FireOnProposedNextSegmentChanged(this.ProposedNextSegment);
                    break;
                case PathVertexAction.CUT_ERASE:
                    bool Erased = path.Erase(input.Value);
                    if (Erased)
                    {
                        this.FireOnProposedNextSegmentChanged(this.ProposedNextSegment);
                    }
                    break;
                default:
                    throw new ArgumentException("Unexpected path action");
            }

            return;
        }

        private void OnMouseUp(object sender, MouseEventArgs e)
        {
            System.Diagnostics.Trace.WriteLine($"PenInput: mouse up button={e.Button} points={Points.Count}");
            if (e.Button.LeftOnly())
            {
                if (Points.Count <= 1)
                {
                    OnPathAbandoned?.Invoke(this, EventArgs.Empty);
                    return;
                }

                OnPathCompleted?.Invoke(this, [.. this.Points]);
            }
        }

        protected virtual void OnPenEnterRange(object sender, PenEventArgs e)
        {
        }

        /// <summary>
        /// The pen left hover range of the tablet, which is the pen's "finished drawing" signal: lifting from the
        /// surface alone only pauses the stroke (see <see cref="OnPenLeaveContact"/>). Completes the path unless the
        /// last touch was unrelated to it.
        /// </summary>
        protected virtual void OnPenLeaveRange(object sender, PenEventArgs e)
        {
            System.Diagnostics.Trace.WriteLine($"PenInput: leave range points={Points.Count} ignoringContact={IgnoringThisPenContact}");
            if (IgnoringThisPenContact)
                return;

            OnPathCompleted?.Invoke(this, [.. this.Points]);
        }

        /// <summary>
        /// When the user is drawing an open curve, allow the user to click the path they have drawn to finalize it.
        /// Taps closer than the resume distance are ignored
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        protected virtual void OnPenContact(object sender, PenEventArgs e)
        {
            if (IsScreenPointBlocked?.Invoke(e.X, e.Y) == true)
            {
                IgnoringThisPenContact = true;
                return;
            }

            if (Points.Count == 0)
            {
                IgnoringThisPenContact = false;
                return;
            }

            Vector2 cursor_position = Parent.ScreenToWorld(e.X, e.Y);
            IgnoringThisPenContact = this.path.Distance(cursor_position) > MaxInteractDistanceInPixels(Parent.Camera.Downsample);
            System.Diagnostics.Trace.WriteLine($"PenInput: contact points={Points.Count} ignoringContact={IgnoringThisPenContact}");

            if (IgnoringThisPenContact)
                return;

            //Now check whether the user clicked on an already drawn shape to cancel the command
            if (Points.Count <= 1)
            {
                //Do not complete a path without any segments
                return;
            }

            //Do not complete the path on an erase contact
            if (e.Erase)
                return;

            double distanceToEnd = Vector2.Distance(Points.Last(), cursor_position);
            double distanceToStart = Vector2.Distance(Points.First(), cursor_position);

            //Check that we are outside the resume distance, if not, check that we are closer to the start of the path than the end (For short path case)
            double resume_distance = ResumeDistanceInPixels(Parent.Camera.Downsample);

            if (distanceToEnd < resume_distance && distanceToStart > distanceToEnd)
                return;

            double complete_distance = CompletionDistanceInPixels(Parent.Camera.Downsample);

            bool pen_contacted_path = path.Segments.Any(seg => seg.DistanceToPoint(cursor_position) <= complete_distance && seg.IsNearestPointWithinLineSegment(cursor_position));
            if (pen_contacted_path)
            {
                OnPathCompleted(this, [.. this.Points]);
            }
        }

        /// <summary>
        /// The pen lifted from the surface. The stroke is paused, not finished: the next touch resumes it if it lands
        /// within the resume distance of the last point. A touch that was ignored as unrelated ends with its
        /// contact, otherwise <see cref="OnPenLeaveRange"/> would never complete the stroke after one stray touch
        /// far from the path.
        /// </summary>
        protected virtual void OnPenLeaveContact(object sender, PenEventArgs e)
        {
            System.Diagnostics.Trace.WriteLine($"PenInput: leave contact points={Points.Count} ignoringContact={IgnoringThisPenContact}");
            IgnoringThisPenContact = false;
            MustCheckResumeDistance = true;
            LastPenPosition = new Vector2?();
        }

        public static double MaxInteractDistanceInPixels(double downsample) => downsample * interactDistance;

        private static double ResumeDistanceInPixels(double downsample)
        {
            if (resumeDistance.HasValue)
                return downsample * resumeDistance.Value;

            return double.PositiveInfinity;
        }

        private static double CompletionDistanceInPixels(double downsample) => downsample * completionDistance;

        protected virtual void OnPenMove(object sender, PenEventArgs e)
        {
            if (IgnoringThisPenContact)
                return;

            if (!e.InContact)
                return;

            Vector2 cursor_position = Parent.ScreenToWorld(e.X, e.Y);

            bool EraseActive = e.Erase && e.InContact;
            bool DrawActive = !e.Erase && e.InContact;

            //Don't report miniscule changes in distance
            if (LastPenPosition.HasValue && Vector2.DistanceSquared(cursor_position, LastPenPosition) < Geometry.Global.EpsilonSquared)
            {
                return;
            }

            if (EraseActive && Points.Count > 1 && this.LastPenPosition.HasValue)
            {
                LineSegment testLine = new(this.LastPenPosition, cursor_position);
                EraseAlongLine(testLine);
            }
            else if (DrawActive)
            {
                PathVertexAction vertex_action = GetActionForFullResolutionPath(cursor_position);
                ApplyVertexAction(vertex_action, cursor_position);
            }

            LastPenPosition = cursor_position;
        }

        /// <summary>
        /// Given a line, erase the first path segment the line crosses, measured from A to B
        /// </summary>
        /// <param name="eraseLine"></param>
        private void EraseAlongLine(LineSegment eraseLine)
        {
            List<LineSegment> intersections = eraseLine.Intersections(path.Segments, out Vector2[] intersectionPoints);
            if (intersections.Any())
            {
                Vector2 firstIntersection = intersectionPoints.OrderByDescending(p => eraseLine.DistanceToPoint(p)).First();
                int iFirstIntersection = intersectionPoints.ToList().IndexOf(firstIntersection);
                LineSegment deleteSegment = intersections[iFirstIntersection];
                int iDeleteSegment = path.Segments.ToList().IndexOf(deleteSegment);
                int iDeletePoint = iDeleteSegment + 1;

                if (iDeletePoint > 0)
                {
                    ApplyVertexAction(PathVertexAction.CUT_ERASE, deleteSegment.A);
                    ApplyVertexAction(PathVertexAction.ADD, firstIntersection);
                }

                /*

                //Sort to find the first line we crossed as we travelled from the previous cursor point to here
                intersections.OrderByDescending((i, seg) => testLine.DistanceToPoint(intersectionPoints[i]) / testLine.Length);
                var randomChoice = intersections.First(); //Todo: Should probably pick the first line we cross from the previous point...
                path.Segments.ToList().IndexOf(intersections);
                */
            }
        }

        public PathVertexAction GetActionForFullResolutionPath(Vector2 pen_position)
        {
            if (Points.Count == 0)
                return PathVertexAction.ADD;

            double distanceToLast = Vector2.Distance(pen_position, Points.Last());

            //Check the resume distance until we succeed, prevents user from drawing geometry across the screen trying to click a button.
            if (MustCheckResumeDistance)
            {
                if (distanceToLast > ResumeDistanceInPixels(Parent.Camera.Downsample))
                    return PathVertexAction.NONE;

                MustCheckResumeDistance = false;
            }


            //if(HasPenTravelledAwayFromLastControlPoint && distanceToLast < ControlPointSelectionRadius)
            //{
            //    return VERTEXACTION.REMOVE;
            //}


            if (distanceToLast >= this.PointIntervalOnDrag)
            {
                if (pen_position != Points.Last())
                    return PathVertexAction.ADD;
            }

            return PathVertexAction.NONE;
        }

        protected CurveViewControlPoints AppendProposedPointToPathCurve(Vector2 worldPos)
        {
            List<Vector2> listControlPoints = [.. this.Points, worldPos];
            return new CurveViewControlPoints(listControlPoints, this.NumCurveInterpolations, TryToClose: false);
        }

        /// <summary>
        /// Return true if a line to the world position from the last vertex will intersect our curve
        /// </summary>
        /// <param name="worldPos"></param>
        /// <returns></returns>
        protected Vector2? ProposedControlPointSelfIntersection(Vector2 worldPos)
        {
            Vector2? retval = new Vector2?();

            if (this.Points.Count < 3)
                return retval;

            if (worldPos != Peek())
            {
                CurveViewControlPoints curveVerticies = AppendProposedPointToPathCurve(worldPos);
                Vector2[] controlPoints = [.. this.Points];
                LineSegment[] proposed_back_curve_segments = LineSegment.SegmentsFromPoints(curveVerticies.CurvePointsBetweenControlPoints(controlPoints.First(), worldPos));
                LineSegment[] proposed_front_curve_segments = LineSegment.SegmentsFromPoints(curveVerticies.CurvePointsBetweenControlPoints(worldPos, controlPoints.Last()));
                LineSegment[] existing_curve_segments = LineSegment.SegmentsFromPoints(curveVerticies.CurvePointsBetweenControlPoints(controlPoints.Last(), controlPoints.First()));

                proposed_front_curve_segments = proposed_front_curve_segments.ShortenLastVertex();
                existing_curve_segments = existing_curve_segments.ShortenLastVertex();

                Vector2[] intersections = [.. proposed_front_curve_segments.Select(pcs => existing_curve_segments.IntersectionPoint(pcs, false)).Where(p => p.HasValue).Select(p => p.Value)];
                if (intersections.Length > 0)
                {
                    retval = intersections.First();
                    return retval;
                }

                intersections = [.. proposed_back_curve_segments.Select(pcs => existing_curve_segments.IntersectionPoint(pcs, false)).Where(p => p.HasValue).Select(p => p.Value)];
                if (intersections.Length > 0)
                {
                    retval = intersections.First();
                    return retval;
                }
            }

            return retval;
        }

        public void Clear()
        {
            path.Clear();
            this.FireOnProposedNextSegmentChanged(this.ProposedNextSegment);
        }



    }

}
