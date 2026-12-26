using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Nabdh.Api.Hubs;
using Nabdh.Application;
using Nabdh.Domain;
using Nabdh.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// --- Database (SQLite by default: zero setup in Codespaces) ----------------
// To use PostgreSQL/SQL Server instead, swap UseSqlite for UseNpgsql /
// UseSqlServer and change the connection string (see README).
var connectionString = builder.Configuration.GetConnectionString("Default")
                       ?? "Data Source=nabdh.db";
builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite(connectionString));
builder.Services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

// --- Application + infrastructure services ----------------------------------
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<CatalogService>();
builder.Services.AddScoped<PatientService>();
builder.Services.AddScoped<AppointmentService>();
builder.Services.AddScoped<VisitService>();
builder.Services.AddScoped<AdmissionService>();
builder.Services.AddScoped<PharmacyService>();
builder.Services.AddScoped<LabService>();
builder.Services.AddScoped<BillingService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
builder.Services.AddScoped<ITokenService, JwtTokenService>();

// --- Authentication (JWT bearer) --------------------------------------------
var jwtKey = builder.Configuration["Jwt:Key"]
             ?? throw new InvalidOperationException("Jwt:Key is not configured.");
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"] ?? "Nabdh",
            ValidAudience = builder.Configuration["Jwt:Audience"] ?? "Nabdh.Api",
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            RoleClaimType = ClaimTypes.Role,
        };
        // SignalR clients pass the token as a query string on the hub URL.
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var token = context.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(token) &&
                    context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                    context.Token = token;
                return Task.CompletedTask;
            },
        };
    });

// --- Authorization policies built from the Domain permission matrix ---------
builder.Services.AddAuthorization(options =>
{
    foreach (var (action, roles) in Permissions.Matrix)
        options.AddPolicy(action, policy => policy.RequireRole(roles));
});

builder.Services.AddControllers();
builder.Services.AddSignalR();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Nabdh Hospital ERP API",
        Version = "v1",
        Description =
            "Hospital ERP (fictional portfolio project): admissions & bed management, " +
            "pharmacy inventory with FEFO dispensing, lab orders with critical-result " +
            "alerts, billing & insurance split, role-based access and audit log. " +
            "All data is fictional. Log in with a demo account from the README, " +
            "then paste the token via the Authorize button.",
    });
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "JWT from POST /api/auth/login",
    });
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        [new OpenApiSecurityScheme
        {
            Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" },
        }] = [],
    });
});

var app = builder.Build();

// --- Create + seed the demo database on first run ---------------------------
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
    await Seed.EnsureSeededAsync(db, hasher);
}

// --- Friendly JSON errors for business-rule violations -----------------------
app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (BusinessException ex)
    {
        context.Response.StatusCode = ex.StatusCode;
        await context.Response.WriteAsJsonAsync(new { error = ex.Message });
    }
});

app.UseDefaultFiles();   // serves wwwroot/index.html (Arabic landing) at /
app.UseStaticFiles();
app.UseSwagger();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "Nabdh Hospital ERP API v1");
    options.DocumentTitle = "Nabdh Hospital ERP API";
});
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "healthy", service = "Nabdh Hospital ERP" }))
    .WithTags("System");
app.MapControllers();
app.MapHub<BedBoardHub>("/hubs/bed-board");

app.Run();
