using AnnotationService.Types;
using System;
using System.ComponentModel;
using System.Diagnostics;

namespace WebAnnotationModel.Objects
{
    /// <summary>
    /// Base of objects used to expose WCF objects, T is the WCF object
    /// </summary>
    /// <typeparam name="T"></typeparam>
    public abstract class WCFObjBase<T> : INotifyPropertyChanged, INotifyPropertyChanging, ICloneable
        where T : DataObject, new()
    {
        protected T Data;

        internal T GetData() => Data;

        bool _SynchCalled = false;
        /// <summary>
        /// Called once when the object is first created
        /// </summary>
        /// <param name="newdata"></param>
        internal virtual void Synch(T newdata)
        {
            Debug.Assert(!_SynchCalled);
            this.Data = newdata;
            _SynchCalled = true;
        }

        /// <summary>
        /// Replaces the underlying WCF data blob. Subclasses that care about UI refresh must override and raise
        /// named <see cref="PropertyChanged"/> events for fields that actually changed; this base method does not
        /// fire a blank property name (that used to make every listener treat the update as "everything changed").
        /// </summary>
        /// <param name="newdata">Server or store payload for this object's ID.</param>
        internal virtual void Update(T newdata)
        {
            this.Data = newdata;
        }



        /// <summary>
        /// What the next save does with this object on the server. Setting it raises <see cref="PropertyChanging"/>
        /// and <see cref="PropertyChanged"/> under <c>nameof(DBAction)</c>; the store that holds the object matches
        /// that exact name to queue it for, or drop it from, its next save, so the name raised here and the one the
        /// store compares must stay the same symbol. UPDATE on an object that is still INSERT is ignored without an
        /// event: the object is not on the server yet, so it stays an insert.
        /// </summary>
        public DBACTION DBAction
        {
            get => Data.DBAction;
            set
            {
                if (Data.DBAction == DBACTION.INSERT && value == DBACTION.UPDATE)
                    return;

                OnPropertyChanging(nameof(DBAction));

                //Just a precaution. I haven't thought whether I could undelete an object
                //     Debug.Assert(false == (Data.DBAction == DBACTION.DELETE && value != DBACTION.DELETE));

                Data.DBAction = value;

                OnPropertyChanged(nameof(DBAction));
            }
        }

        protected void SetDBActionForChange() => DBAction = DBACTION.UPDATE;

        /// <summary>
        /// Include this object in the next update to the database
        /// </summary>
        public void SubmitOnNextUpdate() => DBAction = DBACTION.UPDATE;

        #region INotifyPropertyChanged Members

        protected void OnPropertyChanging(string property) =>
            //We need to ensure these events are invoked on the main thread since UI controls listen to them and they can only 
            //change state on the main thread 
            _PropertyChanging?.Invoke(this, new PropertyChangingEventArgs(property));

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

        protected void OnPropertyChanged(string property) =>
            //We need to ensure these events are invoked on the main thread since UI controls listen to them and they can only 
            //change state on the main thread 
            _PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));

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

        public object Clone()
        {
            WCFObjBase<T> objClone = Activator.CreateInstance(this.GetType(), [this.Data]) as WCFObjBase<T>;
            return objClone;
        }

        /*
        public void Dispose()
        {
            GC.SuppressFinalize(this);
           // Trace.WriteLine("Disposing of object: " + this.ToString());
        }*/
    }
}
