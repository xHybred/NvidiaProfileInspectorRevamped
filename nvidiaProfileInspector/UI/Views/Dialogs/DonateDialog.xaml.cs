namespace nvidiaProfileInspector.UI.Views.Dialogs
{
    using System;
    using System.Diagnostics;
    using System.Linq;
    using System.Windows;

    public partial class DonateDialog : Window
    {
        private const string KofiUrl = "https://ko-fi.com/hybred";
        private const string PatreonUrl = "https://www.patreon.com/c/Hybred";

        private DonateDialog()
        {
            InitializeComponent();
        }

        public static void ShowDonate()
        {
            ShowOwned(new DonateDialog());
        }

        public static void ShowUpdated(Version version)
        {
            ShowOwned(new DonateDialog { Title = $"NVPI Revamped was updated to {version}" });
        }

        private static void ShowOwned(DonateDialog dialog)
        {
            dialog.Owner = Application.Current.Windows.Cast<Window>()
                .FirstOrDefault(w => w.IsActive && w != dialog) ?? Application.Current.MainWindow;
            dialog.ShowDialog();
        }

        private void Kofi_Click(object sender, RoutedEventArgs e)
        {
            OpenAndClose(KofiUrl);
        }

        private void Patreon_Click(object sender, RoutedEventArgs e)
        {
            OpenAndClose(PatreonUrl);
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void OpenAndClose(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch { }
            Close();
        }
    }
}
