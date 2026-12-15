using HoneyDoo.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HoneyDoo.Web.Pages.Tasks;

public class DueDateModel(TaskService tasks, DemoHousehold demo) : PageModel
{
    public string TaskTitle { get; private set; } = string.Empty;
    public string? DueDate { get; private set; }

    private async Task<int?> LoadTaskAsync(int taskId)
    {
        var householdId = await demo.GetIdAsync();
        if (householdId is null) return null;

        var task = await tasks.GetTaskForHouseholdAsync(householdId.Value, taskId);
        if (task is null) return null;

        TaskTitle = task.Title;
        DueDate = DueDateInput.Format(task.DueDate);
        return householdId;
    }

    public async Task<IActionResult> OnGetAsync([FromRoute] int taskId) =>
        await LoadTaskAsync(taskId) is null ? NotFound() : Page();

    public async Task<IActionResult> OnPostAsync([FromRoute] int taskId, IFormCollection form)
    {
        var householdId = await LoadTaskAsync(taskId);
        if (householdId is null) return NotFound();

        DueDate = form[nameof(DueDate)];
        var date = DueDateInput.Parse(DueDate, ModelState);
        if (!ModelState.IsValid) return Page();

        if (!await tasks.SetTaskDueDateAsync(householdId.Value, taskId, date))
            return NotFound();

        return RedirectToPage("/Dashboard");
    }
}
