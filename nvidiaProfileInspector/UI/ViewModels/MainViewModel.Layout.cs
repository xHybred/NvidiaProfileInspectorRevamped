namespace nvidiaProfileInspector.UI.ViewModels
{
    using nvidiaProfileInspector.Common;
    using nvidiaProfileInspector.Common.Helper;
    using nvidiaProfileInspector.Common.Meta;
    using nvidiaProfileInspector.Native.NVAPI2;
    using System;
    using System.Collections.Generic;
    using System.Collections.ObjectModel;
    using System.Linq;
    using System.Windows;
    using System.Windows.Input;

    /// <summary>What the details panel shows for the selected setting.</summary>
    public sealed class SettingDetails
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public string Note { get; set; }
        public string Value { get; set; }
        public string ValueBeforeEdit { get; set; }
        public string GlobalValue { get; set; }
        public string NvidiaValue { get; set; }
        public string RawValue { get; set; }
        public string SettingId { get; set; }
        public string AlternateNames { get; set; }
        public bool CanReset { get; set; }
        public bool CanEditBits { get; set; }
        public string ResetToolTip { get; set; }
    }

    public partial class MainViewModel
    {
        private const double DetailsMinWindowWidth = 1040;

        private readonly Dictionary<uint, string> _descriptionCache = new Dictionary<uint, string>();
        private readonly HashSet<string> _groupsCollapsedInSearch = new HashSet<string>();
        private string _settingsView = "All";
        private bool _showHexColumn;
        private bool _isApplicationsPopupOpen;
        private DateTime _applicationsPopupClosedAt = DateTime.MinValue;
        private double _windowWidth = 1400;
        private SettingDetails _details;
        private string _detailsGlobalValue;
        private string _detailsNvidiaValue;

        public ICommand CloseDetailsCommand { get; private set; }
        public ICommand ShowDetailsCommand { get; private set; }
        public ICommand CopyTextCommand { get; private set; }
        public ICommand UseGlobalValueCommand { get; private set; }
        public ICommand ToggleApplicationsPopupCommand { get; private set; }

        public string CurrentProfileLabel => GetProfileLabel(_currentProfile);

        public string PendingChangesText => PendingChangesCount == 1 ? "1 unsaved change" : $"{PendingChangesCount} unsaved changes";

        /// <summary>Which settings are listed: "All", "Changed" (set by the user) or "Active" (set by anyone).</summary>
        public string SettingsView
        {
            get => _settingsView;
            set
            {
                if (value == null || !SetProperty(ref _settingsView, value, nameof(SettingsView)))
                    return;

                RebuildSettingsView();
                SaveFilterPreferences();
            }
        }

        public bool ShowHexColumn
        {
            get => _showHexColumn;
            set
            {
                if (!SetProperty(ref _showHexColumn, value, nameof(ShowHexColumn)))
                    return;

                OnPropertyChanged(nameof(HexColumnWidth));
                OnPropertyChanged(nameof(IsDetailsPanelVisible));
                OnPropertyChanged(nameof(CanShowDetailsPanel));
                SaveFilterPreferences();
            }
        }

        public double HexColumnWidth => ShowHexColumn ? 110 : 0;

        public double WindowWidth
        {
            get => _windowWidth;
            set
            {
                if (!SetProperty(ref _windowWidth, value, nameof(WindowWidth)))
                    return;

                OnPropertyChanged(nameof(ProfilePickerWidth));
                OnPropertyChanged(nameof(CanShowDetailsPanel));
                OnPropertyChanged(nameof(IsDetailsPanelVisible));
                UpdateVisibleApplications();
            }
        }

        public double ProfilePickerWidth => Math.Max(200, Math.Min(430, 200 + (_windowWidth - 900) * 0.4));

        public bool CanShowDetailsPanel => HasRoomForDetails && !ShowDescriptions;

        private bool HasRoomForDetails => _windowWidth >= DetailsMinWindowWidth + HexColumnWidth;

        public bool IsDetailsPanelVisible => HasRoomForDetails && ShowDescriptions;

        public SettingDetails Details
        {
            get => _details;
            private set => SetProperty(ref _details, value, nameof(Details));
        }

        public ObservableCollection<ApplicationItem> VisibleApplications { get; } = new ObservableCollection<ApplicationItem>();

        public int HiddenApplicationsCount => Applications.Count - VisibleApplications.Count;

        public bool HasHiddenApplications => HiddenApplicationsCount > 0;

        public bool IsApplicationsPopupOpen
        {
            get => _isApplicationsPopupOpen;
            set
            {
                if (SetProperty(ref _isApplicationsPopupOpen, value, nameof(IsApplicationsPopupOpen)) && !value)
                    _applicationsPopupClosedAt = DateTime.UtcNow;
            }
        }

        public bool CanUseGlobalValue =>
            _selectedSetting != null
            && !IsGlobalProfile
            && _detailsGlobalValue != null
            && _selectedSetting.SelectedValue != _detailsGlobalValue;

        public bool CanResetSelected => _selectedSetting != null && (_selectedSetting.IsModified || _selectedSetting.IsUserDefined);

        public string ResetSelectedText => _selectedSetting?.IsModified == true ? "Undo edit" : "Reset to default";

        public string FavoriteSelectedText => _selectedSetting?.IsFavorite == true ? "Remove from favorites" : "Add to favorites";

        private void InitializeLayoutCommands()
        {
            CloseDetailsCommand = new RelayCommand(_ => ShowDescriptions = false);
            ShowDetailsCommand = new RelayCommand(_ => ShowDescriptions = true);
            CopyTextCommand = new RelayCommand(param => CopySelectedText(param as string));
            UseGlobalValueCommand = new RelayCommand(_ =>
            {
                if (CanUseGlobalValue)
                    _selectedSetting.SelectedValue = _detailsGlobalValue;
            });
            ToggleApplicationsPopupCommand = new RelayCommand(_ =>
            {
                if (IsApplicationsPopupOpen)
                    IsApplicationsPopupOpen = false;
                else if ((DateTime.UtcNow - _applicationsPopupClosedAt).TotalMilliseconds > 300)
                    IsApplicationsPopupOpen = true;
            });
        }

        private void UpdateVisibleApplications()
        {
            var count = _windowWidth >= 1600 ? 3 : _windowWidth >= 1350 ? 2 : _windowWidth >= 1150 ? 1 : 0;
            var visible = Applications.Take(count).ToList();
            if (!visible.SequenceEqual(VisibleApplications))
            {
                VisibleApplications.Clear();
                foreach (var app in visible)
                    VisibleApplications.Add(app);
            }

            OnPropertyChanged(nameof(HiddenApplicationsCount));
            OnPropertyChanged(nameof(HasHiddenApplications));
        }

        private void UpdatePendingCounts()
        {
            var pending = Settings.Where(x => x.IsModified)
                .GroupBy(x => x.GroupNameForDisplay ?? "")
                .ToDictionary(x => x.Key, x => x.Count());

            foreach (var header in _settingsViewItems.OfType<SettingGroupHeaderViewModel>())
                header.ModifiedCount = pending.TryGetValue(header.Name, out var count) ? count : 0;
        }

        private bool IsSearching => !string.IsNullOrWhiteSpace(_filterText);

        private bool MatchesSearch(SettingItemViewModel item, string query)
        {
            bool Contains(string text) => text != null && text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;

            if (Contains(item.DisplayName) || Contains(item.AlternateNames) || Contains(item.SettingIdHex) || Contains(item.SelectedValue))
                return true;

            // One or two letters would match nearly every description.
            if (query.Length < 3)
                return false;

            return Contains(GetDescription(item.SettingId))
                || item.DwordValues != null && item.DwordValues.Any(x => x.ValueSource == SettingMetaSource.CustomSettings && Contains(x.ValueName));
        }

        private string GetDescription(uint settingId)
        {
            if (!_descriptionCache.TryGetValue(settingId, out var description))
            {
                description = DlssHelper.ReplaceDlssVersions(_metaService.GetDescription(settingId) ?? "").Replace("\\r\\n", "\r\n");
                _descriptionCache[settingId] = description;
            }

            return description;
        }

        private void LoadDetailValues()
        {
            _detailsGlobalValue = null;
            _detailsNvidiaValue = null;
            // The scan uses the driver session on another thread; its end loads these values.
            if (_selectedSetting == null || IsScanning)
                return;

            try
            {
                _settingService.GetReferenceValues(_loadedProfile, _selectedSetting.SettingId, out _detailsGlobalValue, out _detailsNvidiaValue);
            }
            catch (NvapiException)
            {
            }
        }

        private void UpdateDetails()
        {
            var item = _selectedSetting;
            if (item == null)
            {
                Details = null;
                return;
            }

            var lines = GetDescription(item.SettingId).Replace("\r\n", "\n").Split('\n');
            var notes = lines.Where(x => x.StartsWith("NOTE:", StringComparison.OrdinalIgnoreCase)).ToList();
            var canReset = item.IsModified || item.IsUserDefined;

            Details = new SettingDetails
            {
                Name = item.DisplayName,
                Description = string.Join("\n", lines.Except(notes)).Trim(),
                Note = string.Join("\n", notes.Select(x => x.Substring(5).Trim())),
                Value = item.SelectedValue,
                ValueBeforeEdit = item.IsModified ? item.OldValueText : null,
                GlobalValue = IsGlobalProfile ? null : _detailsGlobalValue,
                NvidiaValue = _detailsNvidiaValue,
                RawValue = item.ShownValueRaw,
                SettingId = item.SettingIdHex,
                AlternateNames = item.AlternateNames,
                CanReset = canReset,
                CanEditBits = item.SettingType == NVDRS_SETTING_TYPE.NVDRS_DWORD_TYPE,
                ResetToolTip = item.IsModified ? "Undo this edit" : "Remove your value from this profile"
            };

            OnPropertyChanged(nameof(CanUseGlobalValue));
            OnPropertyChanged(nameof(CanResetSelected));
            OnPropertyChanged(nameof(ResetSelectedText));
            OnPropertyChanged(nameof(FavoriteSelectedText));
        }

        private static void CopyToClipboard(DataObject data)
        {
            try
            {
                Clipboard.SetDataObject(data, true);
            }
            // Windows can refuse the last step while another program reads the clipboard,
            // although the data is already on it.
            catch (System.Runtime.InteropServices.ExternalException) when (Clipboard.IsCurrent(data))
            {
            }
        }

        private void CopySelectedText(string what)
        {
            if (_selectedSetting == null)
                return;

            var text = what == "Name" ? _selectedSetting.SettingText
                : what == "Value" ? _selectedSetting.SelectedValue
                : _selectedSetting.SettingIdHex;

            try
            {
                CopyToClipboard(new DataObject(text ?? ""));
                ShowSnackbar($"Copied {text}", "Success");
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                OnShowError?.Invoke("The clipboard is in use by another program. Try again.");
            }
        }
    }
}
