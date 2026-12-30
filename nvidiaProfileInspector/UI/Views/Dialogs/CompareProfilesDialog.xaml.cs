using nvidiaProfileInspector.UI.ViewModels;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace nvidiaProfileInspector.UI.Views.Dialogs
{
    public partial class CompareProfilesDialog : Window
    {
        private readonly MainViewModel _viewModel;
        private string _left;
        private string _right;

        public CompareProfilesDialog(MainViewModel viewModel, string leftProfile, string rightProfile)
        {
            InitializeComponent();
            _viewModel = viewModel;
            LeftProfile.ItemsSource = viewModel.ProfileNames;
            RightProfile.ItemsSource = viewModel.ProfileNames;
            LeftProfile.SelectedValue = leftProfile;
            RightProfile.SelectedValue = rightProfile;
            Compare();
        }

        private void Profile_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Searching in the box clears the selection when the chosen profile is filtered out.
            if (((ComboBox)sender).SelectedValue == null)
                return;

            Compare();
        }

        private void Profile_DropDownClosed(object sender, EventArgs e)
        {
            // Waits until the box shows its full list again.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (LeftProfile.SelectedValue == null)
                    LeftProfile.SelectedValue = _left;
                if (RightProfile.SelectedValue == null)
                    RightProfile.SelectedValue = _right;
            }));
        }

        private void Compare()
        {
            if (_viewModel == null)
                return;

            _left = LeftProfile.SelectedValue as string ?? _left;
            _right = RightProfile.SelectedValue as string ?? _right;
            if (_left == null || _right == null)
            {
                DifferenceList.ItemsSource = null;
                CountText.Text = "Choose two profiles";
                return;
            }

            try
            {
                var differences = _viewModel.CompareProfiles(_left, _right);
                DifferenceList.ItemsSource = differences;
                CountText.Text = differences.Count == 0 ? "No differences"
                    : differences.Count == 1 ? "1 difference"
                    : $"{differences.Count} differences";
            }
            catch (Exception ex)
            {
                DifferenceList.ItemsSource = null;
                CountText.Text = $"The profiles could not be read: {ex.Message}";
            }
        }

        private void Close_Executed(object sender, ExecutedRoutedEventArgs e)
        {
            Close();
        }
    }
}
