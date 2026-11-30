using HoneyDoo.Web.Data;
using HoneyDoo.Web.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HoneyDoo.Web.Tests
{
    public class DatabaseTests
    {
        [Fact]
        public async Task CanSaveAndRetrieveTask()
        {
            // Create a temporary SQLite database
            await using var connection =
                new SqliteConnection("Data Source=:memory:");

            await connection.OpenAsync();

            var options =
                new DbContextOptionsBuilder<HoneyDooDbContext>()
                    .UseSqlite(connection)
                    .Options;

            int savedTaskId;

            // Save a household and task
            await using (var db = new HoneyDooDbContext(options))
            {
                await db.Database.EnsureCreatedAsync();

                var household = new Household
                {
                    HouseholdName = "Test Household"
                };

                var task = new TaskItem
                {
                    Title = "Buy groceries",
                    Description = "Pick up milk and eggs",
                    Status = "Pending",
                    Priority = "Normal",
                    Household = household
                };

                db.Tasks.Add(task);

                await db.SaveChangesAsync();

                savedTaskId = task.TaskId;
            }

            // Retrieve the task using a new database context
            await using (var db = new HoneyDooDbContext(options))
            {
                var savedTask = await db.Tasks
                    .Include(t => t.Household)
                    .SingleAsync(t => t.TaskId == savedTaskId);

                // Verify that the information was saved
                Assert.Equal("Buy groceries", savedTask.Title);

                Assert.Equal(
                    "Test Household",
                    savedTask.Household.HouseholdName);

                Assert.Equal("Pending", savedTask.Status);
            }
        }
    }
}