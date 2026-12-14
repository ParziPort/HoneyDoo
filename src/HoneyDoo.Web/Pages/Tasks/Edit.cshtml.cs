using System.ComponentModel.DataAnnotations;
using HoneyDoo.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HoneyDoo.Web.Pages.Tasks;

public class EditModel(TaskService tasks, DemoHousehold demo) : PageModel
{
    [BindProperty, FromForm, DisplayFormat(ConvertEmptyStringToNull = false)]
    public string? Title { get; set; }

    [BindProperty, FromForm, DisplayFormat(ConvertEmptyStringToNull = false)]
    public string? Description { get; set; }

    public async Task<IActionResult> OnGetAsync([FromRoute] int taskId)
    {
        var householdId = await demo.GetIdAsync();
        if (householdId is null) return NotFound();

        var task = await tasks.GetTaskForHouseholdAsync(householdId.Value, taskId);
        if (task is null) return NotFound();

        Title = task.Title;
        Description = task.Description;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync([FromRoute] int taskId)
    {
        var householdId = await demo.GetIdAsync();
        if (householdId is null) return NotFound();
        if (!ModelState.IsValid) return Page();

        try
        {
            var task = await tasks.UpdateTaskAsync(householdId.Value, taskId, Title ?? string.Empty, Description);
            if (task is null) return NotFound();

            return RedirectToPage("/Dashboard");
        }
        catch (ArgumentException error) when (error.ParamName == "title")
        {
            ModelState.AddModelError(nameof(Title), string.IsNullOrWhiteSpace(Title)
                ? "Enter a task title." : "Use 120 characters or fewer after trimming the title.");
        }
        catch (ArgumentException error) when (error.ParamName == "description")
        {
            ModelState.AddModelError(nameof(Description), "Use 1,000 characters or fewer for the description.");
        }

        return Page();
    }
}
