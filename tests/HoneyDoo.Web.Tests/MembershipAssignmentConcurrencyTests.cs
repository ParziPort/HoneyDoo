
using HoneyDoo.Web.Data;
using HoneyDoo.Web.Models;
using HoneyDoo.Web.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace HoneyDoo.Web.Tests
{
    public class MembershipAssignmentConcurrencyTests
    {
        [Fact]
        public async Task RemovingMemberBeforeAssignmentSaveRejectsAssignment()
        {
            string databasePath = Path.Combine(
                Path.GetTempPath(),
                $"HoneyDoo_Concurrency_{Guid.NewGuid():N}.db");

            var connectionBuilder = new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Pooling = false,
                ForeignKeys = true
            };

            var options = new DbContextOptionsBuilder<HoneyDooDbContext>()
                .UseSqlite(connectionBuilder.ToString())
                .Options;

            int householdAId;
            int householdBId;
            int taskAId;
            int taskBId;
            int unrelatedTaskId;

            try
            {
                // Create the real SQLite database and seed test data.
                await using (var db = new HoneyDooDbContext(options))
                {
                    await db.Database.MigrateAsync();

                    var householdA = new Household
                    {
                        HouseholdName = "Concurrency Household A"
                    };

                    var householdB = new Household
                    {
                        HouseholdName = "Concurrency Household B"
                    };

                    db.Households.AddRange(householdA, householdB);
                    await db.SaveChangesAsync();

                    householdAId = householdA.HouseholdId;
                    householdBId = householdB.HouseholdId;

                    var members = new HouseholdMemberService(db);

                    await members.AddMemberAsync(
                        householdAId, "shared-user");

                    await members.AddMemberAsync(
                        householdBId, "shared-user");

                    await members.AddMemberAsync(
                        householdAId, "other-user");

                    var tasks = new TaskService(db);

                    var taskA = await tasks.CreateTaskAsync(
                        householdAId, "Pending assignment in A");

                    var taskB = await tasks.CreateTaskAsync(
                        householdBId, "Existing assignment in B");

                    var unrelated = await tasks.CreateTaskAsync(
                        householdAId, "Unrelated task in A");

                    taskAId = taskA.TaskId;
                    taskBId = taskB.TaskId;
                    unrelatedTaskId = unrelated.TaskId;

                    await tasks.AssignTaskAsync(
                        householdBId, taskBId, "shared-user");

                    await tasks.AssignTaskAsync(
                        householdAId, unrelatedTaskId, "other-user");
                }

                // Pause the assignment immediately before SaveChanges.
                var pause = new PauseBeforeSaveInterceptor();

                var assignmentOptions =
                    new DbContextOptionsBuilder<HoneyDooDbContext>()
                        .UseSqlite(connectionBuilder.ToString())
                        .AddInterceptors(pause)
                        .Options;

                await using (var assigningDb =
                    new HoneyDooDbContext(assignmentOptions))
                {
                    var assigningService = new TaskService(assigningDb);

                    // This operation performs its membership check,
                    // but the interceptor pauses the database save.
                    Task<TaskItem> pendingAssignment =
                        assigningService.AssignTaskAsync(
                            householdAId, taskAId, "shared-user");

                    try
                    {
                        // Confirm assignment reached SaveChanges.
                        await pause.SavingStarted.Task.WaitAsync(
                            TimeSpan.FromSeconds(15));

                        // A second, independent context now removes
                        // the member from household A.
                        await using (var removingDb =
                            new HoneyDooDbContext(options))
                        {
                            var removalService =
                                new HouseholdMemberService(removingDb);

                            bool removed =
                                await removalService.RemoveMemberAsync(
                                    householdAId, "shared-user");

                            Assert.True(removed);
                        }
                    }
                    finally
                    {
                        // Always release the paused operation.
                        pause.ContinueSave();
                    }

                    // Assignment cannot succeed after membership
                    // has been removed. SQLite must reject the write.
                    var failure =
                        await Assert.ThrowsAsync<DbUpdateException>(
                            async () =>
                            {
                                await pendingAssignment;
                            });

                    var sqliteError =
                        Assert.IsType<SqliteException>(
                            failure.InnerException);

                    Assert.Equal(19, sqliteError.SqliteErrorCode);
                    Assert.Equal(787,
                        sqliteError.SqliteExtendedErrorCode);
                }

                // Reopen SQLite to verify persisted results.
                await using (var db = new HoneyDooDbContext(options))
                {
                    // Membership in A was removed.
                    Assert.False(await db.HouseholdMembers.AnyAsync(
                        m => m.HouseholdId == householdAId &&
                             m.UserId == "shared-user"));

                    // Membership in B remains.
                    Assert.True(await db.HouseholdMembers.AnyAsync(
                        m => m.HouseholdId == householdBId &&
                             m.UserId == "shared-user"));

                    var taskA = await db.Tasks.AsNoTracking()
                        .SingleAsync(t => t.TaskId == taskAId);

                    var taskB = await db.Tasks.AsNoTracking()
                        .SingleAsync(t => t.TaskId == taskBId);

                    var unrelated = await db.Tasks.AsNoTracking()
                        .SingleAsync(t => t.TaskId == unrelatedTaskId);

                    // Failed assignment was never persisted.
                    Assert.Null(taskA.AssignedUserId);

                    // Other household remains untouched.
                    Assert.Equal("shared-user", taskB.AssignedUserId);

                    // Unrelated task remains untouched.
                    Assert.Equal("other-user",
                        unrelated.AssignedUserId);

                    // Verify physical SQLite foreign-key integrity.
                    await db.Database.OpenConnectionAsync();

                    await using var command =
                        db.Database.GetDbConnection().CreateCommand();

                    command.CommandText = "PRAGMA foreign_key_check;";

                    await using var reader =
                        await command.ExecuteReaderAsync();

                    Assert.False(await reader.ReadAsync());
                }
            }
            finally
            {
                SqliteConnection.ClearAllPools();

                foreach (string suffix in new[] { "", "-wal", "-shm" })
                {
                    string path = databasePath + suffix;

                    if (File.Exists(path))
                        File.Delete(path);
                }
            }
        }

        // Test-only interceptor: pauses an assignment after its
        // membership check but before its changes are saved.
        private sealed class PauseBeforeSaveInterceptor
            : SaveChangesInterceptor
        {
            public TaskCompletionSource<bool> SavingStarted { get; } =
                new(TaskCreationOptions.RunContinuationsAsynchronously);

            private readonly TaskCompletionSource<bool> _continue =
                new(TaskCreationOptions.RunContinuationsAsynchronously);

            public void ContinueSave()
            {
                _continue.TrySetResult(true);
            }

            public override async ValueTask<InterceptionResult<int>>
                SavingChangesAsync(
                    DbContextEventData eventData,
                    InterceptionResult<int> result,
                    CancellationToken cancellationToken = default)
            {
                SavingStarted.TrySetResult(true);

                await _continue.Task.WaitAsync(cancellationToken);

                return result;
            }
        }
    }
}
