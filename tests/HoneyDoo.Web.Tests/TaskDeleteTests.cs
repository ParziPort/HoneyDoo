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

public sealed class TaskDeleteTests : IAsyncLifetime
{
    private const int Maple = 41, Birch = 83, Target = 91, Foreign = 92, Neighbor = 93;
    private const string DeleteUrl = "/Tasks/Delete/91";
    private const string EncodedTitle = "Wash &amp; dry &lt;towels&gt;";
    private readonly string folder = Directory.CreateTempSubdirectory("HoneyDoo-PB011-").FullName;
    private Snapshot original = null!;

    private string Connection => new SqliteConnectionStringBuilder
    {
        DataSource = Path.Combine(folder, "deletion.demo.db"),
        Pooling = false
    }.ToString();

    private HoneyDooDbContext OpenDb() =>
        new(new DbContextOptionsBuilder<HoneyDooDbContext>().UseSqlite(Connection).Options);

    public async Task InitializeAsync()
    {
        await using (var db = OpenDb())
        {
            await db.Database.MigrateAsync();
            db.Households.AddRange(
                new Household { HouseholdId = Maple, HouseholdName = "Maple" },
                new Household { HouseholdId = Birch, HouseholdName = "Birch" });
            db.HouseholdMembers.AddRange(
                new HouseholdMember { HouseholdId = Maple, UserId = "shared" },
                new HouseholdMember { HouseholdId = Birch, UserId = "shared" },
                new HouseholdMember { HouseholdId = Maple, UserId = "neighbor" });
            db.Tasks.AddRange(
                new TaskItem { HouseholdId = Maple, TaskId = Target, Title = "Wash & dry <towels>", AssignedUserId = "shared" },
                new TaskItem { HouseholdId = Birch, TaskId = Foreign, Title = "Private Birch task",
                    Description = "Other household", AssignedUserId = "shared", DueDate = new DateTime(2026, 12, 21) },
                new TaskItem { HouseholdId = Maple, TaskId = Neighbor, Title = "Water the herbs",
                    Description = "Use the small can", Priority = "High", AssignedUserId = "neighbor",
                    Status = "Completed", CompletedAt = new DateTime(2026, 12, 10) });
            await db.SaveChangesAsync();
        }

        original = await ReadAsync();
        Assert.Equal(new[] { Target, Foreign, Neighbor }, original.Tasks.Select(t => t.TaskId));
    }

    public Task DisposeAsync()
    {
        Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    private sealed record Snapshot(TaskItem[] Tasks, Household[] Households, HouseholdMember[] Members);

    // Each assertion reads every column through a new connection to the migrated file.
    private async Task<Snapshot> ReadAsync()
    {
        await using var db = OpenDb();
        return new Snapshot(
            await db.Tasks.AsNoTracking().OrderBy(t => t.TaskId).ToArrayAsync(),
            await db.Households.AsNoTracking().OrderBy(h => h.HouseholdId).ToArrayAsync(),
            await db.HouseholdMembers.AsNoTracking().OrderBy(m => m.HouseholdId).ThenBy(m => m.UserId).ToArrayAsync());
    }

    private async Task AssertStored(bool deleted = false)
    {
        var expected = deleted
            ? original with { Tasks = original.Tasks.Where(t => t.TaskId != Target).ToArray() }
            : original;
        var actual = await ReadAsync();
        Assert.Equal(expected.Tasks.Select(t => t.TaskId), actual.Tasks.Select(t => t.TaskId));
        Assert.Equivalent(expected, actual, strict: true);
    }

    [Fact]
    public async Task ServiceDeletesOnlyTheSelectedRowAndReportsARepeatAsMissing()
    {
        await using (var db = OpenDb())
            Assert.True(await new TaskService(db).DeleteTaskAsync(Maple, Target));
        await AssertStored(deleted: true);
        await using (var db = OpenDb())
            Assert.False(await new TaskService(db).DeleteTaskAsync(Maple, Target));
        await AssertStored(deleted: true);
    }

    [Theory]
    [InlineData(Foreign)]
    [InlineData(999)]
    public async Task ServiceRejectsForeignAndMissingTargets(int id)
    {
        await using (var db = OpenDb())
            Assert.False(await new TaskService(db).DeleteTaskAsync(Maple, id));
        await AssertStored();
    }

    private WebApplicationFactory<Program> Host(string environment = "Development",
        string household = "41", string? connection = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("Demo:HouseholdId", household);
            builder.UseSetting("ConnectionStrings:HoneyDooConnection", connection ?? Connection);
            builder.ConfigureServices(services => services.AddDataProtection().UseEphemeralDataProtectionProvider());

            // Simulate a signed-in user for task deletion testing.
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

    private static async Task<HttpResponseMessage> Confirm(HttpClient client, string? token,
        string url = DeleteUrl, Dictionary<string, string>? fields = null)
    {
        fields ??= new();
        if (token != null) fields["__RequestVerificationToken"] = token;
        using var form = new FormUrlEncodedContent(fields);
        return await client.PostAsync(url, form);
    }

    [Fact]
    public async Task T06a_CancelThenConfirmAndReloadPreservesEveryControl()
    {
        using var host = Host();
        using var client = Browser(host);
        var list = await client.GetStringAsync("/Dashboard");
        Assert.Contains($"href=\"{DeleteUrl}\"", list);
        Assert.DoesNotContain($"/Tasks/Delete/{Foreign}", list);
        await AssertStored();

        var page = await client.GetStringAsync(DeleteUrl);
        Assert.Contains(EncodedTitle, page);
        Assert.Contains("Delete task?", page);
        Assert.Contains(">Delete</button>", page);
        Assert.Matches("<a [^>]*href=\"/Dashboard\"[^>]*>Cancel</a>", page);
        await AssertStored();

        var cancelled = await client.GetStringAsync("/Dashboard");
        Assert.Contains(EncodedTitle, cancelled);
        await AssertStored();
        var token = Token(await client.GetStringAsync(DeleteUrl));
        await AssertStored();

        using var response = await Confirm(client, token);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Dashboard", response.Headers.Location?.OriginalString);
        await AssertStored(deleted: true);

        for (int read = 0; read < 2; read++)
        {
            var refreshed = await client.GetStringAsync("/Dashboard");
            Assert.DoesNotContain(EncodedTitle, refreshed);
            Assert.DoesNotContain(DeleteUrl, refreshed);
            Assert.Contains("Water the herbs", refreshed);
            Assert.Contains($"/Tasks/Delete/{Neighbor}", refreshed);
            Assert.DoesNotContain("Private Birch task", refreshed);
            Assert.Matches(@"Household Tasks</h2>\s*<p>1</p>", refreshed);
            await AssertStored(deleted: true);
        }
    }

    [Theory]
    [InlineData(Foreign)]
    [InlineData(999)]
    public async Task T06b_ForeignAndMissingGetAndValidTokenPostAreIndistinguishable(int id)
    {
        using var host = Host();
        using var client = Browser(host);
        var token = Token(await client.GetStringAsync(DeleteUrl));
        var url = $"/Tasks/Delete/{id}?HouseholdId=83&taskId=91";
        using var get = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.DoesNotContain("Private Birch task", await get.Content.ReadAsStringAsync());
        await AssertStored();

        using var post = await Confirm(client, token, url, new() { ["HouseholdId"] = "83", ["TaskId"] = "91" });
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        await AssertStored();
    }

    [Fact]
    public async Task T06b_RejectsMissingAndMismatchedTokensOnAnAccessibleTask()
    {
        using var host = Host();
        using var client = Browser(host);
        var token = Token(await client.GetStringAsync(DeleteUrl));
        using var missing = await Confirm(client, null);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        await AssertStored();

        using var other = Browser(host);
        var otherToken = Token(await other.GetStringAsync(DeleteUrl));
        Assert.NotEqual(token, otherToken);
        using var mismatch = await Confirm(other, token);
        Assert.Equal(HttpStatusCode.BadRequest, mismatch.StatusCode);
        await AssertStored();
    }

    [Fact]
    public async Task RouteWinsOverPostedAndQueryIdentifiersAndMetadata()
    {
        using var host = Host();
        using var client = Browser(host);
        var token = Token(await client.GetStringAsync(DeleteUrl));
        using var response = await Confirm(client, token, DeleteUrl + "?taskId=92&HouseholdId=83", new()
        {
            ["TaskId"] = "93", ["HouseholdId"] = "83", ["AssignedUserId"] = "neighbor",
            ["Title"] = "Water the herbs", ["Priority"] = "Low", ["Status"] = "Pending"
        });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        await AssertStored(deleted: true);
    }

    [Fact]
    public async Task RepeatedPostAndStaleConfirmationGetReturnMissing()
    {
        using var host = Host();
        using var client = Browser(host);
        var token = Token(await client.GetStringAsync(DeleteUrl));
        using var first = await Confirm(client, token);
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        await AssertStored(deleted: true);
        using var repeat = await Confirm(client, token);
        Assert.Equal(HttpStatusCode.NotFound, repeat.StatusCode);
        using var stale = await client.GetAsync(DeleteUrl);
        Assert.Equal(HttpStatusCode.NotFound, stale.StatusCode);
        await AssertStored(deleted: true);
    }

    [Fact]
    public async Task PostRechecksScopeIfTaskMovedAfterGet()
    {
        using var host = Host();
        using var client = Browser(host);
        var token = Token(await client.GetStringAsync(DeleteUrl));
        await using (var writer = OpenDb())
        {
            var task = await writer.Tasks.SingleAsync(t => t.TaskId == Target);
            task.HouseholdId = Birch;
            await writer.SaveChangesAsync();
        }
        original.Tasks.Single(t => t.TaskId == Target).HouseholdId = Birch;
        await AssertStored();

        using var post = await Confirm(client, token);
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        await AssertStored();
    }

    [Theory]
    [InlineData("Production", "41", null)]
    [InlineData("Development", "", null)]
    [InlineData("Development", "83", null)]
    [InlineData("Development", "41", "Data Source=relative.demo.db")]
    public async Task DemoRestrictionsApplyToGetAndValidTokenPost(string environment, string household, string? connection)
    {
        using var host = Host(environment, household, connection);
        using var client = Browser(host);
        using var get = await client.GetAsync(DeleteUrl);
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        await AssertStored();

        var token = Token(await client.GetStringAsync("/Account/Login"));
        using var response = await Confirm(client, token);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await AssertStored();
    }

    [Fact]
    public async Task ExistingDatabaseWithoutDemoSuffixIsIneligible()
    {
        var copy = Path.Combine(folder, "regular.db");
        File.Copy(new SqliteConnectionStringBuilder(Connection).DataSource, copy);
        var connection = new SqliteConnectionStringBuilder { DataSource = copy, Pooling = false }.ToString();
        using var host = Host(connection: connection);
        using var client = Browser(host);
        using var get = await client.GetAsync(DeleteUrl);
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        var token = Token(await client.GetStringAsync("/Account/Login"));
        using var post = await Confirm(client, token);
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        await using var reader = new HoneyDooDbContext(
            new DbContextOptionsBuilder<HoneyDooDbContext>().UseSqlite(connection).Options);
        Assert.Equivalent(original.Tasks, await reader.Tasks.AsNoTracking().ToArrayAsync(), strict: true);
        await AssertStored();
    }
}
