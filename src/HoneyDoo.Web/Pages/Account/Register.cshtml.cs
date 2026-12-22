using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.ComponentModel.DataAnnotations;
using HoneyDoo.Web.Data;
using HoneyDoo.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;

namespace HoneyDoo.Web.Pages.Account
{
    public class RegisterModel : PageModel
    {
        // Access the HoneyDoo database.
        private readonly HoneyDooDbContext _context;

        public RegisterModel(HoneyDooDbContext context)
        {
            _context = context;
        }

        [BindProperty]
        [Required(ErrorMessage = "First Name is required.")]
        public string FirstName { get; set; } = string.Empty;

        [BindProperty]
        [Required(ErrorMessage = "Email is required.")]
        [EmailAddress(ErrorMessage = "Enter a valid email address.")]
        public string Email { get; set; } = string.Empty;

        [BindProperty]
        [Required(ErrorMessage = "Password is required.")]
        [MinLength(8, ErrorMessage = "Password must be at least 8 characters.")]
        public string Password { get; set; } = string.Empty;

        [BindProperty]
        [Required(ErrorMessage = "Please confirm your password.")]
        [Compare("Password", ErrorMessage = "Passwords do not match.")]
        public string ConfirmPassword { get; set; } = string.Empty;

        public void OnGet()
        {
        }

        public IActionResult OnPost()
        {
            // Check that all registration fields are valid.
            if (!ModelState.IsValid)
            {
                return Page();
            }

            // Remove extra spaces and make the email lowercase.
            string email = Email.Trim().ToLowerInvariant();

            // Validate the email and reject any remaining spaces.
            if (!new EmailAddressAttribute().IsValid(email) ||
                email.Any(char.IsWhiteSpace))
            {
                ModelState.AddModelError("Email",
                    "Enter a valid email address.");

                return Page();
            }

            // Check if the email is already registered.
            if (_context.UserAccounts.Any(u => u.Email == email))
            {
                ModelState.AddModelError("Email",
                    "This email is already registered.");

                return Page();
            }

            // Create a new user account.
            UserAccount user = new UserAccount
            {
                FirstName = FirstName.Trim(),
                Email = email
            };

            // Hash the password before saving it.
            var passwordHasher = new PasswordHasher<UserAccount>();
            user.PasswordHash = passwordHasher.HashPassword(user, Password);

            // Save the account to the database.
            try
            {
                _context.UserAccounts.Add(user);
                _context.SaveChanges();
            }
            catch (DbUpdateException ex)
                when (ex.InnerException is SqliteException sqlite &&
                      sqlite.SqliteExtendedErrorCode == 2067 &&
                      sqlite.Message.Contains("UserAccounts.Email"))
            {
                ModelState.AddModelError("Email",
                    "This email is already registered.");

                return Page();
            }

            // Return the user to the login page.
            return RedirectToPage("/Account/Login");
        }
    }
}