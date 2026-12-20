using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using SupplyBranchWeb.Helpers;
using SupplyBranchWeb.Services;

namespace SupplyBranchWeb.Controllers
{
    public class AdministrationController : BaseController
    {
        private readonly DBHelper _db;
        private readonly DatabaseBackupService _backupService;

        public AdministrationController(PermissionService permissions, DBHelper db, DatabaseBackupService backupService)
            : base(permissions)
        {
            _db = db;
            _backupService = backupService;
        }

        private string BackupFolder => _backupService.GetBackupFolder();

        // -----------------------------------------------------------------
        // Backup
        // -----------------------------------------------------------------
        [HttpGet]
        public IActionResult Backup()
        {
            if (!Can("Backup")) return AccessDenied();

            ViewBag.Files = ListBackups();
            ViewBag.BackupFolder = _backupService.GetBackupFolder();
            ViewBag.IsAdmin = Permissions.IsAdmin;
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Backup(string? fileName)
        {
            if (!Can("Backup")) return AccessDenied();

            try
            {
                string prefix = string.IsNullOrWhiteSpace(fileName)
                    ? "SupplyDB"
                    : Path.GetFileNameWithoutExtension(fileName.Trim());

                string backupPath = _backupService.CreateBackup(prefix);
                TempData["Success"] = $"Backup created: {Path.GetFileName(backupPath)}";
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Database backup failed: " + ex.Message;
            }

            return RedirectToAction(nameof(Backup));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult ChangeBackupLocation(string? backupFolder)
        {
            if (!Can("Backup") || !Permissions.IsAdmin) return AccessDenied();

            try
            {
                _backupService.SetFolder(backupFolder ?? string.Empty);
                TempData["Success"] = "Automatic backup location changed. All users will now use this shared folder.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Could not change the backup location: " + ex.Message;
            }

            return RedirectToAction(nameof(Backup));
        }

        [HttpGet]
        public IActionResult BrowseBackupFolders(string? path)
        {
            if (!Can("Backup") || !Permissions.IsAdmin) return Forbid();

            try
            {
                string root = _backupService.GetBrowseRoot();
                IReadOnlyList<string> folders = _backupService.GetSubfolders(path);
                string current = string.IsNullOrWhiteSpace(path) ? root : Path.GetFullPath(path.Trim());
                string? parent = string.Equals(current, root, StringComparison.OrdinalIgnoreCase)
                    ? null
                    : Directory.GetParent(current)?.FullName;

                return Json(new
                {
                    current,
                    parent,
                    folders = folders.Select(folder => new { path = folder, name = Path.GetFileName(folder) })
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            {
                return BadRequest(new { error = ex.Message });
            }
        }

        [HttpGet]
        public IActionResult DownloadBackup(string name)
        {
            if (!Can("Backup")) return AccessDenied();

            string safeName = SanitizeFileName(name);
            string path = Path.Combine(BackupFolder, safeName);

            if (!System.IO.File.Exists(path))
            {
                TempData["Error"] = "Backup file not found.";
                return RedirectToAction(nameof(Backup));
            }

            return PhysicalFile(path, "application/octet-stream", safeName);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult DeleteBackup(string name)
        {
            if (!Can("Backup")) return AccessDenied();

            try
            {
                string safeName = SanitizeFileName(name);
                string path = Path.Combine(BackupFolder, safeName);

                if (System.IO.File.Exists(path))
                    System.IO.File.Delete(path);

                TempData["Success"] = "Backup file deleted.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Could not delete the backup file: " + ex.Message;
            }

            return RedirectToAction(nameof(Backup));
        }

        // -----------------------------------------------------------------
        // Restore (admin only)
        // -----------------------------------------------------------------
        [HttpGet]
        public IActionResult Restore()
        {
            if (!Can("Restore") || !Permissions.IsAdmin) return AccessDenied();

            ViewBag.Files = ListBackups();
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Restore(string? name, IFormFile? file)
        {
            if (!Can("Restore") || !Permissions.IsAdmin) return AccessDenied();

            string? restorePath = null;

            try
            {
                // 1. Create a safety backup before restoring.
                string safetyName = $"SupplyDB_Safety_{DateTime.Now:yyyyMMdd_HHmmss}.bak";
                string safetyPath = Path.Combine(BackupFolder, safetyName);

                _db.ExecuteNonQuery(
                    @"BACKUP DATABASE [SupplyDB]
                      TO DISK = @BackupPath
                      WITH FORMAT, INIT, NAME = 'SupplyDB Safety Backup', STATS = 10;",
                    new[] { new SqlParameter("@BackupPath", safetyPath) });

                // 2. Resolve the restore file (uploaded or existing backup).
                if (file != null && file.Length > 0)
                {
                    restorePath = Path.Combine(BackupFolder, SanitizeFileName(file.FileName));

                    using (FileStream stream = System.IO.File.Create(restorePath))
                    {
                        file.CopyTo(stream);
                    }
                }
                else if (!string.IsNullOrWhiteSpace(name))
                {
                    restorePath = Path.Combine(BackupFolder, SanitizeFileName(name));
                }

                if (restorePath == null || !System.IO.File.Exists(restorePath))
                {
                    TempData["Error"] = "Please choose a backup file to restore.";
                    return RedirectToAction(nameof(Restore));
                }

                // 3. Restore. Close pooled connections first so the database can go single-user.
                SqlConnection.ClearAllPools();

                _db.ExecuteNonQuery($@"
                    ALTER DATABASE [SupplyDB] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    RESTORE DATABASE [SupplyDB]
                    FROM DISK = @BackupPath
                    WITH REPLACE, RECOVERY, STATS = 10;
                    ALTER DATABASE [SupplyDB] SET MULTI_USER;",
                    new[] { new SqlParameter("@BackupPath", restorePath) });

                SqlConnection.ClearAllPools();

                TempData["Success"] = $"Database restored from {Path.GetFileName(restorePath)}. A safety backup was created as {safetyName}.";
            }
            catch (Exception ex)
            {
                try
                {
                    _db.ExecuteNonQuery("ALTER DATABASE [SupplyDB] SET MULTI_USER;");
                }
                catch
                {
                    // ignored
                }

                SqlConnection.ClearAllPools();
                TempData["Error"] = "Database restore failed: " + ex.Message;
            }

            return RedirectToAction(nameof(Restore));
        }

        // -----------------------------------------------------------------
        private List<(string Name, long Size, DateTime Modified)> ListBackups()
        {
            return Directory.GetFiles(BackupFolder, "*.bak")
                .Select(path => new FileInfo(path))
                .OrderByDescending(info => info.LastWriteTime)
                .Select(info => (info.Name, info.Length, info.LastWriteTime))
                .ToList();
        }

        private static string SanitizeFileName(string name)
        {
            string fileName = Path.GetFileName(name ?? string.Empty);

            foreach (char invalid in Path.GetInvalidFileNameChars())
                fileName = fileName.Replace(invalid, '_');

            return string.IsNullOrWhiteSpace(fileName) ? $"SupplyDB_{DateTime.Now:yyyyMMdd_HHmmss}.bak" : fileName;
        }
    }
}
