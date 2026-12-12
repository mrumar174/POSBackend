using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using POS.Entities.Common;
using POS.Entities.Data;
using POS.Entities.Entities.Tenancy;
using POS.Entities.IServices;
using POS.Entities.IServices.Backup;
using POS.Entities.IServices.Catalog;
using POS.Entities.IServices.Customers;
using POS.Entities.IServices.Dashboard;
using POS.Entities.IServices.Finance;
using POS.Entities.IServices.Identity;
using POS.Entities.IServices.Inventory;
using POS.Entities.IServices.Purchasing;
using POS.Entities.IServices.Reports;
using POS.Entities.IServices.Sales;
using POS.Entities.IServices.Settings;
using POS.Entities.IServices.Tenancy;
using POS.Entities.Services;
using POS.Entities.Services.Backup;
using POS.Entities.Services.Catalog;
using POS.Entities.Services.Customers;
using POS.Entities.Services.Dashboard;
using POS.Entities.Services.Finance;
using POS.Entities.Services.Identity;
using POS.Entities.Services.Reports;
using POS.Entities.Services.Sales;
using POS.Entities.Services.Settings;
using POS.Entities.Services.Temancy;
using POS.Web.BackgroundServices;
using POS.Web.Hosting;
using POS.Web.Services;
using POS.Web.Setup;
using System.Text;
using System.Threading.RateLimiting;

// One-off maintenance command, see Setup/SetupSecretsCommand.cs
if (SetupSecretsCommand.IsRequested(args))
    return SetupSecretsCommand.Run(Directory.GetCurrentDirectory());

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------
// Log files, one unhandled-error answer and a health page (/health)
// ---------------------------------------------------------------
builder.Logging.AddProvider(new FileLoggerProvider(
    builder.Environment.ContentRootPath,
    builder.Configuration.GetSection("FileLog").Get<FileLoggerOptions>() ?? new FileLoggerOptions()));
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

// ---------------------------------------------------------------
// Controllers + AutoMapper
// ---------------------------------------------------------------
builder.Services.AddControllers();
builder.Services.AddAutoMapper(cfg => { }, typeof(Program).Assembly);

// ---------------------------------------------------------------
// EF Core + multi-tenant current-user resolver
// ---------------------------------------------------------------
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

// ---------------------------------------------------------------
// Application services (add one line per service as you build it —
// see the Tenancy & Identity roadmap for the full list/order)
// ---------------------------------------------------------------
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<ICategoryService, CategoryService>();
builder.Services.AddScoped<ITenantService, TenantService>();
builder.Services.AddScoped<IShopService, ShopService>();
builder.Services.AddScoped<IRoleService, RoleService>();
builder.Services.AddScoped<IPermissionService, PermissionService>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IBrandService, BrandService>();
builder.Services.AddScoped<IUnitService, UnitService>();
builder.Services.AddScoped<IProductService, ProductService>();
builder.Services.AddScoped<IProductImportService, POS.Entities.Services.Catalog.Import.ProductImportService>();
builder.Services.AddScoped<ISupplierService, SupplierService>();
builder.Services.AddScoped<ICustomerService, CustomerService>();
builder.Services.AddScoped<ICustomerCreditService, CustomerCreditService>();
builder.Services.AddScoped<IPaymentMethodService, PaymentMethodService>();
builder.Services.AddScoped<IPurchaseService, PurchaseService>();
builder.Services.AddScoped<ISupplierPaymentService, SupplierPaymentService>();
builder.Services.AddScoped<IPurchaseReturnService, PurchaseReturnService>();
builder.Services.AddScoped<IStockService, StockService>();
builder.Services.AddScoped<ICompanySettingsService, CompanySettingsService>();
builder.Services.AddScoped<IActivityLogService, ActivityLogService>();
builder.Services.AddScoped<ISaleService, SaleService>();
builder.Services.AddScoped<ISaleReturnService, SaleReturnService>();
builder.Services.AddScoped<IExpenseCategoryService, ExpenseCategoryService>();
builder.Services.AddScoped<IExpenseService, ExpenseService>();
builder.Services.AddScoped<IDailyCashClosingService, DailyCashClosingService>();
builder.Services.AddScoped<IRegisterSessionService, RegisterSessionService>();
builder.Services.AddScoped<IReportService, ReportService>();
builder.Services.AddScoped<IBatchService, BatchService>();
builder.Services.AddScoped<IShopLock, SqlShopLock>();
builder.Services.AddScoped<ITillPeriodService, TillPeriodService>();
builder.Services.AddScoped<ICashSummaryService, CashSummaryService>();
builder.Services.AddScoped<IProductCostService, ProductCostService>();
builder.Services.AddSingleton<IBackupService, BackupService>();   // singleton: job progress lives in memory
builder.Services.AddHostedService<AutoBackupHostedService>();
builder.Services.AddHostedService<ActivityLogCleanupHostedService>();
// ---------------------------------------------------------------
// JWT Authentication — required because controllers use [Authorize].
// ICurrentUserService reads tenant_id/shop_id claims from this token.
// ---------------------------------------------------------------
var jwtKey = JwtKeyCheck.GetValidKey(builder.Configuration, builder.Environment);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidateAudience = true,
            ValidAudience = builder.Configuration["Jwt:Audience"],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1)
        };
    });

builder.Services.AddAuthorization();

// ---------------------------------------------------------------
// Rate limits per IP address: slows down password guessing and fake signups.
// ---------------------------------------------------------------
builder.Services.AddRateLimiter(options =>
{
    static FixedWindowRateLimiterOptions Limit(int permits, TimeSpan window) =>
        new() { PermitLimit = permits, Window = window, QueueLimit = 0 };

    static string ClientIp(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    options.AddPolicy("login", context =>
        RateLimitPartition.GetFixedWindowLimiter(ClientIp(context), _ => Limit(10, TimeSpan.FromMinutes(1))));
    options.AddPolicy("signup", context =>
        RateLimitPartition.GetFixedWindowLimiter(ClientIp(context), _ => Limit(5, TimeSpan.FromHours(1))));

    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, token) =>
        await context.HttpContext.Response.WriteAsJsonAsync(
            new { message = "Too many attempts. Please wait a little and try again." }, token);
});

// ---------------------------------------------------------------
// Swagger — with a Bearer-token box so [Authorize] endpoints are
// testable directly from the UI (Authorize button -> paste "<token>").
// ---------------------------------------------------------------
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "POS API", Version = "v1" });

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Paste just the token — Swagger adds the 'Bearer ' prefix for you."
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            Array.Empty<string>()
        }
    });
});

// Websites on another address that may call this API. Not needed when the API serves the website itself (see README).
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy => policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod()));

// ---------------------------------------------------------------
// Custom Authorization Handlers
// ---------------------------------------------------------------
builder.Services.AddSingleton<IAuthorizationPolicyProvider, POS.Web.Authorization.PermissionPolicyProvider>();
builder.Services.AddScoped<IAuthorizationHandler, POS.Web.Authorization.PermissionAuthorizationHandler>();
// Intercepts 403 Forbidden results and formats them as JSON for Angular
builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, POS.Web.Authorization.CustomAuthorizationMiddlewareResultHandler>();

var app = builder.Build();

// One-off maintenance command, see Setup/SetupPermissionsCommand.cs
if (SetupPermissionsCommand.IsRequested(args))
    return await SetupPermissionsCommand.RunAsync(app.Services, args);

// ---------------------------------------------------------------
// Pipeline
// ---------------------------------------------------------------
app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "POS API v1");
        options.RoutePrefix = string.Empty; // Swagger UI is served at "/" so it's the first thing you see on run
    });
}

app.UseHttpsRedirection();

// On the live server the built website is in wwwroot, so one address serves everything.
var servesWebsite = app.Environment.WebRootFileProvider.GetFileInfo("index.html").Exists;
var websiteFiles = new StaticFileOptions
{
    // index.html names the files of the newest version, so browsers must ask for it every time.
    OnPrepareResponse = context =>
    {
        if (context.File.Name == "index.html") context.Context.Response.Headers.CacheControl = "no-cache";
    }
};
if (servesWebsite)
{
    app.UseDefaultFiles();
    app.UseStaticFiles(websiteFiles);
}

app.UseCors();
app.UseRateLimiter();
app.UseAuthentication(); // must run before UseAuthorization — ICurrentUserService depends on this populating HttpContext.User
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health");

if (servesWebsite)
{
    app.MapFallback("/api/{**path}", () => Results.NotFound());
    app.MapFallbackToFile("index.html", websiteFiles); // pages such as /sales/new exist only inside the website
}

app.Run();
return 0;

/// <summary>Public so that POS.Tests can start the real application.</summary>
public partial class Program;
