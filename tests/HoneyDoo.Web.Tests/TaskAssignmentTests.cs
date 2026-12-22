
using HoneyDoo.Web.Data;
using HoneyDoo.Web.Models;
using HoneyDoo.Web.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HoneyDoo.Web.Tests
{
    public class TaskAssignmentTests
    {
        // Create a fresh in-memory SQLite database for each test.
        private static async Task<HoneyDooDbContext> CreateTestDatabaseAsync()
        {
            var options = new DbContextOptionsBuilder<HoneyDooDbContext>()
                .UseSqlite("Data Source=:memory:")
                .Options;

            var db = new HoneyDooDbContext(options);

            await db.Database.OpenConnectionAsync();
            await db.Database.EnsureCreatedAsync();

            // Create two separate households.
            db.Households.AddRange(
                new Household
                {
                    HouseholdId = 1,
                    HouseholdName = "Smith Household"
                },
                new Household
                {
                    HouseholdId = 2,
                    HouseholdName = "Johnson Household"
                }
            );

            // Add two members to household 1 and one to household 2.
            db.HouseholdMembers.AddRange(
                new HouseholdMember
                {
                    HouseholdId = 1,
                    UserId = "user-101",
                    Role = "Member"
                },
                new HouseholdMember
                {
                    HouseholdId = 1,
                    UserId = "user-102",
                    Role = "Member"
                },
                new HouseholdMember
                {
                    HouseholdId = 2,
                    UserId = "user-201",
                    Role = "Member"
                }
            );

            // Create a task for each household.
            db.Tasks.AddRange(
                new TaskItem
                {
                    TaskId = 1,
                    HouseholdId = 1,
                    Title = "Buy groceries"
                },
                new TaskItem
                {
                    TaskId = 2,
                    HouseholdId = 2,
                    Title = "Clean garage"
                }
            );

            await db.SaveChangesAsync();

            return db;
        }

        [Fact]
        public async Task CanAssignTaskToHouseholdMember()
        {
            await using var db = await CreateTestDatabaseAsync();
            var service = new TaskService(db);

            var task = await service.AssignTaskAsync(1, 1, "user-101");

            Assert.Equal("user-101", task.AssignedUserId);

            db.ChangeTracker.Clear();

            var saved = await db.Tasks.SingleAsync(t => t.TaskId == 1);

            Assert.Equal("user-101", saved.AssignedUserId);
        }

        [Fact]
        public async Task CanReassignTaskToAnotherMember()
        {
            await using var db = await CreateTestDatabaseAsync();
            var service = new TaskService(db);

            await service.AssignTaskAsync(1, 1, "user-101");
            var updated = await service.AssignTaskAsync(1, 1, "user-102");

            Assert.Equal("user-102", updated.AssignedUserId);

            db.ChangeTracker.Clear();

            var saved = await db.Tasks.SingleAsync(t => t.TaskId == 1);

            Assert.Equal("user-102", saved.AssignedUserId);
        }

        [Fact]
        public async Task CanUnassignTask()
        {
            await using var db = await CreateTestDatabaseAsync();
            var service = new TaskService(db);

            await service.AssignTaskAsync(1, 1, "user-101");
            var updated = await service.UnassignTaskAsync(1, 1);

            Assert.Null(updated.AssignedUserId);

            db.ChangeTracker.Clear();

            var saved = await db.Tasks.SingleAsync(t => t.TaskId == 1);

            Assert.Null(saved.AssignedUserId);
        }

        [Fact]
        public async Task RejectsAssignmentToAnotherHouseholdMember()
        {
            await using var db = await CreateTestDatabaseAsync();
            var service = new TaskService(db);

            await Assert.ThrowsAsync<ArgumentException>(
                () => service.AssignTaskAsync(1, 1, "user-201"));

            var task = await db.Tasks.SingleAsync(t => t.TaskId == 1);

            Assert.Null(task.AssignedUserId);
        }

        [Fact]
        public async Task RejectsUnknownUser()
        {
            await using var db = await CreateTestDatabaseAsync();
            var service = new TaskService(db);

            await Assert.ThrowsAsync<ArgumentException>(
                () => service.AssignTaskAsync(1, 1, "unknown-user"));

            var task = await db.Tasks.SingleAsync(t => t.TaskId == 1);

            Assert.Null(task.AssignedUserId);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        public async Task RejectsBlankUserIds(string userId)
        {
            await using var db = await CreateTestDatabaseAsync();
            var service = new TaskService(db);

            await Assert.ThrowsAsync<ArgumentException>(
                () => service.AssignTaskAsync(1, 1, userId));
        }

        [Fact]
        public async Task RejectsTaskFromAnotherHousehold()
        {
            await using var db = await CreateTestDatabaseAsync();
            var service = new TaskService(db);

            await Assert.ThrowsAsync<ArgumentException>(
                () => service.AssignTaskAsync(2, 1, "user-201"));

            var task = await db.Tasks.SingleAsync(t => t.TaskId == 1);

            Assert.Null(task.AssignedUserId);
        }

        [Fact]
        public async Task RejectsNonexistentTask()
        {
            await using var db = await CreateTestDatabaseAsync();
            var service = new TaskService(db);

            await Assert.ThrowsAsync<ArgumentException>(
                () => service.AssignTaskAsync(1, 999, "user-101"));
        }

        [Fact]
        public async Task TrimsUserIdBeforeAssignment()
        {
            await using var db = await CreateTestDatabaseAsync();
            var service = new TaskService(db);

            var task = await service.AssignTaskAsync(
                1, 1, "  user-101  ");

            Assert.Equal("user-101", task.AssignedUserId);
        }

        [Fact]
        public async Task RejectsUnassigningTaskFromAnotherHousehold()
        {
            await using var db = await CreateTestDatabaseAsync();
            var service = new TaskService(db);

            await service.AssignTaskAsync(1, 1, "user-101");

            await Assert.ThrowsAsync<ArgumentException>(
                () => service.UnassignTaskAsync(2, 1));

            db.ChangeTracker.Clear();

            var saved = await db.Tasks.SingleAsync(t => t.TaskId == 1);

            Assert.Equal("user-101", saved.AssignedUserId);
        }
    }
}
