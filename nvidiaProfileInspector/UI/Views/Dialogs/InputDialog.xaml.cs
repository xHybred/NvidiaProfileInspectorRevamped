namespace nvidiaProfileInspector.UI.Views.Dialogs
{
    using nvidiaProfileInspector.Services;
    using nvidiaProfileInspector.UI.ViewModels;
    using System;
    using System.Threading.Tasks;
    using System.Windows;
    using System.Windows.Controls;
    using System.Windows.Input;

    public partial class InputDialog : Window
    {
        private readonly InputViewModel _viewModel;

        public string InputValue => _viewModel.InputValue;

        public InputDialog(string title, string prompt, string defaultValue = "", bool allowBrowse = false, Func<string, string> validationFunc = null)
        {
            InitializeComponent();

            _viewModel = new InputViewModel(title, prompt, defaultValue, allowBrowse, validationFunc);
            DataContext = _viewModel;

            InputTextBox.SelectAll();
            InputTextBox.Focus();
        }

        private void BrowseButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Executables (*.exe)|*.exe|All files (*.*)|*.*",
                Title = "Select Application Absolute Path"
            };

            if (dialog.ShowDialog() == true)
            {
                _viewModel.InputValue = dialog.FileName;
            }
        }

        private async void ActiveAppsButton_Click(object sender, RoutedEventArgs e)
        {
            ActiveAppsButton.IsHitTestVisible = false;
            try
            {
                var apps = await Task.Run(() => ActiveAppsService.GetActiveApps());
                if (!IsVisible)
                    return;

                ActiveAppsList.ItemsSource = apps;
                ActiveAppsList.Visibility = apps.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                NoActiveAppsText.Visibility = apps.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
                ActiveAppsPopup.IsOpen = true;
                ActiveAppsList.Focus();
            }
            finally
            {
                if (!ActiveAppsPopup.IsOpen)
                    ActiveAppsButton.IsHitTestVisible = true;
            }
        }

        private void ActiveAppsPopup_Closed(object sender, EventArgs e)
        {
            ActiveAppsButton.IsHitTestVisible = true;
        }

        private void ActiveAppsList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (ItemsControl.ContainerFromElement(ActiveAppsList, e.OriginalSource as DependencyObject) is ListBoxItem item)
                UseActiveApp(item.DataContext as ActiveAppInfo);
        }

        private void ActiveAppsList_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                UseActiveApp(ActiveAppsList.SelectedItem as ActiveAppInfo);
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                ActiveAppsPopup.IsOpen = false;
            }
        }

        private void UseActiveApp(ActiveAppInfo app)
        {
            if (app == null)
                return;

            _viewModel.InputValue = app.ExeName;
            ActiveAppsPopup.IsOpen = false;
            InputTextBox.Focus();
        }

        private void OK_Click(object sender, RoutedEventArgs e)
        {
            if (_viewModel.HasErrors)
                return;

            DialogResult = true;
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
