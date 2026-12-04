using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

namespace SupplyBranch.Helpers
{
    /// <summary>
    /// Keeps desktop and Start Menu shortcut icons pointing at the running exe.
    /// An in-app ZIP update replaces the executable but leaves the shortcuts
    /// untouched, so the new icon appears only after the icon location is
    /// refreshed. The check is cheap and safe to run on every start.
    /// </summary>
    internal static class ShortcutIcon
    {
        public static void RefreshInBackground()
        {
            try
            {
                System.Threading.ThreadPool.QueueUserWorkItem(
                    delegate { Refresh(); });
            }
            catch
            {
                // Cosmetics must never block or crash application start.
            }
        }

        private static void Refresh()
        {
            try
            {
                string exe = Application.ExecutablePath;

                if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                    return;

                Type shellType = Type.GetTypeFromProgID("WScript.Shell");

                if (shellType == null)
                    return;

                object shell = Activator.CreateInstance(shellType);

                if (shell == null)
                    return;

                string expectedIcon = exe + ",0";
                bool changed = false;

                foreach (string folder in GetFolders())
                {
                    if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                        continue;

                    string[] files;

                    try
                    {
                        files = Directory.GetFiles(folder, "*.lnk");
                    }
                    catch
                    {
                        continue;
                    }

                    foreach (string file in files)
                    {
                        if (UpdateShortcut(shell, file, exe, expectedIcon))
                            changed = true;
                    }
                }

                if (changed)
                    RefreshIconCache();
            }
            catch
            {
                // Ignore.
            }
        }

        private static IEnumerable<string> GetFolders()
        {
            yield return Environment.GetFolderPath(
                Environment.SpecialFolder.DesktopDirectory);
            yield return Environment.GetFolderPath(
                Environment.SpecialFolder.CommonDesktopDirectory);
            yield return Environment.GetFolderPath(
                Environment.SpecialFolder.Programs);
            yield return Environment.GetFolderPath(
                Environment.SpecialFolder.CommonPrograms);
        }

        private static bool UpdateShortcut(
            object shell,
            string file,
            string exe,
            string expectedIcon)
        {
            try
            {
                dynamic link = shell;
                dynamic shortcut = link.CreateShortcut(file);

                string target = Convert.ToString(shortcut.TargetPath);
                string description = Convert.ToString(shortcut.Description);
                string name = Path.GetFileNameWithoutExtension(file)
                    .Replace(" ", string.Empty);
                string currentIcon = Convert.ToString(shortcut.IconLocation);

                if (!IsOurShortcut(target, name, description, exe))
                    return false;

                if (string.Equals(
                        currentIcon,
                        expectedIcon,
                        StringComparison.OrdinalIgnoreCase))
                    return false;

                shortcut.IconLocation = expectedIcon;
                shortcut.Save();
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsOurShortcut(
            string target,
            string name,
            string description,
            string exe)
        {
            if (!string.IsNullOrEmpty(target) &&
                string.Equals(target, exe, StringComparison.OrdinalIgnoreCase))
                return true;

            bool named = ContainsSupplyBranch(name) ||
                ContainsSupplyBranch(description) ||
                ContainsSupplyBranch(target);

            if (!named)
                return false;

            if (string.IsNullOrEmpty(target) || !File.Exists(target))
                return true;

            return IsInstallerStub(target);
        }

        private static bool ContainsSupplyBranch(string value)
        {
            return !string.IsNullOrEmpty(value) &&
                value.IndexOf(
                    "SupplyBranch",
                    StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsInstallerStub(string target)
        {
            return target.IndexOf(
                       @"\Microsoft\Installer\",
                       StringComparison.OrdinalIgnoreCase) >= 0 ||
                   target.IndexOf(
                       @"\Windows\Installer\",
                       StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void RefreshIconCache()
        {
            try
            {
                string root = Environment.GetFolderPath(
                    Environment.SpecialFolder.System);

                if (string.IsNullOrEmpty(root))
                    return;

                string ie4uinit = Path.Combine(root, "ie4uinit.exe");

                if (!File.Exists(ie4uinit))
                    return;

                ProcessStartInfo info = new ProcessStartInfo
                {
                    FileName = ie4uinit,
                    Arguments = "-show",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                using (Process process = Process.Start(info))
                {
                    if (process != null)
                        process.WaitForExit(5000);
                }
            }
            catch
            {
                // Ignore.
            }
        }
    }
}
