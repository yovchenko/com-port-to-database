using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using System.Data.Odbc;
using System.IO.Ports;

namespace com_port_to_database
{
    public sealed class SqlData : ICommandRepository
    {
        private readonly string connectionString;
        private readonly int maximumAttempts;

        public SqlData(string connectionString, int maximumAttempts)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new ArgumentException("An ODBC connection string is required.", nameof(connectionString));
            }

            if (maximumAttempts < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumAttempts));
            }

            this.connectionString = connectionString;
            this.maximumAttempts = maximumAttempts;
        }

        public static SqlData FromConfiguration()
        {
            var configuredConnection = ConfigurationManager.ConnectionStrings["Com_Port"];
            if (configuredConnection == null || string.IsNullOrWhiteSpace(configuredConnection.ConnectionString))
            {
                throw new ConfigurationErrorsException("Connection string 'Com_Port' is missing.");
            }

            return new SqlData(configuredConnection.ConnectionString, AppSettings.MaximumCommandAttempts);
        }

        public IReadOnlyCollection<PortConfig> GetPortConfigurations()
        {
            const string sql = @"
SELECT port_name, baud_rate, data_bits, stop_bits, parity, handshake, timeout
FROM dbo.port_config
ORDER BY port_name;";

            var configurations = new List<PortConfig>();
            using (var connection = OpenConnection())
            using (var command = new OdbcCommand(sql, connection))
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    configurations.Add(new PortConfig
                    {
                        PortName = Convert.ToString(reader["port_name"]),
                        BaudRate = Convert.ToInt32(reader["baud_rate"]),
                        DataBits = Convert.ToInt32(reader["data_bits"]),
                        StopBits = ParseEnum<StopBits>(reader["stop_bits"], "stop_bits"),
                        Parity = ParseEnum<Parity>(reader["parity"], "parity"),
                        Handshake = ParseEnum<Handshake>(reader["handshake"], "handshake"),
                        TimeoutMilliseconds = Convert.ToInt32(reader["timeout"])
                    });
                }
            }

            return configurations;
        }

        public PortCommand TryClaimNextCommand(string portName)
        {
            if (string.IsNullOrWhiteSpace(portName))
            {
                throw new ArgumentException("A port name is required.", nameof(portName));
            }

            const string sql = @"
UPDATE dbo.port_data WITH (ROWLOCK)
SET status = 'Processing',
    claimed_at = SYSUTCDATETIME(),
    attempt_count = attempt_count + 1,
    last_error = NULL
OUTPUT INSERTED.id, INSERTED.send_data
WHERE id =
(
    SELECT TOP (1) id
    FROM dbo.port_data WITH (UPDLOCK, READPAST, ROWLOCK)
    WHERE port_name = ? AND status = 'Pending'
    ORDER BY id
);";

            using (var connection = OpenConnection())
            using (var transaction = connection.BeginTransaction(IsolationLevel.ReadCommitted))
            using (var command = new OdbcCommand(sql, connection, transaction))
            {
                command.Parameters.Add("@port_name", OdbcType.VarChar, 31).Value = portName;
                PortCommand result = null;
                using (var reader = command.ExecuteReader(CommandBehavior.SingleRow))
                {
                    if (reader.Read())
                    {
                        result = new PortCommand
                        {
                            Id = Convert.ToInt32(reader["id"]),
                            SendData = reader["send_data"] == DBNull.Value
                                ? null
                                : Convert.ToString(reader["send_data"])
                        };
                    }
                }

                transaction.Commit();
                return result;
            }
        }

        public void CompleteCommand(int commandId, string response)
        {
            const string sql = @"
UPDATE dbo.port_data
SET response_date_time = SYSUTCDATETIME(),
    response_data = ?,
    status = 'Completed',
    claimed_at = NULL,
    last_error = NULL
WHERE id = ? AND status = 'Processing';";

            using (var connection = OpenConnection())
            using (var command = new OdbcCommand(sql, connection))
            {
                command.Parameters.Add("@response_data", OdbcType.NText).Value =
                    (object)response ?? DBNull.Value;
                command.Parameters.Add("@id", OdbcType.Int).Value = commandId;
                EnsureSingleRow(command.ExecuteNonQuery(), commandId, "complete");
            }
        }

        public void FailCommand(int commandId, string error)
        {
            const string sql = @"
UPDATE dbo.port_data
SET status = CASE WHEN attempt_count >= ? THEN 'Failed' ELSE 'Pending' END,
    claimed_at = NULL,
    last_error = ?
WHERE id = ? AND status = 'Processing';";

            using (var connection = OpenConnection())
            using (var command = new OdbcCommand(sql, connection))
            {
                command.Parameters.Add("@maximum_attempts", OdbcType.Int).Value = maximumAttempts;
                command.Parameters.Add("@last_error", OdbcType.NVarChar, 2048).Value = Truncate(error, 2048);
                command.Parameters.Add("@id", OdbcType.Int).Value = commandId;
                EnsureSingleRow(command.ExecuteNonQuery(), commandId, "fail");
            }
        }

        public void RecoverAbandonedCommands(TimeSpan processingTimeout)
        {
            const string sql = @"
UPDATE dbo.port_data
SET status = 'Pending',
    claimed_at = NULL,
    last_error = 'Recovered after an interrupted processing attempt.'
WHERE status = 'Processing' AND claimed_at < ?;";

            using (var connection = OpenConnection())
            using (var command = new OdbcCommand(sql, connection))
            {
                command.Parameters.Add("@cutoff", OdbcType.DateTime).Value =
                    DateTime.UtcNow.Subtract(processingTimeout);
                command.ExecuteNonQuery();
            }
        }

        private OdbcConnection OpenConnection()
        {
            var connection = new OdbcConnection(connectionString);
            try
            {
                connection.Open();
                return connection;
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }

        private static T ParseEnum<T>(object value, string columnName) where T : struct
        {
            if (Enum.TryParse(Convert.ToString(value), true, out T parsed))
            {
                return parsed;
            }

            throw new DataException($"Database column '{columnName}' contains an invalid value '{value}'.");
        }

        private static void EnsureSingleRow(int rowsAffected, int commandId, string operation)
        {
            if (rowsAffected != 1)
            {
                throw new DBConcurrencyException(
                    $"Could not {operation} command {commandId}; its state changed concurrently.");
            }
        }

        private static string Truncate(string value, int maximumLength)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "Unknown serial-port error.";
            }

            return value.Length <= maximumLength ? value : value.Substring(0, maximumLength);
        }
    }
}
