namespace Logazmic.Controls
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.ComponentModel;
    using System.Linq;
    using System.Runtime.CompilerServices;
    using System.Windows;
    using System.Windows.Controls;
    using System.Windows.Controls.Primitives;
    using System.Windows.Data;
    using System.Windows.Input;
    using System.Windows.Media;
    using System.Windows.Threading;

    public static class DataGridBehavior
    {
        class DataGridInfo
        {
            public DataGridInfo(NotifyCollectionChangedEventHandler handler, DispatcherTimer timer)
            {
                Handler = handler;
                Timer = timer;
            }

            public NotifyCollectionChangedEventHandler Handler { get; set; }
            public DispatcherTimer Timer { get; set; }
        }
        public static readonly DependencyProperty AutoscrollProperty = DependencyProperty.RegisterAttached(
            "Autoscroll", typeof(bool), typeof(DataGridBehavior), new PropertyMetadata(default(bool), AutoscrollChangedCallback));

        private static readonly Dictionary<DataGrid, DataGridInfo> InfoDict = new Dictionary<DataGrid, DataGridInfo>();

        private static void AutoscrollChangedCallback(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs args)
        {
            var dataGrid = dependencyObject as DataGrid;
            if (dataGrid == null)
            {
                throw new InvalidOperationException("Dependency object is not DataGrid.");
            }

            if ((bool)args.NewValue)
            {
                Subscribe(dataGrid);
                dataGrid.Unloaded += DataGridOnUnloaded;
                dataGrid.Loaded += DataGridOnLoaded;
            }
            else
            {   
                Unsubscribe(dataGrid);
            dataGrid.Unloaded -= DataGridOnUnloaded;
            dataGrid.Loaded -= DataGridOnLoaded;
            }
        }

        private static void Subscribe(DataGrid dataGrid)
        {
            if (InfoDict.ContainsKey(dataGrid))
                return;

            var timer = new DispatcherTimer(DispatcherPriority.Background);
            var handler = new NotifyCollectionChangedEventHandler((sender, eventArgs) => timer.Start());

            InfoDict.Add(dataGrid, new DataGridInfo(handler, timer));

            timer.Tick += (sender, args) => ScrollToEnd(dataGrid);
            ((INotifyCollectionChanged)dataGrid.Items).CollectionChanged += handler;
            
            timer.Start();
        }

        private static void Unsubscribe(DataGrid dataGrid)
        {
            DataGridInfo info;
            if (InfoDict.TryGetValue(dataGrid, out info))
            {
                ((INotifyCollectionChanged)dataGrid.Items).CollectionChanged -= info.Handler;
                InfoDict.Remove(dataGrid);

                info.Timer.Stop();
            }
        }

        private static void DataGridOnLoaded(object sender, RoutedEventArgs routedEventArgs)
        {
            var dataGrid = (DataGrid)sender;
            if (GetAutoscroll(dataGrid))
            {
                Subscribe(dataGrid);
            }
        }

        private static void DataGridOnUnloaded(object sender, RoutedEventArgs routedEventArgs)
        {
            var dataGrid = (DataGrid)sender;
            if (GetAutoscroll(dataGrid))
            {   
                Unsubscribe(dataGrid);
            }
        }

        private static void ScrollToEnd(DataGrid datagrid)
        {
            InfoDict[datagrid].Timer.Stop();

            if (datagrid.Items.Count == 0)
            {
                return;
            }
            datagrid.ScrollIntoView(datagrid.Items[datagrid.Items.Count - 1]);
        }

        public static void SetAutoscroll(DependencyObject element, bool value)
        {
            element.SetValue(AutoscrollProperty, value);
        }

        public static bool GetAutoscroll(DependencyObject element)
        {
            return (bool)element.GetValue(AutoscrollProperty);
        }

        #region HideableColumns

        private static readonly ConditionalWeakTable<DataGrid, ContextMenu> ColumnsMenus =
            new ConditionalWeakTable<DataGrid, ContextMenu>();

        /// <summary>
        /// When true, right-clicking anywhere in the column header strip (blank area after the last
        /// header included) opens a menu with a checkable item per column to hide/show it, plus
        /// "Show all columns". The last visible column cannot be hidden (its item is greyed out) so
        /// a header strip to right-click is always there; rows and the grid body do not open the
        /// menu. State is per grid instance and not persisted.
        /// </summary>
        /// <summary>
        /// Raised on the DataGrid when hiding a column cleared that column's explicit sort, so the
        /// view can restore its default order (the sequence-sort branch's LogPaneView re-applies
        /// ApplyDefaultOrder); on this branch nothing listens and the clear alone is final.
        /// </summary>
        public static readonly RoutedEvent ColumnVisibilityChangedEvent = EventManager.RegisterRoutedEvent(
            "ColumnVisibilityChanged", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(DataGridBehavior));

        public static readonly DependencyProperty HideableColumnsProperty = DependencyProperty.RegisterAttached(
            "HideableColumns", typeof(bool), typeof(DataGridBehavior), new PropertyMetadata(default(bool), HideableColumnsChangedCallback));

        private static void HideableColumnsChangedCallback(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs args)
        {
            var dataGrid = dependencyObject as DataGrid;
            if (dataGrid == null)
            {
                throw new InvalidOperationException("Dependency object is not DataGrid.");
            }

            if ((bool)args.NewValue)
            {
                dataGrid.Loaded += HideableColumnsOnLoaded;
                dataGrid.PreviewMouseRightButtonUp += HideableColumnsOnRightButtonUp;
            }
            else
            {
                dataGrid.Loaded -= HideableColumnsOnLoaded;
                dataGrid.PreviewMouseRightButtonUp -= HideableColumnsOnRightButtonUp;
                dataGrid.ContextMenu = null;

                ContextMenu menu;
                if (ColumnsMenus.TryGetValue(dataGrid, out menu))
                    ColumnsMenus.Remove(dataGrid);
            }
        }

        /// <summary>
        /// The attached property is set while parsing XAML, before DataGrid.Columns is populated,
        /// so the menu is built once on first load instead.
        /// </summary>
        private static void HideableColumnsOnLoaded(object sender, RoutedEventArgs routedEventArgs)
        {
            var dataGrid = (DataGrid)sender;
            if (ColumnsMenus.TryGetValue(dataGrid, out _))
                return;
            ColumnsMenus.Add(dataGrid, BuildColumnsMenu(dataGrid));
        }

        /// <summary>
        /// Opens the menu when a right-click is released anywhere in the column header strip,
        /// including the blank area after the last header. The menu is opened explicitly, not armed
        /// via ContextMenuService: header containers are regenerated as columns get hidden, and a
        /// reused popup whose placement target was a collapsed header silently refuses to open
        /// again. Re-targeting on every open keeps it alive, and marking the event handled stops
        /// WPF's native context-menu logic from double-opening. Rows/body sit in a different
        /// presenter, so they never open the menu.
        /// </summary>
        private static void HideableColumnsOnRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            var dataGrid = (DataGrid)sender;
            ContextMenu menu;
            if (!ColumnsMenus.TryGetValue(dataGrid, out menu))
                return;

            var source = e.OriginalSource as DependencyObject;
            var target = (DependencyObject)FindAncestor<DataGridColumnHeader>(source)
                         ?? FindAncestor<DataGridColumnHeadersPresenter>(source)
                         ?? (IsInHeaderStrip(dataGrid, e.GetPosition(dataGrid)) ? (DependencyObject)dataGrid : null);
            if (target == null)
                return;

            e.Handled = true;
            menu.PlacementTarget = (UIElement)target;
            menu.Placement = PlacementMode.MousePoint;
            menu.IsOpen = true;
        }

        private static ContextMenu BuildColumnsMenu(DataGrid dataGrid)
        {
            var menu = new ContextMenu();

            // Re-sync check marks and enabled state whenever the menu opens, not just at build time.
            menu.Opened += (sender, args) => SyncMenuChecks(dataGrid, menu);

            foreach (var column in dataGrid.Columns)
            {
                var menuColumn = column;
                var menuItem = new MenuItem
                {
                    Header = GetColumnTitle(column),
                    IsCheckable = true,
                    IsChecked = column.Visibility == Visibility.Visible,
                    Tag = column
                };
                menuItem.Checked += (sender, args) => menuColumn.Visibility = Visibility.Visible;
                menuItem.Unchecked += (sender, args) =>
                {
                    if (GetVisibleColumnCount(dataGrid) <= 1)
                    {
                        // normally impossible, the item is greyed out; keep the grid non-empty
                        menuItem.IsChecked = true;
                        return;
                    }
                    menuColumn.Visibility = Visibility.Collapsed;
                    ClearColumnSort(dataGrid, menuColumn);
                };
                menu.Items.Add(menuItem);
            }

            menu.Items.Add(new Separator());
            var showAllItem = new MenuItem { Header = "Show all columns" };
            showAllItem.Click += (sender, args) =>
            {
                foreach (var column in dataGrid.Columns)
                    column.Visibility = Visibility.Visible;
            };
            menu.Items.Add(showAllItem);

            return menu;
        }

        private static void SyncMenuChecks(DataGrid dataGrid, ContextMenu menu)
        {
            var visibleCount = GetVisibleColumnCount(dataGrid);
            foreach (var item in menu.Items.OfType<MenuItem>())
            {
                var column = item.Tag as DataGridColumn;
                if (column == null)
                    continue;

                var visible = column.Visibility == Visibility.Visible;
                item.IsChecked = visible;
                // greys out the item of the only visible column: hiding it would leave an empty grid
                item.IsEnabled = !visible || visibleCount > 1;
            }
        }

        private static int GetVisibleColumnCount(DataGrid dataGrid)
        {
            int count = 0;
            foreach (var column in dataGrid.Columns)
            {
                if (column.Visibility == Visibility.Visible)
                    count++;
            }
            return count;
        }

        private static string GetColumnTitle(DataGridColumn column)
        {
            var header = column.Header as string;
            return string.IsNullOrEmpty(header) ? "(column)" : header;
        }

        /// <summary>
        /// A hidden column would otherwise silently keep sorting the rows with no glyph to notice,
        /// so drop its sort when it gets hidden. Only an explicit header-click sort is ours to
        /// clear: the sequence-sort branch's default order (OrderBySequence) lives purely in sort
        /// descriptions without any column SortDirection, and hiding Seq must leave it intact.
        /// </summary>
        private static void ClearColumnSort(DataGrid dataGrid, DataGridColumn column)
        {
            if (column.SortDirection == null)
                return;

            column.SortDirection = null;
            dataGrid.RaiseEvent(new RoutedEventArgs(ColumnVisibilityChangedEvent, dataGrid));

            if (dataGrid.ItemsSource == null || string.IsNullOrEmpty(column.SortMemberPath))
                return;

            var view = dataGrid.ItemsSource as ICollectionView
                       ?? CollectionViewSource.GetDefaultView(dataGrid.ItemsSource);
            if (view == null || !view.CanSort)
                return;

            var stale = view.SortDescriptions
                .Where(d => d.PropertyName == column.SortMemberPath)
                .ToList();
            if (stale.Count == 0)
                return;

            using (view.DeferRefresh())
            {
                foreach (var description in stale)
                    view.SortDescriptions.Remove(description);
            }
        }

        private static T FindAncestor<T>(DependencyObject source) where T : DependencyObject
        {
            while (source != null)
            {
                if (source is T)
                    return (T)source;
                source = source is Visual
                    ? VisualTreeHelper.GetParent(source)
                    : LogicalTreeHelper.GetParent(source);
            }
            return null;
        }

        /// <summary>
        /// Whether the point (in data grid coordinates) falls inside the column header strip.
        /// The blank area after the last header is not reliably a hit-testable element, so the
        /// header band is also matched geometrically.
        /// </summary>
        private static bool IsInHeaderStrip(DataGrid dataGrid, Point point)
        {
            var presenter = FindVisualChild<DataGridColumnHeadersPresenter>(dataGrid);
            if (presenter == null || presenter.ActualWidth <= 0 || presenter.ActualHeight <= 0)
                return false;

            var topLeft = presenter.TranslatePoint(new Point(0, 0), dataGrid);
            var bounds = new Rect(topLeft, new Size(presenter.ActualWidth, presenter.ActualHeight));
            return bounds.Contains(point);
        }

        private static T FindVisualChild<T>(DependencyObject root) where T : DependencyObject
        {
            var queue = new Queue<DependencyObject>();
            queue.Enqueue(root);
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                var count = VisualTreeHelper.GetChildrenCount(current);
                for (var i = 0; i < count; i++)
                {
                    var child = VisualTreeHelper.GetChild(current, i);
                    if (child is T)
                        return (T)child;
                    queue.Enqueue(child);
                }
            }
            return null;
        }

        public static void SetHideableColumns(DependencyObject element, bool value)
        {
            element.SetValue(HideableColumnsProperty, value);
        }

        public static bool GetHideableColumns(DependencyObject element)
        {
            return (bool)element.GetValue(HideableColumnsProperty);
        }

        public static void AddColumnVisibilityChangedHandler(DependencyObject element, RoutedEventHandler handler)
        {
            ((UIElement)element).AddHandler(ColumnVisibilityChangedEvent, handler);
        }

        public static void RemoveColumnVisibilityChangedHandler(DependencyObject element, RoutedEventHandler handler)
        {
            ((UIElement)element).RemoveHandler(ColumnVisibilityChangedEvent, handler);
        }

        #endregion
    }
}
