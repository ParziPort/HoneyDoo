
using HoneyDoo.Web.Data;
using HoneyDoo.Web.Models;
using HoneyDoo.Web.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HoneyDoo.Web.Tests
{
    public class HouseholdMemberDiskPersistenceTests
    {
        [Fact]
        public async Task MembershipSurvivesDatabaseReopen()
        {
            string databasePath = Path.Combine(
                Path.GetTempPath(),
                $"HoneyDoo_Membership_{Guid.NewGuid():N}.db");

            var connectionBuilder = new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Pooling = false
            };

            var options = new DbContextOptionsBuilder<HoneyDooDbContext>()
                .UseSqlite(connectionBuilder.ToString())
                .Options;

            try
            {
                int householdId;

                // Create the database using actual EF migrations.
                await using (var db = new HoneyDooDbContext(options))
                {
                    await db.Database.MigrateAsync();

                    var household = new Household
                    {
                        HouseholdName = "Sprint 2 Test Household"
                    };

                    db.Households.Add(household);
                    await db.SaveChangesAsync();

                    householdId = household.HouseholdId;

                    var service = new HouseholdMemberService(db);

                    await service.AddMemberAsync(
                        householdId,
                        "test-user-101",
                        "Admin");
                }

                // Verify that SQLite created the physical file.
                Assert.True(File.Exists(databasePath));

                // Open a completely new database context.
                await using (var db = new HoneyDooDbContext(options))
                {
                    var member = await db.HouseholdMembers
                        .AsNoTracking()
                        .SingleAsync(m =>
                            m.HouseholdId == householdId &&
                            m.UserId == "test-user-101");

                    Assert.Equal("Admin", member.Role);
                    Assert.Equal(householdId, member.HouseholdId);
                    Assert.Equal("test-user-101", member.UserId);

                    Assert.Equal(1,
                        await db.HouseholdMembers.CountAsync());
                }
            }
            finally
            {
                // Delete the temporary test database files.
                foreach (string suffix in new[] { "", "-wal", "-shm" })
                {
                    string path = databasePath + suffix;

                    if (File.Exists(path))
                        File.Delete(path);
                }
            }
        }
    }
}
