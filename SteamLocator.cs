using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading;
using Microsoft.Win32;

namespace Dota2Hotkeys
{
    public static partial class Steam
    {
        static bool IsPathError(Exception e)
        {
            return e is IOException || e is UnauthorizedAccessException || e is SecurityException ||
                e is ArgumentException || e is NotSupportedException;
        }

        static IEnumerable<string> RunningClients()
        {
            var paths = new List<string>();
            foreach (var process in Process.GetProcessesByName("steam"))
            {
                using (process)
                {
                    try { paths.Add(process.MainModule.FileName); }
                    catch (Win32Exception) { }
                    catch (InvalidOperationException) { }
                }
            }
            return paths;
        }

        static string RegistryPath(RegistryHive hive, RegistryView view, string key, string value)
        {
            try
            {
                using (var root = RegistryKey.OpenBaseKey(hive, view))
                using (var entry = root.OpenSubKey(key))
                    return entry == null ? null : entry.GetValue(value) as string;
            }
            catch (Exception e) { if (!IsPathError(e)) throw; return null; }
        }

        static IEnumerable<string> RegisteredClients()
        {
            var views = Environment.Is64BitOperatingSystem
                ? new[] { RegistryView.Registry64, RegistryView.Registry32 }
                : new[] { RegistryView.Registry32 };
            foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
            foreach (var view in views)
            {
                yield return RegistryPath(hive, view, @"SOFTWARE\Valve\Steam", "SteamPath");
                yield return RegistryPath(hive, view, @"SOFTWARE\Valve\Steam", "SteamExe");
                yield return RegistryPath(hive, view, @"SOFTWARE\Valve\Steam", "InstallPath");
                yield return RegistryPath(hive, view, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam", "InstallLocation");
                yield return RegistryPath(hive, view, @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\steam.exe", null);
            }
        }

        static string InstalledClient(string hint)
        {
            string root = Normalize(hint);
            return root != null && File.Exists(Path.Combine(root, "steam.exe")) ? root : null;
        }

        static IEnumerable<string> LocalVolumes()
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                string path;
                try
                {
                    if ((drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.Removable) || !drive.IsReady) continue;
                    path = drive.RootDirectory.FullName;
                }
                catch (Exception e) { if (!IsPathError(e)) throw; continue; }
                yield return path;
            }
        }

        public static string FindFolder()
        {
            try
            {
                if (File.Exists(Preference))
                {
                    string chosen = Normalize(File.ReadAllText(Preference));
                    if (chosen != null) return chosen;
                }
            }
            catch (Exception e) { if (!IsPathError(e)) throw; }

            var known = RunningClients().Concat(RegisteredClients());
            foreach (var path in known)
            {
                string found = InstalledClient(path);
                if (found != null) return found;
            }
            foreach (var special in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.LocalApplicationData })
            {
                string parent = Environment.GetFolderPath(special);
                if (String.IsNullOrEmpty(parent)) continue;
                string found = InstalledClient(Path.Combine(parent, "Steam"));
                if (found != null) return found;
            }
            return null;
        }

        public static string SearchVolumes(CancellationToken cancel)
        {
            string[] volumes = LocalVolumes().ToArray();
            foreach (var volume in volumes)
            foreach (var typical in new[] { "Steam", @"Games\Steam", @"Jogos\Steam", @"Program Files (x86)\Steam", @"Program Files\Steam" })
            {
                cancel.ThrowIfCancellationRequested();
                string found = InstalledClient(Path.Combine(volume, typical));
                if (found != null) return found;
            }
            return SearchDirectories(volumes, cancel);
        }

        // Breadth-first across all volumes, including arbitrarily named portable installations.
        public static string SearchDirectories(IEnumerable<string> roots, CancellationToken cancel)
        {
            var pending = new Queue<DirectoryInfo>(roots.Select(path => new DirectoryInfo(path)));
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            while (pending.Count > 0)
            {
                cancel.ThrowIfCancellationRequested();
                var dir = pending.Dequeue();
                try
                {
                    foreach (var child in dir.EnumerateDirectories())
                    {
                        cancel.ThrowIfCancellationRequested();
                        if (child.Name.Equals("userdata", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(dir.FullName, "steam.exe")))
                            return dir.FullName;
                        if (child.Name.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) ||
                            child.Name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase) ||
                            child.FullName.Equals(windows, StringComparison.OrdinalIgnoreCase)) continue;
                        try
                        {
                            if ((child.Attributes & FileAttributes.ReparsePoint) == 0) pending.Enqueue(child);
                        }
                        catch (Exception e) { if (!IsPathError(e)) throw; }
                    }
                }
                catch (Exception e) { if (!IsPathError(e)) throw; }
            }
            return null;
        }
    }
}
