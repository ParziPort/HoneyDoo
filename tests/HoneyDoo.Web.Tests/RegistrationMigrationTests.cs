using HoneyDoo.Web.Data;
using HoneyDoo.Web.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;
using System;
using System.Collections.Generic;
using System.Text;

namespace HoneyDoo.Web.Tests
{
    public class RegistrationMigrationTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task RegistrationPreservesDatabaseConstraints(
            bool upgradeExistingDatabase)
        {
            // Create a temporary SQLite database.
            string folder = Directory.CreateTempSubdirectory().FullName;

            string connection = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(folder, "migration.db"),
                Pooling = false,
                ForeignKeys = true
            }.ToString();

            var options = new DbContextOptionsBuilder<HoneyDooDbContext>()
                .UseSqlite(connection)
                .Options;

            int householdId;
            int taskId;

            try
            {
                using (var db = new HoneyDooDbContext(options))
                {
                    // Create either an older database or a fresh database.
                    if (upgradeExistingDatabase)
                    {
                        await db.Database.MigrateAsync(
                            "20261215040255_PB017AssignmentIntegrity");
                    }
                    else
                    {
                        await db.Database.MigrateAsync();
                    }

                    // Create a test household.
                    var household = new Household
                    {
                        HouseholdName = "Migration Test Household"
                    };

                    db.Households.Add(household);
                    await db.SaveChangesAsync();

                    householdId = household.HouseholdId;

                    // Add a household member.
                    db.HouseholdMembers.Add(new HouseholdMember
                    {
                        HouseholdId = householdId,
                        UserId = "user-101",
                        Role = "Member"
                    });

                    await db.SaveChangesAsync();

                    // Create an assigned task.
                    var task = new TaskItem
                    {
                        HouseholdId = householdId,
                        Title = "Migration test task",
                        AssignedUserId = "user-101"
                    };

                    db.Tasks.Add(task);
                    await db.SaveChangesAsync();

                    taskId = task.TaskId;
                }

                // Apply the registration migration to the older database.
                if (upgradeExistingDatabase)
                {
                    using var upgradeDb = new HoneyDooDbContext(options);

                    await upgradeDb.Database.MigrateAsync();
                }

                // Reopen the database and verify the original assignment.
                using (var db = new HoneyDooDbContext(options))
                {
                    var savedTask = await db.Tasks
                        .SingleAsync(t => t.TaskId == taskId);

                    Assert.Equal(householdId, savedTask.HouseholdId);
                    Assert.Equal("user-101", savedTask.AssignedUserId);

                    // Verify the household membership still exists.
                    bool memberExists = await db.HouseholdMembers
                        .AnyAsync(m =>
                            m.HouseholdId == householdId &&
                            m.UserId == "user-101");

                    Assert.True(memberExists);

                    // Create a test account.
                    db.UserAccounts.Add(new UserAccount
                    {
                        FirstName = "Test",
                        Email = "test@example.com",
                        PasswordHash = "TestHash"
                    });

                    await db.SaveChangesAsync();

                    Assert.Single(db.UserAccounts);
                }

                // Verify duplicate email addresses are rejected.
                using (var db = new HoneyDooDbContext(options))
                {
                    db.UserAccounts.Add(new UserAccount
                    {
                        FirstName = "Duplicate",
                        Email = "test@example.com",
                        PasswordHash = "TestHash"
                    });

                    var error = await Assert.ThrowsAsync<DbUpdateException>(
                        () => db.SaveChangesAsync());

                    var sqliteError = Assert.IsType<SqliteException>(
                        error.InnerException);

                    Assert.Equal(2067, sqliteError.SqliteExtendedErrorCode);
                }

                // Create a second household with a different member.
                using (var db = new HoneyDooDbContext(options))
                {
                    var otherHousehold = new Household
                    {
                        HouseholdName = "Other Household"
                    };

                    db.Households.Add(otherHousehold);
                    await db.SaveChangesAsync();

                    db.HouseholdMembers.Add(new HouseholdMember
                    {
                        HouseholdId = otherHousehold.HouseholdId,
                        UserId = "user-202",
                        Role = "Member"
                    });

                    await db.SaveChangesAsync();

                    // Attempt to assign a task to another household's member.
                    var task = await db.Tasks
                        .SingleAsync(t => t.TaskId == taskId);

                    task.AssignedUserId = "user-202";

                    var error = await Assert.ThrowsAsync<DbUpdateException>(
                        () => db.SaveChangesAsync());

                    var sqliteError = Assert.IsType<SqliteException>(
                        error.InnerException);

                    Assert.Equal(787, sqliteError.SqliteExtendedErrorCode);
                }

                // Verify failed saves did not change existing records.
                using (var db = new HoneyDooDbContext(options))
                {
                    Assert.Single(db.UserAccounts);

                    var savedTask = await db.Tasks
                        .SingleAsync(t => t.TaskId == taskId);

                    Assert.Equal("user-101", savedTask.AssignedUserId);
                }
            }
            finally
            {
                // Remove the temporary database and folder.
                Directory.Delete(folder, true);
            }
        }
    }
}
