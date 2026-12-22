using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace HoneyDoo.Web.Pages.Account
{
    public class LogoutModel : PageModel
    {
        // Redirect users who visit the logout URL directly.
        public IActionResult OnGet()
        {
            return RedirectToPage("/Index");
        }

        public async Task<IActionResult> OnPostAsync()
        {
            // Remove the user's authentication cookie.
            await HttpContext.SignOutAsync(
                CookieAuthenticationDefaults.AuthenticationScheme);

            // Return the user to the login page.
            return RedirectToPage("/Account/Login");
        }
    }
}
