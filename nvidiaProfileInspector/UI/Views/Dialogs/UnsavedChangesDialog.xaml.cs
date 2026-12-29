namespace nvidiaProfileInspector.UI.Views.Dialogs
{
    using System.Linq;
    using System.Windows;

    public enum UnsavedChangesChoice
    {
        Cancel,
        Discard,
        Apply
    }

    public partial class UnsavedChangesDialog : Window
    {
        private UnsavedChangesChoice _choice = UnsavedChangesChoice.Cancel;

        private UnsavedChangesDialog(string profileName, int changeCount)
        {
            InitializeComponent();
            MessageText.Text = changeCount == 1
                ? $"{profileName} has 1 unsaved change."
                : $"{profileName} has {changeCount} unsaved changes.";
        }

        public static UnsavedChangesChoice Ask(string profileName, int changeCount)
        {
            var dialog = new UnsavedChangesDialog(profileName, changeCount);
            dialog.Owner = Application.Current.Windows.Cast<Window>()
                .FirstOrDefault(w => w.IsActive && w != dialog) ?? Application.Current.MainWindow;
            dialog.ShowDialog();
            return dialog._choice;
        }

        private void Apply_Click(object sender, RoutedEventArgs e)
        {
            _choice = UnsavedChangesChoice.Apply;
            Close();
        }

        private void Discard_Click(object sender, RoutedEventArgs e)
        {
            _choice = UnsavedChangesChoice.Discard;
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
