namespace nvidiaProfileInspector.UI.ViewModels
{
    using nvidiaProfileInspector.Common;
    using nvidiaProfileInspector.Common.Helper;
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Windows.Input;

    public sealed class ProfilePickerHeader
    {
        public ProfilePickerHeader(string title) => Title = title;
        public string Title { get; }
        public bool IsGroupHeader => true;
    }

    public sealed class ProfilePickerRow
    {
        public ProfileListItem Item { get; set; }
        public bool IsPinned { get; set; }
        public bool IsCurrent { get; set; }
        public string Label { get; set; }
        public string Name => Item.ProfileName;
        public bool IsGroupHeader => false;
    }

    public partial class MainViewModel
    {
        private const int MaxRecentProfiles = 8;

        private List<string> _pinnedProfiles = new List<string>();
        private List<string> _recentProfiles = new List<string>();
        private bool _isProfilePickerOpen;
        private DateTime _profilePickerClosedAt = DateTime.MinValue;
        private string _profileSearchText = "";
        private string _profileTab = "All";

        public BulkObservableCollection<object> ProfilePickerItems { get; } = new BulkObservableCollection<object>();

        public ICommand ToggleProfilePickerCommand { get; private set; }
        public ICommand TogglePinnedCommand { get; private set; }

        public ProfileListItem CurrentProfileItem =>
            _profileNames.FirstOrDefault(x => string.Equals(x.ProfileName, CurrentProfile, StringComparison.OrdinalIgnoreCase));

        public bool IsCurrentProfilePinned => _pinnedProfiles.Contains(CurrentProfile);

        public bool IsProfilePickerOpen
        {
            get => _isProfilePickerOpen;
            set
            {
                if (!SetProperty(ref _isProfilePickerOpen, value, nameof(IsProfilePickerOpen)))
                    return;

                if (value)
                {
                    _profileSearchText = "";
                    OnPropertyChanged(nameof(ProfileSearchText));
                    RebuildProfilePicker();
                }
                else
                {
                    _profilePickerClosedAt = DateTime.UtcNow;
                }
            }
        }

        public string ProfileSearchText
        {
            get => _profileSearchText;
            set
            {
                if (SetProperty(ref _profileSearchText, value, nameof(ProfileSearchText)))
                    RebuildProfilePicker();
            }
        }

        public string ProfileTab
        {
            get => _profileTab;
            set
            {
                if (SetProperty(ref _profileTab, value, nameof(ProfileTab)))
                    RebuildProfilePicker();
            }
        }

        public bool IsProfilePickerEmpty => ProfilePickerItems.Count == 0;

        /// <summary>Pinned and recent profiles other than the current one.</summary>
        public List<string> GetSuggestedProfiles()
        {
            return new[] { DrsSettingsService.GlobalProfileName }
                .Concat(_pinnedProfiles)
                .Concat(_recentProfiles)
                .Distinct()
                .Where(x => !IsCurrentProfile(x) && _profileNames.Any(p => p.ProfileName == x))
                .Take(8)
                .ToList();
        }

        private void InitializeProfileCommands()
        {
            ToggleProfilePickerCommand = new RelayCommand(_ =>
            {
                if (IsProfilePickerOpen)
                    IsProfilePickerOpen = false;
                else if ((DateTime.UtcNow - _profilePickerClosedAt).TotalMilliseconds > 300)
                    IsProfilePickerOpen = true;
            });
            TogglePinnedCommand = new RelayCommand(param => TogglePinned(param as string ?? CurrentProfile));
        }

        private void LoadProfileLists(UserSettings settings)
        {
            _pinnedProfiles = settings.PinnedProfiles ?? new List<string>();
            _recentProfiles = settings.RecentProfiles ?? new List<string>();
        }

        private void NotifyCurrentProfileItem()
        {
            OnPropertyChanged(nameof(CurrentProfileItem));
            OnPropertyChanged(nameof(IsCurrentProfilePinned));
            OnPropertyChanged(nameof(CurrentProfileLabel));
        }

        private void TogglePinned(string profileName)
        {
            if (!_pinnedProfiles.Remove(profileName))
                _pinnedProfiles.Add(profileName);

            UpdateUserSettings(x => x.PinnedProfiles = _pinnedProfiles);
            OnPropertyChanged(nameof(IsCurrentProfilePinned));
            if (IsProfilePickerOpen)
                RebuildProfilePicker();
        }

        private void AddRecentProfile(string profileName)
        {
            if (string.IsNullOrEmpty(profileName) || _recentProfiles.FirstOrDefault() == profileName)
                return;

            _recentProfiles.Remove(profileName);
            _recentProfiles.Insert(0, profileName);
            if (_recentProfiles.Count > MaxRecentProfiles)
                _recentProfiles.RemoveRange(MaxRecentProfiles, _recentProfiles.Count - MaxRecentProfiles);

            try
            {
                UpdateUserSettings(x => x.RecentProfiles = _recentProfiles);
            }
            // The list is only a convenience, so a locked settings file must not stop the profile switch.
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
            {
            }
        }

        private static void UpdateUserSettings(Action<UserSettings> change)
        {
            var settings = UserSettings.LoadSettings();
            change(settings);
            settings.SaveSettings();
        }

        private void RebuildProfilePicker()
        {
            var modified = new HashSet<string>(_scannerService.ModifiedProfiles, StringComparer.OrdinalIgnoreCase);
            var pinned = new HashSet<string>(_pinnedProfiles);
            var byName = new Dictionary<string, ProfileListItem>();
            foreach (var profile in _profileNames)
                byName[profile.ProfileName] = profile;

            ProfilePickerRow Row(ProfileListItem item) => new ProfilePickerRow
            {
                Item = item,
                IsPinned = pinned.Contains(item.ProfileName),
                IsCurrent = IsCurrentProfile(item.ProfileName),
                Label = item.IsUserDefined ? "Yours" : modified.Contains(item.ProfileName) ? "Modified" : ""
            };

            var rows = new List<object>();
            var query = (_profileSearchText ?? "").Trim();
            var profiles = _profileNames.Where(x =>
                _profileTab == "All"
                || _profileTab == "Mine" && x.IsUserDefined
                || _profileTab == "Modified" && (modified.Contains(x.ProfileName) || x.IsUserDefined));

            if (query.Length > 0)
            {
                rows.AddRange(profiles
                    .Where(x => x.ProfileName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    .OrderByDescending(x => pinned.Contains(x.ProfileName))
                    .ThenByDescending(x => x.ProfileName.StartsWith(query, StringComparison.OrdinalIgnoreCase))
                    .Select(Row));
            }
            else if (_profileTab == "All")
            {
                void AddSection(string title, IEnumerable<ProfileListItem> items)
                {
                    var section = items.Select(Row).ToList();
                    if (section.Count == 0)
                        return;
                    rows.Add(new ProfilePickerHeader(title));
                    rows.AddRange(section);
                }

                AddSection("Pinned", _pinnedProfiles.Where(byName.ContainsKey).Select(x => byName[x]));
                AddSection("Recent", _recentProfiles.Where(x => byName.ContainsKey(x) && !pinned.Contains(x)).Select(x => byName[x]));
                AddSection("All profiles", profiles);
            }
            else
            {
                rows.AddRange(profiles.Select(Row));
            }

            ProfilePickerItems.ReplaceAll(rows);
            OnPropertyChanged(nameof(IsProfilePickerEmpty));
        }
    }
}
