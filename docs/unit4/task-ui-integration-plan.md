# PB-010 · Dashboard create-and-view handoff

**In Progress — team review pending.** This is the implementation copy of the Unit 4 integration plan. Port confirmed the dashboard layout and chose a separate create page with descriptions shown beneath titles. The original Task 003 plan is preserved in its earlier worktree.

## Revision and changes

| Reference | Revision |
| --- | --- |
| Integration worktree | `C:\workspace\HoneyDoo-unit4-dashboard-sqlite` |
| Local branch | `feature/unit4-dashboard-sqlite` |
| Base / Cris's verified PR #33 head | `067595e3025654aedd31ca600a901da5a02f7e21` on `feature/dashboard-ui`; open when checked |
| Shared master / merged Task 002B | `fdc87d7c5415ad2329383f9a854a3e6445b86873`; verified ancestor of the dashboard head |
| Preserved planning worktree | `C:\workspace\HoneyDoo-unit4-task-ui-integration` |

Cris supplied the dashboard layout, sample panels, table, navigation and styles in [PR #33](https://github.com/ParziPort/HoneyDoo/pull/33). The uncommitted integration changes are:

| Path | Integration change |
| --- | --- |
| `src/HoneyDoo.Web/Pages/Dashboard.cshtml` and `.cshtml.cs` | Enable the create link, list scoped records, render their descriptions, show an empty state and count the displayed tasks. Identify the sample panels and retain disabled controls. |
| `src/HoneyDoo.Web/Pages/Tasks/Create.cshtml` and `.cshtml.cs` | Two-field form, server validation, Cancel back to Dashboard and redirect after Save Task. |
| `src/HoneyDoo.Web/Services/DemoHousehold.cs` and `src/HoneyDoo.Web/Program.cs` | Resolve the configured demo household per request and register the resolver with scoped lifetime. |
| `src/HoneyDoo.Web/wwwroot/css/site.css` | Add form and inline-description styles using Cris's existing palette and components. |
| `tests/HoneyDoo.Web.Tests/DashboardWorkflowTests.cs` | HTTP workflow tests against isolated SQLite databases. |
| `docs/unit4/task-ui-integration-plan.md` | This review and evidence guide. |

## Request flow

`GET /Dashboard` resolves the demo household and calls `Task<List<TaskItem>> GetTasksForHouseholdAsync(int householdId)`. Title and description use Razor's normal encoding. The live household count comes from the returned list. Remaining personal and completed totals, progress, and members are labeled as samples.

`GET /Tasks/Create` renders a form for the same household. On POST, only form fields `Title` and `Description` bind. The server resolves the household again and calls `Task<TaskItem> CreateTaskAsync(int householdId, string title, string? description = null)`. The service trims the title, accepts 1–120 UTF-16 units, and preserves supplied description text through 1,000 units. An invalid submission redisplays entered values with field feedback. Success redirects to `/Dashboard` with HTTP 302, so refreshing repeats a GET. SQLite assigns the integer ID and the existing model supplies `Pending` and `Normal`.

Both routes require Development, a positive server-configured `Demo:HouseholdId` for an existing household, and an explicitly selected existing local database with an absolute path ending in `.demo.db`. The resolver opens it read/write without creating it. Use fictional data only. Missing configuration, the normal development database, and non-Development environments deny the demo with HTTP 404. The dashboard can render its unavailable shell in that response. The create page and POST expose no tasks. The Razor antiforgery cookie/token pair remains required. Real identity, membership, editing, deletion, assignments and status transitions are outside this increment.

## Demonstrate in Visual Studio 2026

1. Open `C:\workspace\HoneyDoo-unit4-dashboard-sqlite\HoneyDoo.sln`. Verify the Git branch, use **Build → Build Solution**, then **Test → Test Explorer → Run All**. Filter by `DashboardWorkflowTests` to inspect the new HTTP cases.
2. Open **View → Terminal** in Visual Studio. Run the following in PowerShell. The prepared database contains fictional **Maple Demo**, ID **41**, and the task **Water the windowsill herbs**. These settings apply to this terminal process. The application never assumes ID 41 or 1.

   ```powershell
   Set-Location 'C:\workspace\HoneyDoo-unit4-dashboard-sqlite'
   $demoDb = (Resolve-Path '.\TestResults\Browser\maple.demo.db').Path
   $env:ASPNETCORE_ENVIRONMENT = 'Development'
   $env:Demo__HouseholdId = '41'
   $env:ConnectionStrings__HoneyDooConnection = "Data Source=$demoDb;Mode=ReadWrite"
   dotnet run --project .\src\HoneyDoo.Web --no-launch-profile -- --urls http://localhost:5188
   ```

3. Open `http://localhost:5188/Dashboard`. Select **+ Create Task**, enter a description, leave the title blank and select **Save Task**. Check that the message appears beside the title and the description remains in the form. Supply a new title such as **Refill the watering can** and save. Verify the title, description and increased household count on the dashboard. Refresh and verify the count stays the same. **Cancel** should return to the dashboard without saving.
4. Press **Ctrl+C** in that terminal. Run the same `dotnet run` command again, keeping the database path and household ID. Reload the dashboard and look for the same entry. For breakpoints, attach Visual Studio's managed debugger to this HoneyDoo.Web process. For a team demonstration, capture only the fictional record and the corresponding Test Explorer results.

**Starting with a new database.** In Visual Studio's Package Manager Console, create a new path and apply the team's existing migration. The seed example uses Python's built-in SQLite library and opens only the new file.

```powershell
$demoDb = Join-Path $env:TEMP ("HoneyDoo-" + [guid]::NewGuid() + ".demo.db")
Update-Database -Project HoneyDoo.Web -StartupProject HoneyDoo.Web -Connection "Data Source=$demoDb"
python -c "import sqlite3,sys; db=sqlite3.connect(sys.argv[1]); row=db.execute('INSERT INTO Households (HouseholdName, CreatedAt) VALUES (?, CURRENT_TIMESTAMP)', ('Maple Demo',)); db.commit(); print(row.lastrowid); db.close()" $demoDb
$demoDb
```

In the launch terminal, set `$demoDb` to the printed path and `Demo__HouseholdId` to the printed ID. This fresh file starts with an empty task list. The website does not seed households or run migrations at startup.

## Verification and evidence

| Complete solution run | Restore | Build | Test results |
| --- | --- | --- | --- |
| Dashboard PR head before integration | Passed | 0 warnings, 0 errors | 16 passed, 0 failed, 0 skipped |
| Final integration worktree | Passed | 0 warnings, 0 errors | 31 passed, 0 failed, 0 skipped, including 15 new HTTP cases |

| Requirement | What was exercised |
| --- | --- |
| Create, view and refresh | A token-bearing form POST redirects to the dashboard. The title and description display once, the count is scoped, and markup in a description is encoded. |
| Invalid submissions | Blank/overlong titles and overlong descriptions return field errors, retain form values, and do not persist. A subsequent valid save at both limits succeeds. |
| Household and environment | A forged household field cannot change ownership. The second household's task is absent. Missing, malformed and unknown household IDs and non-demo databases are denied. Production and Staging deny even a POST with a valid token. |
| Antiforgery | A missing token and an unmatched cookie/token fail with HTTP 400 and leave storage untouched. |
| Persistence | The automated test disposes its first application instance and opens the same migrated SQLite file from a fresh host. A separate HTTP demonstration also stops and starts independent Kestrel processes. |

Managed verification used SDK 11.0.100 targeting `net10.0`, with the tests running on .NET 10.0.15. Restore used the installed package cache. Commands ran from the new worktree:

```powershell
dotnet restore HoneyDoo.sln --source C:\Users\msnew\.nuget\packages -p:NuGetAudit=false --disable-build-servers -m:1
dotnet build HoneyDoo.sln --no-restore --disable-build-servers -m:1
dotnet test HoneyDoo.sln --no-build --disable-build-servers -m:1 --logger "console;verbosity=normal" --logger "trx;LogFileName=003A-review-final.trx" --results-directory .\TestResults
```

The baseline used the same commands with `003A-BASELINE.trx`. The managed host logged an access denial for the usual Windows Data Protection key directory and VSTest used its fallback temporary directory. The HTTP fixtures use disposable Data Protection keys while exercising actual antiforgery validation. The normal application retains its existing key management.

**Browser evidence.** A cookie-preserving HTTP client submitted the Razor form to Kestrel, first with a blank title and then with valid text, followed the redirect, refreshed, and checked the saved record against a second Kestrel process on the same file. Desktop Chrome timed out connecting directly to the managed loopback server. Chrome displayed and captured the saved Razor responses for validation and restart using the actual site styles. The PNGs show those rendered responses. Live click-through in Port's regular terminal and team acceptance remain pending.

| Local evidence | Full path |
| --- | --- |
| Baseline TRX | `C:\workspace\HoneyDoo-unit4-dashboard-sqlite\TestResults\003A-BASELINE.trx` |
| Final TRX | `C:\workspace\HoneyDoo-unit4-dashboard-sqlite\TestResults\003A-review-final.trx` |
| Two-process HTTP record | `C:\workspace\HoneyDoo-unit4-dashboard-sqlite\TestResults\Browser\http-workflow.txt` |
| Validation screenshot | `C:\workspace\HoneyDoo-unit4-dashboard-sqlite\TestResults\Browser\02-validation.png` |
| Restored dashboard screenshot | `C:\workspace\HoneyDoo-unit4-dashboard-sqlite\TestResults\Browser\04-restarted-dashboard.png` |
