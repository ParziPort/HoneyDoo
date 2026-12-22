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
            string html = await client.GetStringAsync(page);

            var token = Regex.Match(html,
                "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");

            Assert.True(token.Success);

            return WebUtility.HtmlDecode(token.Groups[1].Value);
        }

        [Theory]
        [InlineData("/Dashboard")]
        [InlineData("/Tasks/Create")]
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
        [InlineData("test@example.com", "TestPass123!", true)]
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
