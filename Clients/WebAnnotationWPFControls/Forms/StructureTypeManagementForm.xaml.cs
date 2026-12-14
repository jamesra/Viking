using Viking.AnnotationServiceTypes.Interfaces;
using Annotation.ViewModels;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WebAnnotationModel;

namespace WebAnnotation.WPF.Forms
{
    /// <summary>
    /// Interaction logic for StructureTypeManagementForm.xaml
    /// </summary>
    public partial class StructureTypeManagementForm : Window
    {
        private readonly Func<StructureTypeObj> createNewType;
        private readonly string volumeName;

        /// <summary>True when the user may change structure types (the server's write right); false makes them read-only.</summary>
        public bool CanEditTypes { get; }

        /// <summary>True when the user may change link rules (the server's review right); false makes them read-only.</summary>
        public bool CanEditLinkRules { get; }

        /// <summary>The negation of <see cref="CanEditTypes"/>, for the text boxes' IsReadOnly.</summary>
        public bool TypesReadOnly => !CanEditTypes;

        /// <summary>
        /// Whether the user may change a given type: reviewers and the type's creator (review q001403/q001984). Supplied by
        /// the host, which knows the user and their rights.
        /// </summary>
        private readonly Func<StructureTypeObj, bool> mayEditType;

        public static readonly DependencyProperty CanEditSelectedTypeProperty = DependencyProperty.Register(
            nameof(CanEditSelectedType), typeof(bool), typeof(StructureTypeManagementForm), new PropertyMetadata(false));

        /// <summary>True when the type selected in the tree may be changed; the detail fields bind to it.</summary>
        public bool CanEditSelectedType
        {
            get => (bool)GetValue(CanEditSelectedTypeProperty);
            private set
            {
                SetValue(CanEditSelectedTypeProperty, value);
                SetValue(SelectedTypeReadOnlyProperty, !value);
            }
        }

        public static readonly DependencyProperty SelectedTypeReadOnlyProperty = DependencyProperty.Register(
            nameof(SelectedTypeReadOnly), typeof(bool), typeof(StructureTypeManagementForm), new PropertyMetadata(true));

        /// <summary>The negation of <see cref="CanEditSelectedType"/>, for the text boxes' IsReadOnly.</summary>
        public bool SelectedTypeReadOnly => (bool)GetValue(SelectedTypeReadOnlyProperty);

        /// <summary>Apply is enabled when anything here may be changed.</summary>
        public bool CanEditAny => CanEditTypes || CanEditLinkRules;

        /// <summary>Creates the window; the host sets <see cref="FrameworkElement.DataContext"/> to the structure type store.</summary>
        /// <param name="createNewType">
        /// Runs the host's create-structure-type flow for a root type when the user clicks Create New Type, and returns
        /// the type the server created, or null when nothing was created. This library cannot reach the WinForms
        /// properties dialog that flow shows, so the host supplies it.
        /// </param>
        /// <param name="canEditTypes">Whether the user may change structure types (review q001272).</param>
        /// <param name="canEditLinkRules">Whether the user may change link rules (review q001272).</param>
        /// <param name="volumeName">The open volume, named in the question Apply asks.</param>
        /// <param name="mayEditType">
        /// Whether the user may change a given existing type (reviewers and its creator, review q001984); null allows every
        /// type when <paramref name="canEditTypes"/> is set.
        /// </param>
        public StructureTypeManagementForm(Func<StructureTypeObj> createNewType, bool canEditTypes, bool canEditLinkRules, string volumeName,
            Func<StructureTypeObj, bool> mayEditType = null)
        {
            this.createNewType = createNewType ?? throw new ArgumentNullException(nameof(createNewType));
            this.mayEditType = mayEditType;
            CanEditTypes = canEditTypes;
            CanEditLinkRules = canEditLinkRules;
            this.volumeName = volumeName;
            InitializeComponent();
            ReadOnlyNote.Text = StructureTypeManagerClosePrompt.ReadOnlyNote(canEditTypes, canEditLinkRules);
            ReadOnlyNote.Visibility = ReadOnlyNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            /*
            ListPermittedBidirectional.Items.Filter = new Predicate<object>(o => FilterBidirectional(StructureTypeDetailsTabControl.DataContext, o as IPermittedStructureLinkReadOnly));
            ListPermittedInputs.Items.Filter = new Predicate<object>(o => FilterInputs(StructureTypeDetailsTabControl.DataContext, o as IPermittedStructureLinkReadOnly));
            ListPermittedOutputs.Items.Filter = new Predicate<object>(o => FilterOutputs(StructureTypeDetailsTabControl.DataContext, o as IPermittedStructureLinkReadOnly));
            */
            this.Loaded += this.OnLoaded;
            this.Closing += this.OnClosing;

            System.Diagnostics.Debug.Assert(ListPermittedBidirectional.Items.CanFilter, "Collection view does not support required filtering");
        }

        public void OnLoaded(object sender, EventArgs e)
        {
            /*
            CollectionView PermittedSourceTypesCollection = CollectionViewSource.GetDefaultView(ListPermittedInputs.ItemsSource) as CollectionView;
            CollectionView PermittedTargetTypesCollection = CollectionViewSource.GetDefaultView(ListPermittedOutputs.ItemsSource) as CollectionView;
            CollectionView PermittedBidirectionalTypesCollection = CollectionViewSource.GetDefaultView(ListPermittedBidirectional.ItemsSource) as CollectionView;

            PermittedSourceTypesCollection.Filter = new Predicate<object>(o => FilterInputs(StructureTypeDetailsTabControl.DataContext, o as IPermittedStructureLinkReadOnly));
            PermittedTargetTypesCollection.Filter = new Predicate<object>(o => FilterOutputs(StructureTypeDetailsTabControl.DataContext, o as IPermittedStructureLinkReadOnly));
            PermittedBidirectionalTypesCollection.Filter = new Predicate<object>(o => FilterBidirectional(StructureTypeDetailsTabControl.DataContext, o as IPermittedStructureLinkReadOnly));
            */
        }


        /// <summary>
        /// Apply: asks first, because the structure type list is shared by everyone on the volume (review q001272),
        /// then saves every pending structure type and link rule change.
        /// </summary>
        private void OnApply(object sender, RoutedEventArgs e)
        {
            CommitFocusedTextBox();

            string question = StructureTypeManagerClosePrompt.ApplyQuestion(Store.StructureTypes.PendingChangeCount,
                                                                            Store.PermittedStructureLinks.PendingChangeCount,
                                                                            volumeName);
            if (question is null ||
                MessageBox.Show(this, question, Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            string failure = StructureTypeManagerClosePrompt.SaveFailureMessage(StructureTypeObjViewModel.SaveAllPending,
                                                                                () => Store.StructureTypes.LastSaveFault);
            if (failure is not null)
                MessageBox.Show(this, failure, Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }

        /// <summary>
        /// The General tab's text boxes update the type on lost focus, and clicking X or Apply does not always move
        /// focus, so the edit being typed would otherwise be neither counted nor saved.
        /// </summary>
        private static void CommitFocusedTextBox()
        {
            if (Keyboard.FocusedElement is TextBox focused)
                focused.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        }

        /// <summary>
        /// Title-bar X or Alt+F4 while structure type or link rule edits are pending: asks whether to save them (as
        /// Apply does) or discard them. A failed save, or a discard that could not reach the server, shows why and
        /// keeps the window open with the edits still pending.
        /// </summary>
        private void OnClosing(object sender, CancelEventArgs e)
        {
            CommitFocusedTextBox();

            string question = StructureTypeManagerClosePrompt.Question(Store.StructureTypes.PendingChangeCount,
                                                                       Store.PermittedStructureLinks.PendingChangeCount);
            if (question is null)
                return;

            if (MessageBox.Show(this, question, Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                string notDiscarded = StructureTypeManagerClosePrompt.DiscardFailureMessage(StructureTypeObjViewModel.DiscardAllPending());
                if (notDiscarded is null)
                    return;

                MessageBox.Show(this, notDiscarded, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                e.Cancel = true;
                return;
            }

            string failure = StructureTypeManagerClosePrompt.SaveFailureMessage(StructureTypeObjViewModel.SaveAllPending,
                                                                                () => Store.StructureTypes.LastSaveFault);
            if (failure is null)
                return;

            MessageBox.Show(this, failure, Title, MessageBoxButton.OK, MessageBoxImage.Error);
            e.Cancel = true;
        }

        private void StructureTypesTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            Trace.WriteLine(string.Format("Selected TreeViewItem {1} -> {0}", e.NewValue, e.OldValue));

            StructureTypeObj selected = e.NewValue as StructureTypeObj;
            CanEditSelectedType = StructureTypeManagerClosePrompt.MayEditType(CanEditTypes, selected is null || mayEditType is null || mayEditType(selected));
            ReadOnlyNote.Text = StructureTypeManagerClosePrompt.ReadOnlyNote(CanEditTypes, CanEditLinkRules,
                CanEditTypes && !CanEditSelectedType ? selected?.Username : null);
            ReadOnlyNote.Visibility = ReadOnlyNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void StructureTypeTreeItem_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                FrameworkElement element = sender as FrameworkElement;
                DataObject data = new(element.DataContext);
                data.SetData(typeof(IStructureTypeReadOnly), element.DataContext);
                DragDrop.DoDragDrop(element, data, DragDropEffects.Link);
                e.Handled = true;
            }
        }

        private void StructureTypeTreeItem_MouseDown(object sender, MouseButtonEventArgs e) => e.Handled = e.ChangedButton == MouseButton.Left;

        private void StructureTypeTreeItem_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left && e.OriginalSource is Visual source)
            {
                ContentControl control = (ContentControl)sender;
                DependencyObject parent = control;
                while (parent is not TreeViewItem)
                {
                    parent = VisualTreeHelper.GetParent(parent);
                    if (parent is null)
                        return;
                }

                try
                {
                    TreeViewItem item = parent as TreeViewItem;
                    item.IsSelected = true;
                }
                catch (Exception exp)
                {
                    Trace.WriteLine($"{exp}");
                }
            }
        }

        private void OnCreateNewType(object sender, RoutedEventArgs e)
        {
            StructureTypeObj created = createNewType();
            if (created is null)
                return;

            // The tree's root items rebind from the store's RootObjects notification, but their containers are generated
            // in the next layout pass; select after it.
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => SelectRootType(created.ID)));
        }

        /// <summary>Selects and scrolls to the root type with this ID; does nothing when the tree does not show it.</summary>
        private void SelectRootType(long id)
        {
            foreach (object item in StructureTypesTree.Items)
            {
                if (item is StructureTypeObj type && type.ID == id &&
                    StructureTypesTree.ItemContainerGenerator.ContainerFromItem(item) is TreeViewItem container)
                {
                    container.IsSelected = true;
                    container.BringIntoView();
                    return;
                }
            }
        }

        private void OnChooseColor(object sender, RoutedEventArgs e)
        {

        }

        private void On_Drop_ParentStructure(object sender, DragEventArgs e)
        {
            if (CanEditSelectedType && e.Data.GetData(typeof(StructureTypeObj)) is StructureTypeObj newParent)
            {
                if (this.StructureTypeDetailsTabControl.DataContext is StructureTypeObjViewModel model)
                {
                    model.AssignParentCommand?.Execute(newParent);
                }
            }
        }
    }
}
