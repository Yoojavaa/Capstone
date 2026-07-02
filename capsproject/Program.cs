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
    var db = scope.ServiceProvider.GetRequiredService<DriveWiseContext>();
    db.Database.Migrate();
    await DbSeeder.SeedAsync(db);

    var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
    if (!await roleManager.RoleExistsAsync("Driver"))
        await roleManager.CreateAsync(new IdentityRole("Driver"));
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

app.Run();
