using HoneyDoo.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HoneyDoo.Web.Pages.Tasks;

public class DeleteModel(TaskService tasks, DemoHousehold demo) : PageModel
{
    public string TaskTitle { get; private set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync([FromRoute] int taskId)
    {
        var householdId = await demo.GetIdAsync();
        if (householdId is null) return NotFound();

        var task = await tasks.GetTaskForHouseholdAsync(householdId.Value, taskId);
        if (task is null) return NotFound();

        TaskTitle = task.Title;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync([FromRoute] int taskId)
    {
        var householdId = await demo.GetIdAsync();
        if (householdId is null || !await tasks.DeleteTaskAsync(householdId.Value, taskId))
            return NotFound();

        return RedirectToPage("/Dashboard");
    }
}
