using System.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Helpers;
using SupplyBranchWeb.Models;
using SupplyBranchWeb.Services;

namespace SupplyBranchWeb.Controllers
{
    public class HomeController : BaseController
    {
        private readonly DBHelper _db;
        private readonly ICurrentUserService _currentUser;
        private readonly SupplyDAL _supplyDal;

        public HomeController(PermissionService permissions, DBHelper db, ICurrentUserService currentUser, SupplyDAL supplyDal)
            : base(permissions)
        {
            _db = db;
            _currentUser = currentUser;
            _supplyDal = supplyDal;
        }

        private bool IsHtmxRequest =>
            string.Equals(Request.Headers["HX-Request"].ToString(), "true", StringComparison.OrdinalIgnoreCase);

        private void SetHtmxToast(string message, string type)
        {
            Response.Headers["HX-Trigger"] = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["ui-toast"] = new { message, type }
            });
        }

        private DashboardViewModel BuildTasksModel()
        {
            string userName = _currentUser.UserName;
            var model = new DashboardViewModel();

            DataTable taskStats = _db.ExecuteQuery(
                @"SELECT SUM(CASE WHEN IsCompleted = 0 THEN 1 ELSE 0 END) AS Pending
                  FROM ToDoList
                  WHERE UserName = @UserName",
                new[] { new SqlParameter("@UserName", userName) });

            if (taskStats.Rows.Count > 0 && taskStats.Rows[0]["Pending"] != DBNull.Value)
                model.PendingTasks = Convert.ToInt32(taskStats.Rows[0]["Pending"]);

            model.Tasks = _db.ExecuteQuery(
                @"SELECT TaskID, TaskDescription, Priority, IsCompleted, CreatedDate, DueDate
                  FROM ToDoList
                  WHERE UserName = @UserName
                  ORDER BY IsCompleted ASC, Priority DESC, DueDate ASC, TaskID DESC",
                new[] { new SqlParameter("@UserName", userName) });

            return model;
        }

        private IActionResult TaskResult(DashboardViewModel tasksModel)
        {
            return IsHtmxRequest ? PartialView("_DashboardTasks", tasksModel) : RedirectToAction(nameof(Index));
        }

        public IActionResult Index()
        {
            string userName = _currentUser.UserName;
            var model = BuildTasksModel();

            DataTable summary = _db.ExecuteQuery(
                @"SELECT
                    (SELECT COUNT(DISTINCT IndentID)
                     FROM vwIndentBalance
                     WHERE RemainingTotalPieces > 0) AS PendingIndents,
                    (SELECT COUNT(*)
                     FROM vw_CurrentStockPosition
                     WHERE ISNULL(BalanceSheetQty, 0) > 0
                        OR ISNULL(BalanceStampQty, 0) > 0) AS StockItems",
                Array.Empty<SqlParameter>());

            if (summary.Rows.Count > 0)
            {
                DataRow row = summary.Rows[0];
                model.PendingIndents = row["PendingIndents"] == DBNull.Value ? 0 : Convert.ToInt32(row["PendingIndents"]);
                model.StockItems = row["StockItems"] == DBNull.Value ? 0 : Convert.ToInt32(row["StockItems"]);
            }

            model.DraftSupplies = CountSupplies("Draft");
            model.ApprovedSupplies = CountSupplies("Approved");

            SupplyDAL.FinancialYearRange financialYears = SupplyDAL.GetFinancialYearsRange(DateTime.Today);
            model.CurrentFinancialYear = financialYears.CurrentFY;
            model.LastFinancialYear = financialYears.LastFY;
            model.CategorySupplyComparison = _supplyDal.GetCategorySupplyComparison(
                financialYears.CurrentFY,
                financialYears.LastFY);

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult AddTask(string taskDescription, int priority = 2, DateTime? dueDate = null)
        {
            if (string.IsNullOrWhiteSpace(taskDescription))
            {
                if (IsHtmxRequest)
                {
                    SetHtmxToast("Task description is required.", "warning");
                    return TaskResult(BuildTasksModel());
                }
                TempData["Warning"] = "Task description is required.";
                return RedirectToAction(nameof(Index));
            }

            priority = Math.Clamp(priority, 1, 4);

            _db.ExecuteNonQuery(
                @"INSERT INTO ToDoList (UserName, TaskDescription, Priority, CreatedDate, DueDate, IsCompleted)
                  VALUES (@UserName, @TaskDescription, @Priority, @CreatedDate, @DueDate, 0)",
                new[]
                {
                    new SqlParameter("@UserName", _currentUser.UserName),
                    new SqlParameter("@TaskDescription", taskDescription.Trim()),
                    new SqlParameter("@Priority", priority),
                    new SqlParameter("@CreatedDate", DateTime.Now),
                    new SqlParameter("@DueDate", (object?)dueDate ?? DBNull.Value)
                });

            if (IsHtmxRequest)
            {
                SetHtmxToast("Task added.", "success");
                return TaskResult(BuildTasksModel());
            }

            TempData["Success"] = "Task added.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult ToggleTask(int id)
        {
            _db.ExecuteNonQuery(
                @"UPDATE ToDoList
                  SET IsCompleted = CASE WHEN IsCompleted = 1 THEN 0 ELSE 1 END
                  WHERE TaskID = @TaskID AND UserName = @UserName",
                new[]
                {
                    new SqlParameter("@TaskID", id),
                    new SqlParameter("@UserName", _currentUser.UserName)
                });

            return TaskResult(BuildTasksModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult DeleteTask(int id)
        {
            _db.ExecuteNonQuery(
                "DELETE FROM ToDoList WHERE TaskID = @TaskID AND UserName = @UserName",
                new[]
                {
                    new SqlParameter("@TaskID", id),
                    new SqlParameter("@UserName", _currentUser.UserName)
                });

            if (IsHtmxRequest)
            {
                SetHtmxToast("Task deleted.", "success");
                return TaskResult(BuildTasksModel());
            }

            TempData["Success"] = "Task deleted.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult UpdateTaskPriority(int id, int priority)
        {
            priority = Math.Clamp(priority, 1, 4);

            _db.ExecuteNonQuery(
                @"UPDATE ToDoList SET Priority = @Priority
                  WHERE TaskID = @TaskID AND UserName = @UserName",
                new[]
                {
                    new SqlParameter("@Priority", priority),
                    new SqlParameter("@TaskID", id),
                    new SqlParameter("@UserName", _currentUser.UserName)
                });

            return TaskResult(BuildTasksModel());
        }

        public IActionResult AccessDenied()
        {
            Response.StatusCode = StatusCodes.Status403Forbidden;
            return View();
        }

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View();
        }

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult DatabaseBlocked()
        {
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return View();
        }

        private int CountSupplies(params string[] statusNames)
        {
            string placeholders = string.Join(",", statusNames.Select((_, index) => "@s" + index));
            SqlParameter[] parameters = statusNames
                .Select((name, index) => new SqlParameter("@s" + index, name))
                .ToArray();

            object? result = _db.ExecuteScalar(
                $@"SELECT COUNT(*)
                   FROM SupplyMaster SM
                   INNER JOIN Status S ON S.StatusID = SM.StatusID
                   WHERE S.StatusName IN ({placeholders})",
                parameters);

            return result == null || result == DBNull.Value ? 0 : Convert.ToInt32(result);
        }
    }
}
