
using HoneyDoo.Web.Data;
using HoneyDoo.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication.Cookies;

var builder = WebApplication.CreateBuilder(args);

// Register Razor Pages and restrict access to signed-in users.
builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizePage("/Dashboard");
    options.Conventions.AuthorizeFolder("/Tasks");
});

// Configure cookie-based authentication.
builder.Services.AddAuthentication(
    CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
    });

builder.Services.AddAuthorization();

// Register the HoneyDoo SQLite database
builder.Services.AddDbContext<HoneyDooDbContext>(options =>
    options.UseSqlite(
        builder.Configuration.GetConnectionString("HoneyDooConnection")));

// Register the task service
builder.Services.AddScoped<TaskService>();

// Register the demo household service
builder.Services.AddScoped<DemoHousehold>();

// Sprint 2: Register household membership service
builder.Services.AddScoped<HouseholdMemberService>();

var app = builder.Build();

// Configure the application
app.UseStaticFiles();
app.UseRouting();

// Enable authentication and authorization.
app.UseAuthentication();
app.UseAuthorization();

app.MapRazorPages();
app.Run();

// Exposes the entry point to WebApplicationFactory.
public partial class Program { }
