namespace nvidiaProfileInspector.UI.ViewModels
{
    using nvidiaProfileInspector.Common;
    using nvidiaProfileInspector.Common.Meta;
    using nvidiaProfileInspector.Native.NVAPI2;
    using System;
    using System.Collections.Generic;
    using System.Linq;

    public class SettingValueItem
    {
        public string ValueName { get; set; }
        public SettingMetaSource Source { get; set; }
        public ulong? NumericKey { get; set; }
        public string RawKey { get; set; }

        public override string ToString()
        {
            return ValueName;
        }
    }

    public class SettingItemViewModel : ViewModelBase
    {
        private SettingItem _item;
        private string _selectedValue;
        private bool _isInheritedGlobalOverrideModified;
        private string _originalValue;
        private bool _isFavorite;
        private List<SettingValueItem> _cachedValueNameItems;
        private string _cachedGroupNameForDisplay;

        public SettingItemViewModel(SettingItem item)
        {
            _item = item;
            _originalValue = item.ValueText;
            _selectedValue = item.ValueText;
            UpdateGroupNameForDisplay();
            UpdateDisplayName();
        }

        private void UpdateGroupNameForDisplay()
        {
            if (_isFavorite)
                _cachedGroupNameForDisplay = SettingGroupHeaderViewModel.FavoritesKey;
            else
                _cachedGroupNameForDisplay = GroupName;
        }

        // Set by the view model from the persisted filter option. Read only while (re)building
        // the cached DisplayName, so there is no per-row cost while scrolling the list.
        public static bool ShowSettingIdInName;

        private void UpdateDisplayName()
        {
            var name = IsSettingHidden ? "[H] " + SettingText : SettingText;

            // Optionally prefix the setting id, unless the name already is the hex id itself.
            if (ShowSettingIdInName && !(SettingText != null && SettingText.StartsWith("0x", StringComparison.OrdinalIgnoreCase)))
                name = SettingIdHex + " " + name;

            DisplayName = name;
        }

        // Recompute the cached display name in place (used when the "show setting id" option
        // toggles, avoiding a full profile reload).
        public void RefreshDisplayName()
        {
            UpdateDisplayName();
            OnPropertyChanged(nameof(DisplayName));
        }

        private void InvalidateValueNameItems()
        {
            _cachedValueNameItems = null;
            OnPropertyChanged(nameof(ValueNameItems));
        }

        private bool IsValueHiddenForRow(SettingValueItem candidate, DrsSettingsMetaService metaService)
        {
            return metaService != null && metaService.IsValueHidden(SettingId, candidate.NumericKey, candidate.RawKey, _item.ValueRaw);
        }

        public void UpdateValueSources(
            List<SettingValue<uint>> dwordValues,
            List<SettingValue<ulong>> qwordValues,
            List<SettingValue<string>> stringValues,
            List<SettingValue<byte[]>> binaryValues)
        {
            DwordValues = dwordValues;
            QwordValues = qwordValues;
            StringValues = stringValues;
            BinaryValues = binaryValues;
            InvalidateValueNameItems();
        }

        /// <summary>
        /// Takes over everything a freshly loaded row shows. The list keeps this instance, so an unchanged
        /// row raises nothing and its controls stay as they are.
        /// </summary>
        public void UpdateFrom(SettingItemViewModel source)
        {
            if (ReferenceEquals(source, this))
                return;

            var valueSourcesChanged = DwordValues != source.DwordValues
                || QwordValues != source.QwordValues
                || StringValues != source.StringValues
                || BinaryValues != source.BinaryValues
                || ValueRaw != source.ValueRaw;

            if (!valueSourcesChanged
                && _item.HasSameContent(source._item)
                && DisplayName == source.DisplayName
                && SelectedValue == source.SelectedValue
                && IsModified == source.IsModified
                && IsFavorite == source.IsFavorite)
            {
                _item = source._item;
                return;
            }

            _item = source._item;
            _originalValue = source._originalValue;
            _isFavorite = source._isFavorite;
            UpdateGroupNameForDisplay();
            UpdateDisplayName();

            // The combo box clears its text when the list behind it changes, so the value comes after it.
            if (valueSourcesChanged)
                UpdateValueSources(source.DwordValues, source.QwordValues, source.StringValues, source.BinaryValues);

            SelectedValue = source.SelectedValue;
            IsModified = source.IsModified;
            OnPropertyChanged(string.Empty);
        }

        public List<SettingValueItem> ValueNameItems
        {
            get
            {
                if (_cachedValueNameItems == null)
                {
                    var items = new List<SettingValueItem>();
                    if (DwordValues != null)
                    {
                        items.AddRange(DwordValues.Where(v => !string.IsNullOrEmpty(v.ValueName))
                        .Select(v => new SettingValueItem { ValueName = v.ValueName, Source = v.ValueSource, NumericKey = v.Value, RawKey = "0X" + v.Value.ToString("X8") }));
                    }
                    else if (QwordValues != null)
                    {
                        items.AddRange(QwordValues.Where(v => !string.IsNullOrEmpty(v.ValueName))
                        .Select(v => new SettingValueItem { ValueName = v.ValueName, Source = v.ValueSource, NumericKey = v.Value, RawKey = "0X" + v.Value.ToString("X16") }));
                    }
                    else if (StringValues != null)
                    {
                        items.AddRange(StringValues.Where(v => !string.IsNullOrEmpty(v.ValueName))
                        .Select(v => new SettingValueItem { ValueName = v.ValueName, Source = v.ValueSource, NumericKey = null, RawKey = v.Value }));
                    }
                    else if (BinaryValues != null)
                    {
                        items.AddRange(BinaryValues.Where(v => !string.IsNullOrEmpty(v.ValueName))
                        .Select(v => new SettingValueItem { ValueName = v.ValueName, Source = v.ValueSource, NumericKey = null, RawKey = v.Value == null ? null : BitConverter.ToString(v.Value).Replace("-", "").ToUpperInvariant() }));
                    }
                    var metaService = App.Bootstrapper?.Resolve<DrsSettingsMetaService>();
                    items.RemoveAll(v => IsValueHiddenForRow(v, metaService));
                    _cachedValueNameItems = items
                        .OrderBy(v => v.Source == SettingMetaSource.CustomSettings ? 0 : 1)
                        .ThenBy(v => v.Source == SettingMetaSource.ReferenceSettings ? 0 : 1)
                        .ToList();
                }
                return _cachedValueNameItems;
            }
        }

        public SettingItemViewModel() : this(new SettingItem
        {
            SettingId = 0x12345678,
            SettingText = "Sample Setting",
            ValueText = "Enabled",
            ValueRaw = "0x00000001",
            GroupName = "Design Time",
            State = SettingState.NvidiaSetting
        })
        {
        }

        // Discriminator shared with SettingGroupHeaderViewModel for the flattened settings list.
        public bool IsGroupHeader => false;

        public uint SettingId => _item.SettingId;
        public NVDRS_SETTING_TYPE SettingType => _item.SettingType;
        public string SettingIdHex => string.Format("0x{0:X8}", _item.SettingId);
        public string SettingText => _item.SettingText;
        public string ValueText => _item.ValueText;
        public string ValueRaw => _item.ValueRaw;

        // The raw value of what is shown, including an unsaved edit. Null when the edit is no valid value.
        public string ShownValueRaw
        {
            get
            {
                if (!IsModified)
                    return ValueRaw;

                var shown = GetShownMeta();
                switch (SettingType)
                {
                    case NVDRS_SETTING_TYPE.NVDRS_DWORD_TYPE:
                        return DrsUtil.TryParseDwordSettingValue(shown, SelectedValue, out var dword) ? DrsUtil.GetDwordString(dword) : null;
                    case NVDRS_SETTING_TYPE.NVDRS_QWORD_TYPE:
                        return DrsUtil.TryParseQwordSettingValue(shown, SelectedValue, out var qword) ? DrsUtil.GetQwordString(qword) : null;
                    case NVDRS_SETTING_TYPE.NVDRS_WSTRING_TYPE:
                        return DrsUtil.ParseStringSettingValue(shown, SelectedValue);
                    default:
                        return SelectedValue;
                }
            }
        }

        public SettingMeta GetShownMeta()
        {
            return new SettingMeta
            {
                DwordValues = DwordValues,
                QwordValues = QwordValues,
                StringValues = StringValues,
                BinaryValues = BinaryValues
            };
        }

        public string OldValueText => IsInheritedGlobalValue ? $"{ValueText} (global)" : ValueText;
        public string GroupName => _item.GroupName;

        public string AlternateNames => _item.AlternateNames;
        public SettingState State => _item.State;
        public bool IsStringValue => _item.IsStringValue;
        public bool IsApiExposed => _item.IsApiExposed;
        public bool IsSettingHidden => _item.IsSettingHidden;

        public string DisplayName { get; private set; }

        public bool IsUserDefined => State == SettingState.UserdefinedSetting;
        public bool IsNvidiaSetting => State == SettingState.NvidiaSetting;
        public bool IsGlobalSetting => State == SettingState.GlobalSetting;

        public string SourceLabel =>
            IsModified || IsUserDefined ? "You" :
            IsGlobalSetting ? "Global" :
            IsNvidiaSetting ? "NVIDIA" : "Default";

        // "Forced" = the setting has an explicit value in the profile (predefined, global
        // or user), i.e. it is not sitting at the untouched driver default.
        public bool IsForced => State != SettingState.NotAssiged;

        public bool IsInheritedGlobalValue => State == SettingState.GlobalSetting;

        public bool IsFavorite
        {
            get => _isFavorite;
            set
            {
                if (SetProperty(ref _isFavorite, value, nameof(IsFavorite)))
                {
                    UpdateGroupNameForDisplay();
                    OnPropertyChanged(nameof(FavoriteStarVisibility));
                    OnPropertyChanged(nameof(GroupNameForDisplay));
                }
            }
        }

        public string FavoriteStarVisibility => _isFavorite ? "Visible" : "Hidden";

        public string GroupNameForDisplay => _cachedGroupNameForDisplay;

        public string SelectedValue
        {
            get => _selectedValue;
            set
            {
                var wasModified = IsModified;
                if (SetProperty(ref _selectedValue, value, nameof(SelectedValue)))
                {
                    OnPropertyChanged(nameof(ShownValueRaw));
                    if (wasModified != IsModified)
                        NotifyModified();
                }
            }
        }

        public bool IsModified
        {
            get => IsSelectedValueModified || _isInheritedGlobalOverrideModified;
            set
            {
                if (value)
                {
                    MarkInheritedGlobalOverrideModified();
                }
                else
                {
                    SetInheritedGlobalOverrideModified(false);
                }
            }
        }

        private void NotifyModified()
        {
            OnPropertyChanged(nameof(ShownValueRaw));
            OnPropertyChanged(nameof(IsModified));
            OnPropertyChanged(nameof(SourceLabel));
        }

        public void MarkInheritedGlobalOverrideModified()
        {
            if (IsInheritedGlobalValue && !string.IsNullOrEmpty(_selectedValue))
                SetInheritedGlobalOverrideModified(true);
        }

        public void ResetToOriginalValue()
        {
            var wasModified = IsModified;
            _isInheritedGlobalOverrideModified = false;
            SelectedValue = _originalValue;

            if (wasModified != IsModified)
                NotifyModified();
        }

        public SettingItem OriginalItem => _item;

        private bool IsSelectedValueModified => !string.IsNullOrEmpty(_selectedValue) && _selectedValue != _originalValue;

        private void SetInheritedGlobalOverrideModified(bool value)
        {
            var wasModified = IsModified;
            _isInheritedGlobalOverrideModified = value;

            if (wasModified != IsModified)
                NotifyModified();
        }

        public List<SettingValue<uint>> DwordValues { get; private set; }
        public List<SettingValue<ulong>> QwordValues { get; private set; }
        public List<SettingValue<string>> StringValues { get; private set; }
        public List<SettingValue<byte[]>> BinaryValues { get; private set; }
    }
}
