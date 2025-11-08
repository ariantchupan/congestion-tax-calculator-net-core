using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace congestion.calculator
{
   
    public sealed class SqliteTaxRuleRepository : ITaxRuleRepository
    {
        private const string DefaultDatabaseRelativePath = "Data\\taxrules.db";
        private readonly string _connectionString;

        public SqliteTaxRuleRepository(string? connectionString = null, bool ensureDatabase = true)
        {
            if (!string.IsNullOrWhiteSpace(connectionString))
            {
                _connectionString = connectionString!;
            }
            else
            {
                var databasePath = ResolveDatabasePath(DefaultDatabaseRelativePath);
                _connectionString = $"Data Source={databasePath}";
            }

            if (ensureDatabase)
            {
                EnsureDatabase();
            }
        }

        public async Task<CityTaxRule> GetCityTaxRuleAsync(string cityName, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(cityName))
            {
                throw new ArgumentException("City name must be provided.", nameof(cityName));
            }

            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

            var cityId = await GetCityIdAsync(connection, cityName, cancellationToken).ConfigureAwait(false);
            if (cityId == null)
            {
                throw new InvalidOperationException($"No tax rules found for city '{cityName}'.");
            }

            var metadata = await GetCityMetadataAsync(connection, cityId.Value, cancellationToken).ConfigureAwait(false);
            var intervals = await GetIntervalsAsync(connection, cityId.Value, cancellationToken).ConfigureAwait(false);
            var tollFreeMonths = await GetTollFreeMonthsAsync(connection, cityId.Value, cancellationToken).ConfigureAwait(false);
            var tollFreeDates = await GetTollFreeDatesAsync(connection, cityId.Value, cancellationToken).ConfigureAwait(false);
            var tollFreeVehicles = await GetTollFreeVehiclesAsync(connection, cityId.Value, cancellationToken).ConfigureAwait(false);

            return new CityTaxRule(
                cityName,
                metadata.MaxDailyTax,
                intervals,
                tollFreeMonths,
                tollFreeDates,
                tollFreeVehicles,
                metadata.TollFreeWeekends,
                metadata.TollFreeDayBeforeHoliday);
        }

        private static string ResolveDatabasePath(string relativePath)
        {
            var baseDirectory = AppContext.BaseDirectory;
            var databasePath = Path.Combine(baseDirectory, relativePath);
            var directory = Path.GetDirectoryName(databasePath);

            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            return databasePath;
        }

        private void EnsureDatabase()
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var transaction = connection.BeginTransaction();
            ExecuteNonQuery(connection, transaction, @"
                CREATE TABLE IF NOT EXISTS Cities (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Name TEXT NOT NULL UNIQUE,
                    MaxDailyTax INTEGER NOT NULL,
                    TollFreeWeekends INTEGER NOT NULL DEFAULT 1,
                    TollFreeDayBeforeHoliday INTEGER NOT NULL DEFAULT 1
                );
            ");

            ExecuteNonQuery(connection, transaction, @"
                CREATE TABLE IF NOT EXISTS TollIntervals (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    CityId INTEGER NOT NULL,
                    StartMinute INTEGER NOT NULL,
                    EndMinute INTEGER NOT NULL,
                    Amount INTEGER NOT NULL,
                    FOREIGN KEY(CityId) REFERENCES Cities(Id)
                );
            ");

            ExecuteNonQuery(connection, transaction, @"
                CREATE TABLE IF NOT EXISTS TollFreeMonths (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    CityId INTEGER NOT NULL,
                    Month INTEGER NOT NULL,
                    FOREIGN KEY(CityId) REFERENCES Cities(Id)
                );
            ");

            ExecuteNonQuery(connection, transaction, @"
                CREATE TABLE IF NOT EXISTS TollFreeDates (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    CityId INTEGER NOT NULL,
                    Date TEXT NOT NULL,
                    FOREIGN KEY(CityId) REFERENCES Cities(Id)
                );
            ");

            ExecuteNonQuery(connection, transaction, @"
                CREATE TABLE IF NOT EXISTS TollFreeVehicles (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    CityId INTEGER NOT NULL,
                    VehicleType TEXT NOT NULL,
                    FOREIGN KEY(CityId) REFERENCES Cities(Id)
                );
            ");

            SeedGothenburgIfMissing(connection, transaction);
            transaction.Commit();
        }

        private static void ExecuteNonQuery(SqliteConnection connection, SqliteTransaction transaction, string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Transaction = transaction;
            command.ExecuteNonQuery();
        }

        private static void SeedGothenburgIfMissing(SqliteConnection connection, SqliteTransaction transaction)
        {
            const string cityName = "Gothenburg";

            using var selectCommand = connection.CreateCommand();
            selectCommand.Transaction = transaction;
            selectCommand.CommandText = "SELECT Id FROM Cities WHERE Name = $name;";
            selectCommand.Parameters.AddWithValue("$name", cityName);

            var existingId = selectCommand.ExecuteScalar();
            if (existingId != null)
            {
                return;
            }

            using var insertCityCommand = connection.CreateCommand();
            insertCityCommand.Transaction = transaction;
            insertCityCommand.CommandText = @"
                INSERT INTO Cities (Name, MaxDailyTax, TollFreeWeekends, TollFreeDayBeforeHoliday)
                VALUES ($name, $maxDailyTax, $weekends, $dayBefore);
                SELECT last_insert_rowid();
            ";
            insertCityCommand.Parameters.AddWithValue("$name", cityName);
            insertCityCommand.Parameters.AddWithValue("$maxDailyTax", 60);
            insertCityCommand.Parameters.AddWithValue("$weekends", 1);
            insertCityCommand.Parameters.AddWithValue("$dayBefore", 1);

            var cityId = Convert.ToInt32(insertCityCommand.ExecuteScalar(), CultureInfo.InvariantCulture);

            var intervalData = new (int StartMinute, int EndMinute, int Amount)[]
            {
                (6 * 60, 6 * 60 + 29, 8),
                (6 * 60 + 30, 6 * 60 + 59, 13),
                (7 * 60, 7 * 60 + 59, 18),
                (8 * 60, 8 * 60 + 29, 13),
                (8 * 60 + 30, 14 * 60 + 59, 8),
                (15 * 60, 15 * 60 + 29, 13),
                (15 * 60 + 30, 16 * 60 + 59, 18),
                (17 * 60, 17 * 60 + 59, 13),
                (18 * 60, 18 * 60 + 29, 8)
            };

            foreach (var (startMinute, endMinute, amount) in intervalData)
            {
                using var insertIntervalCommand = connection.CreateCommand();
                insertIntervalCommand.Transaction = transaction;
                insertIntervalCommand.CommandText = @"
                    INSERT INTO TollIntervals (CityId, StartMinute, EndMinute, Amount)
                    VALUES ($cityId, $start, $end, $amount);
                ";
                insertIntervalCommand.Parameters.AddWithValue("$cityId", cityId);
                insertIntervalCommand.Parameters.AddWithValue("$start", startMinute);
                insertIntervalCommand.Parameters.AddWithValue("$end", endMinute);
                insertIntervalCommand.Parameters.AddWithValue("$amount", amount);
                insertIntervalCommand.ExecuteNonQuery();
            }

            var tollFreeMonths = new[] { 7 };
            foreach (var month in tollFreeMonths)
            {
                using var insertMonthCommand = connection.CreateCommand();
                insertMonthCommand.Transaction = transaction;
                insertMonthCommand.CommandText = @"
                    INSERT INTO TollFreeMonths (CityId, Month)
                    VALUES ($cityId, $month);
                ";
                insertMonthCommand.Parameters.AddWithValue("$cityId", cityId);
                insertMonthCommand.Parameters.AddWithValue("$month", month);
                insertMonthCommand.ExecuteNonQuery();
            }

            var tollFreeDates = new[]
            {
                "2013-01-01",
                "2013-03-28",
                "2013-03-29",
                "2013-04-01",
                "2013-04-30",
                "2013-05-01",
                "2013-05-08",
                "2013-05-09",
                "2013-06-05",
                "2013-06-06",
                "2013-06-21",
                "2013-11-01",
                "2013-12-24",
                "2013-12-25",
                "2013-12-26",
                "2013-12-31"
            };

            foreach (var date in tollFreeDates)
            {
                using var insertDateCommand = connection.CreateCommand();
                insertDateCommand.Transaction = transaction;
                insertDateCommand.CommandText = @"
                    INSERT INTO TollFreeDates (CityId, Date)
                    VALUES ($cityId, $date);
                ";
                insertDateCommand.Parameters.AddWithValue("$cityId", cityId);
                insertDateCommand.Parameters.AddWithValue("$date", date);
                insertDateCommand.ExecuteNonQuery();
            }

            var tollFreeVehicles = new[]
            {
                VehicleType.Motorcycle,
                VehicleType.Tractor,
                VehicleType.Emergency,
                VehicleType.Diplomat,
                VehicleType.Foreign,
                VehicleType.Military,
                VehicleType.Bus
            };

            foreach (var vehicleType in tollFreeVehicles)
            {
                using var insertVehicleCommand = connection.CreateCommand();
                insertVehicleCommand.Transaction = transaction;
                insertVehicleCommand.CommandText = @"
                    INSERT INTO TollFreeVehicles (CityId, VehicleType)
                    VALUES ($cityId, $vehicleType);
                ";
                insertVehicleCommand.Parameters.AddWithValue("$cityId", cityId);
                insertVehicleCommand.Parameters.AddWithValue("$vehicleType", vehicleType.ToString());
                insertVehicleCommand.ExecuteNonQuery();
            }
        }

        private static async Task<int?> GetCityIdAsync(SqliteConnection connection, string cityName, CancellationToken cancellationToken)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT Id FROM Cities WHERE Name = $name;";
            command.Parameters.AddWithValue("$name", cityName);
            var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);

            return result == null ? null : Convert.ToInt32(result, CultureInfo.InvariantCulture);
        }

        private static async Task<(int MaxDailyTax, bool TollFreeWeekends, bool TollFreeDayBeforeHoliday)> GetCityMetadataAsync(
            SqliteConnection connection,
            int cityId,
            CancellationToken cancellationToken)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT MaxDailyTax, TollFreeWeekends, TollFreeDayBeforeHoliday
                FROM Cities
                WHERE Id = $cityId;
            ";
            command.Parameters.AddWithValue("$cityId", cityId);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Metadata for city id '{cityId}' is missing.");
            }

            var maxDailyTax = reader.GetInt32(0);
            var tollFreeWeekends = reader.GetInt32(1) == 1;
            var tollFreeDayBeforeHoliday = reader.GetInt32(2) == 1;

            return (maxDailyTax, tollFreeWeekends, tollFreeDayBeforeHoliday);
        }

        private static async Task<IReadOnlyCollection<TollInterval>> GetIntervalsAsync(
            SqliteConnection connection,
            int cityId,
            CancellationToken cancellationToken)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT StartMinute, EndMinute, Amount
                FROM TollIntervals
                WHERE CityId = $cityId
                ORDER BY StartMinute ASC, EndMinute ASC;
            ";
            command.Parameters.AddWithValue("$cityId", cityId);

            var intervals = new List<TollInterval>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var startMinute = reader.GetInt32(0);
                var endMinute = reader.GetInt32(1);
                var amount = reader.GetInt32(2);

                intervals.Add(
                    new TollInterval(
                        TimeSpan.FromMinutes(startMinute),
                        TimeSpan.FromMinutes(endMinute),
                        amount));
            }

            if (intervals.Count == 0)
            {
                throw new InvalidOperationException($"No toll intervals were configured for city id '{cityId}'.");
            }

            return intervals;
        }

        private static async Task<IReadOnlyCollection<int>> GetTollFreeMonthsAsync(
            SqliteConnection connection,
            int cityId,
            CancellationToken cancellationToken)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT Month
                FROM TollFreeMonths
                WHERE CityId = $cityId;
            ";
            command.Parameters.AddWithValue("$cityId", cityId);

            var months = new List<int>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                months.Add(reader.GetInt32(0));
            }

            return months;
        }

        private static async Task<IReadOnlyCollection<DateTime>> GetTollFreeDatesAsync(
            SqliteConnection connection,
            int cityId,
            CancellationToken cancellationToken)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT Date
                FROM TollFreeDates
                WHERE CityId = $cityId;
            ";
            command.Parameters.AddWithValue("$cityId", cityId);

            var dates = new List<DateTime>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var dateString = reader.GetString(0);
                if (DateTime.TryParse(dateString, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var date))
                {
                    dates.Add(date.Date);
                }
            }

            return dates;
        }

        private static async Task<IReadOnlyCollection<VehicleType>> GetTollFreeVehiclesAsync(
            SqliteConnection connection,
            int cityId,
            CancellationToken cancellationToken)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT VehicleType
                FROM TollFreeVehicles
                WHERE CityId = $cityId;
            ";
            command.Parameters.AddWithValue("$cityId", cityId);

            var vehicles = new List<VehicleType>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var vehicleTypeString = reader.GetString(0);
                if (Enum.TryParse<VehicleType>(vehicleTypeString, out var vehicleType))
                {
                    vehicles.Add(vehicleType);
                }
            }

            return vehicles;
        }
    }
}

