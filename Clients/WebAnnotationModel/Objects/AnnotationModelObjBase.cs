using Viking.AnnotationServiceTypes.Interfaces;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;

namespace WebAnnotationModel.Objects
{
    /// <summary>
    /// Local annotation object with a pending DBAction. INSERT does not promote to UPDATE — the setter ignores that transition.
    /// Property change events fire on the calling thread; the comments below about the UI thread are intent, not enforcement.
    /// </summary>
    /// <typeparam name="SERVER_INTERFACE">Object sent to us by the server with data</typeparam>
    public abstract class AnnotationModelObjBase<SERVER_INTERFACE> : INotifyPropertyChanged, INotifyPropertyChanging, IChangeAction
    {  
        //bool _SynchCalled = false;

        protected Viking.AnnotationServiceTypes.Interfaces.DBACTION _DBAction = Viking.AnnotationServiceTypes.Interfaces.DBACTION.NONE;

        /// <summary>
        /// The action we would like to perform on the server if we submit this model to the store
        /// </summary>
        public Viking.AnnotationServiceTypes.Interfaces.DBACTION DBAction
        {
            get => _DBAction;
            set
            {
                if (_DBAction == Viking.AnnotationServiceTypes.Interfaces.DBACTION.INSERT && value == Viking.AnnotationServiceTypes.Interfaces.DBACTION.UPDATE)
                    return;

                OnPropertyChanging(nameof(DBAction));

                //Just a precaution. I haven't thought whether I could undelete an object
                //     Debug.Assert(false == (Data.DBAction == DBACTION.DELETE && value != DBACTION.DELETE));

                _DBAction = value;

                // A saved (or server-mirroring) object has no pending local edits. Dropping the set rather than
                // clearing it keeps thousands of cached, unedited objects from each holding an empty one.
                if (value == Viking.AnnotationServiceTypes.Interfaces.DBACTION.NONE)
                    Interlocked.Exchange(ref _LocallyEdited, null);

                OnPropertyChanged(nameof(DBAction));
            }
        }

        /// <summary>
        /// Names of properties the user changed since DBAction was last NONE, or null when there are none. Guarded by
        /// locking the set itself.
        /// </summary>
        private HashSet<string> _LocallyEdited;

        /// <summary>
        /// Called by the editable setters after the value changed. Records the property as a local edit and marks the
        /// object for Save (DBAction UPDATE; an INSERT stays INSERT), unless the change is a server value applied by
        /// <see cref="ApplyServerValues"/> on this thread.
        /// </summary>
        protected void MarkLocalEdit(string propertyName)
        {
            if (IsApplyingServerValues)
                return;

            HashSet<string> edited = LazyInitializer.EnsureInitialized(ref _LocallyEdited);
            lock (edited)
                edited.Add(propertyName);

            DBAction = Viking.AnnotationServiceTypes.Interfaces.DBACTION.UPDATE;
        }

        /// <summary>True if the user changed <paramref name="propertyName"/> and that change has not been saved yet.</summary>
        internal bool IsLocallyEdited(string propertyName)
        {
            HashSet<string> edited = Volatile.Read(ref _LocallyEdited);
            if (edited is null)
                return false;

            lock (edited)
                return edited.Contains(propertyName);
        }

        /// <summary>The object whose server values this thread is applying in <see cref="ApplyServerValues"/>, if any.</summary>
        [ThreadStatic]
        private static object t_ApplyingServerValuesTo;

        /// <summary>True while <see cref="ApplyServerValues"/> runs for this object on the calling thread.</summary>
        private bool IsApplyingServerValues => ReferenceEquals(t_ApplyingServerValuesTo, this);

        /// <summary>
        /// Runs <paramref name="apply"/>, which copies server values onto this object through its setters. Changes it
        /// makes on the calling thread are not local edits: they leave DBAction alone, so a queued Save stays queued and an
        /// object that mirrors the server stays NONE. Edits from other threads are still recorded. Used by the gRPC
        /// server-to-client updaters.
        /// </summary>
        internal void ApplyServerValues(Action apply)
        {
            object previous = t_ApplyingServerValuesTo;
            t_ApplyingServerValuesTo = this;
            try
            {
                apply();
            }
            finally
            {
                t_ApplyingServerValuesTo = previous;
            }
        }

        /// <summary>
        /// Include this object in the next update to the database
        /// </summary>
        public void SubmitOnNextUpdate()
        {
            DBAction = Viking.AnnotationServiceTypes.Interfaces.DBACTION.UPDATE;
        }

        #region INotifyPropertyChanged Members

        protected void OnPropertyChanging(string property)
        {
            // Invoked on the calling thread. UI subscribers must marshal if they touch controls.
            _PropertyChanging?.Invoke(this, new PropertyChangingEventArgs(property));
        }

        private event PropertyChangingEventHandler _PropertyChanging;
        private int PropertyChangingSubCount = 0;

        public event System.ComponentModel.PropertyChangingEventHandler PropertyChanging
        {
            add
            {
                _PropertyChanging += value;
                PropertyChangingSubCount++;
                //          Trace.WriteLine("Add OnPropertyChanging: " + PropertyChangingSubCount.ToString() + ", " + value.ToString());
            }
            remove
            {
                _PropertyChanging -= value;
                PropertyChangingSubCount--;
                Debug.Assert(PropertyChangingSubCount >= 0, "If subscription count is negative the wrong object has events cancelled and there is a memory leak");
                //          Trace.WriteLine("Remove OnPropertyChanging: " + PropertyChangingSubCount.ToString() + ", " + value.ToString()); 
            }
        }

        #endregion

        #region INotifyPropertyChanged Members

        protected void OnPropertyChanged(string property)
        {
            // Invoked on the calling thread. UI subscribers must marshal if they touch controls.
            _PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property)); 
        }

        private event PropertyChangedEventHandler _PropertyChanged;
        private int PropertyChangedSubCount = 0;

        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged
        {
            add
            {
                _PropertyChanged += value;
                PropertyChangedSubCount++;
                //               Trace.WriteLine("Add OnPropertyChanged: " + PropertyChangedSubCount.ToString() + ", " + value.ToString());
            }
            remove
            {
                _PropertyChanged -= value;
                PropertyChangedSubCount--;
                Debug.Assert(PropertyChangedSubCount >= 0, "If subscription count is negative the wrong object has events cancelled and there is a memory leak");
                //               Trace.WriteLine("Remove OnPropertyChanged: " + PropertyChangedSubCount.ToString() + ", " + value.ToString()); 
            }
        }

        #endregion 
    }
}
