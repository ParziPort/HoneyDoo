using HoneyDoo.Web.Models;
using HoneyDoo.Web.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HoneyDoo.Web.Pages
{
    public class DashboardModel(TaskService tasks, DemoHousehold demo) : PageModel
    {
        public IReadOnlyList<TaskItem>? Tasks { get; private set; }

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
