using HoneyDoo.Web.Models;
using Microsoft.AspNetCore.Identity;
using HoneyDoo.Web.Data;
using HoneyDoo.Web.Pages.Account;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;
using System.ComponentModel.DataAnnotations;

namespace HoneyDoo.Web.Tests
{
    public class UserRegistrationTests
    {
        [Fact]
        public void CanRegisterNewUser()
        {
            // Create a temporary SQLite database.
            using var connection =
                new SqliteConnection("Data Source=:memory:");

            connection.Open();

            var options =
                new DbContextOptionsBuilder<HoneyDooDbContext>()
                    .UseSqlite(connection)
                    .Options;

            using var db = new HoneyDooDbContext(options);
            db.Database.EnsureCreated();

            // Enter valid registration information.
            var register = new RegisterModel(db)
            {
                FirstName = "Test",
                Email = "test@example.com",
                Password = "TestPass123!",
                ConfirmPassword = "TestPass123!"
            };

            // Submit the registration.
            var result = register.OnPost();

            // Verify that the user was saved.
            using var checkDb = new HoneyDooDbContext(options);
            var user = Assert.Single(checkDb.UserAccounts);

            Assert.Equal("Test", user.FirstName);
            Assert.Equal("test@example.com", user.Email);

            // Verify the redirect to the login page.
            var redirect = Assert.IsType<RedirectToPageResult>(result);
            Assert.Equal("/Account/Login", redirect.PageName);
        }

        [Theory]
        [InlineData("test@example.com")]
        [InlineData("TEST@EXAMPLE.COM")]
        public void CannotRegisterDuplicateEmail(string email)
        {
            // Create a temporary SQLite database.
            using var connection =
                new SqliteConnection("Data Source=:memory:");

            connection.Open();

            var options =
                new DbContextOptionsBuilder<HoneyDooDbContext>()
                    .UseSqlite(connection)
                    .Options;

            using var db = new HoneyDooDbContext(options);
            db.Database.EnsureCreated();

            // Register the first user.
            var firstUser = new RegisterModel(db)
            {
                FirstName = "Test",
                Email = "test@example.com",
                Password = "TestPass123!",
                ConfirmPassword = "TestPass123!"
            };

            firstUser.OnPost();

            // Attempt to register another user with the same email.
            var secondUser = new RegisterModel(db)
            {
                FirstName = "Another",
                Email = email,
                Password = "TestPass456!",
                ConfirmPassword = "TestPass456!"
            };

            var result = secondUser.OnPost();

            // Verify that registration was rejected.
            Assert.IsType<Microsoft.AspNetCore.Mvc.RazorPages.PageResult>(result);
            Assert.False(secondUser.ModelState.IsValid);

            // Verify that only the original account exists.
            using var checkDb = new HoneyDooDbContext(options);
            var user = Assert.Single(checkDb.UserAccounts);

            Assert.Equal("Test", user.FirstName);
            Assert.Equal("test@example.com", user.Email);
        }

        [Fact]
        public void PasswordIsHashedCorrectly()
        {
            // Create a temporary SQLite database.
            using var connection =
                new SqliteConnection("Data Source=:memory:");

            connection.Open();

            var options =
                new DbContextOptionsBuilder<HoneyDooDbContext>()
                    .UseSqlite(connection)
                    .Options;

            using var db = new HoneyDooDbContext(options);
            db.Database.EnsureCreated();

            // Register a test account.
            var register = new RegisterModel(db)
            {
                FirstName = "Test",
                Email = "test@example.com",
                Password = "TestPass123!",
                ConfirmPassword = "TestPass123!"
            };

            register.OnPost();

            // Retrieve the saved account.
            using var checkDb = new HoneyDooDbContext(options);
            var user = Assert.Single(checkDb.UserAccounts);

            // Confirm the original password was not stored.
            Assert.NotEqual(register.Password, user.PasswordHash);

            // Verify the correct and incorrect passwords.
            var hasher = new PasswordHasher<UserAccount>();

            var correctPassword = hasher.VerifyHashedPassword(
                user, user.PasswordHash, "TestPass123!");

            var incorrectPassword = hasher.VerifyHashedPassword(
                user, user.PasswordHash, "WrongPassword!");

            Assert.Equal(PasswordVerificationResult.Success, correctPassword);
            Assert.Equal(PasswordVerificationResult.Failed, incorrectPassword);
        }

        [Fact]
        public void RegisteredUsersHaveUniqueIds()
        {
            // Create a temporary SQLite database.
            using var connection =
                new SqliteConnection("Data Source=:memory:");

            connection.Open();

            var options =
                new DbContextOptionsBuilder<HoneyDooDbContext>()
                    .UseSqlite(connection)
                    .Options;

            using var db = new HoneyDooDbContext(options);
            db.Database.EnsureCreated();

            // Register the first user.
            var firstUser = new RegisterModel(db)
            {
                FirstName = "Test",
                Email = "first@example.com",
                Password = "TestPass123!",
                ConfirmPassword = "TestPass123!"
            };

            firstUser.OnPost();

            // Register the second user.
            var secondUser = new RegisterModel(db)
            {
                FirstName = "Test",
                Email = "second@example.com",
                Password = "TestPass456!",
                ConfirmPassword = "TestPass456!"
            };

            secondUser.OnPost();

            // Retrieve both saved accounts.
            using var checkDb = new HoneyDooDbContext(options);
            var users = checkDb.UserAccounts.ToList();

            Assert.Equal(2, users.Count);

            // Verify both IDs are valid GUIDs.
            Assert.True(Guid.TryParse(users[0].UserId, out _));
            Assert.True(Guid.TryParse(users[1].UserId, out _));

            // Verify the IDs are different.
            Assert.NotEqual(users[0].UserId, users[1].UserId);
        }

        [Fact]
        public void CannotRegisterWithMismatchedPasswords()
        {
            // Create a temporary SQLite database.
            using var connection =
                new SqliteConnection("Data Source=:memory:");

            connection.Open();

            var options =
                new DbContextOptionsBuilder<HoneyDooDbContext>()
                    .UseSqlite(connection)
                    .Options;

            using var db = new HoneyDooDbContext(options);
            db.Database.EnsureCreated();

            // Enter registration information with mismatched passwords.
            var register = new RegisterModel(db)
            {
                FirstName = "Test",
                Email = "test@example.com",
                Password = "TestPass123!",
                ConfirmPassword = "DifferentPassword!"
            };

            // Check the registration validation rules.
            var validationResults = new List<ValidationResult>();
            var validationContext = new ValidationContext(register);

            bool isValid = Validator.TryValidateObject(
                register, validationContext, validationResults, true);

            Assert.False(isValid);

            Assert.Contains(validationResults,
                error => error.ErrorMessage == "Passwords do not match.");

            // Add the validation errors to the registration form.
            foreach (var error in validationResults)
            {
                register.ModelState.AddModelError(
                    "ConfirmPassword", error.ErrorMessage!);
            }

            // Attempt to register the account.
            var result = register.OnPost();

            // Verify registration was rejected.
            Assert.IsType<Microsoft.AspNetCore.Mvc.RazorPages.PageResult>(result);
            Assert.False(register.ModelState.IsValid);

            // Confirm no account was saved.
            using var checkDb = new HoneyDooDbContext(options);
            Assert.Empty(checkDb.UserAccounts);
        }

        [Theory]
        [InlineData(" @example.com")]
        [InlineData("person@ ")]
        public void CannotRegisterWithInvalidTrimmedEmail(string email)
        {
            // Create a temporary SQLite database.
            using var connection =
                new SqliteConnection("Data Source=:memory:");

            connection.Open();

            var options =
                new DbContextOptionsBuilder<HoneyDooDbContext>()
                    .UseSqlite(connection)
                    .Options;

            using var db = new HoneyDooDbContext(options);
            db.Database.EnsureCreated();

            // Enter an email that becomes invalid after trimming.
            var register = new RegisterModel(db)
            {
                FirstName = "Test",
                Email = email,
                Password = "TestPass123!",
                ConfirmPassword = "TestPass123!"
            };

            // Attempt to register the account.
            var result = register.OnPost();

            // Verify registration was rejected.
            Assert.IsType<Microsoft.AspNetCore.Mvc.RazorPages.PageResult>(result);
            Assert.False(register.ModelState.IsValid);

            // Verify the email field displays the correct error.
            Assert.Contains(register.ModelState["Email"]!.Errors,
                error => error.ErrorMessage == "Enter a valid email address.");

            // Confirm no account was saved.
            using var checkDb = new HoneyDooDbContext(options);
            Assert.Empty(checkDb.UserAccounts);
        }

        [Fact]
        public void CanRegisterWithSpacesAroundEmail()
        {
            // Create a temporary SQLite database.
            using var connection =
                new SqliteConnection("Data Source=:memory:");

            connection.Open();

            var options =
                new DbContextOptionsBuilder<HoneyDooDbContext>()
                    .UseSqlite(connection)
                    .Options;

            using var db = new HoneyDooDbContext(options);
            db.Database.EnsureCreated();

            // Enter a valid email with extra spaces and uppercase letters.
            var register = new RegisterModel(db)
            {
                FirstName = "Test",
                Email = " Test@Example.com ",
                Password = "TestPass123!",
                ConfirmPassword = "TestPass123!"
            };

            // Submit the registration.
            var result = register.OnPost();

            // Verify registration was successful.
            Assert.True(register.ModelState.IsValid);

            // Verify the email was stored correctly.
            using var checkDb = new HoneyDooDbContext(options);
            var user = Assert.Single(checkDb.UserAccounts);

            Assert.Equal("test@example.com", user.Email);

            // Verify the redirect to the login page.
            var redirect = Assert.IsType<RedirectToPageResult>(result);
            Assert.Equal("/Account/Login", redirect.PageName);
        }
    }
}