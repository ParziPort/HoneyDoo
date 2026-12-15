
using HoneyDoo.Web.Data;
using HoneyDoo.Web.Models;
using HoneyDoo.Web.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HoneyDoo.Web.Tests
{
    public class TaskAssignmentDiskPersistenceTests
    {
        [Fact]
        public async Task AssignmentSurvivesDatabaseReopen()
        {
            // Create a unique temporary SQLite database file.
            string databasePath = Path.Combine(
                Path.GetTempPath(),
                $"HoneyDoo_Assignment_{Guid.NewGuid():N}.db");

            var connectionBuilder = new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Pooling = false
            };

            var options = new DbContextOptionsBuilder<HoneyDooDbContext>()
                .UseSqlite(connectionBuilder.ToString())
                .Options;

            int householdId;
            int taskId;

            try
            {
                // First connection: Create the database and assign a task.
                await using (var db = new HoneyDooDbContext(options))
                {
                    // Apply the real EF Core migrations.
                    await db.Database.MigrateAsync();

                    var household = new Household
                    {
                        HouseholdName = "Persistence Test Household"
                    };

                    db.Households.Add(household);
                    await db.SaveChangesAsync();

                    householdId = household.HouseholdId;

                    db.HouseholdMembers.Add(new HouseholdMember
                    {
                        HouseholdId = householdId,
                        UserId = "user-101",
                        Role = "Member"
                    });

                    var task = new TaskItem
                    {
                        HouseholdId = householdId,
                        Title = "Test task assignment persistence"
                    };

                    db.Tasks.Add(task);
                    await db.SaveChangesAsync();

                    taskId = task.TaskId;

                    var service = new TaskService(db);

                    await service.AssignTaskAsync(
                        householdId,
                        taskId,
                        "user-101");
                }

                // The first database context is now closed.

                Assert.True(File.Exists(databasePath));

                // Second connection: Reopen the database.
                await using (var db = new HoneyDooDbContext(options))
                {
                    var savedTask = await db.Tasks
                        .AsNoTracking()
                        .SingleAsync(t =>
                            t.TaskId == taskId &&
                            t.HouseholdId == householdId);

                    // Verify the assignment survived the database reopen.
                    Assert.Equal("user-101", savedTask.AssignedUserId);

                    // Verify the household membership also persisted.
                    bool memberExists = await db.HouseholdMembers
                        .AnyAsync(m =>
                            m.HouseholdId == householdId &&
                            m.UserId == "user-101");

                    Assert.True(memberExists);
                }
            }
            finally
            {
                // Release pooled SQLite connections if any remain.
                SqliteConnection.ClearAllPools();

                // Delete temporary test files.
                foreach (string suffix in new[] { "", "-wal", "-shm" })
                {
                    string filePath = databasePath + suffix;

                    if (File.Exists(filePath))
                    {
                        File.Delete(filePath);
                    }
                }
            }
        }
    }
}
