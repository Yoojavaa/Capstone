using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using capsproject.Data;
using capsproject.Models;
using capsproject.Services;
using Microsoft.Extensions.FileProviders;

var initialContentRoot = Directory.GetCurrentDirectory();
var resolvedContentRoot = initialContentRoot;
var resolvedWwwroot = Path.Combine(initialContentRoot, "wwwroot");

if (!Directory.Exists(resolvedWwwroot))
{
    var projectRoot = Path.GetFullPath(Path.Combine(initialContentRoot, "..", "..", ".."));
    var projectWwwroot = Path.Combine(projectRoot, "wwwroot");
    if (Directory.Exists(projectWwwroot))
    {
        resolvedContentRoot = projectRoot;
        resolvedWwwroot = projectWwwroot;
    }
}

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = resolvedContentRoot,
    WebRootPath = resolvedWwwroot
});

builder.Services.AddControllersWithViews();

builder.Services.AddDbContext<DriveWiseContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("DefaultConnection"),
        x => x.UseNetTopologySuite()
    ));

builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
{
    options.Password.RequireDigit = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireUppercase = false;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequiredLength = 6;
    options.User.RequireUniqueEmail = true;
})
.AddEntityFrameworkStores<DriveWiseContext>()
.AddDefaultTokenProviders();

builder.Services.AddScoped<IUserClaimsPrincipalFactory<ApplicationUser>, ApplicationClaimsPrincipalFactory>();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";
});

builder.Services.AddScoped<FloodStatusService>();
builder.Services.AddScoped<DashboardService>();
builder.Services.AddScoped<SmsAlertService>();
builder.Services.AddHttpClient<OsrmRoutingService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(90);
});
builder.Services.AddHttpClient<GeocodingService>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var serviceProvider = scope.ServiceProvider;
    var db = serviceProvider.GetRequiredService<DriveWiseContext>();

    try
    {
        await db.Database.MigrateAsync();
        await EnsureAuditLogsTableAsync(db);
        await DbSeeder.SeedAsync(db);

        var roleManager = serviceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roleManager.RoleExistsAsync("Driver"))
        {
            await roleManager.CreateAsync(new IdentityRole("Driver"));
        }

        if (!await roleManager.RoleExistsAsync("Admin"))
        {
            await roleManager.CreateAsync(new IdentityRole("Admin"));
        }

        var adminSection = app.Configuration.GetSection("AdminAccount");
        var adminEmail = adminSection["Email"];
        var adminPassword = adminSection["Password"];
        if (!string.IsNullOrWhiteSpace(adminEmail) && !string.IsNullOrWhiteSpace(adminPassword))
        {
            var userManager = serviceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var adminUser = await userManager.FindByEmailAsync(adminEmail);

            if (adminUser == null)
            {
                adminUser = new ApplicationUser
                {
                    UserName = adminEmail,
                    Email = adminEmail,
                    FullName = adminSection["FullName"] ?? "Administrator",
                    PhoneNumber = adminSection["PhoneNumber"],
                    EmailConfirmed = true,
                    PhoneNumberConfirmed = true
                };

                var createResult = await userManager.CreateAsync(adminUser, adminPassword);
                if (!createResult.Succeeded)
                {
                    var errors = string.Join("; ", createResult.Errors.Select(e => e.Description));
                    throw new InvalidOperationException($"Failed to create admin account: {errors}");
                }
            }

            if (!await userManager.IsInRoleAsync(adminUser, "Admin"))
            {
                var addRoleResult = await userManager.AddToRoleAsync(adminUser, "Admin");
                if (!addRoleResult.Succeeded)
                {
                    var errors = string.Join("; ", addRoleResult.Errors.Select(e => e.Description));
                    throw new InvalidOperationException($"Failed to assign Admin role: {errors}");
                }
            }
        }
    }
    catch (Exception ex)
    {
        var logger = serviceProvider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<Program>>();
        logger.LogError(ex, "Error while applying migrations or seeding database");
        throw;
    }
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

var contentPath = Path.Combine(app.Environment.ContentRootPath, "Content");
Directory.CreateDirectory(contentPath);
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(contentPath),
    RequestPath = "/Content"
});

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();
app.MapControllers();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Dashboard}/{action=Index}/{id?}")
    .WithStaticAssets();

static async Task EnsureAuditLogsTableAsync(DriveWiseContext db)
{
    await db.Database.ExecuteSqlRawAsync("""
IF OBJECT_ID(N'[dbo].[AuditLogs]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[AuditLogs] (
        [AuditLogId] bigint NOT NULL IDENTITY(1,1),
        [CreatedAt] datetime2 NOT NULL,
        [Actor] nvarchar(max) NOT NULL,
        [Action] nvarchar(max) NOT NULL,
        [Target] nvarchar(max) NOT NULL,
        [Details] nvarchar(max) NOT NULL,
        CONSTRAINT [PK_AuditLogs] PRIMARY KEY ([AuditLogId])
    );
END
""");
}

app.Run();
