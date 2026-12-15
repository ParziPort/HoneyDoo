
using HoneyDoo.Web.Data;
using HoneyDoo.Web.Models;
using HoneyDoo.Web.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HoneyDoo.Web.Tests
{
    public class MembershipRemovalDiskTests
    {
        [Fact]
        public async Task MemberRemovalPreservesOtherHouseholdsAndTasks()
        {
            string databasePath = Path.Combine(
                Path.GetTempPath(),
                $"HoneyDoo_PB017_{Guid.NewGuid():N}.db");

            var connectionBuilder = new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Pooling = false,
                ForeignKeys = true
            };

            var options = new DbContextOptionsBuilder<HoneyDooDbContext>()
                .UseSqlite(connectionBuilder.ToString())
                .Options;

            try
            {
                int householdAId;
                int householdBId;
                int taskAId;
                int taskBId;
                int unrelatedTaskId;

                // Set up two households using real SQLite migrations.
                await using (var db = new HoneyDooDbContext(options))
                {
                    await db.Database.MigrateAsync();

                    var householdA = new Household
                    {
                        HouseholdName = "Household A"
                    };

                    var householdB = new Household
                    {
                        HouseholdName = "Household B"
                    };

                    db.Households.AddRange(householdA, householdB);
                    await db.SaveChangesAsync();

                    householdAId = householdA.HouseholdId;
                    householdBId = householdB.HouseholdId;

                    var memberService = new HouseholdMemberService(db);

                    // Same user belongs to both households.
                    await memberService.AddMemberAsync(
                        householdAId, "shared-user");

                    await memberService.AddMemberAsync(
                        householdBId, "shared-user");

                    // Another member belongs only to household A.
                    await memberService.AddMemberAsync(
                        householdAId, "other-user");

                    var taskService = new TaskService(db);

                    var taskA = await taskService.CreateTaskAsync(
                        householdAId, "Task in household A");

                    var taskB = await taskService.CreateTaskAsync(
                        householdBId, "Task in household B");

                    var unrelatedTask = await taskService.CreateTaskAsync(
                        householdAId, "Unrelated task in A");

                    taskAId = taskA.TaskId;
                    taskBId = taskB.TaskId;
                    unrelatedTaskId = unrelatedTask.TaskId;

                    await taskService.AssignTaskAsync(
                        householdAId, taskAId, "shared-user");

                    await taskService.AssignTaskAsync(
                        householdBId, taskBId, "shared-user");

                    await taskService.AssignTaskAsync(
                        householdAId, unrelatedTaskId, "other-user");

                    // Removal must fail while tasks are assigned.
                    await Assert.ThrowsAsync<InvalidOperationException>(
                        () => memberService.RemoveMemberAsync(
                            householdAId, "shared-user"));

                    Assert.True(await memberService.IsMemberAsync(
                        householdAId, "shared-user"));

                    // Unassign the task, then remove the membership.
                    await taskService.UnassignTaskAsync(
                        householdAId, taskAId);

                    bool removed = await memberService.RemoveMemberAsync(
                        householdAId, "shared-user");

                    Assert.True(removed);
                }

                // Reopen the physical SQLite database.
                await using (var db = new HoneyDooDbContext(options))
                {
                    // User removed from A.
                    Assert.False(await db.HouseholdMembers.AnyAsync(
                        m => m.HouseholdId == householdAId &&
                             m.UserId == "shared-user"));

                    // User remains in B.
                    Assert.True(await db.HouseholdMembers.AnyAsync(
                        m => m.HouseholdId == householdBId &&
                             m.UserId == "shared-user"));

                    // Unrelated member remains in A.
                    Assert.True(await db.HouseholdMembers.AnyAsync(
                        m => m.HouseholdId == householdAId &&
                             m.UserId == "other-user"));

                    var taskA = await db.Tasks.AsNoTracking()
                        .SingleAsync(t => t.TaskId == taskAId);

                    var taskB = await db.Tasks.AsNoTracking()
                        .SingleAsync(t => t.TaskId == taskBId);

                    var unrelatedTask = await db.Tasks.AsNoTracking()
                        .SingleAsync(t => t.TaskId == unrelatedTaskId);

                    // Tasks are preserved with correct assignments.
                    Assert.Null(taskA.AssignedUserId);
                    Assert.Equal("shared-user", taskB.AssignedUserId);
                    Assert.Equal("other-user",
                        unrelatedTask.AssignedUserId);

                    // Confirm actual foreign-key integrity.
                    await using var command = db.Database
                        .GetDbConnection().CreateCommand();

                    await db.Database.OpenConnectionAsync();

                    command.CommandText = "PRAGMA foreign_key_check;";

                    await using var reader =
                        await command.ExecuteReaderAsync();

                    Assert.False(await reader.ReadAsync());
                }
            }
            finally
            {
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
