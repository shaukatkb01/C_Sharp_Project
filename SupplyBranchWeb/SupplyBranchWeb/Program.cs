using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Helpers;
using SupplyBranchWeb.Services;

var builder = WebApplication.CreateBuilder(args);

DBHelper.Configure(builder.Configuration);

builder.Services.AddControllersWithViews();
builder.Services.AddHttpContextAccessor();

// Data access (same DAL classes / SQL as the desktop application).
builder.Services.AddScoped<DBHelper>();
builder.Services.AddScoped<OfficeZoneDAL>();
builder.Services.AddScoped<OfficeDAL>();
builder.Services.AddScoped<StampCategoryDAL>();
builder.Services.AddScoped<DenominationDAL>();
builder.Services.AddScoped<UnitConversionDAL>();
builder.Services.AddScoped<UserDAL>();
builder.Services.AddScoped<ModuleDAL>();
builder.Services.AddScoped<StockDAL>();
builder.Services.AddScoped<IndentDAL>();
builder.Services.AddScoped<SupplyDAL>();
builder.Services.AddScoped<SaleReturnDAL>();
builder.Services.AddScoped<ReportDAL>();
builder.Services.AddScoped<SupplyNumberGenerator>();
builder.Services.AddScoped<DatabaseBackupService>();

// Auth / permissions
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddScoped<PermissionService>();

builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.LogoutPath = "/Account/Logout";
        options.AccessDeniedPath = "/Home/AccessDenied";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
    });

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
