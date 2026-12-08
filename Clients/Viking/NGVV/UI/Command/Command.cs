using Geometry;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Forms;
using Viking.Common;
using Viking.UI;
using VikingXNAGraphics;
using VikingXNAWinForms;

using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace Viking.UI.Commands
{

    public interface ICommandQueueEntry
    {
        /// <summary>
        /// Depending on the type of entry this call will return an existing command object or create a new one. 
        /// Should be called only once
        /// </summary>
        /// <returns></returns> 
        Command GetOrCreateCommand();
    }

    /// <summary>
    /// An entry either contains an existing command object or the type and constructor parameters to create a new command
    /// </summary>
    public readonly struct CommandQueueEntry(Command command) : ICommandQueueEntry
    {
        public readonly Command commandObj = command;

        public Command GetOrCreateCommand() => commandObj;
    }

    /// <summary>
    /// An entry either contains an existing command object or the type and constructor parameters to create a new command
    /// </summary>
    public readonly struct CommandConstructorQueueEntry(System.Type type, object[]? args) : ICommandQueueEntry
    {
        public readonly System.Type CommandType = type;
        public readonly Object[] Args = args ?? [];

        public Command GetOrCreateCommand() =>
            CommandConstructorBinder.Create(CommandType, Args) as Command
            ?? throw new NullReferenceException($"Failed to create command of type {CommandType}");

    }

    public class CommandInjectedEventHandler(Command injectedCommand, bool SaveCurrentCommand) : System.EventArgs
    {
        public Command injectedCommand = injectedCommand;
        public bool SaveCurrentCommand = SaveCurrentCommand;
    }


    public class CommandQueue
    {
        private readonly Queue<ICommandQueueEntry> _CommandQueue = new();

        public System.Collections.Specialized.NotifyCollectionChangedEventHandler OnQueueChanged;
        public delegate void CommandInjectedHandler(object sender, CommandInjectedEventHandler e);

        public event CommandInjectedHandler? OnCommandInjected;

        public void EnqueueCommand(System.Type CommandType)
        {
            var viewerControl = Viking.UI.State.ViewerControl;
            EnqueueCommand(CommandType, [viewerControl!]);
        }

        /// <summary>
        /// We enqueue commands that we want to run immediately after completing the current command
        /// If the default command is active, then set the passed command as the current command, otherwise add to queue.
        /// </summary>
        /// <param name="CommandType"></param>
        /// <param name="Args"></param>
        public void EnqueueCommand(System.Type CommandType, params object[] Args)
        {
            ICommandQueueEntry entry = new CommandConstructorQueueEntry(CommandType, Args);
            _CommandQueue.Enqueue(entry);
            OnQueueChanged(this, new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Add, entry));
        }

        /// <summary>
        /// We enqueue commands that we want to run immediately after completing the current command
        /// If the default command is active, then set the passed command as the current command, otherwise add to queue.
        /// </summary>
        /// <param name="CommandType"></param>
        /// <param name="Args"></param>
        public void EnqueueCommand<T>(params object[] Args)
        {
            ICommandQueueEntry entry = new CommandConstructorQueueEntry(typeof(T), Args);
            _CommandQueue.Enqueue(entry);
            OnQueueChanged(this, new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Add, entry));
        }

        /// <summary>
        /// Queue an already-constructed command to run after the current command completes.
        /// Prefer this over <see cref="EnqueueCommand(Type, object[])"/> when the caller
        /// can bind a constructor at compile time (optional parameters, interface vs array).
        /// </summary>
        public void EnqueueCommand(Command command)
        {
            ICommandQueueEntry entry = new CommandQueueEntry(command);
            _CommandQueue.Enqueue(entry);
            OnQueueChanged(this, new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Add, entry));
        }

        /// <summary>
        /// Replace our current command with a new one.  By default the existing command will return to being the current command when the new command executes.
        /// </summary>
        /// <param name="replacementCommand"></param>
        /// <param name="SaveCurrentCommand"></param>
        public void InjectCommand(Command replacementCommand, bool SaveCurrentCommand = true) => OnCommandInjected(this, new CommandInjectedEventHandler(replacementCommand, SaveCurrentCommand));

        public void ClearQueue() => _CommandQueue.Clear();

        public int QueueDepth => _CommandQueue.Count;


        /// <summary>
        /// Pop the next command of the queue.  If the queue is empty, return the default command
        /// </summary>
        /// <returns></returns>
        public Command? Pop()
        {
            //Check if there is a command in the queue
            if (_CommandQueue.Count != 0)
            {
                ICommandQueueEntry nextCommand = _CommandQueue.Dequeue();
                return nextCommand.GetOrCreateCommand();
            }

            return null;
        }

        /// <summary>
        /// Push the passed command to the front of the queue
        /// </summary>
        /// <returns></returns>
        public void Push(Command command)
        {
            List<ICommandQueueEntry> rebuilt = [new CommandQueueEntry(command), .. _CommandQueue];
            _CommandQueue.Clear();
            foreach (ICommandQueueEntry e in rebuilt)
            {
                _CommandQueue.Enqueue(e);
            }
        }

        /*
        /// <summary>
        /// OK, the normal state of the UI is that the default command is active.  When the current command dies we 
        /// check for two things
        /// 1) Are there any commands queued to become active when the current command is dead
        /// 2) Are there any commands registered to handle the current selected object
        /// 3) If not, we activate the default command
        /// </summary>
        /// <param name="Parent"></param>
        /// <param name="Obj"></param>
        /// <returns></returns>
        public Command CreateFor(Viking.UI.Controls.SectionViewerControl Parent, object Obj)
        {
            Command newCommand = null;

            //Check if there is a command in the queue
            if (_CommandQueue.Count != 0)
            {
                CommandQueueEntry nextCommand = _CommandQueue.Dequeue();

                if (nextCommand.commandObj != null)
                    newCommand = nextCommand.commandObj;
                else
                    newCommand = Activator.CreateInstance(nextCommand.CommandType, nextCommand.Args) as Command;
            }

            if (Obj != null && newCommand is null)
            {
                System.Type[] Commands = Viking.Common.ExtensionManager.GetCommandsForType(Obj.GetType());

                //TODO: Figure out how to handle multiple commands
                if (Commands.Length > 0)
                {
                    newCommand = Activator.CreateInstance(Commands[0], new object[] { Parent }) as Command;
                }
            }

            if (newCommand is null)
            {
                newCommand = new DefaultCommand(Parent);
            }



            return newCommand;
        }
        */
    }

    public abstract class Command : DependencyObject, ICanvasButtonProvider
    {
        protected Viking.UI.Controls.SectionViewerControl Parent; //Control the command is listening to

        /// <summary>This command's registration in <see cref="Controls.SectionViewerControl.ButtonLayer"/> while it is subscribed.</summary>
        private IDisposable? buttonLayerRegistration;

        /// <summary>
        /// The topmost button this command draws on the canvas at client point (<paramref name="x"/>, <paramref name="y"/>),
        /// or null. The viewer's <see cref="CanvasButtonLayer"/> asks this before any mouse or pen handler runs, so a command
        /// that draws buttons returns them here instead of testing them in its own OnMouseDown or OnPenContact. Overrides
        /// list their buttons drawn-on-top first.
        /// </summary>
        public virtual CanvasButton? ButtonAt(int x, int y) => null;

        protected MouseEventArgs? oldMouse = null;

        protected PenEventArgs? oldPen = null;

        /// <summary>
        /// The mouse actions every command inherits from the viewer: moving the view, zooming and changing sections. Listed under
        /// Always active in the help window.
        /// </summary>
        public static readonly HelpEntry[] DefaultMouseHelp =
        [
            HelpEntry.For(HelpInput.RightDrag, "Move view").In(HelpSection.AlwaysActive),
            HelpEntry.For(HelpInput.Wheel, "Zoom").In(HelpSection.AlwaysActive),
            HelpEntry.For(HelpInput.BackForwardButtons, "Change sections").In(HelpSection.AlwaysActive),
        ];

        private KeyBinding[]? _defaultKeyTable;

        /// <summary>
        /// The keys every command handles: cancel, section steps, magnification and moving the view. <see cref="OnKeyDown"/>
        /// dispatches through <see cref="KeyTable"/>, which starts from these. Listed under Always active in the help window.
        /// </summary>
        protected IReadOnlyList<KeyBinding> DefaultKeyTable => _defaultKeyTable ??= new KeyBinding[]
        {
            KeyBinding.Do(HelpEntry.For(HelpInput.Escape, "Cancel command"), _ => CancelCommand()),
            // One row per key and direction, so the help and the shortcuts page read clearly (Docs RC, 2026-12-06).
            // Plus and Minus include the number pad's keys (HelpInputKeys).
            KeyBinding.Do(HelpEntry.For(HelpInput.Plus, "Step up a section"), e => StepSections(e.KeyCode, 1)),
            KeyBinding.Do(HelpEntry.For(HelpInput.Minus, "Step down a section"), e => StepSections(e.KeyCode, 1)),
            KeyBinding.Do(HelpEntry.For(HelpInput.Plus, "Step up ten sections", HelpModifiers.Shift), e => StepSections(e.KeyCode, 10)),
            KeyBinding.Do(HelpEntry.For(HelpInput.Minus, "Step down ten sections", HelpModifiers.Shift), e => StepSections(e.KeyCode, 10)),
            KeyBinding.Do(HelpEntry.For(HelpInput.PageUp, "Zoom in"), _ => { StepCameraDistance(1); Parent.Invalidate(); }),
            KeyBinding.Do(HelpEntry.For(HelpInput.PageDown, "Zoom out"), _ => { StepCameraDistance(-1); Parent.Invalidate(); }),
            KeyBinding.Do(HelpEntry.For(HelpInput.Arrows, "Move view"), e => PanByArrowKey(e.KeyCode)),
            KeyBinding.Do(HelpEntry.For(HelpInput.Home, "Round magnification to nearest power of 2"),
                _ => { Parent.Downsample = ViewerMagnificationSteps.NearestPowerOfTwo(Parent.Downsample); Parent.Invalidate(); }),
        }.InSection(HelpSection.AlwaysActive);

        /// <summary>
        /// The keys this command handles, first match wins. A command with keys of its own returns them before
        /// <see cref="DefaultKeyTable"/> (or instead of entries it replaces). Its help lists <see cref="KeyHelp"/>.
        /// </summary>
        protected virtual IReadOnlyList<KeyBinding> KeyTable => DefaultKeyTable;

        /// <summary>The help entries of <see cref="KeyTable"/>.</summary>
        public IEnumerable<HelpEntry> KeyHelp => KeyBindings.Help(KeyTable);

        /// <summary>
        /// What the command is for, in a few words ("Pen gesture", "Create structure"), shown after "Active command" in the
        /// help window. Commands override it with a friendly name; otherwise it is made from the class name
        /// (<see cref="PurposeFromTypeName"/>).
        /// </summary>
        public virtual string Purpose => PurposeFromTypeName(GetType().Name);

        /// <summary>
        /// A class name as words: without a trailing "Command" or "CommandBase", split at capitals, only the first word
        /// capitalized ("AdjustCurveControlPointCommand" is "Adjust curve control point"). Runs of capitals stay together.
        /// </summary>
        public static string PurposeFromTypeName(string typeName)
        {
            string name = typeName;
            int generic = name.IndexOf('`');
            if (generic >= 0)
                name = name.Substring(0, generic);

            foreach (string suffix in new[] { "CommandBase", "Command" })
            {
                if (name.EndsWith(suffix, StringComparison.Ordinal) && name.Length > suffix.Length)
                {
                    name = name.Substring(0, name.Length - suffix.Length);
                    break;
                }
            }

            string[] words = System.Text.RegularExpressions.Regex.Split(name, @"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])");
            for (int i = 1; i < words.Length; i++)
            {
                bool acronym = words[i].Length > 1 && words[i].All(char.IsUpper);
                if (!acronym)
                    words[i] = words[i].ToLowerInvariant();
            }

            return string.Join(" ", words);
        }

        /// <summary>
        /// If the base Command class' OnMouseMove is called this variable contains the mouse position at the last mouse move
        /// </summary>
        protected Geometry.Vector2 oldWorldPosition = new(0, 0);

        MouseEventHandler? MyMouseClick;
        MouseEventHandler MyMouseDoubleClick;
        MouseEventHandler MyMouseDown;
        MouseEventHandler MyMouseUp;
        MouseEventHandler MyMouseWheel;
        MouseEventHandler MyMouseHWheel;
        MouseEventHandler MyMouseMove;
        EventHandler MyMouseHover;
        EventHandler MyMouseLeave;
        EventHandler MyMouseEnter;
        KeyPressEventHandler MyKeyPress;
        KeyEventHandler MyKeyDown;
        KeyEventHandler MyKeyUp;

        PropertyChangedEventHandler MyCameraChanged;

        /* UI Extensions, extensions can register with these delegates to be notified whenever the default command does not process input.  This gives
        * extensions the chance to select objects only they are aware of or provide special behavior for key presses */
        public static event MouseEventHandler? OnUnhandledMouseDown;
        public static event KeyPressEventHandler? OnUnhandledKeyPress;

        /// <summary>
        /// Event fired whenever a command completes successfully
        /// </summary>
        public event CommandCompleteEventHandler? OnCommandCompleteHandler;

        public static int _NextID = 0;
        public int ID;

        private void AssignID()
        {
            this.ID = Interlocked.Increment(ref _NextID) - 1;
        }

        public Command(Viking.UI.Controls.SectionViewerControl parent)
        {
            AssignID();
            this.Parent = parent;
        }

        /// <summary>
        /// Allows refreshing the parent regardless of thread
        /// </summary>
        protected void ThreadSafeParentInvalidate()
        {
            if (Parent.InvokeRequired)
                Parent.BeginInvoke(new Action(() => Parent.Invalidate()));
            else
                Parent.Invalidate();
        }

        public void SubscribeToInterfaceEvents()
        {
            MyMouseClick = new MouseEventHandler(this.OnMouseClick);
            MyMouseDoubleClick = new MouseEventHandler(this.OnMouseDoubleClick);
            MyMouseDown = new MouseEventHandler(this.OnMouseDown);
            MyMouseUp = new MouseEventHandler(this.OnMouseUp);
            MyMouseWheel = new MouseEventHandler(this.OnMouseWheel);
            MyMouseHWheel = new MouseEventHandler(this.OnMouseHWheel);
            MyMouseMove = new MouseEventHandler(this.OnMouseMove);

            MyMouseHover = new EventHandler(this.OnMouseHover);
            MyMouseLeave = new EventHandler(this.OnMouseLeave);
            MyMouseEnter = new EventHandler(this.OnMouseEnter);

            MyKeyPress = new KeyPressEventHandler(this.OnKeyPress);
            MyKeyDown = new KeyEventHandler(this.OnKeyDown);
            MyKeyUp = new KeyEventHandler(this.OnKeyUp);

            MyCameraChanged = new PropertyChangedEventHandler(this.OnCameraChanged);

            Parent.MouseClick += MyMouseClick;
            Parent.MouseDoubleClick += MyMouseDoubleClick;
            Parent.MouseDown += MyMouseDown;
            Parent.MouseUp += MyMouseUp;
            Parent.MouseWheel += MyMouseWheel;
            Parent.MouseHWheel += MyMouseHWheel;
            Parent.MouseMove += MyMouseMove;
            Parent.MouseHover += MyMouseHover;
            Parent.MouseLeave += MyMouseLeave;
            Parent.MouseEnter += MyMouseEnter;
            Parent.KeyPress += MyKeyPress;
            Parent.KeyDown += MyKeyDown;
            Parent.KeyUp += MyKeyUp;

            Parent.OnPenEnterRange += OnPenEnterRange;
            Parent.OnPenLeaveRange += OnPenLeaveRange;
            Parent.OnPenContact += OnPenContact;
            Parent.OnPenLeaveContact += OnPenLeaveContact;
            Parent.OnPenMove += OnPenMove;
            Parent.OnPenButtonDown += OnPenButtonDown;
            Parent.OnPenButtonUp += OnPenButtonUp;

            Parent.OnGestureBegin += OnGestureBegin;
            Parent.OnGestureZoom += OnGestureZoom;
            Parent.OnGesturePan += OnGesturePan;

            Parent.Camera.PropertyChanged += MyCameraChanged;

            buttonLayerRegistration?.Dispose();
            buttonLayerRegistration = Parent.ButtonLayer.Register(this);
        }

        protected virtual void OnPenButtonUp(object sender, PenEventArgs e)
        {
            return;
        }

        protected virtual void OnPenButtonDown(object sender, PenEventArgs e)
        {
            return;
        }

        public void UnsubscribeToInterfaceEvents()
        {
            Parent.MouseClick -= MyMouseClick;
            Parent.MouseDoubleClick -= MyMouseDoubleClick;
            Parent.MouseDown -= MyMouseDown;
            Parent.MouseUp -= MyMouseUp;
            Parent.MouseWheel -= MyMouseWheel;
            Parent.MouseHWheel -= MyMouseHWheel;
            Parent.MouseMove -= MyMouseMove;

            Parent.MouseHover -= MyMouseHover;
            Parent.MouseLeave -= MyMouseLeave;
            Parent.MouseEnter -= MyMouseEnter;

            Parent.KeyPress -= MyKeyPress;
            Parent.KeyDown -= MyKeyDown;
            Parent.KeyUp -= MyKeyUp;

            Parent.OnPenEnterRange -= OnPenEnterRange;
            Parent.OnPenLeaveRange -= OnPenLeaveRange;
            Parent.OnPenContact -= OnPenContact;
            Parent.OnPenLeaveContact -= OnPenLeaveContact;
            Parent.OnPenMove -= OnPenMove;
            Parent.OnPenButtonDown -= OnPenButtonDown;
            Parent.OnPenButtonUp -= OnPenButtonUp;

            Parent.OnGestureBegin -= OnGestureBegin;
            Parent.OnGestureZoom -= OnGestureZoom;
            Parent.OnGesturePan -= OnGesturePan;

            Parent.Camera.PropertyChanged -= MyCameraChanged;

            buttonLayerRegistration?.Dispose();
            buttonLayerRegistration = null;
        }

        /// <summary>
        /// Set to true if the command is in the middle of processing user input
        /// </summary>
        private bool _CommandActive = false;

        /// <summary>
        /// Returns true if the command is in the middle of a user input sequence like
        /// defining a rectangle.
        /// </summary>
        public bool CommandActive
        {
            get
            {
                if (_Deactivated)
                    return false;

                return _CommandActive;
            }
            set
            {
                if (_Deactivated != false)
                    return;

                _CommandActive = value;
            }
        }

        /// <summary>
        /// This is set to true when the command is not recieving updates from its parent.  
        /// Once set to true it should never be set to false again. 
        /// </summary>
        /// 
        private bool _Deactivated = false;

        /// <summary>
        /// This is set to true when the command is not recieving updates from its parent.  
        /// Once set to true it should never be set to false again. 
        /// </summary>
        /// 
        public bool Deactivated
        {
            get => _Deactivated;
            set
            {
                if (_Deactivated == false)
                {
                    Trace.WriteLine("Command Deactivated", "Command");

                    //Cancel any active command and remove our mouse events
                    if (value == true)
                    {
                        _CommandActive = false;
                        UnsubscribeToInterfaceEvents();
                        OnDeactivate();

                        OnCommandCompleteHandler?.Invoke(this, EventArgs.Empty);
                    }

                    _Deactivated = value;
                }
            }
        }

        /// <summary>
        /// True while the command is drawing with the pen, including while its stroke is paused between touches. A pen
        /// touch on the section number overlay then goes to the command instead of changing sections.
        /// </summary>
        public virtual bool IsPenDrawing => false;

        public virtual void OnActivate() { }

        protected virtual void OnDeactivate() { }

        public virtual void Undo() { }

        public virtual void Redo() { }

        #region Mouse Events

        protected virtual void OnMouseClick(object sender, MouseEventArgs e)
        {
        }

        protected virtual void OnMouseDoubleClick(object sender, MouseEventArgs e)
        {

        }

        protected virtual void OnMouseDown(object sender, MouseEventArgs e)
        {

            /*if(Touch.IsPenEvent(out uint PointerID))
            {
                Trace.WriteLine("Pen button down {0}", e.Button.ToString());
            }
            else
            {
                Trace.WriteLine("Mouse button down {0}", e.Button.ToString());
            }*/

            if (e.Button == MouseButtons.XButton2)
            {
                Parent.StepUpNSections(1);
            }
            else if (e.Button == MouseButtons.XButton1)
            {
                Parent.StepDownNSections(1);
            }
            else if (Command.OnUnhandledMouseDown != null)
            {
                OnUnhandledMouseDown(sender, e);
            }
        }

        protected virtual void OnMouseUp(object sender, MouseEventArgs e)
        {
        }

        /// <summary>
        /// The sideways (tilt) wheel moved: <see cref="MouseEventArgs.Delta"/> is positive for a tilt to the right. Does nothing
        /// by default; commands that want the wheel override it.
        /// </summary>
        protected virtual void OnMouseHWheel(object sender, MouseEventArgs e)
        {
        }

        protected virtual void OnMouseWheel(object sender, MouseEventArgs e)
        {
            float multiplier = ((float)e.Delta / 120.0f);

            //This seems complicated, but we want the mouse cursor to be pointing at the same 
            //point in the volume before and after the zoom

            //This is the point the mouse is at...
            Geometry.Vector2 BeforeZoomPosition = Parent.ScreenToWorld(e.X, e.Y);

            StepCameraDistance(multiplier);

            //This is the point the mouse is at after zooming camera...
            Geometry.Vector2 AfterZoomPosition = Parent.ScreenToWorld(e.X, e.Y);

            RecenterCameraAfterZoom(BeforeZoomPosition, AfterZoomPosition);

            this.Parent.Invalidate();
        }

        protected void RecenterCameraAfterZoom(Geometry.Vector2 BeforeZoomPosition, Geometry.Vector2 AfterZoomPosition)
        {
            Geometry.Vector2 Offset = BeforeZoomPosition - AfterZoomPosition;

            //Move the camera position by the offset.
            Geometry.Vector2 CameraLookat = Parent.Camera.LookAt.ToVector2();
            Geometry.Vector2 NewCameraLookat = CameraLookat + Offset;
            Parent.Camera.LookAt = new Vector2((float)NewCameraLookat.X, (float)NewCameraLookat.Y);
        }

        protected void StepCameraDistance(float multiplier)
        {
            if (multiplier > 0)
                Parent.Downsample *= 0.86956521739130434782608695652174f;
            else
                Parent.Downsample *= 1.15f;
        }

        protected virtual void OnMouseMove(object sender, MouseEventArgs e)
        {
            Geometry.Vector2 NewPosition = Parent.ScreenToWorld(e.X, e.Y);
            this.Parent.StatusPosition = NewPosition;

            bool TranslateButtonDown = e.Button.Right();
            bool RotateButtonDown = e.Button.Middle();
            if (oldMouse is null)
            {
                oldMouse = e;
                return;
            }

            if (TranslateButtonDown)
            {
                Geometry.Vector2 OldPosition = Parent.ScreenToWorld(oldMouse.X, oldMouse.Y);
                Debug.Assert(double.IsNaN(NewPosition.X) == false);

                OnTranslateInput(NewPosition, OldPosition);
            }
            else if (RotateButtonDown)
            {
                //Figure out if the mouse went clockwise or counterclockwise relative to the center of the screen
                System.Drawing.Rectangle rect = Parent.ClientRectangle;
                Vector2 Center = new(((rect.Width - rect.X) / 2) + rect.X, ((rect.Height - rect.Y) / 2) + rect.Y);

                Vector2 old = new(oldMouse.X - Center.X, oldMouse.Y - Center.Y);
                Vector2 newMouse = new(e.X - Center.X, e.Y - Center.Y);

                newMouse.Normalize();
                old.Normalize();

                float angle = (float)Math.Acos((double)Vector2.Dot(newMouse, old));

                if (newMouse.Y < 0)
                {
                    if (newMouse.X - old.X < 0)
                        angle = -angle;
                }
                else if (newMouse.Y >= 0)
                {
                    if (newMouse.X - old.X > 0)
                        angle = -angle;
                }
                angle = MathHelper.ToDegrees(angle);

                //    Trace.WriteLine("Angle changed " + angle.ToString() + " to " + control.CameraRotation.ToString(), "Command"); 

                Parent.Camera.Rotation += angle;
            }

            SaveAsOldMousePosition(e);
        }

        protected virtual void OnPenMove(object sender, PenEventArgs e)
        {
            Geometry.Vector2 NewPosition = Parent.ScreenToWorld(e.X, e.Y);
            this.Parent.StatusPosition = NewPosition;

            //Cancel the command on a barrel click
            if (oldPen != null && e.Barrel && oldPen.Barrel == false)
            {
                CancelCommand();
                SaveAsOldPenPosition(e);
                return;
            }

            if (oldPen != null && e.Erase && e.InContact)
            {
                Geometry.Vector2 OldPosition = Parent.ScreenToWorld(oldPen.X, oldPen.Y);
                System.Diagnostics.Debug.Assert(double.IsNaN(NewPosition.X) == false);

                OnTranslateInput(NewPosition, OldPosition);
            }

            SaveAsOldPenPosition(e);

            return;
        }

        protected void OnTranslateInput(Geometry.Vector2 NewWorldPosition, Geometry.Vector2 OldWorldPosition)
        {


            Debug.Assert(double.IsNaN(NewWorldPosition.X) == false);

            Geometry.Vector2 delta = NewWorldPosition - OldWorldPosition;

            if (double.IsNaN(delta.X))
                return;

            Parent.Camera.LookAt -= new Vector2((float)delta.X, (float)delta.Y);

            this.Parent.Invalidate();

        }

        protected void SaveAsOldMousePosition(MouseEventArgs e)
        {
            this.oldMouse = e;
            this.oldWorldPosition = Parent.ScreenToWorld(e.X, e.Y);
        }

        protected void SaveAsOldPenPosition(PenEventArgs e)
        {
            this.oldPen = e;
            this.oldWorldPosition = Parent.ScreenToWorld(e.X, e.Y);
        }

        protected virtual void OnMouseHover(object sender, EventArgs e)
        {
        }

        protected virtual void OnMouseLeave(object sender, EventArgs e)
        {
        }

        protected virtual void OnMouseEnter(object sender, EventArgs e)
        {
        }

        #endregion

        /// <summary>
        /// Ends the command as Escape does: clears the command queue and the selection, then deactivates the command so
        /// the viewer falls back to the default command. Public so the viewer can cancel a command whose input no longer
        /// applies (a volume or section transform change).
        /// </summary>
        public void CancelCommand()
        {
            //On escape kill the current command, and any active queues
            this.Parent.CommandQueue.ClearQueue();
            UI.State.SelectedObject = null;

            //This will probably already be set by adjusting the selected object, but to be safe...
            this.Deactivated = true;
        }

        #region Key Event Handlers
        /// <summary>
        /// Characters typed that no key binding took (bindings suppress the key press of a key they handle) go on to
        /// <see cref="OnUnhandledKeyPress"/>. Z starts a screen capture in the viewer (<c>SectionViewerControl.KeyTable</c>),
        /// which ends this command.
        /// </summary>
        protected virtual void OnKeyPress(object sender, KeyPressEventArgs e)
        {
            Command.OnUnhandledKeyPress?.Invoke(sender, e);
            Parent.Invalidate();
        }

        protected virtual void OnKeyUp(object sender, KeyEventArgs e)
        {
            return;
        }

        /// <summary>Runs the binding in <see cref="KeyTable"/> for the key, if any.</summary>
        protected virtual void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (!e.Handled)
                KeyBindings.TryDispatch(KeyTable, e);
        }

        private void StepSections(Keys keyCode, int count)
        {
            if (keyCode is Keys.Oemplus or Keys.Add)
                Parent.StepUpNSections(count);
            else
                Parent.StepDownNSections(count);

            Parent.Invalidate();
        }

        /// <summary>Moves the view a quarter of the screen in the arrow's direction.</summary>
        private void PanByArrowKey(Keys keyCode)
        {
            switch (keyCode)
            {
                case Keys.Left:
                    Geometry.Vector2 Left = Parent.ScreenToWorld(Parent.ClientRectangle.Left, Parent.ClientRectangle.Top);
                    Geometry.Vector2 Right = Parent.ScreenToWorld(Parent.ClientRectangle.Right, Parent.ClientRectangle.Top);
                    Geometry.Vector2 Diff = Right - Left;
                    Diff *= 0.25;

                    Parent.Camera.LookAt -= new Vector2((float)Diff.X, (float)Diff.Y);
                    this.Parent.Invalidate();
                    break;
                case Keys.Right:
                    Left = Parent.ScreenToWorld(Parent.ClientRectangle.Left, Parent.ClientRectangle.Top);
                    Right = Parent.ScreenToWorld(Parent.ClientRectangle.Right, Parent.ClientRectangle.Top);
                    Diff = Right - Left;
                    Diff *= 0.25;

                    Parent.Camera.LookAt += new Vector2((float)Diff.X, (float)Diff.Y);
                    this.Parent.Invalidate();
                    break;
                case Keys.Up:
                    Geometry.Vector2 Bottom = Parent.ScreenToWorld(Parent.ClientRectangle.Left, Parent.ClientRectangle.Bottom);
                    Geometry.Vector2 Top = Parent.ScreenToWorld(Parent.ClientRectangle.Left, Parent.ClientRectangle.Top);
                    Diff = Top - Bottom;
                    Diff *= 0.25;

                    Parent.Camera.LookAt += new Vector2((float)Diff.X, (float)Diff.Y);
                    this.Parent.Invalidate();
                    break;
                case Keys.Down:
                    Bottom = Parent.ScreenToWorld(Parent.ClientRectangle.Left, Parent.ClientRectangle.Bottom);
                    Top = Parent.ScreenToWorld(Parent.ClientRectangle.Left, Parent.ClientRectangle.Top);
                    Diff = Top - Bottom;
                    Diff *= 0.25;

                    Parent.Camera.LookAt -= new Vector2((float)Diff.X, (float)Diff.Y);
                    this.Parent.Invalidate();
                    break;
            }
        }

        #endregion

        /// <summary>
        /// Where a gesture began in world coordinates
        /// </summary>
        /// 
        Geometry.Vector2 PanGestureWorldPositionOrigin;

        /// <summary>
        /// Distance between the fingers when they first begin the zoom gesture
        /// </summary>
        double ZoomGestureInitialLineLength;

        /// <summary>
        /// Magnification level when a zoom gesture first began
        /// </summary>
        double ZoomGestureStartingMagnification;

        protected virtual void OnGestureBegin(object sender, BeginGestureEventArgs e)
        {
            Trace.WriteLine($"{this.ID}: Begin Gesture");
            PanGestureWorldPositionOrigin = Parent.Camera.LookAt.ToVector2();
            ZoomGestureStartingMagnification = Parent.Camera.Downsample;
        }

        protected virtual void OnGesturePan(object sender, PanGestureEventArgs e)
        {
            Geometry.Vector2 screen_begin = new(e.BeginPt.X, e.BeginPt.Y);
            Geometry.Vector2 screen_end = new(e.EndPt.X, e.EndPt.Y);

            //Trace.WriteLine($"{e}");
            /*
            Geometry.Vector2 screen_delta = new Geometry.Vector2(e.Delta.X, e.Delta.Y);
            Geometry.Vector2 screen_origin = screen_end - screen_delta; 

            Geometry.Vector2 Begin = Parent.ScreenToWorld(screen_origin.X, screen_origin.Y);
            Geometry.Vector2 End   = Parent.ScreenToWorld(screen_end.X, screen_end.Y);
            Geometry.Vector2 World_Delta = End - Begin;
            Parent.Camera.LookAt = World_Delta.ToXNAVector2();
            this.Parent.Invalidate();  
            */


            if (e.Gesture.State == GestureState.GF_BEGIN)
            {
                //PanGestureWorldPositionOrigin = Parent.ScreenToWorld(e.BeginPt.X, e.BeginPt.Y);
                return;
            }


            Geometry.Vector2 Begin = Parent.ScreenToWorld(screen_begin.X, screen_begin.Y);
            Geometry.Vector2 End = Parent.ScreenToWorld(screen_end.X, screen_end.Y);
            Geometry.Vector2 World_Delta = End - Begin;
            //Trace.WriteLine($"{this.ID}: {End} - {Begin} = {World_Delta}");
            Parent.Camera.LookAt = (PanGestureWorldPositionOrigin - World_Delta).ToXNAVector2();
            this.Parent.Invalidate();
        }

        protected virtual void OnGestureZoom(object sender, PanGestureEventArgs e)
        {

            //Geometry.Vector2 screen_begin = new Geometry.Vector2(e.BeginPt.X, e.BeginPt.Y);
            Geometry.Vector2 screen_Center = new(e.EndPt.X, e.EndPt.Y);

            /*if (screen_begin == screen_end)
                return;
            */

            //Figure out how much of the total client screen the distance represents
            double DistanceBetweenFingers = (double)e.Gesture.Arguments;

            if (e.Gesture.State == GestureState.GF_BEGIN)
            {
                ZoomGestureInitialLineLength = DistanceBetweenFingers;
                return;
            }

            double scale = ZoomGestureInitialLineLength / DistanceBetweenFingers;
            double newDownsample = ZoomGestureStartingMagnification * scale;
            //Trace.WriteLine($"{this.ID}: Zoom: {newDownsample} = {ZoomGestureStartingMagnification:F2} * {scale:F2} Length: {ZoomGestureInitialLineLength:F2} / {DistanceBetweenFingers:F2}");

            /*
            if (newDownsample < 0.5)
                newDownsample = 0.5; 

            if (newDownsample > 256)
                newDownsample = 256;
            */

            //This is the point the mouse is at before zoom...
            Geometry.Vector2 BeforeZoomPosition = Parent.ScreenToWorld(screen_Center.X, screen_Center.Y);

            Parent.Camera.Downsample = newDownsample;

            //This is the point the mouse is at after zoom...
            Geometry.Vector2 AfterZoomPosition = Parent.ScreenToWorld(screen_Center.X, screen_Center.Y);

            RecenterCameraAfterZoom(BeforeZoomPosition, AfterZoomPosition);

            this.Parent.Invalidate();
        }


        /// <summary>
        /// Called when the user input is completed and the command should make whatever changes are required and shut down
        /// </summary>
        protected virtual void Execute()
        {
            this.Deactivated = true;
            Parent.Invalidate();
        }

        public virtual void OnDraw(GraphicsDevice graphicsDevice, VikingXNA.Scene scene, BasicEffect basicEffect)
        {
            return;
        }

        protected virtual void OnCameraChanged(object sender, PropertyChangedEventArgs e)
        {
        }

        protected virtual void OnPenEnterRange(object sender, PenEventArgs e)
        {
        }

        protected virtual void OnPenLeaveRange(object sender, PenEventArgs e)
        {
        }

        protected virtual void OnPenContact(object sender, PenEventArgs e)
        {
        }
        protected virtual void OnPenLeaveContact(object sender, PenEventArgs e)
        {
        }

    }
}
