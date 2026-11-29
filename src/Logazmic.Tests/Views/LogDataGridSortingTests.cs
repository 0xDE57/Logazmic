using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows.Data;
using Logazmic.Core.Log;
using NUnit.Framework;

namespace Logazmic.Tests.Views
{
    /// <summary>
    /// Regression tests for the three-state column sorting contract used by
    /// <c>LogPaneView.OnLogDataGridSorting</c> (ascending -> descending -> unsorted).
    /// These exercise the WPF <see cref="ICollectionView"/> semantics the handler relies on,
    /// without needing a DataGrid or an STA thread.
    /// </summary>
    [TestFixture]
    public class LogDataGridSortingTests
    {
        private static ObservableCollection<LogMessage> CreateMessages()
        {
            // Note: "bravo" and "delta" share a timestamp on purpose - the unsorted state
            // must restore their original relative order, which re-sorting cannot guarantee.
            return new ObservableCollection<LogMessage>
            {
                new LogMessage { Message = "alpha",   TimeStamp = new DateTime(2026, 1, 3) },
                new LogMessage { Message = "bravo",   TimeStamp = new DateTime(2026, 1, 1) },
                new LogMessage { Message = "charlie", TimeStamp = new DateTime(2026, 1, 2) },
                new LogMessage { Message = "delta",   TimeStamp = new DateTime(2026, 1, 1) },
            };
        }

        private static List<string> ViewedMessages(ICollectionView view)
        {
            return view.Cast<LogMessage>().Select(m => m.Message).ToList();
        }

        /// <summary>
        /// Mirrors the DeferRefresh(Clear + optional Add) block of the Sorting handler.
        /// </summary>
        private static void ApplySort(ICollectionView view, string propertyName, ListSortDirection? direction)
        {
            using (view.DeferRefresh())
            {
                view.SortDescriptions.Clear();
                if (direction.HasValue)
                {
                    view.SortDescriptions.Add(new SortDescription(propertyName, direction.Value));
                }
            }
        }

        [Test]
        public void DefaultViewOfItemsSourceThatIsAlreadyAView_ReturnsSameViewInstance()
        {
            // The grid's ItemsSource is bound to CollectionViewSource.View (already a view).
            // The handler mutates SortDescriptions on CollectionViewSource.GetDefaultView(ItemsSource);
            // that is only correct because WPF returns the very same view, not a wrapper.
            var messages = CreateMessages();
            var view = CollectionViewSource.GetDefaultView(messages);

            Assert.That(ReferenceEquals(view, CollectionViewSource.GetDefaultView(view)), Is.True);
        }

        [Test]
        public void AscendingDescendingUnsorted_CycleRestoresOriginalArrivalOrder()
        {
            var messages = CreateMessages();
            var view = CollectionViewSource.GetDefaultView(messages);

            var originalOrder = ViewedMessages(view);
            Assert.That(originalOrder, Is.EqualTo(new[] { "alpha", "bravo", "charlie", "delta" }));

            ApplySort(view, nameof(LogMessage.TimeStamp), ListSortDirection.Ascending);
            Assert.That(ViewedMessages(view), Is.EqualTo(new[] { "bravo", "delta", "charlie", "alpha" }));

            ApplySort(view, nameof(LogMessage.TimeStamp), ListSortDirection.Descending);
            Assert.That(ViewedMessages(view), Is.EqualTo(new[] { "alpha", "charlie", "bravo", "delta" }));

            // Unsorted state: tied timestamps (bravo/delta) must come back in arrival order.
            ApplySort(view, nameof(LogMessage.TimeStamp), null);
            Assert.That(ViewedMessages(view), Is.EqualTo(originalOrder));
        }

        [Test]
        public void Sorting_DoesNotReorderSourceCollection()
        {
            var messages = CreateMessages();
            var view = CollectionViewSource.GetDefaultView(messages);

            ApplySort(view, nameof(LogMessage.TimeStamp), ListSortDirection.Descending);

            Assert.That(messages.Select(m => m.Message),
                Is.EqualTo(new[] { "alpha", "bravo", "charlie", "delta" }),
                "The view must sort a copy; the source collection keeps arrival order so unsorting can restore it.");
        }

        [Test]
        public void Unsorted_WithActiveFilter_KeepsSourceOrderOfShownItems()
        {
            var messages = CreateMessages();
            var view = CollectionViewSource.GetDefaultView(messages);
            view.Filter = o => ((LogMessage)o).Message != "bravo";

            ApplySort(view, nameof(LogMessage.TimeStamp), ListSortDirection.Ascending);
            Assert.That(ViewedMessages(view), Is.EqualTo(new[] { "delta", "charlie", "alpha" }));

            ApplySort(view, nameof(LogMessage.TimeStamp), null);
            Assert.That(ViewedMessages(view), Is.EqualTo(new[] { "alpha", "charlie", "delta" }),
                "Filtering must not reorder the items it keeps once sorting is cleared.");
        }

        [Test]
        public void DeferRefresh_CoalescesClearAndAddIntoSingleViewReset()
        {
            var messages = CreateMessages();
            var view = CollectionViewSource.GetDefaultView(messages);
            ApplySort(view, nameof(LogMessage.TimeStamp), ListSortDirection.Ascending);

            var resets = 0;
            ((INotifyCollectionChanged)view).CollectionChanged += (_, e) =>
            {
                if (e.Action == NotifyCollectionChangedAction.Reset) resets++;
            };

            // Un-deferred: Clear and Add each trigger their own full refresh -> 2 resets.
            view.SortDescriptions.Clear();
            view.SortDescriptions.Add(new SortDescription(nameof(LogMessage.TimeStamp), ListSortDirection.Descending));
            Assert.That(resets, Is.EqualTo(2));

            // Deferred (what the handler does): exactly one full refresh -> 1 reset.
            resets = 0;
            ApplySort(view, nameof(LogMessage.TimeStamp), null);
            Assert.That(resets, Is.EqualTo(1),
                "DeferRefresh must collapse Clear + Add into a single refresh; more means wasted re-sorts.");
        }
    }
}
