using System.Net;
using System.Text.RegularExpressions;
using HoneyDoo.Web.Data;
using HoneyDoo.Web.Models;
using HoneyDoo.Web.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HoneyDoo.Web.Tests;

public sealed class TaskEditTests : IAsyncLifetime
{
    private const int HouseholdId = 41;
    private const int OtherHouseholdId = 83;
    private const int TaskId = 91;
    private const int ForeignTaskId = 92;
    private const string EditUrl = "/Tasks/Edit/91";
    private const string OriginalTitle = "Wash & dry";
    private const string OriginalDescription = "Use <blue> towels.";
    private static readonly string LimitTitle = new string('t', 118) + "\U0001F41D";
    private static readonly string LimitDescription = new string('d', 998) + "\U0001F41D";
    private readonly string folder = Directory.CreateTempSubdirectory("HoneyDoo-PB012-").FullName;

    private string Connection => new SqliteConnectionStringBuilder
    {
        DataSource = Path.Combine(folder, "editing.demo.db"),
        Pooling = false
    }.ToString();

    private HoneyDooDbContext OpenDb() =>
        new(new DbContextOptionsBuilder<HoneyDooDbContext>().UseSqlite(Connection).Options);

    private static TaskItem SavedTask() => new()
    {
        HouseholdId = HouseholdId,
        TaskId = TaskId,
        Title = OriginalTitle,
        Description = OriginalDescription,
        AssignedUserId = "maple-member",
        Priority = "High",
        Status = "Completed",
        CreatedAt = new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc),
        CompletedAt = new DateTime(2026, 12, 11, 9, 0, 0, DateTimeKind.Utc),
        DueDate = new DateTime(2026, 12, 12)
    };

    public async Task InitializeAsync()
    {
        await using var db = OpenDb();
        await db.Database.MigrateAsync();
        db.Households.AddRange(
            new Household { HouseholdId = HouseholdId, HouseholdName = "Maple" },
            new Household { HouseholdId = OtherHouseholdId, HouseholdName = "Birch" });
        db.HouseholdMembers.Add(new HouseholdMember { HouseholdId = HouseholdId, UserId = "maple-member" });
        db.Tasks.AddRange(SavedTask(),
            new TaskItem { TaskId = ForeignTaskId, HouseholdId = OtherHouseholdId, Title = "Private Birch task" },
            new TaskItem { TaskId = 93, HouseholdId = HouseholdId, Title = "Neighbor" });
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync()
    {
        Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    // Reopen the physical file, independent of any EF-tracked values or HTTP request scope.
    private async Task AssertStored(string title = OriginalTitle, string? description = OriginalDescription)
    {
        await using var db = OpenDb();
        var rows = await db.Tasks.AsNoTracking().OrderBy(t => t.TaskId).ToListAsync();
        Assert.Equal(3, rows.Count);
        var expected = SavedTask();
        expected.Title = title;
        expected.Description = description;
        Assert.Equivalent(expected, rows[0], strict: true);
        Assert.Equal((ForeignTaskId, OtherHouseholdId, "Private Birch task"), (rows[1].TaskId, rows[1].HouseholdId, rows[1].Title));
        Assert.Equal((93, HouseholdId, "Neighbor"), (rows[2].TaskId, rows[2].HouseholdId, rows[2].Title));
    }

    [Fact]
    public async Task UpdatePersistsAtUtf16LimitsAndPreservesAllOtherFields()
    {
        await using (var db = OpenDb())
        {
            var service = new TaskService(db);
            var row = await service.UpdateTaskAsync(HouseholdId, TaskId, "  " + LimitTitle + "  ", LimitDescription);
            Assert.NotNull(row);
            Assert.Equal(TaskId, row.TaskId);
            Assert.Same(row, Assert.Single(db.Tasks.Local));
        }
        await AssertStored(LimitTitle, LimitDescription);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  first\nsecond  ")]
    public async Task UpdatePreservesOptionalDescriptionExactly(string? description)
    {
        await using var db = OpenDb();
        await new TaskService(db).UpdateTaskAsync(HouseholdId, TaskId, OriginalTitle, description);
        await AssertStored(OriginalTitle, description);
    }

    public static TheoryData<string, string, string> InvalidEdits => new()
    {
        { "", "Keep draft", "title" },
        { "   ", "Keep draft", "title" },
        { LimitTitle + "x", "Keep draft", "title" },
        { "Attempted change", LimitDescription + "x", "description" }
    };

    [Theory]
    [MemberData(nameof(InvalidEdits))]
    public async Task RejectionLeavesTrackedAndSavedValuesIntact(string title, string description, string field)
    {
        await using var db = OpenDb();
        var tracked = await db.Tasks.SingleAsync(t => t.TaskId == TaskId);
        var service = new TaskService(db);
        await Assert.ThrowsAsync<ArgumentException>(field,
            () => service.UpdateTaskAsync(HouseholdId, TaskId, title, description));
        Assert.Equal(OriginalTitle, tracked.Title);
        Assert.Equal(OriginalDescription, tracked.Description);
        Assert.False(db.ChangeTracker.HasChanges());
        await AssertStored();
    }

    [Theory]
    [InlineData(ForeignTaskId)]
    [InlineData(999)]
    public async Task MissingAndForeignUpdatesReturnNull(int id)
    {
        await using var db = OpenDb();
        var service = new TaskService(db);
        Assert.Null(await service.UpdateTaskAsync(HouseholdId, id, "Forbidden", "ignored"));
        Assert.Null(await service.UpdateTaskAsync(HouseholdId, id, "", "ignored"));
        await AssertStored();
    }

    private WebApplicationFactory<Program> Host(string environment = "Development", string household = "41") =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("Demo:HouseholdId", household);
            builder.UseSetting("ConnectionStrings:HoneyDooConnection", Connection);
            builder.ConfigureServices(services => services.AddDataProtection().UseEphemeralDataProtectionProvider());

            // Simulate a signed-in user for task editing tests.
            TestAuthHandler.Configure(builder);
        });

    private static HttpClient Browser(WebApplicationFactory<Program> host) =>
        host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static string Token(string html)
    {
        var match = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(match.Success);
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static Task<HttpResponseMessage> Post(HttpClient client, string? token, string title,
        string description, string url = EditUrl)
    {
        var form = new Dictionary<string, string> { ["Title"] = title, ["Description"] = description };
        if (token != null) form["__RequestVerificationToken"] = token;
        return client.PostAsync(url, new FormUrlEncodedContent(form));
    }

    [Fact]
    public async Task DashboardLinksToPrefilledEditAndCancelReturnsWithoutWriting()
    {
        using var host = Host();
        using var client = Browser(host);
        var dashboard = await client.GetStringAsync("/Dashboard");
        Assert.Contains($"href=\"{EditUrl}\"", dashboard);
        Assert.DoesNotContain($"/Tasks/Edit/{ForeignTaskId}", dashboard);
        var html = await client.GetStringAsync(EditUrl);
        Assert.Contains("value=\"Wash &amp; dry\"", html);
        Assert.Contains("Use &lt;blue&gt; towels.", html);
        Assert.Matches("<a [^>]*href=\"/Dashboard\"[^>]*>Cancel</a>", html);
        await AssertStored();
        Assert.Contains("Wash &amp; dry", await client.GetStringAsync("/Dashboard"));
        await AssertStored();
    }

    [Fact]
    public async Task SaveIgnoresForgedFieldsRedirectsAndSupportsClearingDescription()
    {
        using var host = Host();
        using var client = Browser(host);
        var token = Token(await client.GetStringAsync(EditUrl));
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Title"] = "  " + LimitTitle + "  ", ["Description"] = LimitDescription,
            ["TaskId"] = "93", ["HouseholdId"] = "83", ["AssignedUserId"] = "unknown",
            ["Priority"] = "Low", ["Status"] = "Pending", ["DueDate"] = "2030-02-01",
            ["CreatedAt"] = "2030-02-02", ["CompletedAt"] = ""
        });
        using var response = await client.PostAsync(EditUrl + "?taskId=93&HouseholdId=83", form);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Dashboard", response.Headers.Location?.OriginalString);
        await AssertStored(LimitTitle, LimitDescription);

        for (int read = 0; read < 2; read++)
        {
            var html = WebUtility.HtmlDecode(await client.GetStringAsync("/Dashboard"));
            Assert.Contains(LimitTitle, html);
            Assert.Contains(LimitDescription, html);
            Assert.DoesNotContain("Private Birch task", html);
            Assert.Matches(@"Household Tasks</h2>\s*<p>2</p>", html);
        }

        using var cleared = await Post(client, Token(await client.GetStringAsync(EditUrl)), "Clean towels", "");
        Assert.Equal(HttpStatusCode.Redirect, cleared.StatusCode);
        var refreshed = await client.GetStringAsync("/Dashboard");
        Assert.Contains("Clean towels", refreshed);
        Assert.DoesNotContain("task-description", refreshed);
        await AssertStored("Clean towels", "");
    }

    [Fact]
    public async Task SavingAnOpenFormPreservesNewerProgressAndAssignment()
    {
        using var host = Host();
        using var client = Browser(host);
        var token = Token(await client.GetStringAsync(EditUrl));

        // Another workflow changes the saved task while this browser still has the original form.
        TaskItem latest;
        await using (var writer = OpenDb())
        {
            latest = await writer.Tasks.SingleAsync(t => t.TaskId == TaskId);
            latest.AssignedUserId = null;
            latest.Status = "Pending";
            latest.CompletedAt = null;
            latest.Priority = "Normal";
            latest.DueDate = null;
            await writer.SaveChangesAsync();
        }

        using var response = await Post(client, token, "Clean towels", "Air dry");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        latest.Title = "Clean towels";
        latest.Description = "Air dry";
        await using var reader = OpenDb();
        Assert.Equivalent(latest, await reader.Tasks.SingleAsync(t => t.TaskId == TaskId), strict: true);
    }

    [Fact]
    public async Task QueryValuesCannotSupplyMissingEditFields()
    {
        using var host = Host();
        using var client = Browser(host);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Token(await client.GetStringAsync(EditUrl))
        });
        using var response = await client.PostAsync(EditUrl + "?Title=Injected&Description=Ignored", form);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Enter a task title.", await response.Content.ReadAsStringAsync());
        await AssertStored();
    }

    [Theory]
    [MemberData(nameof(InvalidEdits))]
    public async Task InvalidFormKeepsInputThenAcceptsCorrection(string title, string description, string field)
    {
        using var host = Host();
        using var client = Browser(host);
        var token = Token(await client.GetStringAsync(EditUrl));
        using var response = await Post(client, token, title, description);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains(field == "description" ? "Use 1,000 characters" :
            string.IsNullOrWhiteSpace(title) ? "Enter a task title." : "Use 120 characters", html);
        Assert.Contains($"value=\"{title}\"", html);
        Assert.Contains(description, html);
        await AssertStored();

        using var corrected = await Post(client, Token(html), "Corrected", "Saved after correction");
        Assert.Equal(HttpStatusCode.Redirect, corrected.StatusCode);
        await AssertStored("Corrected", "Saved after correction");
    }

    [Theory]
    [InlineData("Development", "41", ForeignTaskId)]
    [InlineData("Development", "41", 999)]
    [InlineData("Development", "", TaskId)]
    [InlineData("Development", "83", TaskId)]
    [InlineData("Production", "41", TaskId)]
    public async Task GetAndTokenBearingPostEnforceScope(string environment, string household, int id)
    {
        using var host = Host(environment, household);
        using var client = Browser(host);
        var url = $"/Tasks/Edit/{id}?HouseholdId=83";
        using var get = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.DoesNotContain("Private Birch task", await get.Content.ReadAsStringAsync());
        var token = Token(await client.GetStringAsync("/Account/Login"));
        using var post = await Post(client, token, "Forbidden", "Ignored", url);
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        await AssertStored();
    }

    [Fact]
    public async Task MissingTokenAndMismatchedCookieAreRejected()
    {
        using var host = Host();
        using var client = Browser(host);
        var token = Token(await client.GetStringAsync(EditUrl));
        using var missing = await Post(client, null, "Forbidden", "");
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        using var other = Browser(host);
        using var mismatch = await Post(other, token, "Forbidden", "");
        Assert.Equal(HttpStatusCode.BadRequest, mismatch.StatusCode);
        await AssertStored();
    }
}
