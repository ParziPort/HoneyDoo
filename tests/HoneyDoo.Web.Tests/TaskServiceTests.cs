using System;
using System.IO;
using System.Threading.Tasks;
using HoneyDoo.Web.Data;
using HoneyDoo.Web.Models;
using HoneyDoo.Web.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HoneyDoo.Web.Tests
{
    public class TaskServiceTests
    {
        // TEST 1: Verify tasks can be created and retrieved
        [Fact]
        public async Task CanCreateAndRetrieveHouseholdTask()
        {
            // Create a temporary SQLite database
            await using var connection =
                new SqliteConnection("Data Source=:memory:");

            await connection.OpenAsync();

            var options =
                new DbContextOptionsBuilder<HoneyDooDbContext>()
                    .UseSqlite(connection)
                    .Options;

            int householdId;

            // Create a test household
            await using (var db = new HoneyDooDbContext(options))
            {
                await db.Database.EnsureCreatedAsync();

                var household = new Household
                {
                    HouseholdName = "Test Household"
                };

                db.Households.Add(household);
                await db.SaveChangesAsync();

                householdId = household.HouseholdId;
            }

            // Create a task using TaskService
            await using (var db = new HoneyDooDbContext(options))
            {
                var service = new TaskService(db);

                await service.CreateTaskAsync(
                    householdId,
                    "Buy groceries",
                    "Pick up milk and eggs");
            }

            // Retrieve the saved task using TaskService
            await using (var db = new HoneyDooDbContext(options))
            {
                var service = new TaskService(db);

                var tasks = await service
                    .GetTasksForHouseholdAsync(householdId);

                var savedTask = Assert.Single(tasks);

                Assert.Equal("Buy groceries", savedTask.Title);
                Assert.Equal("Pick up milk and eggs", savedTask.Description);
                Assert.Equal(householdId, savedTask.HouseholdId);
            }
        }

        // TEST 2: Reject empty or whitespace-only task titles
        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        public async Task RejectsEmptyTaskTitles(string title)
        {
            // Create a temporary SQLite database
            await using var connection =
                new SqliteConnection("Data Source=:memory:");

            await connection.OpenAsync();

            var options =
                new DbContextOptionsBuilder<HoneyDooDbContext>()
                    .UseSqlite(connection)
                    .Options;

            await using var db = new HoneyDooDbContext(options);

            await db.Database.EnsureCreatedAsync();

            // Create a fictional household
            var household = new Household
            {
                HouseholdName = "Test Household"
            };

            db.Households.Add(household);
            await db.SaveChangesAsync();

            var service = new TaskService(db);

            // Verify invalid titles are rejected
            await Assert.ThrowsAsync<ArgumentException>(
                () => service.CreateTaskAsync(
                    household.HouseholdId,
                    title));

            // Verify no invalid tasks were saved
            Assert.Empty(await db.Tasks.ToListAsync());
        }

        // TEST 3: Reject tasks assigned to nonexistent households
        [Fact]
        public async Task RejectsNonexistentHousehold()
        {
            // Create a temporary SQLite database
            await using var connection =
                new SqliteConnection("Data Source=:memory:");

            await connection.OpenAsync();

            var options =
                new DbContextOptionsBuilder<HoneyDooDbContext>()
                    .UseSqlite(connection)
                    .Options;

            await using var db = new HoneyDooDbContext(options);

            await db.Database.EnsureCreatedAsync();

            var service = new TaskService(db);

            // Household 999 does not exist
            await Assert.ThrowsAsync<ArgumentException>(
                () => service.CreateTaskAsync(
                    999,
                    "Buy groceries"));

            // Verify that no task was saved
            Assert.Empty(await db.Tasks.ToListAsync());
        }

        // TEST 4: Verify tasks are separated by household
        [Fact]
        public async Task OnlyReturnsTasksForRequestedHousehold()
        {
            // Create a temporary SQLite database
            await using var connection =
                new SqliteConnection("Data Source=:memory:");

            await connection.OpenAsync();

            var options =
                new DbContextOptionsBuilder<HoneyDooDbContext>()
                    .UseSqlite(connection)
                    .Options;

            await using var db = new HoneyDooDbContext(options);

            await db.Database.EnsureCreatedAsync();

            // Create two separate households
            var householdA = new Household
            {
                HouseholdName = "Smith Household"
            };

            var householdB = new Household
            {
                HouseholdName = "Johnson Household"
            };

            db.Households.AddRange(householdA, householdB);
            await db.SaveChangesAsync();

            var service = new TaskService(db);

            // Create tasks for Household A
            await service.CreateTaskAsync(
                householdA.HouseholdId,
                "Wash dishes");

            await service.CreateTaskAsync(
                householdA.HouseholdId,
                "Take out trash");

            // Create a task for Household B
            await service.CreateTaskAsync(
                householdB.HouseholdId,
                "Walk the dog");

            // Retrieve tasks belonging to Household A
            var tasksA = await service
                .GetTasksForHouseholdAsync(householdA.HouseholdId);

            // Household A should have exactly two tasks
            Assert.Equal(2, tasksA.Count);

            // Every returned task should belong to Household A
            Assert.All(tasksA, task =>
                Assert.Equal(
                    householdA.HouseholdId,
                    task.HouseholdId));

            // Household B's task must not appear in Household A
            Assert.DoesNotContain(
                tasksA,
                task => task.Title == "Walk the dog");

            // Retrieve tasks belonging to Household B
            var tasksB = await service
                .GetTasksForHouseholdAsync(householdB.HouseholdId);

            // Household B should have exactly one task
            var savedTaskB = Assert.Single(tasksB);

            Assert.Equal("Walk the dog", savedTaskB.Title);

            Assert.Equal(
                householdB.HouseholdId,
                savedTaskB.HouseholdId);
        }

        // TEST 5: Verify SQLite data persists after reopening database
        [Fact]
        public async Task TasksPersistAfterDatabaseIsReopened()
        {
            // Create a unique temporary database file
            string databasePath = Path.Combine(
                Path.GetTempPath(),
                $"HoneyDooTest_{Guid.NewGuid():N}.db");

            // Disable pooling so SQLite releases the temporary file
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Pooling = false
            }.ToString();

            var options =
                new DbContextOptionsBuilder<HoneyDooDbContext>()
                    .UseSqlite(connectionString)
                    .Options;

            try
            {
                int householdId;

                // FIRST CONNECTION:
                // Create the database and save information
                await using (var db = new HoneyDooDbContext(options))
                {
                    // Apply HoneyDoo's actual EF Core migrations
                    await db.Database.MigrateAsync();

                    var household = new Household
                    {
                        HouseholdName = "Persistence Test Household"
                    };

                    db.Households.Add(household);
                    await db.SaveChangesAsync();

                    householdId = household.HouseholdId;

                    var service = new TaskService(db);

                    await service.CreateTaskAsync(
                        householdId,
                        "Complete HoneyDoo Sprint 1",
                        "Verify SQLite data persistence");
                }

                // The first database context is now closed

                // Verify that the physical database file exists
                Assert.True(File.Exists(databasePath));

                // SECOND CONNECTION:
                // Reopen the database and retrieve saved information
                await using (var db = new HoneyDooDbContext(options))
                {
                    var service = new TaskService(db);

                    var tasks = await service
                        .GetTasksForHouseholdAsync(householdId);

                    var savedTask = Assert.Single(tasks);

                    // Verify the task survived closing the database
                    Assert.Equal(
                        "Complete HoneyDoo Sprint 1",
                        savedTask.Title);

                    Assert.Equal(
                        "Verify SQLite data persistence",
                        savedTask.Description);

                    Assert.Equal(
                        householdId,
                        savedTask.HouseholdId);

                    Assert.Equal(
                        "Pending",
                        savedTask.Status);
                }
            }
            finally
            {
                // Remove the temporary test database and SQLite sidecars
                // without touching the real HoneyDoo.db file
                foreach (var file in new[]
                {
                    databasePath,
                    databasePath + "-wal",
                    databasePath + "-shm"
                })
                {
                    if (File.Exists(file))
                    {
                        File.Delete(file);
                    }
                }
            }
        }
    }
}