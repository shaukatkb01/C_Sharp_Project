using Microsoft.Data.SqlClient;
using System.Data;

namespace SupplyBranchWeb.Helpers
{
    /// <summary>
    /// Central ADO.NET helper. Uses the same SupplyDB database and the same
    /// queries as the desktop application.
    /// </summary>
    public class DBHelper
    {
        private static string _connectionString = string.Empty;

        public static void Configure(IConfiguration configuration)
        {
            string connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException(
                    "Configure ConnectionStrings:DefaultConnection using user-secrets or the deployment environment.");
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new InvalidOperationException(
                    "Configure ConnectionStrings:DefaultConnection using user-secrets or the deployment environment.");

            var builder = new SqlConnectionStringBuilder(connectionString)
            {
                ConnectTimeout = 60,
                ConnectRetryCount = 3,
                ConnectRetryInterval = 10,
                Pooling = true,
                MinPoolSize = 1,
                MaxPoolSize = 100
            };
            builder["Encrypt"] = true;
            builder["TrustServerCertificate"] = false;

            _connectionString = builder.ConnectionString;
        }

        public DBHelper()
        {
        }

        public DBHelper(IConfiguration configuration)
        {
            if (string.IsNullOrWhiteSpace(_connectionString))
                Configure(configuration);
        }

        public SqlConnection GetConnection()
        {
            if (string.IsNullOrWhiteSpace(_connectionString))
                throw new InvalidOperationException("Database connection is not configured.");

            return new SqlConnection(_connectionString);
        }

        private static void OpenWithRetry(SqlConnection connection)
        {
            int attempts = 0;

            while (true)
            {
                try
                {
                    connection.Open();
                    return;
                }
                catch (SqlException) when (attempts < 2)
                {
                    attempts++;
                    Thread.Sleep(attempts * 1000);
                }
            }
        }

        public int ExecuteNonQuery(string query, SqlParameter[]? parameters = null)
        {
            using SqlConnection con = GetConnection();
            OpenWithRetry(con);

            using SqlCommand cmd = new SqlCommand(query, con) { CommandTimeout = 120 };
            if (parameters != null)
                cmd.Parameters.AddRange(parameters);

            return cmd.ExecuteNonQuery();
        }

        public object? ExecuteScalar(string query, SqlParameter[]? parameters = null)
        {
            using SqlConnection con = GetConnection();
            OpenWithRetry(con);

            using SqlCommand cmd = new SqlCommand(query, con) { CommandTimeout = 120 };
            if (parameters != null)
                cmd.Parameters.AddRange(parameters);

            return cmd.ExecuteScalar();
        }

        public DataTable ExecuteQuery(string query, SqlParameter[]? parameters = null)
        {
            using SqlConnection con = GetConnection();
            OpenWithRetry(con);

            using SqlCommand cmd = new SqlCommand(query, con) { CommandTimeout = 120 };

            if (parameters != null)
                cmd.Parameters.AddRange(parameters);

            using SqlDataAdapter da = new SqlDataAdapter(cmd);
            DataTable dt = new DataTable();
            da.Fill(dt);
            return dt;
        }

        public DataTable GetDataTable(string query, SqlParameter[]? parameters = null)
        {
            return ExecuteQuery(query, parameters);
        }

        public bool ExecuteTransaction(Action<SqlConnection, SqlTransaction> action)
        {
            ExecuteTransaction((con, tran) =>
            {
                action(con, tran);
                return true;
            });

            return true;
        }

        public bool ExecuteTransaction(Func<SqlConnection, SqlTransaction, bool> action)
        {
            using SqlConnection con = GetConnection();
            OpenWithRetry(con);

            using SqlTransaction transaction = con.BeginTransaction();
            try
            {
                bool result = action(con, transaction);
                transaction.Commit();
                return result;
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        }
    }
}
