using HoneyDoo.Web.Data;
using HoneyDoo.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace HoneyDoo.Web.Services
{
    public class TaskService
    {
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

        // Create and save a new household task
        public async Task<TaskItem> CreateTaskAsync(
            int householdId,
            string title,
            string? description = null)
        {
            if (string.IsNullOrWhiteSpace(title))
            {
                throw new ArgumentException(
                    "Task title is required.");
            }

            bool householdExists = await _db.Households
                .AnyAsync(h => h.HouseholdId == householdId);

            if (!householdExists)
            {
                throw new ArgumentException(
                    "Household does not exist.");
            }

            var task = new TaskItem
            {
                HouseholdId = householdId,
                Title = title.Trim(),
                Description = description
            };

            _db.Tasks.Add(task);

            await _db.SaveChangesAsync();

            return task;
        }
    }
}