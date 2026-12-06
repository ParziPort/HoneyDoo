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
            var householdId = await demo.GetIdAsync();
            if (householdId is null)
            {
                Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            Tasks = await tasks.GetTasksForHouseholdAsync(householdId.Value);
        }
    }
}
