using System;

namespace HoneyDoo.Web.Models
{
    public class UserAccount
    {
        // Generate a unique ID for each new account.
        public string UserId { get; set; } = Guid.NewGuid().ToString();

        public string FirstName { get; set; } = string.Empty;

        public string Email { get; set; } = string.Empty;

        // Store the hashed password.
        public string PasswordHash { get; set; } = string.Empty;
    }
}