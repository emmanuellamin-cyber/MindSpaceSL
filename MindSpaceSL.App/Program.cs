
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

// --------------------------------------------------
// APPLICATION CONFIGURATION
// --------------------------------------------------

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddOpenApi("v1", options =>
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Info.Title = "MindSpace SL API";
        document.Info.Version = "v1";
        return Task.CompletedTask;
    }));

// One PostgreSQL database for application data and ASP.NET Core Identity.
var connectionString = DatabaseConfiguration.ResolveConnectionString(
    builder.Configuration,
    builder.Environment);
var applyMigrationsAtStartup = builder.Configuration.GetValue<bool?>("Database:ApplyMigrationsAtStartup")
    ?? builder.Environment.IsDevelopment();

builder.Services.AddDbContext<AppDb>(options =>
    options.UseNpgsql(connectionString));
builder.Services.AddScoped<ChatSettingsService>();
builder.Services.AddScoped<ChatConversationAccessService>();
builder.Services.AddScoped<ReferralWorkflowService>();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 8,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

// --------------------------------------------------
// IDENTITY AND AUTHENTICATION
// --------------------------------------------------

builder.Services
    .AddIdentityApiEndpoints<AppUser>(options =>
    {
        options.User.RequireUniqueEmail = true;

        options.Password.RequiredLength = 10;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;

        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan =
            TimeSpan.FromMinutes(15);
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<AppDb>();

builder.Services.Configure<BearerTokenOptions>(IdentityConstants.BearerScheme, options =>
{
    options.BearerTokenExpiration = TimeSpan.FromMinutes(15);
    options.RefreshTokenExpiration = TimeSpan.FromDays(14);
});

// Authentication cookie configuration
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "MindSpaceSL.Auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;

    // HTTPS is mandatory in production. Set ASPNETCORE_ENVIRONMENT=Development for local HTTP.
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;

    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;

    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = 401;
        return Task.CompletedTask;
    };

    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = 403;
        return Task.CompletedTask;
    };
});

builder.Services.AddAuthorization();

// --------------------------------------------------
// BUILD APPLICATION
// --------------------------------------------------

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseRouting();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

// Reject cross-origin browser writes. SameSite=Strict is an additional CSRF defence.
app.Use(async (context, next) =>
{
    var isApiWrite = context.Request.Path.StartsWithSegments("/api") &&
        (HttpMethods.IsPost(context.Request.Method) ||
         HttpMethods.IsPut(context.Request.Method) ||
         HttpMethods.IsPatch(context.Request.Method) ||
         HttpMethods.IsDelete(context.Request.Method));
    var isMobileAuthRequest = context.Request.Path.StartsWithSegments("/api/mobile/auth");
    var hasBearerAuthorization = context.Request.Headers.Authorization
        .ToString()
        .StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);
    if (isApiWrite && !isMobileAuthRequest && !hasBearerAuthorization)
    {
        // Browser writes must carry a same-origin Origin header. If a browser
        // omits it, accept only a same-origin Referer as a fallback.
        var origin = context.Request.Headers.Origin.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(origin))
        {
            var referer = context.Request.Headers.Referer.FirstOrDefault();
            if (Uri.TryCreate(referer, UriKind.Absolute, out var parsedReferer))
                origin = parsedReferer.GetLeftPart(UriPartial.Authority);
        }

        if (string.IsNullOrWhiteSpace(origin) ||
            !Uri.TryCreate(origin, UriKind.Absolute, out var parsedOrigin) ||
            !string.Equals(parsedOrigin.Authority, context.Request.Host.Value, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(parsedOrigin.Scheme, context.Request.Scheme, StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { error = "A same-origin request is required." });
            return;
        }
    }
    await next();
});

// API authentication protection
app.Use(async (context, next) =>
{
    var path = context.Request.Path;

    if (path.StartsWithSegments("/api") &&
        !path.StartsWithSegments("/api/auth") &&
        !path.StartsWithSegments("/api/mobile/auth") &&
        !path.StartsWithSegments("/api/professionals/register") &&
        !path.Equals("/api/health"))
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            context.Response.StatusCode = 401;

            await context.Response.WriteAsJsonAsync(new
            {
                error = "Please sign in to continue."
            });

            return;
        }

        if (path.StartsWithSegments("/api/admin") &&
            !context.User.IsInRole("Admin") &&
            !(path.StartsWithSegments("/api/admin/reports") && context.User.IsInRole("Moderator")))
        {
            context.Response.StatusCode = 403;
            await context.Response.WriteAsJsonAsync(new { error = "Administrator access is required." });
            return;
        }

        if (path.StartsWithSegments("/api/admin/reports") &&
            !(context.User.IsInRole("Admin") || context.User.IsInRole("Moderator")))
        {
            context.Response.StatusCode = 403;
            await context.Response.WriteAsJsonAsync(new { error = "Moderator or administrator access is required." });
            return;
        }
    }

    await next();
});

// --------------------------------------------------
// DATABASE INITIALIZATION AND ROLE SEEDING
// --------------------------------------------------

using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;

    var db = services.GetRequiredService<AppDb>();

    if (db.Database.IsRelational())
    {
        if (applyMigrationsAtStartup)
        {
            await db.Database.MigrateAsync();
        }
        else
        {
            app.Logger.LogInformation(
                "Automatic database migrations are disabled in {Environment}; apply migrations before starting the application.",
                builder.Environment.EnvironmentName);
        }
    }
    else
    {
        await db.Database.EnsureCreatedAsync();
    }
    Seed(db);

    var roleManager =
        services.GetRequiredService<RoleManager<IdentityRole>>();

    foreach (var role in new[] { "User", "Professional", "Admin", "Moderator" })
    {
        if (!await roleManager.RoleExistsAsync(role))
        {
            await roleManager.CreateAsync(new IdentityRole(role));
        }
    }

    // Optional administrator account.
    // Set these environment variables before starting the app.

    var adminEmail =
        Environment.GetEnvironmentVariable("MINDSPACE_ADMIN_EMAIL");

    var adminPassword =
        Environment.GetEnvironmentVariable("MINDSPACE_ADMIN_PASSWORD");

    if (!string.IsNullOrWhiteSpace(adminEmail) &&
        !string.IsNullOrWhiteSpace(adminPassword))
    {
        var userManager =
            services.GetRequiredService<UserManager<AppUser>>();

        var admin = await userManager.FindByEmailAsync(adminEmail);

        if (admin is null)
        {
            admin = new AppUser
            {
                UserName = adminEmail.Trim(),
                Email = adminEmail.Trim(),
                EmailConfirmed = false,
                DisplayName = "MindSpace Administrator"
            };

            var created = await userManager.CreateAsync(
                admin,
                adminPassword
            );

            if (created.Succeeded)
            {
                await userManager.AddToRoleAsync(admin, "Admin");
            }
            else
            {
                var errors = string.Join(
                    "; ",
                    created.Errors.Select(e => e.Description)
                );

                throw new InvalidOperationException(
                    "Administrator account could not be created: " + errors
                );
            }
        }
        else if (!await userManager.IsInRoleAsync(admin, "Admin"))
        {
            await userManager.AddToRoleAsync(admin, "Admin");
        }
    }
}

// --------------------------------------------------
// AUTHENTICATION ENDPOINTS
// --------------------------------------------------

app.MapPost("/api/auth/register",
    async (
        RegisterIn input,
        UserManager<AppUser> users,
        SignInManager<AppUser> signIn
    ) =>
{
    if (string.IsNullOrWhiteSpace(input.Email) ||
        string.IsNullOrWhiteSpace(input.DisplayName) ||
        string.IsNullOrWhiteSpace(input.Password))
    {
        return Results.BadRequest(new
        {
            error = "Enter your name, email and password."
        });
    }

    if (input.DisplayName.Trim().Length > 60 ||
        input.Email.Trim().Length > 254)
    {
        return Results.BadRequest(new
        {
            error = "Please check the length of your details."
        });
    }

    var user = new AppUser
    {
        UserName = input.Email.Trim(),
        Email = input.Email.Trim(),
        DisplayName = input.DisplayName.Trim(),
        CreatedUtc = DateTime.UtcNow
    };

    var result = await users.CreateAsync(user, input.Password);

    if (!result.Succeeded)
    {
        return Results.BadRequest(new
        {
            error = string.Join(
                " ",
                result.Errors.Select(e => e.Description)
            )
        });
    }

    var roleResult = await users.AddToRoleAsync(user, "User");
    if (!roleResult.Succeeded)
    {
        await users.DeleteAsync(user);
        return Results.Problem("The account could not be assigned its default role. Please try again.");
    }

    await signIn.SignInAsync(user, isPersistent: false);

    return Results.Ok(new
    {
        user.Id,
        user.Email,
        user.DisplayName,
        role = "User"
    });
}).RequireRateLimiting("auth");

app.MapPost("/api/auth/login",
    async (
        LoginIn input,
        UserManager<AppUser> users,
        SignInManager<AppUser> signIn
    ) =>
{
    if (string.IsNullOrWhiteSpace(input.Email) ||
        string.IsNullOrWhiteSpace(input.Password))
    {
        return Results.BadRequest(new
        {
            error = "Enter your email and password."
        });
    }

    var user = await users.FindByEmailAsync(input.Email.Trim());

    if (user is null)
    {
        return Results.BadRequest(new
        {
            error = "The email or password is incorrect."
        });
    }

    var result = await signIn.PasswordSignInAsync(
        user,
        input.Password,
        isPersistent: false,
        lockoutOnFailure: true
    );

    if (!result.Succeeded)
    {
        return Results.BadRequest(new
        {
            error = result.IsLockedOut
                ? "Too many attempts. Please wait 15 minutes before trying again."
                : "The email or password is incorrect."
        });
    }

    return Results.Ok(new
    {
        user.Id,
        user.Email,
        user.DisplayName,
        role = (await users.GetRolesAsync(user)).FirstOrDefault() ?? "User",
        roles = await users.GetRolesAsync(user)
    });
}).RequireRateLimiting("auth");

app.MapPost("/api/auth/logout",
    async (SignInManager<AppUser> signIn) =>
{
    await signIn.SignOutAsync();

    return Results.Ok(new
    {
        message = "You are signed out."
    });
});

app.MapGet("/api/auth/me",
    async (
        ClaimsPrincipal principal,
        UserManager<AppUser> users
    ) =>
{
    var user = await users.GetUserAsync(principal);

    if (user is null)
    {
        return Results.Unauthorized();
    }

    return Results.Ok(new
    {
        user.Id,
        user.Email,
        user.DisplayName,
        role = (await users.GetRolesAsync(user)).FirstOrDefault() ?? "User",
        roles = await users.GetRolesAsync(user)
    });
});

app.MapAccountEndpoints();

// --------------------------------------------------
// HEALTH CHECK
// --------------------------------------------------

app.MapGet("/api/health", () => new
{
    status = "healthy",
    product = "MindSpace SL",
    version = "1.0 prototype"
});

app.MapCareEndpoints();
app.MapCircleEndpoints();

app.MapProfessionalEndpoints();
app.MapChatEndpoints();
app.MapAdminEndpoints();
app.MapResourceAdminEndpoints();
app.MapAppointmentEndpoints();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi("/openapi/{documentName}.json");
}

// APPLICATION FALLBACK
// --------------------------------------------------

app.MapFallbackToFile("index.html");

app.Run();

// --------------------------------------------------
// HELPER METHODS
// --------------------------------------------------

// Seed development resources and circles when the database is empty.
static void Seed(AppDb db)
{
    if (!db.Resources.Any())
    {
        db.Resources.AddRange(
            new Resource
            {
                Title = "A one-minute breathing pause",
                Category = "Grounding",
                Language = "English",
                Body = "Breathe in gently and breathe out slowly at a comfortable pace. Stop if you feel dizzy.",
                Duration = "1 min"
            },
            new Resource
            {
                Title = "Grounding with your senses",
                Category = "Grounding",
                Language = "English",
                Body = "Notice five things you see, four you feel, three you hear, two you smell and one you taste.",
                Duration = "3 min"
            },
            new Resource
            {
                Title = "Reach out to someone safe",
                Category = "Connection",
                Language = "English",
                Body = "Consider messaging someone you trust: I am having a difficult day. Can we talk?",
                Duration = "2 min"
            },
            new Resource
            {
                Title = "Small steps for a difficult day",
                Category = "Self-care",
                Language = "English",
                Body = "Choose one manageable action: drink water, eat something, wash your face, step outside or rest.",
                Duration = "2 min"
            },
            new Resource
            {
                Title = "Krio content review placeholder",
                Category = "Krio",
                Language = "Krio",
                Body = "Krio content requires review by fluent local speakers and qualified mental-health professionals before release.",
                Duration = "1 min"
            }
        );
    }

    if (!db.Circles.Any())
    {
        db.Circles.AddRange(
            new Circle
            {
                Name = "Alcohol Recovery Circle",
                Category = "Recovery",
                Description = "A respectful peer space for triggers, cravings, coping strategies and recovery goals.",
                Language = "English / Krio",
                Capacity = 12
            },
            new Circle
            {
                Name = "Substance Recovery Circle",
                Category = "Recovery",
                Description = "Peer encouragement alongside professional support and harm-reduction information.",
                Language = "English / Krio",
                Capacity = 10
            },
            new Circle
            {
                Name = "Student Pressure & Stress",
                Category = "Life & Wellbeing",
                Description = "Share practical ways to manage school pressure, expectations and stress.",
                Language = "English / Krio",
                Capacity = 12
            },
            new Circle
            {
                Name = "Unemployment & Life Changes",
                Category = "Life & Wellbeing",
                Description = "Support for people navigating unemployment, uncertainty and change.",
                Language = "English / Krio",
                Capacity = 12
            },
            new Circle
            {
                Name = "Parenting & Family Support",
                Category = "Life & Wellbeing",
                Description = "A respectful space to discuss family pressures and relationships.",
                Language = "English / Krio",
                Capacity = 10
            }
        );
    }

    if (!db.Professionals.Any())
    {
        db.Professionals.AddRange(
            new Professional
            {
                Name = "Demo Counsellor Listing A",
                Role = "Counsellor",
                Specialty = "Stress and emotional wellbeing",
                Location = "Freetown",
                Languages = "English",
                Verification = "DEMO — NOT VERIFIED"
            },
            new Professional
            {
                Name = "Demo Community Service B",
                Role = "Support organisation",
                Specialty = "Community support and referral information",
                Location = "Bo",
                Languages = "English / Krio",
                Verification = "DEMO — NOT VERIFIED"
            }
        );
    }

    db.SaveChanges();
}

public partial class Program
{
}
