using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using HoneyDoo.Web.Data;
using HoneyDoo.Web.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;

namespace HoneyDoo.Web.Pages.Account
{
    public class LoginModel : PageModel
    {
        // Access the HoneyDoo database.
        private readonly HoneyDooDbContext _context;

        public LoginModel(HoneyDooDbContext context)
        {
            _context = context;
        }

        [BindProperty]
        [Required(ErrorMessage = "Email is required.")]
        [EmailAddress(ErrorMessage = "Enter a valid email address.")]
        public string Email { get; set; } = string.Empty;

        [BindProperty]
        [Required(ErrorMessage = "Password is required.")]
        public string Password { get; set; } = string.Empty;

        public void OnGet()
        {
        }

        public async Task<IActionResult> OnPostAsync()
        {
            // Check that both login fields are valid.
            if (!ModelState.IsValid)
            {
                return Page();
            }

            // Remove extra spaces and make the email lowercase.
            string email = Email.Trim().ToLowerInvariant();

            // Apply the same post-trim validation used during registration.
            if (!new EmailAddressAttribute().IsValid(email) || email.Any(char.IsWhiteSpace))
            {
                ModelState.AddModelError(nameof(Email), "Enter a valid email address.");
                return Page();
            }

            // Find the registered account.
            var user = await _context.UserAccounts
                .FirstOrDefaultAsync(u => u.Email == email);

            if (user == null)
            {
                ModelState.AddModelError(string.Empty,
                    "Invalid email or password.");

                return Page();
            }

            // Verify the entered password against the stored hash.
            var passwordHasher = new PasswordHasher<UserAccount>();

            var result = passwordHasher.VerifyHashedPassword(
                user, user.PasswordHash, Password);

            if (result == PasswordVerificationResult.Failed)
            {
                ModelState.AddModelError(string.Empty,
                    "Invalid email or password.");

                return Page();
            }

            // Store the user's identity information.
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.NameIdentifier, user.UserId),
                new Claim(ClaimTypes.Name, user.FirstName)
            };

            var identity = new ClaimsIdentity(
                claims, CookieAuthenticationDefaults.AuthenticationScheme);

            // Sign in the user.
            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(identity));

            // Redirect to the dashboard.
            return RedirectToPage("/Dashboard");
        }
    }
}
