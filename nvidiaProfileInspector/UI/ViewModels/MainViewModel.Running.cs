namespace nvidiaProfileInspector.UI.ViewModels
{
    using nvidiaProfileInspector.Services;
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using System.Windows.Media;

    public sealed class RunningAppItem
    {
        public string Title { get; set; }
        public string ExeName { get; set; }
        public string ExePath { get; set; }
        public ImageSource Icon { get; set; }
        public string ProfileName { get; set; }

        public bool HasProfile => !string.IsNullOrEmpty(ProfileName);
        public string Caption => HasProfile ? $"{ExeName}  •  {ProfileName}" : $"{ExeName}  •  No profile";
        public string OpenToolTip => $"Open the profile {ProfileName}";
        public string ButtonText => HasProfile ? "Open profile" : "Create profile";
    }

    public partial class MainViewModel
    {
        // Desktop programs that use a 3D API without being games.
        private static readonly HashSet<string> DesktopPrograms = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "chrome.exe", "msedge.exe", "msedgewebview2.exe", "firefox.exe", "brave.exe", "opera.exe", "vivaldi.exe",
            "discord.exe", "steam.exe", "steamwebhelper.exe", "epicgameslauncher.exe", "galaxyclient.exe", "eadesktop.exe",
            "upc.exe", "battle.net.exe", "obs64.exe", "spotify.exe", "slack.exe", "code.exe", "devenv.exe", "rider64.exe",
            "nvidia app.exe", "nvcplui.exe", "nvidia overlay.exe", "windowsterminal.exe", "photoshop.exe", "acrobat.exe"
        };

        private RunningAppItem _runningGame;
        private bool _isCheckingRunningApps;
        private DateTime _runningAppsCheckedAt = DateTime.MinValue;

        public RunningAppItem RunningGame
        {
            get => _runningGame;
            private set
            {
                _runningGame = value;
                OnPropertyChanged(nameof(RunningGame));
                OnPropertyChanged(nameof(HasRunningGame));
            }
        }

        public bool HasRunningGame => _runningGame != null;

        public async Task RefreshRunningGameAsync()
        {
            if (_isCheckingRunningApps || IsScanning || (DateTime.UtcNow - _runningAppsCheckedAt).TotalSeconds < 2)
                return;

            _isCheckingRunningApps = true;
            try
            {
                RunningGame = PickRunningGame(await GetRunningAppsAsync());
            }
            finally
            {
                _isCheckingRunningApps = false;
                _runningAppsCheckedAt = DateTime.UtcNow;
            }
        }

        /// <summary>Returns running 3D apps, most recently used first, with the profile each one uses.</summary>
        public async Task<List<RunningAppItem>> GetRunningAppsAsync()
        {
            List<ActiveAppInfo> apps;
            try
            {
                apps = await Task.Run(() => ActiveAppsService.GetActiveApps().Where(IsLikelyGame).ToList());
            }
            catch
            {
                return new List<RunningAppItem>();
            }

            // The driver session is not safe to share with a running scan.
            if (IsScanning)
                await WaitForActiveScanAsync();

            return apps.Select(app => new RunningAppItem
            {
                Title = app.Title,
                ExeName = app.ExeName,
                ExePath = app.ExePath,
                Icon = app.Icon,
                ProfileName = FindProfileForExe(app.ExePath)
            }).ToList();
        }

        private static bool IsLikelyGame(ActiveAppInfo app)
        {
            if (DesktopPrograms.Contains(app.ExeName))
                return false;

            // Desktop programs built on Chromium ship this file next to the executable.
            return !File.Exists(Path.Combine(Path.GetDirectoryName(app.ExePath) ?? "", "chrome_100_percent.pak"));
        }

        private string FindProfileForExe(string exePath)
        {
            foreach (var name in new[] { exePath.Replace('\\', '/').ToLowerInvariant(), Path.GetFileName(exePath).ToLowerInvariant() })
            {
                try
                {
                    var profileName = _settingService.GetProfileNameByExeName(name);
                    if (!string.IsNullOrEmpty(profileName) && _profileNames.Any(x => x.ProfileName == profileName))
                        return profileName;
                }
                catch
                {
                }
            }

            return null;
        }

        private static RunningAppItem PickRunningGame(List<RunningAppItem> apps)
        {
            var withProfile = apps.Where(x => x.HasProfile).ToList();
            var games = App.Bootstrapper?.Resolve<InstalledGamesService>();
            if (games != null && games.HasCachedResults)
            {
                var installed = new HashSet<string>(games.GetCachedResults().Select(x => x.ExeName ?? ""), StringComparer.OrdinalIgnoreCase);
                var match = withProfile.FirstOrDefault(x => installed.Contains(x.ExeName));
                if (match != null)
                    return match;
            }

            return withProfile.FirstOrDefault();
        }

        // Replaces the "applied" message when a game that uses the saved profile is running.
        private async Task SuggestRestartAsync(int snackbarToken)
        {
            var profileName = _currentProfile;
            var apps = await GetRunningAppsAsync();
            var game = string.IsNullOrEmpty(profileName)
                ? PickRunningGame(apps)
                : apps.FirstOrDefault(x => string.Equals(x.ProfileName, profileName, StringComparison.OrdinalIgnoreCase));

            if (game != null && snackbarToken == _snackbarToken)
                ShowSnackbar($"Applied. Restart {game.ProfileName} to see the changes.");
        }
    }
}
