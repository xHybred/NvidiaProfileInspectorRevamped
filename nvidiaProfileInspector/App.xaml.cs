namespace nvidiaProfileInspector
{
    using nvidiaProfileInspector.Common;
    using nvidiaProfileInspector.Common.Helper;
    using nvidiaProfileInspector.Common.Updates;
    using nvidiaProfileInspector.Native.NVAPI2;
    using nvidiaProfileInspector.Native.WINAPI;
    using nvidiaProfileInspector.Services;
    using nvidiaProfileInspector.UI.ViewModels;
    using nvidiaProfileInspector.UI.Views;
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using System.Windows;
    using System.Windows.Controls.Primitives;
    using System.Windows.Interop;
    using System.Windows.Media;
    using System.Windows.Threading;

    public partial class App : Application
    {
        private static Mutex _mutex;
        private static bool _mutexOwned;
        private static AppBootstrapper _bootstrapper;
        private static string _logFilePath;
        private StartupSplashScreen _startupSplashScreen;
        private readonly StartupOptions _startupOptions;
        private readonly Task<AppBootstrapper> _bootstrapperTask;
        private const string SingleInstanceMutexName = "nvidiaProfileInspector";
        internal const string ImportFilesMessagePrefix = "ImportNipFiles:";
        internal const string LegacyProfilesImportedMessage = "ProfilesImported";

        public static AppBootstrapper Bootstrapper => _bootstrapper;

        public static bool JustUpdated { get; private set; }

        public App()
        {
            _startupOptions = ParseStartupOptions(Environment.GetCommandLineArgs().Skip(1));

            // The services take about as long as the app resources and the splash screen, so both load at once.
            if (_startupOptions.RequiresSingleInstanceMutex && TryAcquireSingleInstanceMutex())
            {
                JustUpdated = UserSettings.RecordRunningVersion(AppUpdateService.GetCurrentVersion());
                _bootstrapperTask = Task.Run(() => HasCompatibleDriver(_startupOptions) ? CreateBootstrapper() : null);
            }

            // Command line imports and exports write to the driver at once, so only the full app reads ahead.
            _bootstrapperTask?.ContinueWith(
                task => task.Result?.Resolve<DrsSettingsService>().PreloadProfiles(),
                TaskContinuationOptions.OnlyOnRanToCompletion);
        }

        private bool HasArgument(IEnumerable<string> args, string name)
        {
            return args.Any(_ => string.Equals(_, name, StringComparison.InvariantCultureIgnoreCase));
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            var startupOptions = _startupOptions;

            RegisterUnhandledExceptionHandlers();
            base.OnStartup(e);

            if (!startupOptions.RequiresSingleInstanceMutex)
            {
                HandleStartupCommandWithoutMutex(startupOptions);
                return;
            }

            if (!_mutexOwned)
            {
                ActivateRunningInstance();
                Shutdown();
                return;
            }

            if (startupOptions.UseSoftwareRendering)
            {
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            }

            if (startupOptions.DisableTransparency)
            {
                Resources["SearchableComboBoxPopupAllowsTransparency"] = false;
                Resources["SearchableComboBoxPopupAnimation"] = PopupAnimation.None;
            }

            ShowStartupSplashScreen();
            if (!EnsureCompatibleDriver(startupOptions))
                return;

            RunFullApplication(startupOptions);
        }

        private void RegisterUnhandledExceptionHandlers()
        {
            if (Debugger.IsAttached)
                return;

            DispatcherUnhandledException += App_DispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
        }

        private void HandleStartupCommandWithoutMutex(StartupOptions startupOptions)
        {
            if (startupOptions.CreateCustomSettingNames)
            {
                WriteCustomSettingNamesFile();
                Shutdown();
                return;
            }

            if (startupOptions.HasImportFiles)
            {
                HandleImportStartupCommand(startupOptions);
                Shutdown();
                return;
            }

            if (startupOptions.ExportCustomized)
            {
                if (EnsureCompatibleDriver(startupOptions))
                    ExportCustomizedProfiles();

                Shutdown();
                return;
            }
        }

        private void HandleImportStartupCommand(StartupOptions startupOptions)
        {
            // This headless flow may open the import-mode prompt as the very first window.
            // Under the default OnMainWindowClose mode WPF would adopt that prompt as the
            // MainWindow and shut the app down when it closes - before the result message box
            // can show. The branch ends with an explicit Shutdown(), so opt out of auto-shutdown.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            // Forward the explicit mode (or "prompt") so the running instance handles it
            // the same way this process would have.
            if (TryForwardImportFilesToRunningInstance(startupOptions.NipFiles, ResolveForcedImportMode(startupOptions), bringToFront: !startupOptions.IsSilentMode))
                return;

            if (!EnsureCompatibleDriver(startupOptions))
                return;

            InitializeBootstrapper();
            HandleImportArguments(startupOptions);
        }

        private bool TryAcquireSingleInstanceMutex()
        {
            _mutex = new Mutex(true, SingleInstanceMutexName, out _mutexOwned);
            return _mutexOwned;
        }

        private bool EnsureCompatibleDriver(StartupOptions startupOptions)
        {
            if (HasCompatibleDriver(startupOptions))
                return true;

            CloseStartupSplashScreen();
            MessageBoxViewModel.Show("No compatible NVIDIA Driver was detected on your system. Your NVIDIA GPU might be disabled.", "NVPI Revamped", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return false;
        }

        private static bool HasCompatibleDriver(StartupOptions startupOptions)
        {
            return startupOptions.UseMockDriver
                || NvapiDrsWrapper.Instance.NvAPI_Initialize != null && NvapiDrsWrapper.Instance.SYS_GetDriverAndBranchVersion != null;
        }

        private void ShowStartupSplashScreen()
        {
            if (Debugger.IsAttached)
                return;

            if (UserSettings.LoadSettings().DisableSplashScreen)
                return;

            _startupSplashScreen = StartupSplashScreen.Show();
        }

        private void RunFullApplication(StartupOptions startupOptions)
        {
            if (!startupOptions.UseMockDriver)
                Task.Run(RunCommonStartupTasks);

            PrewarmPopupCreateWindow();
            InitializeBootstrapper();

            // Creating the theme manager applies the saved theme.
            _bootstrapper.Resolve<ThemeManager>();

            // Defer MainWindow creation to ensure resources are loaded
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var mainWindow = new MainWindow(startupOptions.ShowOnlyCustomizedSettings, startupOptions.DisableInitialScan);
                mainWindow.ContentRendered += MainWindow_ContentRendered;
                mainWindow.Closed += MainWindow_Closed;
                MainWindow = mainWindow;
                mainWindow.Show();
            }), DispatcherPriority.Background);
        }

        private void PrewarmPopupCreateWindow()
        {
            var dummyPopup = new System.Windows.Controls.Primitives.Popup
            {
                Width = 1,
                Height = 1,
                AllowsTransparency = true,
                Opacity = 0,
                Child = new System.Windows.Controls.Border()
            };
            dummyPopup.IsOpen = true;
            dummyPopup.IsOpen = false;
        }

        private static void RunCommonStartupTasks()
        {
            try
            {
                SafeNativeMethods.DeleteFile(Environment.GetCommandLineArgs()[0] + ":Zone.Identifier");
            }
            catch { }

            try
            {
                FileAssociationHelper.RegisterNipAssociation();
            }
            catch { }
        }

        private void InitializeBootstrapper()
        {
            _bootstrapper = _bootstrapperTask?.GetAwaiter().GetResult() ?? CreateBootstrapper();
        }

        private static AppBootstrapper CreateBootstrapper()
        {
            var bootstrapper = new AppBootstrapper();
            bootstrapper.Initialize();
            return bootstrapper;
        }

        private void ExportCustomizedProfiles()
        {
            InitializeBootstrapper();
            var path = Path.Combine(
                Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),
                $"CustomProfiles_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.nip");
            _bootstrapper.Resolve<nvidiaProfileInspector.Common.DrsImportService>().ExportAllCustomizedProfiles(path);
        }

        private void MainWindow_ContentRendered(object sender, EventArgs e)
        {
            if (sender is Window window)
            {
                window.ContentRendered -= MainWindow_ContentRendered;
                BringMainWindowToFront(window);
            }

            CloseStartupSplashScreen();
        }

        private void MainWindow_Closed(object sender, EventArgs e)
        {
            if (sender is Window window)
                window.Closed -= MainWindow_Closed;

            CloseStartupSplashScreen();
        }

        private void CloseStartupSplashScreen()
        {
            _startupSplashScreen?.Dispose();
            _startupSplashScreen = null;
        }

        private void BringMainWindowToFront(Window window)
        {
            if (window == null)
                return;

            if (window.WindowState == WindowState.Minimized)
                window.WindowState = WindowState.Normal;

            var handle = new WindowInteropHelper(window).Handle;
            if (handle != IntPtr.Zero)
            {
                // Last-resort guard: if the window ended up outside every monitor, move it back
                // before activation. Otherwise the app would appear to start with no visible window.
                WindowPlacementHelper.EnsureHandleOnScreen(handle);
            }

            window.Activate();
            window.Focus();

            if (handle != IntPtr.Zero)
                new MessageHelper().bringAppToFront(handle.ToInt32());
        }

        private void HandleImportArguments(StartupOptions startupOptions)
        {
            try
            {
                var importService = _bootstrapper.Resolve<DrsImportService>();

                var mode = ResolveForcedImportMode(startupOptions);
                if (mode == null)
                {
                    // Interactive launch (e.g. file-association double-click) without a running
                    // instance and without an explicit switch. Only ask before touching profiles
                    // when an existing profile would be affected; new profiles are just created.
                    CloseStartupSplashScreen();
                    if (importService.AnyImportedProfileExists(startupOptions.NipFiles))
                    {
                        mode = UI.Views.Dialogs.ProfileImportModePrompt.Ask(null, startupOptions.NipFiles.Length);
                        if (mode == null)
                            return; // cancelled
                    }
                    else
                    {
                        mode = ProfileImportMode.Replace;
                    }
                }

                var report = ImportNipFiles(importService, startupOptions.NipFiles, mode.Value);

                if (startupOptions.IsSilentMode)
                    return;

                if (string.IsNullOrWhiteSpace(report))
                    MessageBoxViewModel.Show("Profile(s) imported successfully!", "Import", MessageBoxButton.OK, MessageBoxImage.Information);
                else
                    MessageBoxViewModel.Show($"Some profile(s) could not be imported!\r\n\r\n{report}", "Import Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                MessageBoxViewModel.Show($"Import Error: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private StartupOptions ParseStartupOptions(IEnumerable<string> args)
        {
            var arguments = args?.ToArray() ?? Array.Empty<string>();
            var nipFiles = arguments
                .Where(File.Exists)
                .Where(path => string.Equals(Path.GetExtension(path), ".nip", StringComparison.InvariantCultureIgnoreCase))
                .Select(Path.GetFullPath)
                .Distinct(StringComparer.InvariantCultureIgnoreCase)
                .ToArray();

            return new StartupOptions
            {
                NipFiles = nipFiles,
                CreateCustomSettingNames = HasArgument(arguments, "-createCSN"),
                ShowOnlyCustomizedSettings = HasArgument(arguments, "-showOnlyCSN"),
                DisableInitialScan = HasArgument(arguments, "-disableScan"),
                IsSilentMode = HasArgument(arguments, "-silentImport") || HasArgument(arguments, "-silent"),
                ExportCustomized = HasArgument(arguments, "-exportCustomized"),
                UseMockDriver = HasArgument(arguments, "-mock"),
                UseSoftwareRendering = HasArgument(arguments, "-useSoftwareRendering"),
                DisableTransparency = HasArgument(arguments, "-disableTransparency"),
                ImportMode = ParseImportMode(arguments)
            };
        }

        private ProfileImportMode? ParseImportMode(IEnumerable<string> arguments)
        {
            if (HasArgument(arguments, "-mergeImport"))
                return ProfileImportMode.Merge;
            if (HasArgument(arguments, "-replaceImport"))
                return ProfileImportMode.Replace;
            return null;
        }

        /// <summary>
        /// Resolves the import mode for a non-interactive context: an explicit switch wins,
        /// silent mode falls back to Replace (legacy behavior), otherwise null = ask the user.
        /// </summary>
        private ProfileImportMode? ResolveForcedImportMode(StartupOptions startupOptions)
        {
            if (startupOptions.ImportMode.HasValue)
                return startupOptions.ImportMode.Value;
            if (startupOptions.IsSilentMode)
                return ProfileImportMode.Replace;
            return null;
        }

        private void WriteCustomSettingNamesFile()
        {
            var xml = EmbeddedResourceHelper.GetFileAsString("nvidiaProfileInspector.CustomSettingNames.xml") ?? string.Empty;
            File.WriteAllText("CustomSettingNames.xml", xml, Encoding.UTF8);
        }

        private string ImportNipFiles(DrsImportService importService, IEnumerable<string> filePaths, ProfileImportMode mode)
        {
            var files = (filePaths ?? Array.Empty<string>()).ToArray();
            var report = importService.ImportProfiles(files, mode);

            GC.Collect();
            NotifyRunningInstanceAboutImportedProfiles();

            return report;
        }

        private static IEnumerable<IntPtr> GetOtherInstanceWindows()
        {
            using (var current = Process.GetCurrentProcess())
            {
                foreach (var process in Process.GetProcessesByName(current.ProcessName))
                {
                    if (process.Id != current.Id && process.MainWindowHandle != IntPtr.Zero)
                        yield return process.MainWindowHandle;
                }
            }
        }

        private static void NotifyRunningInstanceAboutImportedProfiles()
        {
            foreach (var window in GetOtherInstanceWindows())
                new MessageHelper().sendWindowsStringMessage((int)window, 0, LegacyProfilesImportedMessage);
        }

        private static bool TryForwardImportFilesToRunningInstance(string[] files, ProfileImportMode? forcedMode, bool bringToFront)
        {
            var window = GetOtherInstanceWindows().FirstOrDefault();
            if (window == IntPtr.Zero)
                return false;

            var messageHelper = new MessageHelper();
            messageHelper.sendWindowsStringMessage((int)window, 0, BuildImportFilesMessage(files, forcedMode));
            if (bringToFront)
                messageHelper.bringAppToFront((int)window);

            return true;
        }

        private static void ActivateRunningInstance()
        {
            var window = GetOtherInstanceWindows().FirstOrDefault();
            if (window == IntPtr.Zero)
            {
                MessageBoxViewModel.Show("NVPI Revamped is already running.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // The window may be outside every monitor, where bringing it to the front shows nothing.
            WindowPlacementHelper.EnsureHandleOnScreen(window);
            new MessageHelper().bringAppToFront((int)window);
        }

        internal static string BuildImportFilesMessage(IEnumerable<string> filePaths, ProfileImportMode? forcedMode)
        {
            var files = filePaths?.ToArray() ?? Array.Empty<string>();
            // First line carries the mode token (prompt|merge|replace), the rest are file paths.
            var modeToken = forcedMode.HasValue ? forcedMode.Value.ToString().ToLowerInvariant() : "prompt";
            return ImportFilesMessagePrefix + string.Join("\n", new[] { modeToken }.Concat(files));
        }

        internal sealed class ImportFilesRequest
        {
            public ProfileImportMode? Mode { get; set; }
            public IReadOnlyList<string> Files { get; set; } = Array.Empty<string>();
        }

        internal static ImportFilesRequest ParseImportFilesMessage(string message)
        {
            var result = new ImportFilesRequest();
            if (string.IsNullOrWhiteSpace(message) || !message.StartsWith(ImportFilesMessagePrefix, StringComparison.InvariantCulture))
                return result;

            var tokens = message.Substring(ImportFilesMessagePrefix.Length)
                .Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0)
                return result;

            result.Mode = ParseModeToken(tokens[0]);

            result.Files = tokens.Skip(1)
                .Where(File.Exists)
                .Where(path => string.Equals(Path.GetExtension(path), ".nip", StringComparison.InvariantCultureIgnoreCase))
                .Select(Path.GetFullPath)
                .Distinct(StringComparer.InvariantCultureIgnoreCase)
                .ToArray();
            return result;
        }

        private static ProfileImportMode? ParseModeToken(string token)
        {
            if (string.Equals(token, "merge", StringComparison.OrdinalIgnoreCase))
                return ProfileImportMode.Merge;
            if (string.Equals(token, "replace", StringComparison.OrdinalIgnoreCase))
                return ProfileImportMode.Replace;
            return null; // "prompt" or anything unexpected -> ask interactively
        }

        private void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            HandleException(e.Exception);
            e.Handled = true;
        }

        private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            if (e.ExceptionObject is Exception ex)
            {
                HandleException(ex, isShutdown: true);
            }
        }

        private static string GetDriverVersionSafe()
        {
            // NVAPI access itself may be the crash cause (e.g. no NVIDIA driver installed),
            // so the crash logger must never die on it.
            try
            {
                var version = Common.DrsSettingsServiceBase.DriverVersion;
                var branch = Common.DrsSettingsServiceBase.DriverBranch;
                return version > 0
                    ? version.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) +
                        (string.IsNullOrEmpty(branch) ? "" : $" ({branch})")
                    : "unknown";
            }
            catch
            {
                return "unknown";
            }
        }

        private void HandleException(Exception exception, bool isShutdown = false)
        {
            try
            {
                string productName = ((AssemblyProductAttribute)Attribute.GetCustomAttribute(
                        Assembly.GetExecutingAssembly(), typeof(AssemblyProductAttribute))).Product;

                var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), productName);
                Directory.CreateDirectory(path);

                // Create logs directory if it doesn't exist
                var logsDir = Path.Combine(path, "Logs");
                Directory.CreateDirectory(logsDir);

                // Generate log file name with timestamp
                var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
                _logFilePath = Path.Combine(logsDir, $"Crash_{timestamp}.log");

                // Write detailed log
                var logContent = new System.Text.StringBuilder();
                logContent.AppendLine("=== NVPI Revamped Crash Report ===");
                logContent.AppendLine($"Date/Time: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                logContent.AppendLine($"Version: {GetType().Assembly.GetName().Version}");
                logContent.AppendLine($"OS: {Environment.OSVersion}");
                logContent.AppendLine($"64-bit: {Environment.Is64BitOperatingSystem}");
                logContent.AppendLine($"Driver: {GetDriverVersionSafe()}");
                logContent.AppendLine();
                logContent.AppendLine("=== Exception Details ===");
                logContent.AppendLine($"Type: {exception.GetType().FullName}");
                logContent.AppendLine($"Message: {exception.Message}");
                logContent.AppendLine($"Source: {exception.Source}");
                logContent.AppendLine($"TargetSite: {exception.TargetSite}");
                logContent.AppendLine($"StackTrace: {exception.StackTrace}");

                if (exception.InnerException != null)
                {
                    logContent.AppendLine();
                    logContent.AppendLine("=== Inner Exception ===");
                    logContent.AppendLine($"Type: {exception.InnerException.GetType().FullName}");
                    logContent.AppendLine($"Message: {exception.InnerException.Message}");
                    logContent.AppendLine($"StackTrace: {exception.InnerException.StackTrace}");
                }

                File.WriteAllText(_logFilePath, logContent.ToString());

                // Show error message with link to log file
                var message = $"An unexpected error occurred:\n\n{exception.Message}\n\n" +
                             $"A detailed crash log has been created at:\n{_logFilePath}\n\n" +
                             $"Would you like to open the log file location?";

                var result = MessageBoxViewModel.Show(message, "Error", MessageBoxButton.YesNo, MessageBoxImage.Error);

                if (result == MessageBoxResult.Yes)
                {
                    try
                    {
                        // Open folder containing the log file
                        System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{_logFilePath}\"");
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                // If logging fails, show basic error
                MessageBox.Show(
                    $"An unexpected error occurred:\n\n{exception.Message}\n\n{ex.Message}",
                    "Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            CloseStartupSplashScreen();
            _bootstrapper?.Dispose();
            if (_mutexOwned)
                _mutex?.ReleaseMutex();
            _mutex?.Dispose();
            base.OnExit(e);
        }

        private sealed class StartupOptions
        {
            public bool CreateCustomSettingNames { get; set; }
            public bool DisableInitialScan { get; set; }
            public bool IsSilentMode { get; set; }
            public string[] NipFiles { get; set; } = Array.Empty<string>();
            public bool ShowOnlyCustomizedSettings { get; set; }
            public bool ExportCustomized { get; set; }
            public bool UseMockDriver { get; set; }

            /// <summary>Explicit import mode from the command line; null = ask interactively.</summary>
            public ProfileImportMode? ImportMode { get; set; }

            public bool HasImportFiles => NipFiles.Length > 0;
            public bool RequiresSingleInstanceMutex => !CreateCustomSettingNames && !HasImportFiles && !ExportCustomized;

            public bool UseSoftwareRendering { get; set; }
            public bool DisableTransparency { get; set; }
        }
    }
}
