using System.Threading.RateLimiting;
using ElyGames.Backend.Abstractions.Persistence;
using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Exceptions;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.Auth;
using ElyGames.Backend.Internals.DeviceSessions;
using ElyGames.Backend.Internals.EmailDelivery;
using ElyGames.Backend.Internals.Logging;
using ElyGames.Backend.Middleware;
using ElyGames.Backend.Persistence;
using ElyGames.Backend.Repositories;
using ElyGames.Backend.Services.Core;
using ElyGames.Backend.Services.HostedServices;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.IdentityModel.Tokens;

#if DEBUG
using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;
#endif



// ==============================
// Hosting and MVC
// ==============================

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddProblemDetails();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(DeviceSessionConstants.RateLimitPolicy, context =>
        RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? string.Empty,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 120,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});



// ==============================
// Daily file logging
// Keep the default providers and add a structured UTC log file.
// ==============================

var fileLoggingOptions = FileLoggingOptions.Load(builder.Configuration);
builder.Services.AddSingleton(fileLoggingOptions);
FileLoggingConfiguration.Register(builder.Logging, fileLoggingOptions);



// ==============================
// SQL Server and Dapper
// Each scope owns one connection and may open one transaction at a time.
// ==============================

const string databaseSetting = "ConnectionStrings:ElyGames";
var configuredConnectionString = builder.Configuration.GetConnectionString("ElyGames");

if (string.IsNullOrWhiteSpace(configuredConnectionString))
{
    throw new InvalidOperationException($"Set {databaseSetting} in appsettings.json before starting the backend.");
}

SqlConnectionStringBuilder sqlOptions;

try
{
    sqlOptions = new SqlConnectionStringBuilder(configuredConnectionString);
}
catch (ArgumentException)
{
    throw new InvalidOperationException($"{databaseSetting} must be a valid SQL Server connection string.");
}

if (string.IsNullOrWhiteSpace(sqlOptions.DataSource) || string.IsNullOrWhiteSpace(sqlOptions.InitialCatalog))
{
    throw new InvalidOperationException($"{databaseSetting} must specify both Server and Database.");
}

var connectionString = sqlOptions.ConnectionString;
builder.Services.AddScoped<IUnitOfWork>(services =>
    new UnitOfWork(new SqlConnection(connectionString), services.GetRequiredService<ILogger<UnitOfWork>>()));
builder.Services.AddScoped<IDbSchemaInstaller, DbSchemaInstaller>();
builder.Services.AddScoped<IDbMigrator, DbMigrator>();



// ==============================
// Application services
// Local email delivery uses the application password supplied in Email:Token.
// ==============================

builder.Services.Configure<EmailOptions>(builder.Configuration.GetSection(EmailOptions.SectionName));
builder.Services.Configure<FrontendOptions>(builder.Configuration.GetSection(FrontendOptions.SectionName));

builder.Services.AddSingleton(DeviceSessionOptions.Load(builder.Configuration));
builder.Services.AddScoped<IDeviceSessionRepository, DeviceSessionRepository>();
builder.Services.AddScoped<IDeviceSessionService, DeviceSessionService>();
builder.Services.AddSingleton<IDeviceProofService, DeviceProofService>();
builder.Services.AddSingleton<IDeviceProofHttpHandlerService, DeviceProofHttpHandlerService>();
builder.Services.AddScoped<IDbMetaDataRepository, DbMetaDataRepository>();
builder.Services.AddScoped<IEmailTemplateRepository, EmailTemplateRepository>();
builder.Services.AddScoped<ILogRetentionSettingsRepository, LogRetentionSettingsRepository>();
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<IUserSecurityActionRepository, UserSecurityActionRepository>();
builder.Services.AddScoped<IVerificationCodeRepository, VerificationCodeRepository>();

builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IBackendInitService, BackendInitService>();
builder.Services.AddSingleton<IDataValidationService, DataValidationService>();
builder.Services.AddScoped<IEmailBuilderService, EmailBuilderService>();
builder.Services.AddScoped<IEmailService, EmailDeliveryService>();
builder.Services.AddScoped<IEmailTransportService, EmailService>();
builder.Services.AddScoped<IEmailRetryQueueService, EmailRetryQueueService>();
builder.Services.AddScoped<IEmailRetryQueueRepository, EmailRetryQueueRepository>();
builder.Services.AddScoped<IEmailTemplateService, EmailTemplateService>();
builder.Services.AddSingleton<IEmailTemplateValidationService, EmailTemplateValidationService>();
builder.Services.AddSingleton<IFrontendUrlService, FrontendUrlService>();
builder.Services.AddScoped<IJwtService, JwtService>();
builder.Services.AddScoped<ILoggingService, LoggingService>();
builder.Services.AddSingleton<IPasswordHasherService, PasswordHasherService>();
builder.Services.AddSingleton<IRequestValidationService, RequestValidationService>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IUserSecurityActionService, UserSecurityActionService>();
builder.Services.AddScoped<IVerificationCodeService, VerificationCodeService>();
builder.Services.AddSingleton<PasswordResetRequestQueue>();
builder.Services.AddSingleton<EmailRetrySignal>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHostedService<VerificationCodeCleanUpHostedService>();
builder.Services.AddHostedService<UnverifiedUserCleanUpHostedService>();
builder.Services.AddHostedService<PasswordResetRequestHostedService>();
builder.Services.AddHostedService<EmailRetryHostedService>();
builder.Services.AddHostedService<LogMaintenanceHostedService>();
builder.Services.AddHostedService<DeviceSessionCleanUpHostedService>();
builder.Services.AddHostedService<UserSecurityActionCleanUpHostedService>();



// ==============================
// Email retry payload protection
// Keep the key ring outside the SQL database and retain it across restarts.
// ==============================

var emailRetryKeyPath = builder.Configuration["EmailRetry:KeyRingPath"];
if (string.IsNullOrWhiteSpace(emailRetryKeyPath))
{
    var userDataPath = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
        Environment.SpecialFolderOption.DoNotVerify);
    if (string.IsNullOrWhiteSpace(userDataPath))
    {
        throw new InvalidOperationException("Set EmailRetry:KeyRingPath when a local user data directory is unavailable.");
    }

    emailRetryKeyPath = Path.Combine(userDataPath, "ElyGames", "EmailRetryKeys");
}

if (!Path.IsPathFullyQualified(emailRetryKeyPath))
{
    throw new InvalidOperationException("EmailRetry:KeyRingPath must be an absolute directory path.");
}

var emailRetryKeyDirectory = OperatingSystem.IsWindows()
    ? Directory.CreateDirectory(emailRetryKeyPath)
    : Directory.CreateDirectory(emailRetryKeyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
var emailProtection = builder.Services.AddDataProtection()
    .SetApplicationName("ElyGames.Backend")
    .PersistKeysToFileSystem(emailRetryKeyDirectory);
if (OperatingSystem.IsWindows())
{
    emailProtection.ProtectKeysWithDpapi();
}



// ==============================
// CORS
// List each browser frontend origin in Cors:AllowedOrigins.
// ==============================

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];

builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .WithOrigins(allowedOrigins)
    .AllowAnyHeader()
    .AllowAnyMethod()));



// ==============================
// JWT bearer authentication
// Token issuance and validation use the same validated settings.
// ==============================

var jwtOptions = JwtOptions.Load(builder.Configuration);
builder.Services.AddSingleton(jwtOptions);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidAlgorithms = [JwtConstants.SigningAlgorithm],
            RequireSignedTokens = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = jwtOptions.SigningKey,
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            IgnoreTrailingSlashWhenValidatingAudience = false,
            RequireExpirationTime = true,
            ValidateLifetime = true,
            ClockSkew = JwtConstants.ClockSkew,
            NameClaimType = JwtConstants.SubjectClaimType,
            RoleClaimType = JwtConstants.RoleClaimType
        };

        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var session = AccessSessionContext.Read(context.Principal);
                if (session is null)
                {
                    context.Fail("Invalid session claims.");
                    return;
                }

                var sessions = context.HttpContext.RequestServices.GetRequiredService<IDeviceSessionService>();
                if (!await sessions.IsAccessAllowedAsync(session.UserId, session.SessionId, session.Role,
                    session.CredentialVersion, context.HttpContext.RequestAborted))
                {
                    context.Fail("The session is inactive.");
                }
            }
        };
    });

builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<TimeProvider>((options, clock) =>
    {
        options.TokenValidationParameters.LifetimeValidator = (notBefore, expires, _, _) =>
        {
            var now = clock.GetUtcNow().UtcDateTime;
            return expires is { } end && end > now && (notBefore is null || notBefore <= now);
        };
    });
builder.Services.AddAuthorization();



// ==============================
// OpenAPI generation
// The document and Swagger UI are compiled only in Debug builds.
// ==============================

#if DEBUG
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[JwtBearerDefaults.AuthenticationScheme] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "Paste the raw access token."
        };

        return Task.CompletedTask;
    });

    options.AddOperationTransformer((operation, context, _) =>
    {
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;

        if (metadata.OfType<IAuthorizeData>().Any() && !metadata.OfType<IAllowAnonymous>().Any())
        {
            operation.Security ??= [];
            operation.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference(JwtBearerDefaults.AuthenticationScheme, context.Document)] = []
            });
        }

        if (context.Description.ActionDescriptor.RouteValues.TryGetValue("controller", out var controller)
            && context.Description.ActionDescriptor.RouteValues.TryGetValue("action", out var action)
            && ((controller == "Auth" && action is "Register" or "Login" or "VerifyEmail" or "Refresh" or "Logout" or "LogoutBySessionIds")
                || (controller == "Device" && action == "DeleteDeviceById")))
        {
            operation.Parameters ??= [];
            operation.Parameters.Add(new OpenApiParameter
            {
                Name = DeviceSessionConstants.ProofHeader,
                In = ParameterLocation.Header,
                Description = "An ES256 DPoP proof. A nonce challenge returns HTTP 400 and a DPoP-Nonce response header.",
                Schema = new OpenApiSchema { Type = JsonSchemaType.String }
            });
            operation.Description = action switch
            {
                "Refresh" => "Uses the same-origin refresh cookie and device proof. Rotates the cookie on success.",
                "Logout" => "Ends the bearer session, or uses the same-origin refresh cookie and device proof when no bearer is supplied.",
                "LogoutBySessionIds" => "Uses the bearer JWT and proof from its device key to end selected sessions. An explicit empty list ends all sessions.",
                "DeleteDeviceById" => "Uses the bearer JWT and proof from its device key to delete another owned device and its sessions.",
                _ => "Returns a bearer JWT and sets a same-origin refresh cookie after verifying the installation key."
            };
            if (action == "Logout")
            {
                operation.Security ??= [];
                operation.Security.Add(new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference(JwtBearerDefaults.AuthenticationScheme, context.Document)] = []
                });
                operation.Security.Add(new OpenApiSecurityRequirement());
            }
        }

        return Task.CompletedTask;
    });
});
#endif

var app = builder.Build();

try
{
    fileLoggingOptions.EnsureDirectory();
}
catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
{
    app.Logger.LogWarning("Could not open the daily log directory ({ErrorType}).", exception.GetType().Name);
}



// ==============================
// HTTP middleware and controller routes
// ==============================

app.UseMiddleware<ServerErrorLoggingMiddleware>();
app.UseExceptionHandler(new ExceptionHandlerOptions
{
    StatusCodeSelector = static exception => exception switch
    {
        BannedAccountException or DeviceProofRejectedException => StatusCodes.Status401Unauthorized,
        DeviceLimitReachedException or UsernameAlreadyTakenException => StatusCodes.Status409Conflict,
        SessionStoreUnavailableException or SqlException { IsTransient: true } => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status500InternalServerError
    },
    SuppressDiagnosticsCallback = static context => context.Exception
        is BannedAccountException or DeviceProofRejectedException or DeviceLimitReachedException or UsernameAlreadyTakenException
});

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

#if DEBUG
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "ElyGames API v1");
        options.HeadContent += """
            <style>
                div#swagger-ui .wrapper {
                    max-width: none;
                }
            </style>
            """;
    });
}
#endif

app.MapControllers();



// ==============================
// Startup database initialization
// Validate or create the schema before the HTTP server starts.
// ==============================

await using (var scope = app.Services.CreateAsyncScope())
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    var initializationService = scope.ServiceProvider.GetRequiredService<IBackendInitService>();

    try
    {
        await initializationService.InitializeAsync(timeout.Token);
    }
    catch (SqlException exception)
    {
        throw new InvalidOperationException(
            $"Database startup failed (SQL error {exception.Number}). Check {databaseSetting}, server access, and database permissions.");
    }
    catch (OperationCanceledException) when (timeout.IsCancellationRequested)
    {
        throw new InvalidOperationException("Database startup timed out while connecting to or initializing the configured database.");
    }
}



// ==============================
// Start the HTTP server
// ==============================

await app.RunAsync();
