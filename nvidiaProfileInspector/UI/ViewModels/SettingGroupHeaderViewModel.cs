namespace nvidiaProfileInspector.UI.ViewModels
{
    using System;
    using System.Text.RegularExpressions;

    /// <summary>
    /// Header row for a settings group in the flattened settings list. The settings list is
    /// rendered without WPF CollectionView grouping (hierarchical group virtualization is slow
    /// and breaks container recycling), so group headers are plain items in the flat list.
    /// </summary>
    public class SettingGroupHeaderViewModel : ViewModelBase
    {
        public const string FavoritesKey = "⭐ Favorites";

        private readonly Action<SettingGroupHeaderViewModel> _onExpandedChanged;
        private bool _isExpanded;

        public SettingGroupHeaderViewModel(string name, bool isExpanded, Action<SettingGroupHeaderViewModel> onExpandedChanged)
        {
            Name = name ?? "";
            _isExpanded = isExpanded;
            _onExpandedChanged = onExpandedChanged;
        }

        public string Name { get; }

        // Group names carry a "01 - " prefix that only controls their order.
        public string Title =>
            Name.Length == 0 ? "Other" :
            Name == FavoritesKey ? "Favorites" : Regex.Replace(Name, @"^\d+\s*-\s*", "");

        public string CountText => Count == 1 ? "1 setting" : $"{Count} settings";

        public int Count
        {
            get => _count;
            set => SetProperty(ref _count, value, nameof(Count));
        }
        private int _count;

        public int ModifiedCount
        {
            get => _modifiedCount;
            set
            {
                if (SetProperty(ref _modifiedCount, value, nameof(ModifiedCount)))
                    OnPropertyChanged(nameof(HasModifiedChanges));
            }
        }
        private int _modifiedCount;

        public bool HasModifiedChanges => ModifiedCount > 0;

        // Discriminators for the shared item container style; SettingItemViewModel exposes the
        // same properties so style triggers bind cleanly on either item type.
        public bool IsGroupHeader => true;
        public bool IsModified => false;

        public bool IsExpanded
        {
            get => _isExpanded;
            set
            {
                if (SetProperty(ref _isExpanded, value, nameof(IsExpanded)))
                    _onExpandedChanged?.Invoke(this);
            }
        }
    }
}
