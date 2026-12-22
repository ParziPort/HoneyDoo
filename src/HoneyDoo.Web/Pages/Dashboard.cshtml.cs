using HoneyDoo.Web.Models;
using HoneyDoo.Web.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc;

namespace HoneyDoo.Web.Pages
{
    public class DashboardModel(TaskService tasks, DemoHousehold demo) : PageModel
    {
        public IReadOnlyList<TaskItem>? Tasks { get; private set; }

        public async Task<IActionResult> OnPostStartTaskAsync(int taskId)
        {
            var householdId = await demo.GetIdAsync();
            if (householdId is null) return NotFound();

            if (!await tasks.StartTaskAsync(householdId.Value, taskId))
                return NotFound();

            return RedirectToPage("/Dashboard");
        }

        public async Task<IActionResult> OnPostCompleteTaskAsync(int taskId)
        {
            var householdId = await demo.GetIdAsync();
            if (householdId is null)
                return NotFound();

            if (!await tasks.CompleteTaskAsync(householdId.Value, taskId))
                return NotFound();

            return RedirectToPage("/Dashboard");
        }

        public async Task<IActionResult> OnPostReopenTaskAsync(int taskId)
        {
            var householdId = await demo.GetIdAsync();
            if (householdId is null)
                return NotFound();

            if (!await tasks.ReopenTaskAsync(householdId.Value, taskId))
                return NotFound();

            return RedirectToPage("/Dashboard");
        }

        public async Task OnGetAsync()
        {
            // Check whether a demo household is available.
            var householdId = await demo.GetIdAsync();

            // Allow the dashboard to load without household task data.
            if (householdId is null)
            {
                return;
            }

            Tasks = await tasks.GetTasksForHouseholdAsync(householdId.Value);
        }
    }
}
