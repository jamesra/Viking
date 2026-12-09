using Annotation.ViewModels.Commands;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using WebAnnotationModel;
using WebAnnotationModel.Objects;

namespace Annotation.ViewModels
{
    public class ClearStructureTypeParentCommand : System.Windows.Input.ICommand
    {
        public event EventHandler CanExecuteChanged { add { } remove { } }

        public bool CanExecute(object item)
        {
            StructureTypeObj obj = item as StructureTypeObj;
            if (obj is null)
            {
                long ID;
                try
                {
                    ID = System.Convert.ToInt64(item);
                }
                catch
                {
                    Trace.WriteLine(string.Format("Could not convert parameter {0} to StructureTypeObj", item));
                    return false;
                }

                obj = Store.StructureTypes.GetObjectByID(ID);
            }

            if (obj is null)
                return false;

            return obj.ParentID.HasValue;
        }

        public void Execute(object item)
        {
            StructureTypeObj obj = item as StructureTypeObj;
            if (obj is null)
            {
                long ID;
                try
                {
                    ID = System.Convert.ToInt64(item);
                }
                catch
                {
                    Trace.WriteLine(string.Format("Could not convert parameter {0} to StructureTypeObj", item));
                    return;
                }

                obj = Store.StructureTypes.GetObjectByID(ID);
            }

            if (obj is null)
                return;

            obj.ParentID = null;
        }
    }

    public class StructureTypeObjViewModel : DependencyObject, INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        public StructureTypeObj Model
        {
            get => (StructureTypeObj)GetValue(ModelProperty);
            set => SetValue(ModelProperty, value);
        }

        // Using a DependencyProperty as the backing store for structureTypeObj.  This enables animation, styling, binding, etc...
        public static readonly DependencyProperty ModelProperty =
            DependencyProperty.Register("Model", typeof(StructureTypeObj), typeof(StructureTypeObjViewModel), new PropertyMetadata());

        public System.Windows.Input.ICommand AssignParentCommand { get; set; }

        public ObservableCollection<PermittedStructureLinkObj> NewPermits
        {
            get => (ObservableCollection<PermittedStructureLinkObj>)GetValue(NewPermitsProperty);
            set => SetValue(NewPermitsProperty, value);
        }

        // Using a DependencyProperty as the backing store for NewPermits.  This enables animation, styling, binding, etc...
        public static readonly DependencyProperty NewPermitsProperty =
            DependencyProperty.Register("NewPermits", typeof(ObservableCollection<PermittedStructureLinkObj>), typeof(PermittedStructureLinkViewModel), new PropertyMetadata(new ObservableCollection<PermittedStructureLinkObj>()));

        public System.Windows.Input.ICommand AddPermittedLinkSourceTypeCommand { get; set; }
        public System.Windows.Input.ICommand AddPermittedLinkTargetTypeCommand { get; set; }
        public System.Windows.Input.ICommand AddPermittedLinkBidirectionalTypeCommand { get; set; }

        public System.Windows.Input.ICommand DeletePermittedLinkSourceTypeCommand { get; set; }
        public System.Windows.Input.ICommand DeletePermittedLinkTargetTypeCommand { get; set; }
        public System.Windows.Input.ICommand DeletePermittedLinkBidirectionalTypeCommand { get; set; }

        public System.Windows.Input.ICommand SaveModelCommand { get; set; }
        public System.Windows.Input.ICommand ResetModelCommand { get; set; }


        public StructureTypeObjViewModel(StructureTypeObj model)
        {
            AssignParentCommand = new DelegateCommand<StructureTypeObj>(AssignParent, CanAssignParent);
            DeletePermittedLinkSourceTypeCommand = new DelegateCommand(DeletePermittedLinkSourceType, CanDeletePermittedLinkSourceType);
            DeletePermittedLinkTargetTypeCommand = new DelegateCommand(DeletePermittedLinkTargetType, CanDeletePermittedLinkTargetType);
            DeletePermittedLinkBidirectionalTypeCommand = new DelegateCommand(DeletePermittedLinkBidirectionalType, CanDeletePermittedLinkBidirectionalType);

            AddPermittedLinkSourceTypeCommand = new DelegateCommand(AddPermittedLinkSourceType, CanAddPermittedLinkSourceType);
            AddPermittedLinkTargetTypeCommand = new DelegateCommand(AddPermittedLinkTargetType, CanAddPermittedLinkTargetType);
            AddPermittedLinkBidirectionalTypeCommand = new DelegateCommand(AddPermittedLinkBidirectionalType, CanAddPermittedLinkBidirectionalType);

            SaveModelCommand = new DelegateCommand(SaveModel, CanSaveModel);
            ResetModelCommand = new DelegateCommand(RestoreModel, CanRestoreModel);

            Model = model;
            Model.PermittedLinks.CollectionChanged += OnPermittedLinksCollectionChanged;
            Model.PropertyChanged += Model_PropertyChanged;
        }

        private void Model_PropertyChanged(object sender, PropertyChangedEventArgs e) => this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Model"));

        public static void PropertyChangedCallback(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            PermittedStructureLinkViewModel viewmodel = d as PermittedStructureLinkViewModel;

            if (e.Property == ModelProperty)
            {
                StructureTypeObj oldObj = e.OldValue as StructureTypeObj;
                StructureTypeObj newObj = e.NewValue as StructureTypeObj;

                if (oldObj != null)
                {
                    oldObj.PermittedLinks.CollectionChanged -= viewmodel.OnPermittedLinksCollectionChanged;
                }

                if (newObj != null)
                {
                    newObj.PermittedLinks.CollectionChanged += viewmodel.OnPermittedLinksCollectionChanged;
                }
            }
        }
        public void OnPermittedLinksCollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (PropertyChanged != null)
            {
                PropertyChanged(this, new PropertyChangedEventArgs("PermittedLinkSourceTypes"));
                PropertyChanged(this, new PropertyChangedEventArgs("PermittedLinkTargetTypes"));
                PropertyChanged(this, new PropertyChangedEventArgs("PermittedLinkBidirectionalTypes"));
            }
        }

        public long[] PermittedLinkSourceTypes => [.. Model.PermittedLinks.Where(pl => pl.TargetTypeID == Model.ID && pl.Bidirectional == false).Select(pl => pl.SourceTypeID)];

        public long[] PermittedLinkTargetTypes => [.. Model.PermittedLinks.Where(pl => pl.SourceTypeID == Model.ID && pl.Bidirectional == false).Select(pl => pl.TargetTypeID)];

        public long[] PermittedLinkBidirectionalTypes => [.. Model.PermittedLinks.Where(pl => (pl.SourceTypeID == Model.ID || pl.TargetTypeID == Model.ID) && pl.Bidirectional == true).Select(pl => pl.SourceTypeID == Model.ID ? pl.TargetTypeID : pl.SourceTypeID)];

        private bool CanAssignParent(StructureTypeObj arg)
        {

            if (arg is null)
                return true;  //We can make it a root node

            //Make sure we don't create a cycle with this assignment where a type is its own parent
            var step = arg;
            while (step != null)
            {
                if (step.ID == this.Model.ID)
                    return false;

                step = step.Parent;
            }

            return true;
        }

        private void AssignParent(StructureTypeObj obj)
        {
            if (CanAssignParent(obj))
                Model.Parent = obj;
        }

        public string Name
        {
            get => Model.Name;
            set => Model.Name = value;
        }

        public uint Color
        {
            get => Model.Color;
            set => Model.Color = value;
        }

        public string Code
        {
            get => Model.Code;
            set => Model.Code = value;
        }

        #region Delete commands
        private void DeletePermittedLinkSourceType(object item)
        {
            long ID;
            try
            {
                ID = System.Convert.ToInt64(item);
            }
            catch
            {
                Trace.WriteLine(string.Format("Could not convert parameter to ID {0}", item));
                return;
            }

            PermittedStructureLinkKey key = new(ID, Model.ID, false);

            var obj = Store.PermittedStructureLinks.GetObjectByID(key, false);
            if (NewPermits.Contains(obj))
                NewPermits.Remove(obj);

            Store.PermittedStructureLinks.Remove(key);
        }

        private bool CanDeletePermittedLinkSourceType(object item) => true;

        private void DeletePermittedLinkTargetType(object item)
        {
            long ID;
            try
            {
                ID = System.Convert.ToInt64(item);
            }
            catch
            {
                Trace.WriteLine(string.Format("Could not convert parameter to ID {0}", item));
                return;
            }

            PermittedStructureLinkKey key = new(Model.ID, ID, false);
            var obj = Store.PermittedStructureLinks.GetObjectByID(key, false);
            if (NewPermits.Contains(obj))
                NewPermits.Remove(obj);

            Store.PermittedStructureLinks.Remove(key);
        }

        private bool CanDeletePermittedLinkTargetType(object item) => true;

        private void DeletePermittedLinkBidirectionalType(object item)
        {
            long ID;
            try
            {
                ID = System.Convert.ToInt64(item);
            }
            catch
            {
                Trace.WriteLine(string.Format("Could not convert parameter to ID {0}", item));
                return;
            }

            PermittedStructureLinkKey key = new(Model.ID, ID, true);
            var obj = Store.PermittedStructureLinks.GetObjectByID(key, false);
            if (NewPermits.Contains(obj))
                NewPermits.Remove(obj);

            Store.PermittedStructureLinks.Remove(key);
        }

        private bool CanDeletePermittedLinkBidirectionalType(object item) => true;

        #endregion

        private static long ParamterToStructureTypeID(object item)
        {
            long ID;

            if (item is StructureTypeObj stype)
            {
                ID = stype.ID;
            }
            else
            {
                try
                {
                    ID = System.Convert.ToInt64(item);
                }
                catch
                {
                    Trace.WriteLine(string.Format("Could not convert parameter to ID {0}", item));
                    throw;
                }
            }

            return ID;
        }

        #region Add commands
        private void AddPermittedLinkSourceType(object item)
        {
            long ID = ParamterToStructureTypeID(item);

            PermittedStructureLinkObj key = new(ID, Model.ID, false);
            NewPermits.Add(key);
            Store.PermittedStructureLinks.Add(key);
        }

        private bool CanAddPermittedLinkSourceType(object item)
        {
            long ID = ParamterToStructureTypeID(item);
            return Model.PermittedLinkSourceTypes.Contains(ID) == false;
        }

        private void AddPermittedLinkTargetType(object item)
        {
            long ID = ParamterToStructureTypeID(item);

            PermittedStructureLinkObj key = new(Model.ID, ID, false);
            NewPermits.Add(key);
            Store.PermittedStructureLinks.Add(key);
        }

        private bool CanAddPermittedLinkTargetType(object item)
        {
            long ID = ParamterToStructureTypeID(item);
            return Model.PermittedLinkTargetTypes.Contains(ID) == false;
        }

        private void AddPermittedLinkBidirectionalType(object item)
        {
            long ID = ParamterToStructureTypeID(item);

            PermittedStructureLinkObj key = new(Model.ID, ID, true);
            NewPermits.Add(key);
            Store.PermittedStructureLinks.Add(key);
        }

        #endregion

        private bool CanAddPermittedLinkBidirectionalType(object item)
        {
            long ID = ParamterToStructureTypeID(item);
            return Model.PermittedLinkBidirectionalTypes.Contains(ID) == false;
        }

        private bool CanSaveModel(object item)
        {
            return true;
        }

        private void SaveModel(object item) => SaveAllPending();

        /// <summary>
        /// What Apply in the F7 structure type manager saves, also used when that window is closed with Save: every
        /// changed structure type (not only the selected one), then every pending permitted link change (added links
        /// are INSERT, removed links DELETE). Links are saved even when no link was added, so a delete-only Apply
        /// reaches the server. Whatever was not saved stays pending.
        /// </summary>
        /// <returns>
        /// False when the structure type save failed; that store does not throw, it records the cause in
        /// <c>Store.StructureTypes.LastSaveFault</c>. The link save throws what its store throws.
        /// </returns>
        public static bool SaveAllPending()
        {
            bool typesSaved = Store.StructureTypes.Save();
            Store.PermittedStructureLinks.Save();
            return typesSaved;
        }

        /// <summary>
        /// What No does when the F7 structure type manager is closed with unsaved edits (review q001272): link rule
        /// changes are undone first (they also mark their structure types changed), then every changed structure type
        /// is reloaded from the server. A type that cannot be reloaded (no connection) stays pending.
        /// </summary>
        /// <returns>How many changes are still pending afterwards; 0 when everything was discarded.</returns>
        public static int DiscardAllPending()
        {
            Store.PermittedStructureLinks.DiscardPendingChanges();
            foreach (long id in Store.StructureTypes.PendingChangeKeys)
                Store.StructureTypes.GetObjectByID(id, AskServer: true, ForceRefreshFromServer: true);

            return Store.StructureTypes.PendingChangeCount + Store.PermittedStructureLinks.PendingChangeCount;
        }

        private bool CanRestoreModel(object item) => Model.DBAction != AnnotationService.Types.DBACTION.NONE;

        private void RestoreModel(object item) => Store.StructureTypes.GetObjectByID(Model.ID, AskServer: true, ForceRefreshFromServer: true);
    }
}
