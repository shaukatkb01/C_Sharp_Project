using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;

namespace SupplyBranch.Helpers
{
    /// <summary>
    /// Small, dependency-free user settings store. Values are kept in
    /// %APPDATA%\SupplyBranch\ui-settings.txt so window placement, sidebar
    /// state and the last opened module survive restarts.
    /// </summary>
    public static class UiSettings
    {
        private static readonly object SyncRoot = new object();
        private static Dictionary<string, string> _values;
        private static bool _loaded;

        private static string SettingsFilePath
        {
            get
            {
                string folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "SupplyBranch");

                Directory.CreateDirectory(folder);
                return Path.Combine(folder, "ui-settings.txt");
            }
        }

        private static Dictionary<string, string> Values
        {
            get
            {
                if (_loaded)
                    return _values;

                lock (SyncRoot)
                {
                    if (_loaded)
                        return _values;

                    _values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                    try
                    {
                        string path = SettingsFilePath;
                        if (File.Exists(path))
                        {
                            foreach (string line in File.ReadAllLines(path))
                            {
                                int separator = line.IndexOf('=');
                                if (separator <= 0)
                                    continue;

                                string key = line.Substring(0, separator).Trim();
                                string value = line.Substring(separator + 1);

                                if (key.Length > 0)
                                    _values[key] = value;
                            }
                        }
                    }
                    catch
                    {
                        // A corrupt settings file must never stop the app.
                    }

                    _loaded = true;
                    return _values;
                }
            }
        }

        public static string GetString(string key, string fallback)
        {
            if (string.IsNullOrWhiteSpace(key))
                return fallback;

            string value;
            return Values.TryGetValue(key, out value) ? value : fallback;
        }

        public static void SetString(string key, string value)
        {
            if (string.IsNullOrWhiteSpace(key))
                return;

            lock (SyncRoot)
            {
                Values[key] = value ?? string.Empty;
                Save();
            }
        }

        public static bool GetBool(string key, bool fallback)
        {
            string value = GetString(key, null);
            if (string.IsNullOrWhiteSpace(value))
                return fallback;

            bool parsed;
            return bool.TryParse(value, out parsed) ? parsed : fallback;
        }

        public static void SetBool(string key, bool value)
        {
            SetString(key, value ? "true" : "false");
        }

        public static int GetInt(string key, int fallback)
        {
            string value = GetString(key, null);
            if (string.IsNullOrWhiteSpace(value))
                return fallback;

            int parsed;
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed)
                ? parsed
                : fallback;
        }

        public static void SetInt(string key, int value)
        {
            SetString(key, value.ToString(CultureInfo.InvariantCulture));
        }

        public static Rectangle? GetBounds(string key)
        {
            string value = GetString(key, null);
            if (string.IsNullOrWhiteSpace(value))
                return null;

            string[] parts = value.Split(',');
            if (parts.Length != 4)
                return null;

            int x, y, width, height;
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out x) ||
                !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out y) ||
                !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out width) ||
                !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out height))
                return null;

            if (width <= 0 || height <= 0)
                return null;

            return new Rectangle(x, y, width, height);
        }

        public static void SetBounds(string key, Rectangle bounds)
        {
            SetString(
                key,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "{0},{1},{2},{3}",
                    bounds.X,
                    bounds.Y,
                    bounds.Width,
                    bounds.Height));
        }

        private static void Save()
        {
            try
            {
                StringBuilder builder = new StringBuilder();

                foreach (KeyValuePair<string, string> pair in _values)
                {
                    builder.Append(pair.Key);
                    builder.Append('=');
                    builder.Append(pair.Value);
                    builder.AppendLine();
                }

                File.WriteAllText(SettingsFilePath, builder.ToString());
            }
            catch
            {
                // Settings are a convenience; never surface an I/O error.
            }
        }
    }
}
