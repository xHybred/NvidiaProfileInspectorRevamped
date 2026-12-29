namespace nvidiaProfileInspector.UI.ViewModels
{
    using System.Collections.Generic;
    using System.Collections.ObjectModel;
    using System.Collections.Specialized;
    using System.ComponentModel;
    using System.Linq;

    /// <summary>
    /// ObservableCollection that can swap its entire content with a single Reset notification,
    /// avoiding per-item CollectionChanged handling when the settings view is rebuilt.
    /// </summary>
    public class BulkObservableCollection<T> : ObservableCollection<T>
    {
        private const int MaxSingleChanges = 200;

        public void ReplaceAll(IEnumerable<T> items)
        {
            Items.Clear();
            if (items != null)
            {
                foreach (var item in items)
                    Items.Add(item);
            }

            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }

        /// <summary>
        /// Raises events only for the items that differ, so a bound list keeps the rows of all others.
        /// </summary>
        public void UpdateTo(IReadOnlyList<T> items)
        {
            var kept = new HashSet<T>(items);
            kept.IntersectWith(Items);

            var changes = Count + items.Count - 2 * kept.Count;
            if (changes == 0 && Items.SequenceEqual(items))
                return;

            if (kept.Count == 0 || changes > MaxSingleChanges || !Items.Where(kept.Contains).SequenceEqual(items.Where(kept.Contains)))
            {
                ReplaceAll(items);
                return;
            }

            for (int i = Count - 1; i >= 0; i--)
            {
                if (!kept.Contains(Items[i]))
                    RemoveAt(i);
            }

            for (int i = 0; i < items.Count; i++)
            {
                if (!kept.Contains(items[i]))
                    Insert(i, items[i]);
            }
        }
    }
}
