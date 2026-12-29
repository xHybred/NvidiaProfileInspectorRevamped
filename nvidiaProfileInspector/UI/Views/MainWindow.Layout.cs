using nvidiaProfileInspector.UI.ViewModels;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace nvidiaProfileInspector.UI.Views
{
    public partial class MainWindow
    {

        private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            _viewModel.WindowWidth = ActualWidth;
        }

        private async void Window_Activated(object sender, EventArgs e)
        {
            if (IsLoaded)
                await _viewModel.RefreshRunningGameAsync();
        }

        private void RunningGameButton_Click(object sender, RoutedEventArgs e)
        {
            if (_viewModel.RunningGame != null)
                _viewModel.SelectProfile(_viewModel.RunningGame.ProfileName);
        }

        #region Profile menu

        private void ProfileMenuButton_Click(object sender, RoutedEventArgs e)
        {
            ProfileMenu.PlacementTarget = ProfileMenuButton;
            ProfileMenu.Placement = PlacementMode.Bottom;
            ProfileMenu.VerticalOffset = 4;
            ProfileMenu.IsOpen = true;
        }

        private void ProfileMenu_Opened(object sender, RoutedEventArgs e)
        {
            var presets = _viewModel.GetPresetNames();
            PresetMenu.Items.Clear();
            foreach (var name in presets)
                PresetMenu.Items.Add(CreateMenuItem(name, _viewModel.ApplyPresetCommand, name));
            if (presets.Count > 0)
                PresetMenu.Items.Add(new Separator());
            PresetMenu.Items.Add(CreateMenuItem("Save as preset...", _viewModel.SavePresetCommand, null));
            if (presets.Count > 0)
            {
                var deleteMenu = CreateMenuItem("Delete preset", null, null);
                foreach (var name in presets)
                    deleteMenu.Items.Add(CreateMenuItem(name, _viewModel.DeletePresetCommand, name));
                PresetMenu.Items.Add(deleteMenu);
            }

            CompareMenu.Items.Clear();
            foreach (var name in _viewModel.GetSuggestedProfiles())
                CompareMenu.Items.Add(CreateMenuItem(name, _viewModel.CompareProfileCommand, name));
            CompareMenu.Items.Add(new Separator());
            CompareMenu.Items.Add(CreateMenuItem("Other profile...", _viewModel.CompareProfileCommand, null));
        }

        private static MenuItem CreateMenuItem(string text, ICommand command, object parameter)
        {
            // A TextBlock keeps underscores in profile names from turning into access keys.
            return new MenuItem { Header = new TextBlock { Text = text }, Command = command, CommandParameter = parameter };
        }

        #endregion

        #region Profile picker

        private void ProfilePickerPopup_Opened(object sender, EventArgs e)
        {
            SelectPickerRow(_viewModel.ProfilePickerItems.OfType<ProfilePickerRow>().FirstOrDefault(x => x.IsCurrent));
            Dispatcher.BeginInvoke(new Action(() => Keyboard.Focus(ProfileSearchBox)), DispatcherPriority.Input);
        }

        private void ProfilePickerButton_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Down && !_viewModel.IsProfilePickerOpen)
            {
                _viewModel.IsProfilePickerOpen = true;
                e.Handled = true;
            }
        }

        private void ProfilePickerPopup_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var rows = _viewModel.ProfilePickerItems.OfType<ProfilePickerRow>().ToList();
            var index = rows.IndexOf(ProfilePickerList.SelectedItem as ProfilePickerRow);

            switch (e.Key)
            {
                case Key.Down:
                case Key.PageDown:
                    SelectPickerRow(rows.ElementAtOrDefault(Math.Min(rows.Count - 1, index + (e.Key == Key.Down ? 1 : 10))));
                    break;
                case Key.Up:
                case Key.PageUp:
                    SelectPickerRow(rows.ElementAtOrDefault(Math.Max(0, index - (e.Key == Key.Up ? 1 : 10))));
                    break;
                case Key.Enter:
                    OpenPickerRow(index >= 0 ? rows[index] : rows.FirstOrDefault());
                    break;
                case Key.Escape:
                    _viewModel.IsProfilePickerOpen = false;
                    ProfilePickerButton.Focus();
                    break;
                default:
                    return;
            }

            e.Handled = true;
        }

        private void ProfilePickerList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            var element = e.OriginalSource as DependencyObject;
            if (FindAncestor<Button>(element) == null && FindAncestor<ScrollBar>(element) == null)
                OpenPickerRow(FindAncestor<ListBoxItem>(element)?.DataContext as ProfilePickerRow);
        }

        private void SelectPickerRow(ProfilePickerRow row)
        {
            if (row == null)
                return;

            ProfilePickerList.SelectedItem = row;
            ProfilePickerList.ScrollIntoView(row);
        }

        private void OpenPickerRow(ProfilePickerRow row)
        {
            if (row == null)
                return;

            _viewModel.IsProfilePickerOpen = false;
            _viewModel.SelectProfile(row.Name);
        }

        #endregion

        #region Settings list

        private void SettingsListView_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            var row = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
            var isKeyboard = e.CursorLeft < 0;
            if (_viewModel.SelectedSetting == null || !isKeyboard && row?.DataContext is not SettingItemViewModel)
                e.Handled = true;
        }

        #endregion

        private static T FindAncestor<T>(DependencyObject element) where T : DependencyObject
        {
            while (element != null && element is not T)
                element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);

            return element as T;
        }
    }
}
