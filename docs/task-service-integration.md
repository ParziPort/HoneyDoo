# Using the SQLite task service

PB-010 now supports creating, listing and looking up household tasks through Jacob's scoped `TaskService` and `HoneyDooDbContext`. Both IDs are integers. SQLite generates `TaskId`. The create-and-view page is the remaining UI step for this slice.

| Method | Result |
| --- | --- |
| `Task<TaskItem> CreateTaskAsync(int householdId, string title, string? description = null)` | Saves a task for an existing household and returns the entity with its generated ID. |
| `Task<List<TaskItem>> GetTasksForHouseholdAsync(int householdId)` | Returns untracked tasks for that household ordered by due date. An empty or unknown household returns an empty list. |
| `Task<TaskItem?> GetTaskForHouseholdAsync(int householdId, int taskId)` | Matches both IDs in one untracked query. Returns `null` for a missing task or a task belonging to another household. |

Creation trims the title, rejects blank input, and accepts 1–120 UTF-16 code units after trimming. An optional description can contain up to 1,000 UTF-16 code units. The service preserves null, empty strings, whitespace and line breaks in descriptions. Both limits use .NET `string.Length`. An invalid create throws `ArgumentException` with `ParamName` set to `title`, `description` or `householdId`. All checks run before adding the task to the context or saving it.

New tasks use the model's UTC creation time, `Pending` status and `Normal` priority. They start unassigned, without a due date or completion timestamp. The team still needs to settle “Pending” versus the earlier “Not Started” wording before implementing status transitions.

## Connecting the form and list

For a **local development demo**, deliberately select an existing fictional household and set `Demo:HouseholdId` in local development configuration. This example uses a server-selected household for every call. It accepts only a task ID from the URL. Cris can use the returned list and selected task for display and map validation errors to the form fields.

```csharp
public class TasksModel(TaskService tasks, IConfiguration config, IWebHostEnvironment environment) : PageModel
{
    private int HouseholdId => environment.IsDevelopment()
        ? config.GetValue<int?>("Demo:HouseholdId") ?? throw new InvalidOperationException("Select a demo household.")
        : throw new InvalidOperationException("This example requires a local development household.");

    public List<TaskItem> Items { get; private set; } = [];
    public TaskItem? Selected { get; private set; }

    public async Task<IActionResult> OnGetAsync(int? taskId)
    {
        var householdId = HouseholdId;
        if (taskId is int id)
        {
            Selected = await tasks.GetTaskForHouseholdAsync(householdId, id);
            if (Selected is null) return NotFound();
        }

        Items = await tasks.GetTasksForHouseholdAsync(householdId);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string title, string? description)
    {
        var householdId = HouseholdId;
        try
        {
            var created = await tasks.CreateTaskAsync(householdId, title, description);
            return RedirectToPage(new { taskId = created.TaskId });
        }
        catch (ArgumentException error)
        {
            // A missing household is a page-level error, since the user cannot select it here.
            var field = error.ParamName is "title" or "description" ? error.ParamName : string.Empty;
            ModelState.AddModelError(field, error.Message);
            Items = await tasks.GetTasksForHouseholdAsync(householdId);
            return Page();
        }
    }
}
```

Before exposing task operations to users, Cris and Jacob need a way to resolve the signed-in user's authorized household from membership data on every request. A posted household ID cannot establish membership. Jacob's future membership and assignment work should define how a permitted household and assignee are selected. Form-level feedback can mirror these text rules while the service continues to enforce them.

## Review and test

Open `C:\workspace\HoneyDoo-task-service-integration\HoneyDoo.sln` in Visual Studio 2026. Confirm the Git branch is `feature/task-service-integration`, choose **Build → Build Solution**, then **Test → Test Explorer → Run All**. Filter by `TaskServiceTests` to examine the validation, lookup and file-reopen cases. Clear the filter to see the database and page tests.

For a normal development terminal, run from the feature worktree:

```powershell
dotnet restore HoneyDoo.sln
dotnet build HoneyDoo.sln --no-restore
dotnet test HoneyDoo.sln --no-build
```

The managed workspace used these commands with its installed package cache:

```powershell
dotnet restore HoneyDoo.sln --source C:\Users\msnew\.nuget\packages -p:NuGetAudit=false --disable-build-servers -m:1
dotnet build HoneyDoo.sln --no-restore --disable-build-servers -m:1
dotnet test HoneyDoo.sln --no-build --disable-build-servers -m:1 --logger "console;verbosity=normal"
```

Service validation, household isolation and no-tracking checks use SQLite in memory. `TasksPersistAfterDatabaseIsReopened` applies the existing migrations to a unique temporary file, closes it, reads the saved task through a new context, and cleans up that file. These tests do not open the development database.
