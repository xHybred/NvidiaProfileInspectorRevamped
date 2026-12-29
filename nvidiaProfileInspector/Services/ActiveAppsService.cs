namespace nvidiaProfileInspector.Services
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Text;
    using System.Windows.Media;

    public sealed class ActiveAppInfo
    {
        public string Title { get; set; }
        public string ExeName { get; set; }
        public string ExePath { get; set; }
        public ImageSource Icon { get; set; }
    }

    public static class ActiveAppsService
    {
        private const uint ProcessQueryInformation = 0x0400;
        private const uint ProcessQueryLimitedInformation = 0x1000;
        private const uint ProcessVmRead = 0x0010;
        private const uint ListModulesAll = 0x03;
        private const int DwmwaCloaked = 14;

        // dxgi.dll is left out because most desktop programs load it.
        private static readonly HashSet<string> GraphicsModules = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "d3d8.dll", "d3d9.dll", "d3d10.dll", "d3d10_1.dll", "d3d11.dll", "d3d12.dll", "opengl32.dll", "vulkan-1.dll"
        };

        /// <summary>
        /// Returns running apps that have a visible window and use a 3D API, most recently used first.
        /// </summary>
        public static List<ActiveAppInfo> GetActiveApps()
        {
            var apps = new List<ActiveAppInfo>();
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";

            foreach (var window in GetWindowTitlesByProcess())
            {
                var path = GetProcessPath(window.Key);
                if (string.IsNullOrEmpty(path)
                    || path.StartsWith(windowsDirectory, StringComparison.OrdinalIgnoreCase)
                    || seenPaths.Contains(path)
                    || !UsesGraphicsApi(window.Key))
                    continue;

                seenPaths.Add(path);
                apps.Add(new ActiveAppInfo
                {
                    Title = window.Value,
                    ExeName = Path.GetFileName(path),
                    ExePath = path,
                    Icon = InstalledGamesService.GetIcon(path)
                });
            }

            return apps;
        }

        private static List<KeyValuePair<uint, string>> GetWindowTitlesByProcess()
        {
            var windows = new List<KeyValuePair<uint, string>>();
            var seenProcesses = new HashSet<uint> { GetCurrentProcessId() };

            // EnumWindows walks top-level windows in Z-order, front to back.
            EnumWindows((hWnd, lParam) =>
            {
                if (!IsWindowVisible(hWnd))
                    return true;

                if (DwmGetWindowAttribute(hWnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                    return true;

                var title = new StringBuilder(256);
                if (GetWindowText(hWnd, title, title.Capacity) == 0)
                    return true;

                GetWindowThreadProcessId(hWnd, out uint processId);
                if (processId != 0 && seenProcesses.Add(processId))
                    windows.Add(new KeyValuePair<uint, string>(processId, title.ToString()));

                return true;
            }, IntPtr.Zero);

            return windows;
        }

        private static string GetProcessPath(uint processId)
        {
            var process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
            if (process == IntPtr.Zero)
                return null;

            try
            {
                var path = new StringBuilder(1024);
                var length = path.Capacity;
                return QueryFullProcessImageName(process, 0, path, ref length) ? path.ToString() : null;
            }
            finally
            {
                CloseHandle(process);
            }
        }

        private static bool UsesGraphicsApi(uint processId)
        {
            // Anti-cheat software can block reading a game's modules, so unreadable processes stay in the list.
            var process = OpenProcess(ProcessQueryInformation | ProcessVmRead, false, processId);
            if (process == IntPtr.Zero)
                return true;

            try
            {
                var modules = new IntPtr[1024];
                if (!EnumProcessModulesEx(process, modules, modules.Length * IntPtr.Size, out int needed, ListModulesAll))
                    return true;

                if (needed > modules.Length * IntPtr.Size)
                {
                    modules = new IntPtr[needed / IntPtr.Size];
                    if (!EnumProcessModulesEx(process, modules, modules.Length * IntPtr.Size, out needed, ListModulesAll))
                        return true;
                }

                var count = Math.Min(needed / IntPtr.Size, modules.Length);
                var name = new StringBuilder(260);
                for (var i = 0; i < count; i++)
                {
                    name.Clear();
                    if (GetModuleBaseName(process, modules[i], name, name.Capacity) > 0
                        && GraphicsModules.Contains(name.ToString()))
                        return true;
                }

                return false;
            }
            finally
            {
                CloseHandle(process);
            }
        }

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hWnd, int attribute, out int value, int size);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentProcessId();

        [DllImport("kernel32.dll")]
        private static extern IntPtr OpenProcess(uint access, bool inheritHandle, uint processId);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int length);

        [DllImport("psapi.dll")]
        private static extern bool EnumProcessModulesEx(IntPtr process, [Out] IntPtr[] modules, int size, out int needed, uint filter);

        [DllImport("psapi.dll", CharSet = CharSet.Unicode)]
        private static extern uint GetModuleBaseName(IntPtr process, IntPtr module, StringBuilder name, int size);
    }
}
