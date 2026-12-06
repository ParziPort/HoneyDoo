using HoneyDoo.Web.Data;
using HoneyDoo.Web.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Register Razor Pages
builder.Services.AddRazorPages();

// Register the HoneyDoo SQLite database
builder.Services.AddDbContext<HoneyDooDbContext>(options =>
    options.UseSqlite(
        builder.Configuration.GetConnectionString("HoneyDooConnection")));

// Register the task service
builder.Services.AddScoped<TaskService>();
builder.Services.AddScoped<DemoHousehold>();

var app = builder.Build();

// Configure the application
app.UseStaticFiles();
app.MapRazorPages();
app.Run();

// Exposes the entry point to WebApplicationFactory.
public partial class Program { }
