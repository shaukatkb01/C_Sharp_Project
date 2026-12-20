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
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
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

        public int ExecuteNonQuery(string query, SqlParameter[]? parameters = null)
        {
            using SqlConnection con = GetConnection();
            con.Open();

            using SqlCommand cmd = new SqlCommand(query, con);
            if (parameters != null)
                cmd.Parameters.AddRange(parameters);

            return cmd.ExecuteNonQuery();
        }

        public object? ExecuteScalar(string query, SqlParameter[]? parameters = null)
        {
            using SqlConnection con = GetConnection();
            con.Open();

            using SqlCommand cmd = new SqlCommand(query, con);
            if (parameters != null)
                cmd.Parameters.AddRange(parameters);

            return cmd.ExecuteScalar();
        }

        public DataTable ExecuteQuery(string query, SqlParameter[]? parameters = null)
        {
            using SqlConnection con = GetConnection();
            using SqlCommand cmd = new SqlCommand(query, con);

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
            con.Open();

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
