using Microsoft.Data.SqlClient;
using System.Text.Json;

namespace SupplyBranchWeb.Helpers
{
    public sealed class DatabaseBackupService
    {
        private readonly DBHelper _db;
        private readonly IWebHostEnvironment _environment;
        private readonly IConfiguration _configuration;

        private sealed class BackupConfiguration
        {
            public string? Folder { get; set; }
        }

        public DatabaseBackupService(DBHelper db, IWebHostEnvironment environment, IConfiguration configuration)
        {
            _db = db;
            _environment = environment;
            _configuration = configuration;
        }

        private string ConfigurationPath => Path.Combine(_environment.ContentRootPath, "App_Data", "database-backup.json");

        public bool IsConfigured => !string.IsNullOrWhiteSpace(GetConfiguration().Folder);

        public string GetConfiguredFolder()
        {
            BackupConfiguration configuration = GetConfiguration();
            return !string.IsNullOrWhiteSpace(configuration.Folder)
                ? configuration.Folder.Trim()
                : string.Empty;
        }

        public string GetDefaultFolder()
        {
            return Path.Combine(GetBrowseRoot(), "backups");
        }

        public string GetBrowseRoot()
        {
            string? configuredRoot = _configuration["DatabaseBackup:BrowseRoot"];
            if (!string.IsNullOrWhiteSpace(configuredRoot))
                return Path.GetFullPath(configuredRoot.Trim());

            string? savedFolder = GetConfiguration().Folder;
            string? savedDriveRoot = string.IsNullOrWhiteSpace(savedFolder) ? null : Path.GetPathRoot(savedFolder.Trim());
            string root = string.IsNullOrWhiteSpace(savedDriveRoot)
                ? Path.Combine(_environment.ContentRootPath, "App_Data")
                : savedDriveRoot;
            return Path.GetFullPath(root);
        }

        public IReadOnlyList<string> GetSubfolders(string? path)
        {
            string root = GetBrowseRoot();
            Directory.CreateDirectory(root);
            string current = string.IsNullOrWhiteSpace(path) ? root : Path.GetFullPath(path.Trim());

            if (!IsWithinRoot(root, current))
                throw new InvalidOperationException("The selected folder is outside the permitted backup folders.");

            return Directory.GetDirectories(current)
                .Where(directory => IsWithinRoot(root, directory))
                .OrderBy(directory => Path.GetFileName(directory), StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        public bool IsWithinBrowseRoot(string path)
        {
            return IsWithinRoot(GetBrowseRoot(), Path.GetFullPath(path.Trim()));
        }

        private static bool IsWithinRoot(string root, string path)
        {
            string relative = Path.GetRelativePath(root, path);
            return relative == "." ||
                (!Path.IsPathRooted(relative) && relative != ".." &&
                 !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
                 !relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal));
        }

        public string GetBackupFolder()
        {
            string configured = GetConfiguredFolder();
            string folder = string.IsNullOrWhiteSpace(configured) ? GetDefaultFolder() : Path.GetFullPath(configured);
            if (!IsWithinBrowseRoot(folder))
                throw new InvalidOperationException("The configured backup folder is outside the permitted backup location. Choose it again.");

            return folder;
        }

        public void SetFolder(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
                throw new ArgumentException("Backup folder is required.", nameof(folder));

            string fullPath = Path.GetFullPath(folder.Trim());
            if (!IsWithinBrowseRoot(fullPath))
                throw new InvalidOperationException("Choose a folder inside the permitted backup location.");

            Directory.CreateDirectory(fullPath);

            BackupConfiguration configuration = GetConfiguration();
            configuration.Folder = fullPath;
            SaveConfiguration(configuration);
        }

        public string CreateBackup(string prefix = "SupplyDB", bool overwriteExisting = false)
        {
            string folder = GetBackupFolder();
            Directory.CreateDirectory(folder);

            string fileName = overwriteExisting ? "SupplyDB.bak" : $"{prefix}_{DateTime.Now:yyyyMMdd_HHmmss}.bak";
            string fullPath = Path.Combine(folder, fileName);

            SqlConnectionStringBuilder connection = new SqlConnectionStringBuilder(_configuration.GetConnectionString("DefaultConnection"));
            string databaseName = string.IsNullOrWhiteSpace(connection.InitialCatalog)
                ? "SupplyDB"
                : connection.InitialCatalog;

            _db.ExecuteNonQuery(
                $@"BACKUP DATABASE [{databaseName.Replace("]", "]]")}]
                   TO DISK = @BackupPath
                   WITH FORMAT, INIT,
                        NAME = '{prefix.Replace("'", "''")} Full Backup',
                        STATS = 10;",
                new[] { new SqlParameter("@BackupPath", fullPath) });

            return fullPath;
        }

        private BackupConfiguration GetConfiguration()
        {
            try
            {
                if (System.IO.File.Exists(ConfigurationPath))
                {
                    string json = System.IO.File.ReadAllText(ConfigurationPath);
                    BackupConfiguration? saved = JsonSerializer.Deserialize<BackupConfiguration>(json);
                    if (saved != null)
                        return saved;
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                throw new InvalidOperationException("The saved database backup settings could not be read.", ex);
            }

            string? configuredFolder = _configuration["DatabaseBackup:Folder"];

            return new BackupConfiguration
            {
                Folder = string.IsNullOrWhiteSpace(configuredFolder) ? null : configuredFolder
            };
        }

        private void SaveConfiguration(BackupConfiguration configuration)
        {
            string folder = Path.GetDirectoryName(ConfigurationPath)!;
            Directory.CreateDirectory(folder);

            string temporaryPath = ConfigurationPath + ".tmp";
            string json = JsonSerializer.Serialize(configuration, new JsonSerializerOptions { WriteIndented = true });
            System.IO.File.WriteAllText(temporaryPath, json);
            System.IO.File.Move(temporaryPath, ConfigurationPath, true);
        }
    }
}
