
using HoneyDoo.Web.Data;
using HoneyDoo.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace HoneyDoo.Web.Services
{
    public class TaskService
    {
        private const int MaxTitleLength = 120;
        private const int MaxDescriptionLength = 1_000;
        private readonly HoneyDooDbContext _db;

        public TaskService(HoneyDooDbContext db)
        {
            _db = db;
        }

        // Retrieve tasks belonging to a household.
        public async Task<List<TaskItem>> GetTasksForHouseholdAsync(
            int householdId)
        {
            return await _db.Tasks
                .AsNoTracking()
                .Where(t => t.HouseholdId == householdId)
                .OrderBy(t => t.DueDate)
                .ToListAsync();
        }

        public Task<TaskItem?> GetTaskForHouseholdAsync(
            int householdId,
            int taskId)
        {
            return _db.Tasks
                .AsNoTracking()
                .SingleOrDefaultAsync(t =>
                    t.HouseholdId == householdId &&
                    t.TaskId == taskId);
        }

        public async Task<TaskItem?> UpdateTaskAsync(
            int householdId,
            int taskId,
            string title,
            string? description = null)
        {
            var task = await _db.Tasks
                .AsTracking()
                .SingleOrDefaultAsync(t =>
                    t.HouseholdId == householdId &&
                    t.TaskId == taskId);

            if (task is null) return null;

            var trimmedTitle = ValidateTaskText(title, description);
            task.Title = trimmedTitle;
            task.Description = description;

            await _db.SaveChangesAsync();

            return task;
        }

        public async Task<bool> SetTaskDueDateAsync(
            int householdId,
            int taskId,
            DateOnly? dueDate)
        {
            // Recheck scope in the write and leave every
            // other column to its own workflow.
            var storedDate = dueDate?.ToDateTime(TimeOnly.MinValue);

            var updated = await _db.Tasks
                .Where(t =>
                    t.HouseholdId == householdId &&
                    t.TaskId == taskId)
                .ExecuteUpdateAsync(update =>
                    update.SetProperty(t => t.DueDate, storedDate));

            return updated == 1;
        }

        // Only start pending tasks in the current household.
        public async Task<bool> StartTaskAsync(int householdId, int taskId)
        {
            var updated = await _db.Tasks
                .Where(t => t.HouseholdId == householdId &&
                            t.TaskId == taskId &&
                            t.Status == "Pending")
                .ExecuteUpdateAsync(update =>
                    update.SetProperty(t => t.Status, "In Progress"));

            return updated == 1;
        }

        // Complete an in-progress task and record when it was completed.
        public async Task<bool> CompleteTaskAsync(int householdId, int taskId)
        {
            DateTime? completedAt = DateTime.UtcNow;
            var updated = await _db.Tasks
                .Where(t => t.HouseholdId == householdId &&
                            t.TaskId == taskId &&
                            t.Status == "In Progress")
                .ExecuteUpdateAsync(update => update
                    .SetProperty(t => t.Status, "Completed")
                    .SetProperty(t => t.CompletedAt, completedAt));
            return updated == 1;
        }

        // Reopen a completed task and clear its completion time.
        public async Task<bool> ReopenTaskAsync(int householdId, int taskId)
        {
            var updated = await _db.Tasks
                .Where(t => t.HouseholdId == householdId &&
                            t.TaskId == taskId &&
                            t.Status == "Completed")
                .ExecuteUpdateAsync(update => update
                    .SetProperty(t => t.Status, "In Progress")
                    .SetProperty(t => t.CompletedAt, (DateTime?)null));
            return updated == 1;
        }

        public async Task<bool> DeleteTaskAsync(
            int householdId,
            int taskId)
        {
            // Check scope in the DELETE itself, even if
            // the task moved after confirmation opened.
            var deleted = await _db.Tasks
                .Where(t =>
                    t.HouseholdId == householdId &&
                    t.TaskId == taskId)
                .ExecuteDeleteAsync();

            return deleted == 1;
        }

        private static string ValidateTaskText(
            string title,
            string? description)
        {
            if (string.IsNullOrWhiteSpace(title))
            {
                throw new ArgumentException(
                    "Task title is required.",
                    nameof(title));
            }

            var trimmedTitle = title.Trim();

            if (trimmedTitle.Length > MaxTitleLength)
            {
                throw new ArgumentException(
                    $"Task title exceeds {MaxTitleLength} UTF-16 code units.",
                    nameof(title));
            }

            if (description?.Length > MaxDescriptionLength)
            {
                throw new ArgumentException(
                    $"Task description exceeds {MaxDescriptionLength} UTF-16 code units.",
                    nameof(description));
            }

            return trimmedTitle;
        }

        // Create and save a new household task.
        public async Task<TaskItem> CreateTaskAsync(
            int householdId,
            string title,
            string? description = null,
            DateOnly? dueDate = null)
        {
            var trimmedTitle = ValidateTaskText(title, description);

            bool householdExists = await _db.Households
                .AnyAsync(h => h.HouseholdId == householdId);

            if (!householdExists)
            {
                throw new ArgumentException(
                    "Household does not exist.",
                    nameof(householdId));
            }

            var task = new TaskItem
            {
                HouseholdId = householdId,
                Title = trimmedTitle,
                Description = description,
                DueDate = dueDate?.ToDateTime(TimeOnly.MinValue)
            };

            _db.Tasks.Add(task);

            await _db.SaveChangesAsync();

            return task;
        }

        // PB-017: Assign or reassign a task to an existing
        // member of the same household.
        //
        // This validates household membership, not the
        // caller's authorization. Authentication and
        // assignment permissions must be enforced before
        // exposing this operation through the UI.
        public async Task<TaskItem> AssignTaskAsync(
            int householdId,
            int taskId,
            string userId)
        {
            if (string.IsNullOrWhiteSpace(userId))
            {
                throw new ArgumentException(
                    "An assigned user ID is required.",
                    nameof(userId));
            }

            string trimmedUserId = userId.Trim();

            var task = await _db.Tasks
                .SingleOrDefaultAsync(t =>
                    t.HouseholdId == householdId &&
                    t.TaskId == taskId);

            if (task == null)
            {
                throw new ArgumentException(
                    "Task does not exist in the specified household.",
                    nameof(taskId));
            }

            bool isMember = await _db.HouseholdMembers
                .AnyAsync(m =>
                    m.HouseholdId == householdId &&
                    m.UserId == trimmedUserId);

            if (!isMember)
            {
                throw new ArgumentException(
                    "The selected user is not a member of this household.",
                    nameof(userId));
            }

            // PB-017: Preserve the existing tracked assignment
            // and its modification status before attempting
            // the database update.
            //
            // This matters when another DbContext removes
            // the membership after our membership check
            // but before our assignment is saved.
            _db.ChangeTracker.DetectChanges();

            var assignmentProperty = _db.Entry(task)
                .Property(t => t.AssignedUserId);

            string? previousAssignment = task.AssignedUserId;
            bool wasModified = assignmentProperty.IsModified;

            task.AssignedUserId = trimmedUserId;

            try
            {
                await _db.SaveChangesAsync();
            }
            catch
            {
                // Restore only the failed assignment.
                // Do not detach the task, clear the context,
                // or discard unrelated pending edits.
                //
                // Without this correction, a rejected
                // assignment could be saved unexpectedly
                // by a later unrelated SaveChanges call.
                task.AssignedUserId = previousAssignment;
                assignmentProperty.IsModified = wasModified;

                throw;
            }

            return task;
        }

        // PB-017: Remove an existing assignment.
        public async Task<TaskItem> UnassignTaskAsync(
            int householdId,
            int taskId)
        {
            var task = await _db.Tasks
                .SingleOrDefaultAsync(t =>
                    t.HouseholdId == householdId &&
                    t.TaskId == taskId);

            if (task == null)
            {
                throw new ArgumentException(
                    "Task does not exist in the specified household.",
                    nameof(taskId));
            }

            task.AssignedUserId = null;

            await _db.SaveChangesAsync();

            return task;
        }
    }
}
