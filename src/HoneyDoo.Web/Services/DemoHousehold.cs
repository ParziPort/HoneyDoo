using HoneyDoo.Web.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HoneyDoo.Web.Services;

// Resolves only the server-selected household in a deliberately named local demo database.
public sealed class DemoHousehold(IWebHostEnvironment environment, IConfiguration config, HoneyDooDbContext db)
{
    public async Task<int?> GetIdAsync()
    {
        if (!environment.IsDevelopment() || !int.TryParse(config["Demo:HouseholdId"], out var id) || id <= 0)
            return null;

        try
        {
            var connection = new SqliteConnectionStringBuilder(db.Database.GetConnectionString());
            var path = connection.DataSource;
            if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || path.StartsWith("//")
                || !path.EndsWith(".demo.db", StringComparison.OrdinalIgnoreCase)
                || !File.Exists(path) || connection.Mode is SqliteOpenMode.Memory or SqliteOpenMode.ReadOnly)
                return null;

            // Even if the file disappears between requests, a page must never create a database.
            connection.Mode = SqliteOpenMode.ReadWrite;
            db.Database.SetConnectionString(connection.ToString());
            return await db.Households.AnyAsync(h => h.HouseholdId == id) ? id : null;
        }
        catch (Exception error) when (error is ArgumentException or FormatException)
        {
            return null; // Invalid SQLite connection configuration.
        }
        catch (SqliteException error) when (error.SqliteErrorCode is 1 or 14 or 26)
        {
            return null; // Uninitialized, unavailable, or invalid demo database.
        }
    }
}
