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

        // Retrieve tasks belonging to a household
        public async Task<List<TaskItem>> GetTasksForHouseholdAsync(
            int householdId)
        {
            return await _db.Tasks
                .AsNoTracking()
                .Where(t => t.HouseholdId == householdId)
                .OrderBy(t => t.DueDate)
                .ToListAsync();
        }

        public Task<TaskItem?> GetTaskForHouseholdAsync(int householdId, int taskId)
        {
            return _db.Tasks
                .AsNoTracking()
                .SingleOrDefaultAsync(t => t.HouseholdId == householdId && t.TaskId == taskId);
        }

        public async Task<TaskItem?> UpdateTaskAsync(
            int householdId,
            int taskId,
            string title,
            string? description = null)
        {
            var task = await _db.Tasks
                .AsTracking()
                .SingleOrDefaultAsync(t => t.HouseholdId == householdId && t.TaskId == taskId);

            if (task is null) return null;

            var trimmedTitle = ValidateTaskText(title, description);
            task.Title = trimmedTitle;
            task.Description = description;
            await _db.SaveChangesAsync();

            return task;
        }

        public async Task<bool> SetTaskDueDateAsync(int householdId, int taskId, DateOnly? dueDate)
        {
            // Recheck scope in the write and leave every other column to its own workflow.
            var storedDate = dueDate?.ToDateTime(TimeOnly.MinValue);
            var updated = await _db.Tasks
                .Where(t => t.HouseholdId == householdId && t.TaskId == taskId)
                .ExecuteUpdateAsync(update => update.SetProperty(t => t.DueDate, storedDate));

            return updated == 1;
        }

        public async Task<bool> DeleteTaskAsync(int householdId, int taskId)
        {
            // Check scope in the DELETE itself, even if the task moved after confirmation opened.
            var deleted = await _db.Tasks
                .Where(t => t.HouseholdId == householdId && t.TaskId == taskId)
                .ExecuteDeleteAsync();

            return deleted == 1;
        }

        private static string ValidateTaskText(string title, string? description)
        {
            if (string.IsNullOrWhiteSpace(title))
            {
                throw new ArgumentException(
                    "Task title is required.", nameof(title));
            }

            var trimmedTitle = title.Trim();
            if (trimmedTitle.Length > MaxTitleLength)
            {
                throw new ArgumentException(
                    $"Task title exceeds {MaxTitleLength} UTF-16 code units.", nameof(title));
            }

            if (description?.Length > MaxDescriptionLength)
            {
                throw new ArgumentException(
                    $"Task description exceeds {MaxDescriptionLength} UTF-16 code units.", nameof(description));
            }

            return trimmedTitle;
        }

        // Create and save a new household task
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
                    "Household does not exist.", nameof(householdId));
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
    }
}
