using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

using ECommons.DalamudServices;

namespace CatTweaks.Helpers;

internal static class LauncherLocator {
    private struct ProcessInfo {
        public nint ExitStatus;
        public nint AddressPEB;
        public nint AffinityMask;
        public nint BasePriority;
        public nint UniqueProcessId;
        public nint ParentProcessId;
    }

    // Looks for where the program that started the game is located
    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(nint handle, int infoClass, ref ProcessInfo info, int size, out int returned);

    internal static string FindLauncher() {
        try {
            if (!OperatingSystem.IsWindows()) {
                throw new PlatformNotSupportedException();
            }

            var info = new ProcessInfo();

            using var self = Process.GetCurrentProcess();

            if (NtQueryInformationProcess(self.Handle, 0, ref info, Marshal.SizeOf<ProcessInfo>(), out _) == 0) {
                using var parent = Process.GetProcessById((int)info.ParentProcessId);
                var path = parent.MainModule?.FileName;

                if (!string.IsNullOrEmpty(path) && Path.GetFileName(path).StartsWith("XIVLauncher", StringComparison.OrdinalIgnoreCase) && File.Exists(path)) {
                    return path;
                }
            }
        } catch { }

        var candidates = new[] {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XIVLauncher", "current", "XIVLauncher.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XIVLauncher", "XIVLauncher.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "XIVLauncher", "XIVLauncher.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "XIVLauncher", "XIVLauncher.exe")
        };

        foreach (var candidate in candidates) {
            if (File.Exists(candidate)) {
                return candidate;
            }
        }

        return string.Empty;
    }

    internal static string RoamingArgument() {
        try {
            var root = Svc.PluginInterface.ConfigDirectory.Parent?.Parent?.FullName;
            var normal = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XIVLauncher");

            if (!string.IsNullOrEmpty(root) && !string.Equals(Path.TrimEndingDirectorySeparator(root), normal, StringComparison.OrdinalIgnoreCase)) {
                return $"--roamingPath=\"{root}\"";
            }
        } catch { }

        return string.Empty;
    }
}
