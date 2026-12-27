using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Data.SqlClient;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Helpers;
using SupplyBranchWeb.Services;

var builder = WebApplication.CreateBuilder(args);

DBHelper.Configure(builder.Configuration);

builder.Services.AddControllersWithViews();
builder.Services.AddHttpContextAccessor();
// In-memory session: keeps the last Issue Printing Work form values while the user prints / navigates back.
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromHours(8);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
});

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
builder.Services.AddScoped<PostalStampDAL>();
builder.Services.AddScoped<PSFileDAL>();
builder.Services.AddScoped<PSCommDAL>();
builder.Services.AddScoped<PSPhilatelicDAL>();
builder.Services.AddScoped<PSInvoiceDAL>();
builder.Services.AddScoped<PSIssueDAL>();
builder.Services.AddScoped<PSAddressDAL>();
builder.Services.AddScoped<PSAdminDAL>();
builder.Services.AddScoped<SupplyNumberGenerator>();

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
        options.Cookie.MaxAge = null;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = false;
    });

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});

var app = builder.Build();

var forwardedOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
};
forwardedOptions.KnownNetworks.Clear();
forwardedOptions.KnownProxies.Clear();
app.UseForwardedHeaders(forwardedOptions);

using (var scope = app.Services.CreateScope())
{
    try
    {
        int migratedPasswords = scope.ServiceProvider
            .GetRequiredService<UserDAL>()
            .MigrateLegacyPasswords();
        if (migratedPasswords > 0)
            app.Logger.LogInformation("Upgraded {Count} legacy user passwords to secure hashes.", migratedPasswords);

        scope.ServiceProvider
            .GetRequiredService<ModuleDAL>()
            .EnsureModule("POSTALSTAMP", "Postal Stamp Branch", 80);

        // PS Branch schema patches (StampImage table, Design.DesignRemark width). Non-fatal if the
        // database login lacks DDL rights: the app logs a warning and continues.
        try
        {
            scope.ServiceProvider.GetRequiredService<PSCommDAL>().EnsureSchema();
        }
        catch (Exception ex)
        {
            app.Logger.LogWarning(ex, "PS Comm schema check did not complete.");
        }
    }
    catch (SqlException ex) when (ex.Number == 40615)
    {
        app.Logger.LogError(
            ex,
            "Azure SQL firewall blocked startup database access. Add the current client/outbound IP to the SQL server firewall rules.");
    }
}

app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        var exceptionFeature = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>();
        var exception = exceptionFeature?.Error;

        while (exception?.InnerException != null)
            exception = exception.InnerException;

        if (exception is SqlException sqlException && sqlException.Number == 40615)
        {
            app.Logger.LogError(sqlException, "Azure SQL firewall blocked a database request.");
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            context.Response.Redirect("/Home/DatabaseBlocked");
            return;
        }

        app.Logger.LogError(exception, "Unhandled exception while processing {Method} {Path}.", context.Request.Method, context.Request.Path);
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.Redirect("/Home/Error");
    });
});

// Somee.com HTTP testing ke liye off; pakka HTTPS enable hone par wapas on karein:
// app.UseHttpsRedirection();

app.UseStaticFiles();
app.UseRouting();

app.UseSession();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();