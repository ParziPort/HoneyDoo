using System.Net;
using System.Text.RegularExpressions;
using HoneyDoo.Web.Data;
using HoneyDoo.Web.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HoneyDoo.Web.Tests;

public sealed class DashboardWorkflowTests : IAsyncLifetime
{
    private readonly string folder = Directory.CreateTempSubdirectory("HoneyDoo-003A-").FullName;
    private string Connection => new SqliteConnectionStringBuilder
    {
        DataSource = Path.Combine(folder, "households.demo.db"),
        Pooling = false
    }.ToString();
    private const int DemoId = 41;
    private const int OtherId = 83;
    private const string OtherTitle = "Other household only";

    private HoneyDooDbContext OpenDb() =>
        new(new DbContextOptionsBuilder<HoneyDooDbContext>().UseSqlite(Connection).Options);

    public async Task InitializeAsync()
    {
        await using var db = OpenDb();
        await db.Database.MigrateAsync();
        db.Households.AddRange(
            new Household { HouseholdId = DemoId, HouseholdName = "Maple Demo" },
            new Household { HouseholdId = OtherId, HouseholdName = "Birch Demo" });
        db.Tasks.Add(new TaskItem { HouseholdId = OtherId, Title = OtherTitle });
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync()
    {
        Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    private WebApplicationFactory<Program> Host(string environment = "Development", string? household = "41",
        string? connection = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("Demo:HouseholdId", household ?? "");
            builder.UseSetting("ConnectionStrings:HoneyDooConnection", connection ?? Connection);
            builder.ConfigureServices(services => services.AddDataProtection().UseEphemeralDataProtectionProvider());

            // Simulate a signed-in user for dashboard testing.
            TestAuthHandler.Configure(builder);
        });

    private static HttpClient Browser(WebApplicationFactory<Program> host) =>
        host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<string> Token(HttpClient client, string page = "/Tasks/Create")
    {
        var html = await client.GetStringAsync(page);
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(token.Success, "The page must supply the Razor antiforgery token.");
        return WebUtility.HtmlDecode(token.Groups[1].Value);
    }

    private static Task<HttpResponseMessage> Post(HttpClient client, string title, string description, string? token,
        bool forgeHousehold = false)
    {
        var fields = new Dictionary<string, string> { ["Title"] = title, ["Description"] = description };
        if (token is not null) fields["__RequestVerificationToken"] = token;
        if (forgeHousehold) fields["HouseholdId"] = OtherId.ToString();
        return client.PostAsync("/Tasks/Create", new FormUrlEncodedContent(fields));
    }

    [Fact]
    public async Task SavedTaskAppearsOnceAfterRedirectRefreshAndHostRestart()
    {
        const string title = "Tea & towels";
        const string description = "  Use <blue> towels.\nHang to dry.  ";
        using (var firstHost = Host())
        using (var client = Browser(firstHost))
        {
            var empty = await client.GetStringAsync("/Dashboard");
            Assert.Contains("No tasks yet", empty);
            Assert.DoesNotContain(OtherTitle, empty);

            using var saved = await Post(client, "  " + title + "  ", description, await Token(client), true);
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
            Assert.Equal("/Dashboard", saved.Headers.Location?.OriginalString);
            for (var read = 0; read < 2; read++)
            {
                var html = await client.GetStringAsync("/Dashboard");
                Assert.Contains("Tea &amp; towels", html);
                Assert.Contains("Use &lt;blue&gt; towels.", html);
                Assert.DoesNotContain(OtherTitle, html);
                Assert.Matches(@"Household Tasks</h2>\s*<p>1</p>", html);
            }
        }

        using var secondHost = Host();
        using var restarted = Browser(secondHost);
        Assert.Contains("Tea &amp; towels", await restarted.GetStringAsync("/Dashboard"));
        await using var db = OpenDb();
        var row = await db.Tasks.SingleAsync(t => t.HouseholdId == DemoId);
        Assert.Equal(title, row.Title);
        Assert.Equal(description, row.Description);
        Assert.Equal("Pending", row.Status);
        Assert.Equal("Normal", row.Priority);
        Assert.Equal(OtherTitle, (await db.Tasks.SingleAsync(t => t.HouseholdId == OtherId)).Title);
    }

    [Theory]
    [InlineData("blank")]
    [InlineData("long title")]
    [InlineData("long description")]
    public async Task RejectedFormKeepsInputAndSavesOnlyTheSubsequentValidTask(string invalid)
    {
        using var host = Host();
        using var client = Browser(host);
        var token = await Token(client);
        var title = invalid switch { "blank" => " \t ", "long title" => new string('t', 121), _ => "Wash dishes" };
        var description = invalid == "long description" ? new string('d', 1001) : "Keep this draft";
        using var response = await Post(client, title, description, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains(invalid switch
        {
            "blank" => "Enter a task title.",
            "long title" => "Use 120 characters",
            _ => "Use 1,000 characters"
        }, html);
        Assert.Contains(description, html);
        if (invalid != "blank") Assert.Contains(title, html);
        await using var db = OpenDb();
        Assert.False(await db.Tasks.AnyAsync(t => t.HouseholdId == DemoId));

        var atLimit = new string('t', 118) + "\U0001F41D";
        using var valid = await Post(client, " " + atLimit + " ", new string('d', 1000), token);
        Assert.Equal(HttpStatusCode.Redirect, valid.StatusCode);
        Assert.Equal(atLimit, (await db.Tasks.SingleAsync(t => t.HouseholdId == DemoId)).Title);
    }

    [Theory]
    [InlineData("Production", "41", true)]
    [InlineData("Staging", "41", true)]
    [InlineData("Development", null, true)]
    [InlineData("Development", "bad", true)]
    [InlineData("Development", "0", true)]
    [InlineData("Development", "999", true)]
    [InlineData("Development", "41", false)]
    public async Task UnavailableDemoShowsDashboardAndDeniesTaskAccess(string env, string? id, bool validFile)
    {
        // A real database without the demo filename must stay separate even if it has this household ID.
        var nonDemo = Path.Combine(folder, "ordinary.db");
        File.Copy(Path.Combine(folder, "households.demo.db"), nonDemo);
        var selected = validFile ? Connection : new SqliteConnectionStringBuilder { DataSource = nonDemo, Pooling = false }.ToString();
        using var host = Host(env, id, selected);
        using var client = Browser(host);
        using var dashboard = await client.GetAsync("/Dashboard?HouseholdId=83");

        Assert.Equal(HttpStatusCode.OK, dashboard.StatusCode);

        string html = await dashboard.Content.ReadAsStringAsync();

        Assert.Contains("You have successfully signed in.", html);
        Assert.DoesNotContain(OtherTitle, html);
        Assert.DoesNotContain("My Pending Tasks", html);

        using var form = await client.GetAsync("/Tasks/Create");
        Assert.Equal(HttpStatusCode.NotFound, form.StatusCode);

        var token = await Token(client, "/Account/Login");
        using var denied = await Post(client, "Must not persist", "", token, true);

        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        await using var db = new HoneyDooDbContext(new DbContextOptionsBuilder<HoneyDooDbContext>().UseSqlite(selected).Options);
        Assert.Equal(1, await db.Tasks.CountAsync());
    }

    [Fact]
    public async Task QueryStringCannotSupplyMissingFormFields()
    {
        using var host = Host();
        using var client = Browser(host);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = await Token(client)
        });
        using var response = await client.PostAsync("/Tasks/Create?Title=FromQuery&Description=Ignored", form);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Enter a task title.", await response.Content.ReadAsStringAsync());
        await using var db = OpenDb();
        Assert.False(await db.Tasks.AnyAsync(t => t.HouseholdId == DemoId));
    }

    [Theory]
    [InlineData("missing file")]
    [InlineData("malformed")]
    public async Task BadDatabaseConfigurationCannotCreateADemoFile(string scenario)
    {
        var missingPath = Path.Combine(folder, "absent.demo.db");
        var connection = scenario == "malformed" ? "UnknownSetting=bad" : $"Data Source={missingPath}";
        using var host = Host(connection: connection);
        using var client = Browser(host);
        using var dashboard = await client.GetAsync("/Dashboard");

        Assert.Equal(HttpStatusCode.OK, dashboard.StatusCode);

        string html = await dashboard.Content.ReadAsStringAsync();

        Assert.Contains("You have successfully signed in.", html);
        Assert.DoesNotContain("My Pending Tasks", html);

        using var denied = await Post(client, "Do not insert", "", await Token(client, "/Account/Login"));

        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        Assert.False(File.Exists(missingPath));
    }

    [Fact]
    public async Task AntiforgeryRequiresMatchingCookieAndToken()
    {
        using var host = Host();
        using var client = Browser(host);
        var token = await Token(client);
        using var absent = await Post(client, "No token", "", null);
        Assert.Equal(HttpStatusCode.BadRequest, absent.StatusCode);
        using var anotherClient = Browser(host);
        using var mismatched = await Post(anotherClient, "No matching cookie", "", token);
        Assert.Equal(HttpStatusCode.BadRequest, mismatched.StatusCode);
        await using var db = OpenDb();
        Assert.False(await db.Tasks.AnyAsync(t => t.HouseholdId == DemoId));
    }
}
