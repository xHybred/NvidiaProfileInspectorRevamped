namespace nvidiaProfileInspector.UI.ViewModels
{
    using nvidiaProfileInspector.Common;
    using nvidiaProfileInspector.Common.Helper;
    using nvidiaProfileInspector.Common.Import;
    using nvidiaProfileInspector.Common.Meta;
    using nvidiaProfileInspector.Native.NVAPI2;
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using System.Windows;
    using System.Windows.Input;

    public sealed class ProfileDifference
    {
        public uint SettingId { get; set; }
        public string Name { get; set; }
        public string LeftValue { get; set; }
        public string RightValue { get; set; }
    }

    public partial class MainViewModel
    {
        private const string SettingsClipboardFormat = "NvidiaProfileInspector.Settings";

        private readonly PresetService _presets = new PresetService();

        public ICommand DuplicateProfileCommand { get; private set; }
        public ICommand PasteSettingsCommand { get; private set; }
        public ICommand ApplyPresetCommand { get; private set; }
        public ICommand SavePresetCommand { get; private set; }
        public ICommand DeletePresetCommand { get; private set; }
        public ICommand CompareProfileCommand { get; private set; }

        private void InitializeReuseCommands()
        {
            DuplicateProfileCommand = new RelayCommand(_ => ShowErrors(DuplicateProfile));
            CopySettingsCommand = new RelayCommand(_ => ShowErrors(CopySettings));
            PasteSettingsCommand = new RelayCommand(_ => ShowErrors(PasteSettings));
            ApplyPresetCommand = new RelayCommand(param => ShowErrors(() =>
            {
                var name = (string)param;
                AddAsEdits(_presets.GetSettings(name), name);
            }));
            SavePresetCommand = new RelayCommand(_ => ShowErrors(SavePreset));
            DeletePresetCommand = new RelayCommand(param => ShowErrors(() => DeletePreset((string)param)));
            CompareProfileCommand = new RelayCommand(param => ShowErrors(() => ShowCompareDialog(param as string)));
        }

        public List<string> GetPresetNames()
        {
            try
            {
                return _presets.GetNames();
            }
            catch (Exception ex)
            {
                OnShowError?.Invoke($"The presets could not be read: {ex.Message}");
                return new List<string>();
            }
        }

        private void ShowErrors(Action action)
        {
            // The scan uses the driver session on another thread, and its end reloads the list.
            if (IsScanning)
            {
                ShowSnackbar("Wait until the profile scan is finished.", "Warning");
                return;
            }

            try
            {
                action();
            }
            catch (Exception ex)
            {
                OnShowError?.Invoke(ex.Message);
            }
        }

        private static Window GetActiveWindow()
        {
            return Application.Current.Windows.Cast<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current.MainWindow;
        }

        private string AskForProfileName(string title, string message, string proposal)
        {
            var dialog = new Views.Dialogs.InputDialog(title, message, proposal ?? "", false, val =>
            {
                if (string.IsNullOrWhiteSpace(val))
                    return "Enter a name.";
                return val.Equals(_baseProfileName, StringComparison.OrdinalIgnoreCase)
                    || _profileNames.Any(p => p.ProfileName.Equals(val, StringComparison.OrdinalIgnoreCase))
                    ? "A profile with this name already exists."
                    : null;
            })
            { Owner = GetActiveWindow() };

            return dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.InputValue) ? dialog.InputValue : null;
        }

        private void DuplicateProfile()
        {
            if (!ConfirmPendingChanges())
                return;

            var sourceName = _currentProfile;
            var label = GetProfileLabel(sourceName);
            var proposal = $"{label} (copy)";
            for (var i = 2; _profileNames.Any(x => x.ProfileName.Equals(proposal, StringComparison.OrdinalIgnoreCase)); i++)
                proposal = $"{label} (copy {i})";

            var newName = AskForProfileName(
                "Duplicate Profile",
                "The new profile gets the same settings. Applications stay with the original profile.",
                proposal);
            if (newName == null)
                return;

            // A game profile's NVIDIA values are part of how it behaves; the global ones apply everywhere anyway.
            var copy = _importService.ReadProfile(sourceName, includePredefined: !string.IsNullOrEmpty(sourceName));
            copy.ProfileName = newName;
            copy.Executeables.Clear();
            copy.ExecutableFindFiles.Clear();

            // Fails when the driver has a profile with this name that the list does not show.
            // The import alone would overwrite it.
            _settingService.CreateProfile(newName);
            try
            {
                var error = _importService.ImportProfiles(new Profiles { copy });
                if (!string.IsNullOrEmpty(error))
                    throw new InvalidOperationException(error.Trim());
            }
            catch
            {
                _settingService.DeleteProfile(newName);
                throw;
            }

            AddModifiedProfileToCache(newName, isUserDefined: true);
            RefreshProfilesCombo(newName);
            ShowSnackbar($"Created {newName}", "Success");
        }

        // The user's values in this profile, including edits that are not saved yet.
        private List<ProfileSetting> GetOwnSettings()
        {
            var settings = _importService.ReadProfile(_currentProfile, includePredefined: false).Settings;
            foreach (var item in Settings.Where(x => x.IsModified))
            {
                settings.RemoveAll(x => x.SettingId == item.SettingId);
                settings.Add(ToProfileSetting(item));
            }

            return settings;
        }

        private static ProfileSetting ToProfileSetting(SettingItemViewModel item)
        {
            var shown = item.GetShownMeta();
            var text = item.SelectedValue;
            var result = new ProfileSetting { SettingId = item.SettingId, SettingNameInfo = item.SettingText };

            switch (item.SettingType)
            {
                case NVDRS_SETTING_TYPE.NVDRS_DWORD_TYPE:
                    result.SettingValue = DrsUtil.ParseDwordSettingValue(shown, text).ToString();
                    break;
                case NVDRS_SETTING_TYPE.NVDRS_QWORD_TYPE:
                    result.ValueType = SettingValueType.Qword;
                    result.SettingValue = DrsUtil.ParseQwordSettingValue(shown, text).ToString();
                    break;
                case NVDRS_SETTING_TYPE.NVDRS_BINARY_TYPE:
                    result.ValueType = SettingValueType.Binary;
                    result.SettingValue = Convert.ToBase64String(DrsUtil.ParseBinarySettingValue(shown, text) ?? new byte[0]);
                    break;
                default:
                    result.ValueType = SettingValueType.String;
                    result.SettingValue = DrsUtil.ParseStringSettingValue(shown, text);
                    break;
            }

            return result;
        }

        private static string GetValueText(SettingMeta meta, ProfileSetting setting)
        {
            switch (setting.ValueType)
            {
                case SettingValueType.Dword when meta.SettingType == NVDRS_SETTING_TYPE.NVDRS_DWORD_TYPE:
                    return DrsUtil.GetDwordSettingValueName(meta, uint.Parse(setting.SettingValue));
                case SettingValueType.Qword when meta.SettingType == NVDRS_SETTING_TYPE.NVDRS_QWORD_TYPE:
                    return DrsUtil.GetQwordSettingValueName(meta, ulong.Parse(setting.SettingValue));
                case SettingValueType.String when meta.SettingType == NVDRS_SETTING_TYPE.NVDRS_WSTRING_TYPE:
                    return DrsUtil.GetStringSettingValueName(meta, setting.SettingValue);
                case SettingValueType.Binary when meta.SettingType == NVDRS_SETTING_TYPE.NVDRS_BINARY_TYPE:
                    return DrsUtil.GetBinarySettingValueName(meta, Convert.FromBase64String(setting.SettingValue));
                default:
                    return null;
            }
        }

        // Some values share a name. The raw value is used when the name stands for another one.
        private static string GetEditText(SettingMeta meta, ProfileSetting setting)
        {
            var text = GetValueText(meta, setting);
            if (string.IsNullOrEmpty(text))
                return text;

            switch (setting.ValueType)
            {
                case SettingValueType.Dword:
                    var dword = uint.Parse(setting.SettingValue);
                    return DrsUtil.TryParseDwordSettingValue(meta, text, out var parsedDword) && parsedDword == dword ? text : DrsUtil.GetDwordString(dword);
                case SettingValueType.Qword:
                    var qword = ulong.Parse(setting.SettingValue);
                    return DrsUtil.TryParseQwordSettingValue(meta, text, out var parsedQword) && parsedQword == qword ? text : DrsUtil.GetQwordString(qword);
                default:
                    return text;
            }
        }

        private void CopySettings()
        {
            var settings = GetOwnSettings();
            if (settings.Count == 0)
            {
                ShowSnackbar($"{GetProfileLabel(_currentProfile)} has no settings changed by you.");
                return;
            }

            var text = new StringBuilder();
            text.AppendLine($"Profile: {GetProfileLabel(_currentProfile)}");
            text.AppendLine();
            foreach (var setting in settings)
            {
                var meta = _metaService.GetSettingMeta(setting.SettingId);
                text.AppendLine($"{meta.SettingName ?? setting.SettingNameInfo,-40} {GetValueText(meta, setting) ?? setting.SettingValue}");
            }

            var data = new DataObject();
            data.SetText(text.ToString());
            data.SetData(SettingsClipboardFormat, XMLHelper<Profiles>.SerializeToXmlString(
                new Profiles { new Profile { ProfileName = GetProfileLabel(_currentProfile), Settings = settings } }, Encoding.Unicode, true));
            CopyToClipboard(data);
            ShowSnackbar(settings.Count == 1 ? "Copied 1 setting" : $"Copied {settings.Count} settings", "Success");
        }

        private void PasteSettings()
        {
            var xml = Clipboard.GetData(SettingsClipboardFormat) as string;
            if (string.IsNullOrEmpty(xml))
            {
                ShowSnackbar("There are no copied settings to paste.");
                return;
            }

            var source = XMLHelper<Profiles>.DeserializeFromXmlString(xml.TrimStart('\uFEFF')).FirstOrDefault();
            AddAsEdits(source?.Settings ?? new List<ProfileSetting>(), source?.ProfileName);
        }

        // Puts the values into the list as unsaved edits, so they can be reviewed before saving.
        private void AddAsEdits(List<ProfileSetting> settings, string sourceName)
        {
            var newItems = new List<SettingItemViewModel>();
            var favoriteIds = new HashSet<uint>(UserSettings.LoadSettings().FavoriteSettingIds ?? new List<uint>());
            var changed = 0;
            var skipped = 0;

            FilterText = "";
            foreach (var setting in settings)
            {
                var text = GetEditText(_metaService.GetSettingMeta(setting.SettingId), setting);
                if (string.IsNullOrEmpty(text))
                {
                    skipped++;
                    continue;
                }

                var item = Settings.FirstOrDefault(x => x.SettingId == setting.SettingId);
                if (item == null)
                {
                    item = CreateSettingRow(_settingService.GetSettingItem(_currentProfile, setting.SettingId));
                    item.IsFavorite = favoriteIds.Contains(setting.SettingId);
                    newItems.Add(item);
                }

                item.SelectedValue = text;
                item.MarkInheritedGlobalOverrideModified();
                if (item.IsModified)
                    changed++;
            }

            if (newItems.Count > 0)
            {
                foreach (var item in newItems.Where(x => x.IsModified))
                    Settings.Add(item);
                ReorderSettingsWithPosition(false);
            }
            else
            {
                RebuildSettingsView();
            }

            var message = changed == 0 ? "This profile already has these values."
                : changed == 1 ? $"Added 1 change from {sourceName}. Apply to save it."
                : $"Added {changed} changes from {sourceName}. Apply to save them.";
            if (skipped > 0)
                message += $" {skipped} could not be read.";
            ShowSnackbar(message, skipped > 0 ? "Warning" : "Information");
        }

        private SettingItemViewModel CreateSettingRow(SettingItem item)
        {
            var meta = _metaService.GetSettingMeta(item.SettingId);
            return new SettingItemViewModel(item)
            {
                DwordValues = meta?.DwordValues,
                QwordValues = meta?.QwordValues,
                StringValues = meta?.StringValues,
                BinaryValues = meta?.BinaryValues
            };
        }

        private void SavePreset()
        {
            var settings = GetOwnSettings();
            if (settings.Count == 0)
            {
                ShowSnackbar($"{GetProfileLabel(_currentProfile)} has no settings changed by you.");
                return;
            }

            var names = _presets.GetNames();
            var dialog = new Views.Dialogs.InputDialog("Save Preset", "Saves the settings you changed in this profile.", "", false, val =>
            {
                if (string.IsNullOrWhiteSpace(val))
                    return "Enter a name.";
                return names.Contains(val, StringComparer.OrdinalIgnoreCase) ? "A preset with this name already exists." : null;
            })
            { Owner = GetActiveWindow() };

            if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.InputValue))
                return;

            _presets.Add(dialog.InputValue, settings);
            ShowSnackbar($"Saved preset {dialog.InputValue}", "Success");
        }

        private void DeletePreset(string name)
        {
            if (MessageBoxEx.Show($"Delete the preset {name}?", "Delete Preset", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            _presets.Delete(name);
            ShowSnackbar($"Deleted preset {name}", "Success");
        }

        private void ShowCompareDialog(string otherProfile)
        {
            new Views.Dialogs.CompareProfilesDialog(this, CurrentProfile, otherProfile) { Owner = GetActiveWindow() }.ShowDialog();
        }

        public List<ProfileDifference> CompareProfiles(string leftProfile, string rightProfile)
        {
            var left = ReadValues(leftProfile);
            var right = ReadValues(rightProfile);
            foreach (var id in right.Keys.Except(left.Keys).ToList())
                left[id] = _settingService.GetSettingItem(ToDriverName(leftProfile), id);
            foreach (var id in left.Keys.Except(right.Keys).ToList())
                right[id] = _settingService.GetSettingItem(ToDriverName(rightProfile), id);

            return left.Values
                .Where(x => (_isDevMode || !x.IsSettingHidden) && x.ValueText != right[x.SettingId].ValueText)
                .OrderBy(x => string.IsNullOrEmpty(x.GroupName))
                .ThenBy(x => x.GroupName)
                .ThenBy(x => x.SettingText)
                .Select(x => new ProfileDifference
                {
                    SettingId = x.SettingId,
                    Name = x.SettingText,
                    LeftValue = x.ValueText,
                    RightValue = right[x.SettingId].ValueText
                })
                .ToList();
        }

        private string ToDriverName(string profileName)
        {
            return profileName == DrsSettingsService.GlobalProfileName || profileName == _baseProfileName ? null : profileName;
        }

        private Dictionary<uint, SettingItem> ReadValues(string profileName)
        {
            var applications = new Dictionary<string, string>();
            var values = new Dictionary<uint, SettingItem>();
            foreach (var item in _settingService.GetSettingsForProfile(ToDriverName(profileName), true, ref applications))
                values[item.SettingId] = item;
            return values;
        }
    }
}
