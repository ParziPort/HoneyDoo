using System.Net;
using System.Text.RegularExpressions;
using HoneyDoo.Web.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HoneyDoo.Web.Tests
{
    public class UserRegistrationIntegrationTests
    {
        [Theory]
        [InlineData(" Test@Example.com ", true)]
        [InlineData("review er@example.com", false)]
        [InlineData("review@exam ple.com", false)]
        [InlineData("a @gmail.com", false)]
        public async Task RegistrationValidatesEmailAfterMigration(
    string email, bool shouldRegister)
        {
            // Create a temporary folder and SQLite database file.
            string folder = Directory.CreateTempSubdirectory().FullName;
            string databasePath = Path.Combine(folder, "registration.db");

            string connection = new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Pooling = false
            }.ToString();

            var options = new DbContextOptionsBuilder<HoneyDooDbContext>()
                .UseSqlite(connection)
                .Options;

            try
            {
                // Apply the actual database migrations.
                using (var db = new HoneyDooDbContext(options))
                {
                    await db.Database.MigrateAsync();
                }

                // Run HoneyDoo using the temporary database.
                using var factory = new WebApplicationFactory<Program>();

                using var host = factory.WithWebHostBuilder(builder =>
                {
                    builder.UseEnvironment("Development");
                    builder.UseSetting(
                        "ConnectionStrings:HoneyDooConnection",
                        connection);
                });

                using var client = host.CreateClient(
                    new WebApplicationFactoryClientOptions
                    {
                        AllowAutoRedirect = false
                    });

                // Open the registration page.
                string html = await client.GetStringAsync(
                    "/Account/Register");

                // Get the form verification token.
                var token = Regex.Match(html,
                    "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");

                Assert.True(token.Success);

                // Enter registration information.
                var form = new Dictionary<string, string>
                {
                    ["FirstName"] = "Test",
                    ["Email"] = email,
                    ["Password"] = "TestPass123!",
                    ["ConfirmPassword"] = "TestPass123!",
                    ["__RequestVerificationToken"] =
                        token.Groups[1].Value
                };

                // Submit the registration form.
                using var response = await client.PostAsync(
                    "/Account/Register",
                    new FormUrlEncodedContent(form));

                // Verify invalid email addresses are rejected.
                if (!shouldRegister)
                {
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);

                    string result = await response.Content.ReadAsStringAsync();

                    Assert.Contains("Enter a valid email address.", result);

                    // Reopen the database and verify no account was created.
                    using (var checkDb = new HoneyDooDbContext(options))
                    {
                        Assert.Empty(checkDb.UserAccounts);
                    }

                    return;
                }

                // Verify the redirect to the login page.
                Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
                Assert.Equal("/Account/Login",
                    response.Headers.Location?.ToString());

                string userId;

                // Verify the account was saved.
                using (var db = new HoneyDooDbContext(options))
                {
                    var user = Assert.Single(db.UserAccounts);

                    Assert.Equal("Test", user.FirstName);
                    Assert.Equal("test@example.com", user.Email);
                    Assert.True(Guid.TryParse(user.UserId, out _));

                    userId = user.UserId;
                }

                // Reopen the database and verify the account remains.
                using (var checkDb = new HoneyDooDbContext(options))
                {
                    var savedUser = Assert.Single(checkDb.UserAccounts);

                    Assert.Equal(userId, savedUser.UserId);
                    Assert.Equal("test@example.com", savedUser.Email);
                }
            }
            finally
            {
                // Remove the temporary database and folder.
                Directory.Delete(folder, true);
            }
        }
    }
}