using System.Globalization;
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

public sealed class TaskDueDateTests : IAsyncLifetime
{
    private const string DatePage = "/Tasks/DueDate/91";
    private const string CreatePage = "/Tasks/Create";
    private const string TokenName = "__RequestVerificationToken";
    private const string EncodedTitle = "Wash &amp; dry &lt;towels&gt;";
    private readonly string folder = Directory.CreateTempSubdirectory("HoneyDoo-PB018-").FullName;
    private string Connection => new SqliteConnectionStringBuilder
    {
        DataSource = Path.Combine(folder, "dates.demo.db"),
        Pooling = false
    }.ToString();

    private HoneyDooDbContext OpenDb() =>
        new(new DbContextOptionsBuilder<HoneyDooDbContext>().UseSqlite(Connection).Options);

    private sealed record Snapshot(TaskItem[] Tasks, Household[] Households, HouseholdMember[] Members);
    private Snapshot original = null!;

    public async Task InitializeAsync()
    {
        await using (var db = OpenDb())
        {
            await db.Database.MigrateAsync();
            db.Households.AddRange(
                new Household { HouseholdId = 41, HouseholdName = "Maple" },
                new Household { HouseholdId = 83, HouseholdName = "Birch" });
            db.HouseholdMembers.AddRange(
                new HouseholdMember { HouseholdId = 41, UserId = "shared" },
                new HouseholdMember { HouseholdId = 83, UserId = "shared" },
                new HouseholdMember { HouseholdId = 41, UserId = "neighbor" });
            db.Tasks.AddRange(
                new TaskItem { HouseholdId = 41, TaskId = 91, Title = "Wash & dry <towels>",
                    Description = "Blue towels", AssignedUserId = "shared", Priority = "High" },
                new TaskItem { HouseholdId = 83, TaskId = 92, Title = "Private Birch task",
                    AssignedUserId = "shared", DueDate = new DateTime(2026, 12, 19) },
                new TaskItem { HouseholdId = 41, TaskId = 93, Title = "Water the herbs",
                    AssignedUserId = "neighbor", DueDate = new DateTime(2026, 12, 21, 15, 30, 0) });
            await db.SaveChangesAsync();
        }

        original = await ReadAsync();
    }

    public Task DisposeAsync()
    {
        Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    // Reopen the migrated file with pooling off for every comparison.
    private async Task<Snapshot> ReadAsync()
    {
        await using var db = OpenDb();
        return new Snapshot(
            await db.Tasks.AsNoTracking().OrderBy(t => t.TaskId).ToArrayAsync(),
            await db.Households.AsNoTracking().OrderBy(h => h.HouseholdId).ToArrayAsync(),
            await db.HouseholdMembers.AsNoTracking().OrderBy(m => m.HouseholdId).ThenBy(m => m.UserId).ToArrayAsync());
    }

    private async Task AssertStoredAsync(Snapshot expected) =>
        Assert.Equivalent(expected, await ReadAsync(), strict: true);

    private WebApplicationFactory<Program> Host(string environment = "Development", string household = "41",
        string? connection = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("Demo:HouseholdId", household);
            builder.UseSetting("ConnectionStrings:HoneyDooConnection", connection ?? Connection);
            builder.ConfigureServices(services => services.AddDataProtection().UseEphemeralDataProtectionProvider());

            // Simulate a signed-in user for due date testing.
            TestAuthHandler.Configure(builder);
        });

    private static HttpClient Browser(WebApplicationFactory<Program> host) =>
        host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<string> TokenAsync(HttpClient client, string page = DatePage)
    {
        var html = await client.GetStringAsync(page);
        var match = Regex.Match(html, "name=\"" + TokenName + "\"[^>]*value=\"([^\"]+)\"");
        Assert.True(match.Success);
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string? token, string? date,
        string url = DatePage, Dictionary<string, string>? fields = null)
    {
        fields ??= new();
        if (token != null) fields[TokenName] = token;
        if (date != null) fields["DueDate"] = date;
        using var content = new FormUrlEncodedContent(fields);
        return await client.PostAsync(url, content);
    }

    private static void AssertSaved(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Dashboard", response.Headers.Location?.OriginalString);
    }

    private async Task SetDateAsync(DateOnly? date)
    {
        await using var db = OpenDb();
        Assert.True(await new TaskService(db).SetTaskDueDateAsync(41, 91, date));
        original.Tasks.Single(t => t.TaskId == 91).DueDate = date?.ToDateTime(TimeOnly.MinValue);
        await AssertStoredAsync(original);
    }

    [Fact]
    public async Task ServiceCreatesWithAndWithoutDatesAndUpdatesOnlyTheSelectedDate()
    {
        await using (var db = OpenDb())
        {
            var service = new TaskService(db);
            var noDate = await service.CreateTaskAsync(41, "No date");
            var withDate = await service.CreateTaskAsync(41, "With date", dueDate: new DateOnly(2026, 12, 20));
            Assert.Null(noDate.DueDate);
            Assert.Equal(new DateTime(2026, 12, 20), withDate.DueDate);
            Assert.Equal(DateTimeKind.Unspecified, withDate.DueDate?.Kind);
            original = original with { Tasks = [.. original.Tasks, noDate, withDate] };
        }
        await AssertStoredAsync(original);
        await SetDateAsync(new DateOnly(2026, 12, 20));
        await SetDateAsync(new DateOnly(2026, 12, 22));
        await SetDateAsync(null);
    }

    [Theory]
    [InlineData(92)]
    [InlineData(999)]
    public async Task ServiceRejectsForeignAndMissingTargets(int id)
    {
        await using var db = OpenDb();
        Assert.False(await new TaskService(db).SetTaskDueDateAsync(41, id, new DateOnly(2026, 12, 20)));
        await AssertStoredAsync(original);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2026-12-20")]
    [InlineData("2024-02-29")]
    [InlineData("1999-01-01")]
    public async Task T07a_CreatePersistsCalendarDayOrNullWithDefaults(string? date)
    {
        using var host = Host();
        using var client = Browser(host);
        var token = await TokenAsync(client, CreatePage);
        using var saved = await PostAsync(client, token, date, CreatePage + "?DueDate=2033-01-01", new()
        {
            ["Title"] = "  Pick up milk  ", ["Description"] = "For breakfast", ["HouseholdId"] = "83",
            ["AssignedUserId"] = "shared", ["Priority"] = "High", ["Status"] = "Completed"
        });
        AssertSaved(saved);
        var actual = await ReadAsync();
        var created = Assert.Single(actual.Tasks, t => t.TaskId > 93);
        Assert.Equivalent(original, actual with { Tasks = actual.Tasks[..^1] }, strict: true);
        Assert.Equal(41, created.HouseholdId);
        Assert.Equal("Pick up milk", created.Title);
        Assert.Equal("For breakfast", created.Description);
        Assert.Null(created.AssignedUserId);
        Assert.Null(created.CompletedAt);
        Assert.Equal("Pending", created.Status);
        Assert.Equal("Normal", created.Priority);
        var expected = string.IsNullOrEmpty(date) ? (DateTime?)null :
            DateTime.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        Assert.Equal(expected, created.DueDate);
        if (created.DueDate.HasValue) Assert.Equal(DateTimeKind.Unspecified, created.DueDate.Value.Kind);
        await AssertDisplayedAsync(client, created.TaskId, date);
    }

    private static async Task AssertDisplayedAsync(HttpClient client, int id, string? date)
    {
        var url = "/Tasks/DueDate/" + id;
        var html = await client.GetStringAsync("/Dashboard");
        var row = Assert.Single(Regex.Matches(html, @"<tr>.*?</tr>", RegexOptions.Singleline).Cast<Match>(),
            m => m.Value.Contains($"href=\"{url}\""));
        var display = string.IsNullOrEmpty(date) ? "\u2014" : date;
        Assert.Contains($"<td>{display}</td>", WebUtility.HtmlDecode(row.Value));
        Assert.DoesNotContain("Private Birch task", html);
        var page = await client.GetStringAsync(url);
        Assert.Contains("type=\"date\"", page);
        Assert.Matches($"<input [^>]*name=\"DueDate\"[^>]*value=\"{date}\"", page);
    }

    [Fact]
    public async Task T07a_SetChangeCancelAndClearWithFreshReads()
    {
        using var host = Host();
        using var client = Browser(host);
        await AssertDisplayedAsync(client, 91, null);
        await AssertStoredAsync(original);
        foreach (var value in new[] { "2026-12-20", "2026-12-22", "" })
        {
            var page = await client.GetStringAsync(DatePage);
            Assert.Contains(EncodedTitle, page);
            Assert.Matches("<a [^>]*href=\"/Dashboard\"[^>]*>Cancel</a>", page);
            await client.GetStringAsync("/Dashboard");
            await AssertStoredAsync(original);
            using var saved = await PostAsync(client, await TokenAsync(client), value);
            AssertSaved(saved);
            original.Tasks[0].DueDate = value == "" ? null :
                DateTime.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            await AssertDisplayedAsync(client, 91, value);
            await AssertStoredAsync(original);
        }
    }

    [Theory]
    [InlineData("2026-02-30")]
    [InlineData("not a date")]
    [InlineData("2026-12-22T00:00:00")]
    [InlineData("2026-12-22T00:00:00-05:00")]
    [InlineData("12/22/2026")]
    [InlineData("2026-2-01")]
    public async Task T07b_InvalidDatePreservesDataAndAllowsCorrection(string badDate)
    {
        await SetDateAsync(new DateOnly(2026, 12, 20));
        using var host = Host();
        using var client = Browser(host);
        var token = await TokenAsync(client);
        using var edit = await PostAsync(client, token, badDate);
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        Assert.Contains("Enter a valid date", await edit.Content.ReadAsStringAsync());
        await AssertStoredAsync(original);

        var fields = new Dictionary<string, string> { ["Title"] = "Milk & eggs", ["Description"] = "Keep this draft" };
        using var create = await PostAsync(client, token, badDate, CreatePage, fields);
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var html = await create.Content.ReadAsStringAsync();
        Assert.Contains("Enter a valid date", html);
        Assert.Contains("Milk &amp; eggs", html);
        Assert.Contains("Keep this draft", html);
        await AssertStoredAsync(original);

        using var corrected = await PostAsync(client, token, "2026-12-22");
        AssertSaved(corrected);
        original.Tasks[0].DueDate = new DateTime(2026, 12, 22);
        await AssertStoredAsync(original);
        using var created = await PostAsync(client, token, "2026-12-22", CreatePage, fields);
        AssertSaved(created);
        var actual = await ReadAsync();
        Assert.Equal(4, actual.Tasks.Length);
        Assert.Equal("Milk & eggs", actual.Tasks[^1].Title);
        Assert.Equal(new DateTime(2026, 12, 22), actual.Tasks[^1].DueDate);
        Assert.Equivalent(original, actual with { Tasks = actual.Tasks[..^1] }, strict: true);
    }

    [Fact]
    public async Task InvalidTitlePreservesTheValidDateAndDraft()
    {
        using var host = Host();
        using var client = Browser(host);
        using var response = await PostAsync(client, await TokenAsync(client, CreatePage), "2024-02-29",
            CreatePage, new() { ["Title"] = "  ", ["Description"] = "Keep me" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Enter a task title.", html);
        Assert.Contains("Keep me", html);
        Assert.Contains("value=\"2024-02-29\"", html);
        await AssertStoredAsync(original);
    }

    [Theory]
    [InlineData(92, "2026-12-20")]
    [InlineData(92, "2026-02-30")]
    [InlineData(999, "2026-12-20")]
    [InlineData(999, "bad")]
    public async Task T07b_MissingAndForeignTargetsAreHiddenBeforeValidation(int id, string date)
    {
        using var host = Host();
        using var client = Browser(host);
        var token = await TokenAsync(client);
        var url = $"/Tasks/DueDate/{id}?taskId=91&HouseholdId=83";
        using var get = await client.GetAsync(url);
        using var post = await PostAsync(client, token, date, url, new() { ["TaskId"] = "91", ["HouseholdId"] = "83" });
        foreach (var response in new[] { get, post })
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("Private Birch task", html);
            Assert.DoesNotContain("Enter a valid date", html);
        }
        await AssertStoredAsync(original);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?DueDate=2026-12-22")]
    public async Task T07b_OmittedFormFieldCannotClearASavedDate(string query)
    {
        await SetDateAsync(new DateOnly(2026, 12, 20));
        using var host = Host();
        using var client = Browser(host);
        using var response = await PostAsync(client, await TokenAsync(client), null, DatePage + query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Submit the due date field", await response.Content.ReadAsStringAsync());
        await AssertStoredAsync(original);
    }

    [Fact]
    public async Task MissingAndMismatchedAntiforgeryTokensFailOnAccessibleTask()
    {
        using var host = Host();
        using var client = Browser(host);
        var token = await TokenAsync(client);
        using var missing = await PostAsync(client, null, "2026-12-22");
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        await AssertStoredAsync(original);
        using var other = Browser(host);
        await TokenAsync(other);
        using var mismatch = await PostAsync(other, token, "2026-12-22");
        Assert.Equal(HttpStatusCode.BadRequest, mismatch.StatusCode);
        await AssertStoredAsync(original);
    }

    [Fact]
    public async Task RouteAndHouseholdWinOverForgedMetadataAndCalendarCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("th-TH");
            using var host = Host();
            using var client = Browser(host);
            using var saved = await PostAsync(client, await TokenAsync(client), "2024-02-29",
                DatePage + "?taskId=92&HouseholdId=83&DueDate=2026-12-30", new()
                {
                    ["TaskId"] = "93", ["HouseholdId"] = "83", ["AssignedUserId"] = "neighbor",
                    ["Title"] = "Forged", ["Description"] = "Forged", ["Status"] = "Completed",
                    ["Priority"] = "Low", ["CreatedAt"] = "1999-01-01", ["CompletedAt"] = "2024-02-28"
                });
            AssertSaved(saved);
            original.Tasks[0].DueDate = new DateTime(2024, 2, 29);
            await AssertDisplayedAsync(client, 91, "2024-02-29");
            await AssertStoredAsync(original);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostRechecksDeletedOrMovedTask(bool deleted)
    {
        using var host = Host();
        using var client = Browser(host);
        var token = await TokenAsync(client);
        await using (var writer = OpenDb())
        {
            var task = await writer.Tasks.SingleAsync(t => t.TaskId == 91);
            if (deleted) writer.Tasks.Remove(task);
            else task.HouseholdId = 83;
            await writer.SaveChangesAsync();
        }
        var latest = await ReadAsync();
        using var response = await PostAsync(client, token, "2026-12-20");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await AssertStoredAsync(latest);
    }

    [Fact]
    public async Task PostUsesCurrentConfiguredHouseholdAfterGet()
    {
        using var host = Host();
        using var client = Browser(host);
        var token = await TokenAsync(client);
        host.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()["Demo:HouseholdId"] = "83";
        using var response = await PostAsync(client, token, "2026-12-20");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await AssertStoredAsync(original);
    }

    [Fact]
    public async Task OpenDateFormPreservesNewerTextAssignmentAndProgress()
    {
        using var host = Host();
        using var client = Browser(host);
        var token = await TokenAsync(client);
        await using (var writer = OpenDb())
        {
            var task = await writer.Tasks.SingleAsync(t => t.TaskId == 91);
            task.Title = "Fresh title";
            task.Description = "Latest description";
            task.AssignedUserId = "neighbor";
            task.Status = "Completed";
            task.CompletedAt = new DateTime(2026, 12, 11);
            task.Priority = "Normal";
            await writer.SaveChangesAsync();
        }
        var latest = await ReadAsync();
        using var saved = await PostAsync(client, token, "2026-12-20");
        AssertSaved(saved);
        latest.Tasks[0].DueDate = new DateTime(2026, 12, 20);
        await AssertStoredAsync(latest);
    }

    [Fact]
    public async Task OpenTextFormPreservesNewerDate()
    {
        const string edit = "/Tasks/Edit/91";
        using var host = Host();
        using var client = Browser(host);
        var token = await TokenAsync(client, edit);
        await SetDateAsync(new DateOnly(2026, 12, 22));
        using var saved = await PostAsync(client, token, "2000-01-01", edit, new()
        {
            ["Title"] = "Updated title", ["Description"] = "Updated description"
        });
        AssertSaved(saved);
        original.Tasks[0].Title = "Updated title";
        original.Tasks[0].Description = "Updated description";
        await AssertStoredAsync(original);
    }

    [Theory]
    [InlineData("Production", "41", null)]
    [InlineData("Development", "", null)]
    [InlineData("Development", "0", null)]
    [InlineData("Development", "bad", null)]
    [InlineData("Development", "999", null)]
    [InlineData("Development", "41", "Data Source=relative.demo.db")]
    public async Task UnavailableDemoDeniesGetAndTokenBearingPost(string environment, string household, string? connection)
    {
        using var host = Host(environment, household, connection);
        using var client = Browser(host);
        using var get = await client.GetAsync(DatePage);
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        var token = await TokenAsync(client, "/Account/Login");
        using var post = await PostAsync(client, token, "2026-12-20");
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        await AssertStoredAsync(original);
    }

    [Theory]
    [InlineData("ordinary.db", SqliteOpenMode.ReadWrite)]
    [InlineData("readonly.demo.db", SqliteOpenMode.ReadOnly)]
    public async Task NonDemoAndReadOnlyFilesAreDenied(string file, SqliteOpenMode mode)
    {
        var copy = Path.Combine(folder, file);
        File.Copy(new SqliteConnectionStringBuilder(Connection).DataSource, copy);
        var connection = new SqliteConnectionStringBuilder { DataSource = copy, Mode = mode, Pooling = false }.ToString();
        using var host = Host(connection: connection);
        using var client = Browser(host);
        using var get = await client.GetAsync(DatePage);
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        using var post = await PostAsync(client, await TokenAsync(client, "/Account/Login"), "2026-12-20");
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        await using var reader = new HoneyDooDbContext(new DbContextOptionsBuilder<HoneyDooDbContext>()
            .UseSqlite(connection).Options);
        Assert.Equivalent(original.Tasks, await reader.Tasks.AsNoTracking().ToArrayAsync(), strict: true);
        await AssertStoredAsync(original);
    }
}
