using Microsoft.Data.SqlClient;
using SupplyBranchWeb.Helpers;
using System.Data;

namespace SupplyBranchWeb.DataAccess
{
    /// <summary>
    /// PS Branch Administration data access - legacy Roles / UserRoles bookkeeping converted from
    /// WinForms UserRoles.cs. User creation itself always goes through UserDAL (hashed passwords,
    /// IsActive = 1); this DAL only reads/writes the legacy Roles and UserRoles tables.
    /// </summary>
    public sealed class PSAdminDAL
    {
        private readonly DBHelper _db;

        public PSAdminDAL(DBHelper db)
        {
            _db = db;
        }

        public DataTable GetUsersForRoles()
        {
            return _db.ExecuteQuery(@"
                SELECT UserID, FullName, UserName
                FROM dbo.UsersInfo
                ORDER BY UserID DESC");
        }

        public DataTable GetRoles()
        {
            return _db.ExecuteQuery("SELECT RoleID, RoleName FROM dbo.Roles ORDER BY RoleID");
        }

        public DataTable GetUserRoles()
        {
            return _db.ExecuteQuery(@"
                SELECT U.UserID, U.FullName, U.UserName, R.RoleID, R.RoleName, UR.AssignedAt
                FROM dbo.UserRoles UR
                JOIN dbo.UsersInfo U ON UR.UserID = U.UserID
                JOIN dbo.Roles R ON UR.RoleID = R.RoleID
                ORDER BY U.FullName, R.RoleID");
        }

        public bool UserExists(int userId)
        {
            object? count = _db.ExecuteScalar(
                "SELECT COUNT(*) FROM dbo.UsersInfo WHERE UserID = @UserID",
                new[] { new SqlParameter("@UserID", SqlDbType.Int) { Value = userId } });
            return count != null && count != DBNull.Value && Convert.ToInt32(count) > 0;
        }

        public bool RoleExists(int roleId)
        {
            object? count = _db.ExecuteScalar(
                "SELECT COUNT(*) FROM dbo.Roles WHERE RoleID = @RoleID",
                new[] { new SqlParameter("@RoleID", SqlDbType.Int) { Value = roleId } });
            return count != null && count != DBNull.Value && Convert.ToInt32(count) > 0;
        }

        public bool RoleAssigned(int userId, int roleId)
        {
            object? count = _db.ExecuteScalar(
                "SELECT COUNT(*) FROM dbo.UserRoles WHERE UserID = @UserID AND RoleID = @RoleID",
                new[]
                {
                    new SqlParameter("@UserID", SqlDbType.Int) { Value = userId },
                    new SqlParameter("@RoleID", SqlDbType.Int) { Value = roleId }
                });
            return count != null && count != DBNull.Value && Convert.ToInt32(count) > 0;
        }

        /// <summary>AssignedAt is left to the database default (getdate()).</summary>
        public int AssignRole(int userId, int roleId)
        {
            return _db.ExecuteNonQuery(
                "INSERT INTO dbo.UserRoles (UserID, RoleID) VALUES (@UserID, @RoleID)",
                new[]
                {
                    new SqlParameter("@UserID", SqlDbType.Int) { Value = userId },
                    new SqlParameter("@RoleID", SqlDbType.Int) { Value = roleId }
                });
        }

        /// <summary>Per-role variant (web improvement, see 05 spec 4.2.8): never deletes the Admin role (RoleID = 1).</summary>
        public int RemoveRole(int userId, int roleId)
        {
            return _db.ExecuteNonQuery(@"
                DELETE FROM dbo.UserRoles
                WHERE UserID = @UserID AND RoleID = @RoleID AND RoleID != 1",
                new[]
                {
                    new SqlParameter("@UserID", SqlDbType.Int) { Value = userId },
                    new SqlParameter("@RoleID", SqlDbType.Int) { Value = roleId }
                });
        }

        /// <summary>Legacy bulk parity variant: removes every non-Admin role of the user.</summary>
        public int RemoveNonAdminRoles(int userId)
        {
            return _db.ExecuteNonQuery(
                "DELETE FROM dbo.UserRoles WHERE UserID = @UserID AND RoleID != 1",
                new[] { new SqlParameter("@UserID", SqlDbType.Int) { Value = userId } });
        }

        public int? GetUserIdByUserName(string userName)
        {
            object? result = _db.ExecuteScalar(
                "SELECT UserID FROM dbo.UsersInfo WHERE UserName = @UserName",
                new[] { new SqlParameter("@UserName", SqlDbType.NVarChar, 50) { Value = userName } });
            if (result == null || result == DBNull.Value) return null;
            return Convert.ToInt32(result);
        }
    }
}
