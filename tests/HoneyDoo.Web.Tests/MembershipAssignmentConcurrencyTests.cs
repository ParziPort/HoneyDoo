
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
                // Create a real SQLite database using migrations.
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
                        householdAId,
                        unrelatedTaskId,
                        "other-user");
                }

                // Pause assignment after membership validation
                // but before SaveChanges writes to SQLite.
                var pause = new PauseBeforeSaveInterceptor();

                var assignmentOptions =
                    new DbContextOptionsBuilder<HoneyDooDbContext>()
                        .UseSqlite(connectionBuilder.ToString())
                        .AddInterceptors(pause)
                        .Options;

                await using (var assigningDb =
                    new HoneyDooDbContext(assignmentOptions))
                {
                    var assigningService =
                        new TaskService(assigningDb);

                    // Create an unrelated pending edit.
                    // The assignment failure must not discard it.
                    var unrelatedTracked = await assigningDb.Tasks
                        .SingleAsync(t => t.TaskId == unrelatedTaskId);

                    unrelatedTracked.Priority = "High";

                    // Start assigning task A to shared-user.
                    Task<TaskItem> pendingAssignment =
                        assigningService.AssignTaskAsync(
                            householdAId,
                            taskAId,
                            "shared-user");

                    try
                    {
                        // Wait until assignment reaches SaveChanges.
                        await pause.SavingStarted.Task.WaitAsync(
                            TimeSpan.FromSeconds(15));

                        // A second context removes the membership
                        // while the assignment is paused.
                        await using (var removingDb =
                            new HoneyDooDbContext(options))
                        {
                            var removalService =
                                new HouseholdMemberService(removingDb);

                            bool removed =
                                await removalService.RemoveMemberAsync(
                                    householdAId,
                                    "shared-user");

                            Assert.True(removed);
                        }
                    }
                    finally
                    {
                        // Always release the paused save.
                        pause.ContinueSave();
                    }

                    // The composite foreign key must reject
                    // the assignment after membership removal.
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
                    Assert.Equal(
                        787,
                        sqliteError.SqliteExtendedErrorCode);

                    // NEW: Verify EF no longer tracks the
                    // rejected assignment as a modification.
                    assigningDb.ChangeTracker.DetectChanges();

                    var rejectedTask = assigningDb.Tasks.Local
                        .Single(t => t.TaskId == taskAId);

                    Assert.Null(rejectedTask.AssignedUserId);

                    Assert.False(
                        assigningDb.Entry(rejectedTask)
                            .Property(t => t.AssignedUserId)
                            .IsModified);

                    // NEW: The unrelated pending edit must
                    // still be present in the original context.
                    Assert.Equal("High", unrelatedTracked.Priority);

                    Assert.True(
                        assigningDb.Entry(unrelatedTracked)
                            .Property(t => t.Priority)
                            .IsModified);

                    // NEW: Restore the membership using a
                    // completely separate database context.
                    await using (var restoringDb =
                        new HoneyDooDbContext(options))
                    {
                        var membershipService =
                            new HouseholdMemberService(restoringDb);

                        await membershipService.AddMemberAsync(
                            householdAId,
                            "shared-user");
                    }

                    // NEW: Confirm membership restoration did
                    // not itself restore the failed assignment.
                    await using (var verifyingDb =
                        new HoneyDooDbContext(options))
                    {
                        var storedTask = await verifyingDb.Tasks
                            .AsNoTracking()
                            .SingleAsync(t => t.TaskId == taskAId);

                        Assert.Null(storedTask.AssignedUserId);
                    }

                    // NEW: Reuse the ORIGINAL assigning DbContext
                    // to edit a completely different task.
                    //
                    // This triggers another SaveChangesAsync.
                    // The previous rejected assignment must
                    // NOT be replayed during this save.
                    var editedTask =
                        await assigningService.UpdateTaskAsync(
                            householdAId,
                            unrelatedTaskId,
                            "Unrelated edit",
                            "Control text");

                    Assert.NotNull(editedTask);

                    // The original context must still show
                    // the rejected task as unassigned.
                    Assert.Null(rejectedTask.AssignedUserId);
                }

                // Reopen the physical database and verify
                // the final persisted state.
                await using (var db = new HoneyDooDbContext(options))
                {
                    // Household A membership was restored.
                    Assert.True(await db.HouseholdMembers.AnyAsync(
                        m => m.HouseholdId == householdAId &&
                             m.UserId == "shared-user"));

                    // Household B membership remains intact.
                    Assert.True(await db.HouseholdMembers.AnyAsync(
                        m => m.HouseholdId == householdBId &&
                             m.UserId == "shared-user"));

                    var taskA = await db.Tasks.AsNoTracking()
                        .SingleAsync(t => t.TaskId == taskAId);

                    var taskB = await db.Tasks.AsNoTracking()
                        .SingleAsync(t => t.TaskId == taskBId);

                    var unrelated = await db.Tasks.AsNoTracking()
                        .SingleAsync(t =>
                            t.TaskId == unrelatedTaskId);

                    // Most important regression assertion:
                    // The failed assignment was NEVER replayed.
                    Assert.Null(taskA.AssignedUserId);

                    // Other household remains unchanged.
                    Assert.Equal(
                        "shared-user",
                        taskB.AssignedUserId);

                    // Unrelated task assignment is preserved.
                    Assert.Equal(
                        "other-user",
                        unrelated.AssignedUserId);

                    // The later, legitimate task edit succeeded.
                    Assert.Equal(
                        "Unrelated edit",
                        unrelated.Title);

                    Assert.Equal(
                        "Control text",
                        unrelated.Description);

                    // The pending priority edit was not lost.
                    Assert.Equal("High", unrelated.Priority);

                    // Verify physical SQLite foreign-key integrity.
                    await db.Database.OpenConnectionAsync();

                    await using var command =
                        db.Database.GetDbConnection().CreateCommand();

                    command.CommandText =
                        "PRAGMA foreign_key_check;";

                    await using var reader =
                        await command.ExecuteReaderAsync();

                    Assert.False(await reader.ReadAsync());
                }
            }
            finally
            {
                SqliteConnection.ClearAllPools();

                foreach (string suffix in
                    new[] { "", "-wal", "-shm" })
                {
                    string path = databasePath + suffix;

                    if (File.Exists(path))
                    {
                        File.Delete(path);
                    }
                }
            }
        }

        // Test-only interceptor that pauses assignment
        // immediately before SaveChanges executes.
        private sealed class PauseBeforeSaveInterceptor
            : SaveChangesInterceptor
        {
            public TaskCompletionSource<bool> SavingStarted
            { get; } =
                new(
                    TaskCreationOptions
                        .RunContinuationsAsynchronously);

            private readonly TaskCompletionSource<bool> _continue =
                new(
                    TaskCreationOptions
                        .RunContinuationsAsynchronously);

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

                await _continue.Task.WaitAsync(
                    cancellationToken);

                return result;
            }
        }
    }
}
