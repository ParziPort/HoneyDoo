using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using Xunit;
using HoneyDoo.Web.Data;
using HoneyDoo.Web.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;

namespace HoneyDoo.Web.Tests
{
    public class UserAuthenticationTests
    {
        // Get the verification token from a form.
        private static async Task<string> GetToken(
            HttpClient client, string page)
        {
            return TokenFrom(await client.GetStringAsync(page));
        }

        private static string TokenFrom(string html)
        {
            var token = Regex.Match(html,
                "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");

            Assert.True(token.Success);

            return WebUtility.HtmlDecode(token.Groups[1].Value);
        }

        [Theory]
        [InlineData("/Dashboard")]
        [InlineData("/Tasks/Create")]
        [InlineData("/Tasks/Edit/1")]
        [InlineData("/Tasks/DueDate/1")]
        [InlineData("/Tasks/Delete/1")]
        public async Task SignedOutUserCannotAccessProtectedPages(
            string page)
        {
            // Start a test version of HoneyDoo.
            using var factory = new WebApplicationFactory<Program>();

            // Create a browser without a signed-in user.
            using var client = factory.CreateClient(
                new WebApplicationFactoryClientOptions
                {
                    AllowAutoRedirect = false
                });

            // Attempt to access a protected page.
            using var response = await client.GetAsync(page);

            // Verify the user is redirected.
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

            // Verify the redirect leads to the login page.
            var location = response.Headers.Location;

            Assert.NotNull(location);

            var redirect = new Uri(client.BaseAddress!, location);

            Assert.Equal("/Account/Login", redirect.AbsolutePath);
        }

        [Theory]
        [InlineData("te st@example.com")]
        [InlineData("test@ example.com")]
        [InlineData("test@ ")]
        public async Task LoginRejectsInvalidEmailBeforeAccountLookup(string email)
        {
            using var factory = new WebApplicationFactory<Program>();
            using var host = factory.WithWebHostBuilder(builder =>
                builder.UseSetting("ConnectionStrings:HoneyDooConnection", "Data Source=:memory:"));
            using var client = host.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false
            });

            // The empty database has no accounts table. Validation must run first.
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Email"] = email,
                ["Password"] = "TestPass123!",
                ["__RequestVerificationToken"] = await GetToken(client, "/Account/Login")
            });
            using var response = await client.PostAsync("/Account/Login", form);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("Enter a valid email address.", await response.Content.ReadAsStringAsync());
        }

        [Theory]
        [InlineData("test@example.com", "TestPass123!", true)]
        [InlineData("  TEST@Example.com  ", "TestPass123!", true)]
        [InlineData("test@example.com", "WrongPassword123!", false)]
        [InlineData("unknown@example.com", "TestPass123!", false)]
        public async Task LoginChecksCredentials(
            string email, string password, bool shouldLogin)
        {
            // Create a temporary SQLite database.
            string folder = Directory.CreateTempSubdirectory().FullName;

            string connection = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(folder, "authentication.db"),
                Pooling = false
            }.ToString();

            var options = new DbContextOptionsBuilder<HoneyDooDbContext>()
                .UseSqlite(connection)
                .Options;

            try
            {
                // Create the database and apply migrations.
                using (var db = new HoneyDooDbContext(options))
                {
                    await db.Database.MigrateAsync();

                    // Create a test account.
                    var user = new UserAccount
                    {
                        FirstName = "Test",
                        Email = "test@example.com"
                    };

                    // Hash the test password.
                    var hasher = new PasswordHasher<UserAccount>();

                    user.PasswordHash = hasher.HashPassword(
                        user, "TestPass123!");

                    db.UserAccounts.Add(user);
                    await db.SaveChangesAsync();
                }

                // Run HoneyDoo using the temporary database.
                using var factory = new WebApplicationFactory<Program>();

                using var host = factory.WithWebHostBuilder(builder =>
                {
                    builder.UseSetting(
                        "ConnectionStrings:HoneyDooConnection",
                        connection);
                });

                using var client = host.CreateClient(
                    new WebApplicationFactoryClientOptions
                    {
                        AllowAutoRedirect = false
                    });

                // Get the login form verification token.
                string token = await GetToken(client, "/Account/Login");

                // Enter the login credentials being tested.
                var form = new Dictionary<string, string>
                {
                    ["Email"] = email,
                    ["Password"] = password,
                    ["__RequestVerificationToken"] = token
                };

                // Submit the login form.
                using var response = await client.PostAsync(
                    "/Account/Login",
                    new FormUrlEncodedContent(form));

                if (shouldLogin)
                {
                    // Verify successful login.
                    Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
                    Assert.Equal("/Dashboard",
                        response.Headers.Location?.ToString());

                    // Follow the login redirect using the same authenticated session.
                    using var dashboard = await client.GetAsync(
                        response.Headers.Location);

                    Assert.Equal(HttpStatusCode.OK, dashboard.StatusCode);

                    // Verify the dashboard displays the signed-in user's name.
                    string html = await dashboard.Content.ReadAsStringAsync();

                    Assert.Contains("Welcome home, Test.", html);
                    Assert.Contains("Logout", html);
                    Assert.Contains("Dashboard", html);

                    // Verify the message when no household is configured.
                    Assert.Contains("You have successfully signed in.", html);
                    Assert.DoesNotContain("dashboard-task-table", html);
                    Assert.DoesNotContain("href=\"/Tasks/Create\"", html);
                    using var create = await client.GetAsync("/Tasks/Create");
                    Assert.Equal(HttpStatusCode.NotFound, create.StatusCode);
                }
                else
                {
                    // Verify unsuccessful login.
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);

                    string html = await response.Content.ReadAsStringAsync();

                    Assert.Contains("Invalid email or password.", html);

                    // Confirm the user still cannot access the dashboard.
                    using var dashboard = await client.GetAsync("/Dashboard");

                    Assert.Equal(HttpStatusCode.Redirect, dashboard.StatusCode);
                }
            }
            finally
            {
                // Remove the temporary database.
                Directory.Delete(folder, true);
            }
        }

        private static async Task VerifyTaskLifecycle(
            HttpClient client, DbContextOptions<HoneyDooDbContext> options)
        {
            const string title = "Water the basil";
            var createPage = await client.GetStringAsync("/Tasks/Create");
            var createForm = Assert.Single(
                Regex.Matches(createPage, @"<form\b[^>]*>.*?</form>", RegexOptions.Singleline),
                form => form.Value.Contains("name=\"Title\""));
            using var fields = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Title"] = title,
                ["__RequestVerificationToken"] = TokenFrom(createForm.Value)
            });
            using var created = await client.PostAsync("/Tasks/Create", fields);
            Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
            Assert.Equal("/Dashboard", created.Headers.Location?.OriginalString);

            await using var db = new HoneyDooDbContext(options);
            var saved = await db.Tasks.AsNoTracking().SingleAsync();
            Assert.Equal(41, saved.HouseholdId);
            Assert.Equal(title, saved.Title);
            Assert.Equal("Pending", saved.Status);
            Assert.Null(saved.CompletedAt);

            // Use the task's rendered action and token, never the header's Logout form.
            async Task<TaskItem> Submit(string button, string currentLabel, string expectedStatus)
            {
                string page = await client.GetStringAsync("/Dashboard");
                var row = Assert.Single(Regex.Matches(page, @"<tr\b[^>]*>.*?</tr>", RegexOptions.Singleline),
                    r => r.Value.Contains($"<span>{title}</span>")).Value;
                Assert.Contains($">{currentLabel}</span>", row);
                var form = Assert.Single(Regex.Matches(row, @"<form\b[^>]*>.*?</form>", RegexOptions.Singleline)).Value;
                Assert.Contains($"aria-label=\"{button} {title}\"", form);
                string action = WebUtility.HtmlDecode(Regex.Match(form, "action=\"([^\"]+)\"").Groups[1].Value);
                Assert.StartsWith("/Dashboard?", action);
                Assert.Contains($"handler={button}Task", action);
                Assert.Contains($"taskId={saved.TaskId}", action);

                using var token = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = TokenFrom(form)
                });
                using var response = await client.PostAsync(action, token);
                Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
                Assert.Equal("/Dashboard", response.Headers.Location?.OriginalString);
                var task = await db.Tasks.AsNoTracking().SingleAsync(t => t.TaskId == saved.TaskId);
                Assert.Equal(expectedStatus, task.Status);
                return task;
            }

            var started = await Submit("Start", "Not Started", "In Progress");
            Assert.Null(started.CompletedAt);
            var before = DateTime.UtcNow;
            var completed = await Submit("Complete", "In Progress", "Completed");
            Assert.NotNull(completed.CompletedAt);
            Assert.InRange(completed.CompletedAt.Value, before, DateTime.UtcNow);
            var reopened = await Submit("Reopen", "Completed", "In Progress");
            Assert.Null(reopened.CompletedAt);
            Assert.Contains($"aria-label=\"Complete {title}\"", await client.GetStringAsync("/Dashboard"));
        }

        [Fact]
        public async Task RegistrationLoginAndLogoutWithDemoHousehold()
        {
            // Create a temporary SQLite database.
            string folder = Directory.CreateTempSubdirectory().FullName;

            string connection = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(folder, "households.demo.db"),
                Pooling = false
            }.ToString();

            var options = new DbContextOptionsBuilder<HoneyDooDbContext>()
                .UseSqlite(connection)
                .Options;

            try
            {
                // Apply migrations and create a demo household.
                using (var db = new HoneyDooDbContext(options))
                {
                    await db.Database.MigrateAsync();

                    db.Households.Add(new Household
                    {
                        HouseholdId = 41,
                        HouseholdName = "Test Household"
                    });

                    await db.SaveChangesAsync();
                }

                // Configure the application with a demo household.
                using var factory = new WebApplicationFactory<Program>();

                using var host = factory.WithWebHostBuilder(builder =>
                {
                    builder.UseEnvironment("Development");
                    builder.UseSetting("Demo:HouseholdId", "41");
                    builder.UseSetting(
                        "ConnectionStrings:HoneyDooConnection",
                        connection);
                });

                using var client = host.CreateClient(
                    new WebApplicationFactoryClientOptions
                    {
                        AllowAutoRedirect = false
                    });

                // Open the registration form.
                string registerToken = await GetToken(
                    client, "/Account/Register");

                var registrationForm = new Dictionary<string, string>
                {
                    ["FirstName"] = "Mochi",
                    ["Email"] = "mochi@example.com",
                    ["Password"] = "TestPass123!",
                    ["ConfirmPassword"] = "TestPass123!",
                    ["__RequestVerificationToken"] = registerToken
                };

                // Register a new account.
                using var registration = await client.PostAsync(
                    "/Account/Register",
                    new FormUrlEncodedContent(registrationForm));

                Assert.Equal(HttpStatusCode.Redirect,
                    registration.StatusCode);

                Assert.Equal("/Account/Login",
                    registration.Headers.Location?.ToString());

                // Log in using the newly registered account.
                string loginToken = await GetToken(
                    client, "/Account/Login");

                var loginForm = new Dictionary<string, string>
                {
                    ["Email"] = "mochi@example.com",
                    ["Password"] = "TestPass123!",
                    ["__RequestVerificationToken"] = loginToken
                };

                using var login = await client.PostAsync(
                    "/Account/Login",
                    new FormUrlEncodedContent(loginForm));

                Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

                Assert.Equal("/Dashboard",
                    login.Headers.Location?.ToString());

                // Follow the actual login redirect.
                using var dashboard = await client.GetAsync(
                    login.Headers.Location);

                Assert.Equal(HttpStatusCode.OK, dashboard.StatusCode);

                string html = await dashboard.Content.ReadAsStringAsync();

                // Verify the personalized greeting and demo household.
                Assert.Contains("Welcome home, Mochi.", html);
                Assert.Contains("Logout", html);
                Assert.Contains("My Pending Tasks", html);
                Assert.Contains("Showing saved tasks for the demo household.", html);

                Assert.Contains("No tasks yet", html);
                await VerifyTaskLifecycle(client, options);

                // Get the logout verification token.
                string logoutToken = await GetToken(
                    client, "/About");

                var logoutForm = new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = logoutToken
                };

                // Log out of the application.
                using var logout = await client.PostAsync(
                    "/Account/Logout",
                    new FormUrlEncodedContent(logoutForm));

                Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);

                // Verify the dashboard requires login again.
                using var signedOut = await client.GetAsync("/Dashboard");

                Assert.Equal(HttpStatusCode.Redirect, signedOut.StatusCode);

                var location = signedOut.Headers.Location;

                Assert.NotNull(location);

                var redirect = new Uri(client.BaseAddress!, location);

                Assert.Equal("/Account/Login", redirect.AbsolutePath);
            }
            finally
            {
                // Remove the temporary database.
                Directory.Delete(folder, true);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task LoginSessionAndLogout(bool logout)
        {
            // Create a temporary SQLite database.
            string folder = Directory.CreateTempSubdirectory().FullName;

            string connection = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(folder, "authentication.db"),
                Pooling = false
            }.ToString();

            var options = new DbContextOptionsBuilder<HoneyDooDbContext>()
                .UseSqlite(connection)
                .Options;

            try
            {
                // Apply migrations and create a test account.
                using (var db = new HoneyDooDbContext(options))
                {
                    await db.Database.MigrateAsync();

                    var user = new UserAccount
                    {
                        FirstName = "Test",
                        Email = "test@example.com"
                    };

                    var hasher = new PasswordHasher<UserAccount>();

                    user.PasswordHash = hasher.HashPassword(
                        user, "TestPass123!");

                    db.UserAccounts.Add(user);
                    await db.SaveChangesAsync();
                }

                // Start the application with the temporary database.
                using var factory = new WebApplicationFactory<Program>();

                using var host = factory.WithWebHostBuilder(builder =>
                {
                    builder.UseSetting(
                        "ConnectionStrings:HoneyDooConnection",
                        connection);
                });

                using var client = host.CreateClient(
                    new WebApplicationFactoryClientOptions
                    {
                        AllowAutoRedirect = false
                    });

                // Sign in with valid credentials.
                string token = await GetToken(client, "/Account/Login");

                var form = new Dictionary<string, string>
                {
                    ["Email"] = "test@example.com",
                    ["Password"] = "TestPass123!",
                    ["__RequestVerificationToken"] = token
                };

                using var loginResponse = await client.PostAsync(
                    "/Account/Login",
                    new FormUrlEncodedContent(form));

                Assert.Equal(HttpStatusCode.Redirect,
                    loginResponse.StatusCode);

                // Verify authentication continues between pages.
                string home = await client.GetStringAsync("/");
                string about = await client.GetStringAsync("/About");

                Assert.Contains("Logout", home);
                Assert.Contains("Logout", about);
                Assert.Contains("Dashboard", about);

                if (logout)
                {
                    // Get the logout form verification token.
                    string logoutToken = await GetToken(client, "/About");

                    var logoutForm = new Dictionary<string, string>
                    {
                        ["__RequestVerificationToken"] = logoutToken
                    };

                    // Submit the logout request.
                    using var logoutResponse = await client.PostAsync(
                        "/Account/Logout",
                        new FormUrlEncodedContent(logoutForm));

                    // Verify the redirect to login.
                    Assert.Equal(HttpStatusCode.Redirect,
                        logoutResponse.StatusCode);

                    Assert.Equal("/Account/Login",
                        logoutResponse.Headers.Location?.ToString());

                    // Verify signed-out navigation.
                    string signedOut = await client.GetStringAsync("/About");

                    Assert.Contains("Login", signedOut);
                    Assert.DoesNotContain("Logout", signedOut);

                    // Verify dashboard access is restricted again.
                    using var dashboard = await client.GetAsync("/Dashboard");

                    Assert.Equal(HttpStatusCode.Redirect,
                        dashboard.StatusCode);

                    Assert.NotNull(dashboard.Headers.Location);

                    var redirect = new Uri(client.BaseAddress!,
                        dashboard.Headers.Location);

                    Assert.Equal("/Account/Login", redirect.AbsolutePath);
                }
            }
            finally
            {
                // Remove the temporary database.
                Directory.Delete(folder, true);
            }
        }
    }
}
