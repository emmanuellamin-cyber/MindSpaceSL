
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

// --------------------------------------------------
// APPLICATION CONFIGURATION
// --------------------------------------------------

var builder = WebApplication.CreateBuilder(args);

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
    .AddIdentity<AppUser, IdentityRole>(options =>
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
    .AddEntityFrameworkStores<AppDb>();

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
    if (isApiWrite)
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

// --------------------------------------------------
// HEALTH CHECK
// --------------------------------------------------

app.MapGet("/api/health", () => new
{
    status = "healthy",
    product = "MindSpace SL",
    version = "1.0 prototype"
});

// --------------------------------------------------
// DASHBOARD
// --------------------------------------------------

app.MapGet("/api/dashboard", async (ClaimsPrincipal principal, UserManager<AppUser> users, AppDb db) =>
{
    var user = await users.GetUserAsync(principal);
    if (user is null) return Results.Unauthorized();
    return Results.Ok(new
    {
        moodCheckIns = await db.Moods.CountAsync(x => x.UserId == user.Id),
        assessments = await db.Assessments.CountAsync(x => x.UserId == user.Id),
        activeMembers = await db.Members.CountAsync(x => x.UserId == user.Id && x.Status == "Active"),
        referrals = await db.Referrals.CountAsync(x => x.UserId == user.Id),
        openReports = await db.Reports.CountAsync(x => x.UserId == user.Id && x.Status == "Open"),
        circles = await db.Circles.CountAsync()
    });
});

// --------------------------------------------------
// MINDSPACE CARE: MOOD CHECK-INS
// --------------------------------------------------

app.MapGet("/api/moods", async (ClaimsPrincipal principal, UserManager<AppUser> users, AppDb db) =>
{
    var user = await users.GetUserAsync(principal);
    if (user is null) return Results.Unauthorized();
    return Results.Ok(await db.Moods.Where(x => x.UserId == user.Id)
        .OrderByDescending(x => x.Created).Take(100)
        .Select(x => new { x.Id, x.Mood, x.Score, x.Note, x.Created }).ToListAsync());
});

app.MapPost("/api/moods", async (MoodIn input, ClaimsPrincipal principal, UserManager<AppUser> users, AppDb db) =>
{
    var user = await users.GetUserAsync(principal);
    if (user is null) return Results.Unauthorized();
    if (input.Score < 1 || input.Score > 5 || string.IsNullOrWhiteSpace(input.Mood) || input.Mood.Trim().Length > 40)
        return Results.BadRequest(new { error = "Choose a valid mood and score from 1 to 5." });
    var mood = new MoodEntry { UserId = user.Id, Mood = input.Mood.Trim(), Score = input.Score,
        Note = Cut(input.Note, 1000), Created = DateTime.UtcNow };
    db.Moods.Add(mood);
    await db.SaveChangesAsync();
    return Results.Ok(mood);
});

// --------------------------------------------------
// MINDSPACE CARE: RESOURCES
// --------------------------------------------------

app.MapGet("/api/resources",
    async (string? language, AppDb db) =>
{
    var query = db.Resources.AsQueryable();

    if (!string.IsNullOrWhiteSpace(language))
    {
        query = query.Where(x => x.Language == language);
    }

    return await query
        .OrderBy(x => x.Category)
        .ToListAsync();
});

// --------------------------------------------------
// MINDSPACE CARE: WELLBEING CHECK-IN
// --------------------------------------------------

app.MapPost("/api/assessments", async (AssessmentIn input, ClaimsPrincipal principal, UserManager<AppUser> users, AppDb db) =>
{
    var user = await users.GetUserAsync(principal);
    if (user is null) return Results.Unauthorized();
    if (input.Answers is null || input.Answers.Length != 5 || input.Answers.Any(a => a < 0 || a > 3))
        return Results.BadRequest(new { error = "Answer all five questions." });
    var score = input.Answers.Sum();
    var assessment = new Assessment { UserId = user.Id, Score = score, Created = DateTime.UtcNow,
        Interpretation = score <= 4 ? "Lower reported distress" : score <= 9 ? "Some reported distress" : "Higher reported distress" };
    db.Assessments.Add(assessment);
    await db.SaveChangesAsync();
    return Results.Ok(new { assessment.Id, assessment.Score, assessment.Interpretation,
        notice = "This informal check-in is not a diagnosis, validated clinical assessment or safety test." });
});

// --------------------------------------------------
// MINDSPACE CIRCLES
// --------------------------------------------------

app.MapGet("/api/circles", async (AppDb db) =>
    await db.Circles.ToListAsync()
);

app.MapGet("/api/circles/{id:int}",
    async (int id, ClaimsPrincipal principal, UserManager<AppUser> users, AppDb db) =>
{
    var circle = await db.Circles.FindAsync(id);

    if (circle is null)
    {
        return Results.NotFound();
    }

    var user = await users.GetUserAsync(principal);
    if (user is null) return Results.Unauthorized();
    var membership = await db.Members.FirstOrDefaultAsync(m => m.CircleId == id && m.UserId == user.Id && m.Status == "Active");
    var posts = membership is null ? new List<CirclePost>() : await db.Posts
        .Where(p => p.CircleId == id && !p.Hidden && p.UserId != null)
        .OrderByDescending(p => p.Created).Take(100).ToListAsync();
    var safePosts = posts.Select(p => new { p.Id, nickname = p.Nickname, body = p.Body, created = p.Created });
    var members = await db.Members.CountAsync(m => m.CircleId == id && m.Status == "Active");
    return Results.Ok(new { circle, posts = safePosts, members, isMember = membership is not null, nickname = membership?.Nickname });
});

app.MapPost("/api/circles/{id:int}/join", async (int id, JoinIn input, ClaimsPrincipal principal, UserManager<AppUser> users, AppDb db) =>
{
    var user = await users.GetUserAsync(principal);
    if (user is null) return Results.Unauthorized();
    var circle = await db.Circles.FindAsync(id);
    if (circle is null || !circle.IsOpen) return Results.NotFound();
    if (!input.AcceptedRules || !input.AcceptedPrivacy)
        return Results.BadRequest(new { error = "Review and accept the group rules and privacy limits first." });
    if (string.IsNullOrWhiteSpace(input.Nickname) || input.Nickname.Trim().Length > 30)
        return Results.BadRequest(new { error = "Choose a nickname up to 30 characters." });
    var nickname = input.Nickname.Trim();
    var existing = await db.Members.FirstOrDefaultAsync(m => m.CircleId == id && m.UserId == user.Id);
    if (existing is not null && existing.Status != "Left")
        return Results.Conflict(new { error = "You already have an active membership or are on the waitlist." });
    if (await db.Members.AnyAsync(m => m.CircleId == id && m.Nickname == nickname && m.UserId != user.Id && m.Status != "Left"))
        return Results.Conflict(new { error = "Nickname already used in this circle." });
    var count = await db.Members.CountAsync(m => m.CircleId == id && m.Status == "Active");
    var member = existing ?? new Member();
    member.UserId = user.Id; member.CircleId = id; member.Nickname = nickname;
    member.Status = count >= circle.Capacity ? "Waitlisted" : "Active";
    member.Consented = DateTime.UtcNow;
    if (existing is null) db.Members.Add(member);
    await db.SaveChangesAsync();
    return Results.Ok(new { member.Id, member.CircleId, member.Nickname, member.Status, member.Consented });
});

app.MapPost("/api/circles/{id:int}/leave", async (int id, ClaimsPrincipal principal, UserManager<AppUser> users, AppDb db) =>
{
    var user = await users.GetUserAsync(principal);
    if (user is null) return Results.Unauthorized();
    var member = await db.Members.FirstOrDefaultAsync(m => m.CircleId == id && m.UserId == user.Id && m.Status != "Left");
    if (member is null) return Results.NotFound();
    member.Status = "Left";
    await db.SaveChangesAsync();
    return Results.Ok(new { message = "Membership ended." });
});

app.MapPost("/api/circles/{id:int}/posts", async (int id, PostIn input, ClaimsPrincipal principal, UserManager<AppUser> users, AppDb db) =>
{
    var user = await users.GetUserAsync(principal);
    if (user is null) return Results.Unauthorized();
    var member = await db.Members.FirstOrDefaultAsync(m => m.CircleId == id && m.UserId == user.Id && m.Status == "Active");
    if (member is null) return Results.Forbid();
    if (string.IsNullOrWhiteSpace(input.Body) || input.Body.Trim().Length > 1500)
        return Results.BadRequest(new { error = "Message must be 1–1,500 characters." });
    var post = new CirclePost { UserId = user.Id, CircleId = id, Nickname = member.Nickname,
        Body = input.Body.Trim(), Created = DateTime.UtcNow };
    db.Posts.Add(post);
    await db.SaveChangesAsync();
    return Results.Ok(new { post.Id, post.CircleId, nickname = post.Nickname, post.Body, post.Created });
});

app.MapPost("/api/circles/{id:int}/report", async (int id, ReportIn input, ClaimsPrincipal principal, UserManager<AppUser> users, AppDb db) =>
{
    var user = await users.GetUserAsync(principal);
    if (user is null) return Results.Unauthorized();
    if (!await db.Circles.AnyAsync(c => c.Id == id)) return Results.NotFound();
    if (string.IsNullOrWhiteSpace(input.Reason) || input.Reason.Trim().Length > 500)
        return Results.BadRequest(new { error = "Please provide a brief reason (up to 500 characters)." });
    if (input.PostId.HasValue && !await db.Posts.AnyAsync(p => p.Id == input.PostId.Value && p.CircleId == id))
        return Results.BadRequest(new { error = "The selected post does not belong to this circle." });
    var membership = await db.Members.FirstOrDefaultAsync(m => m.CircleId == id && m.UserId == user.Id);
    var report = new Report { UserId = user.Id, CircleId = id, PostId = input.PostId, Nickname = membership?.Nickname ?? "Member",
        Reason = input.Reason.Trim(), Created = DateTime.UtcNow, Status = "Open" };
    db.Reports.Add(report);
    await db.SaveChangesAsync();
    return Results.Ok(new { report.Id, message = "Report submitted. The current prototype does not provide live moderation or emergency response." });
});

// Circle administration: only administrators can create, edit or archive circles.
app.MapPost("/api/admin/circles", async (CircleCreateIn input, AppDb db) =>
{
    if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 100 ||
        string.IsNullOrWhiteSpace(input.Category) || input.Category.Trim().Length > 80 ||
        string.IsNullOrWhiteSpace(input.Description) || input.Description.Trim().Length > 600 ||
        string.IsNullOrWhiteSpace(input.Language) || input.Language.Trim().Length > 80 ||
        input.Capacity is < 3 or > 100)
        return Results.BadRequest(new { error = "Provide a name, category, description, language and a capacity between 3 and 100." });
    var circle = new Circle { Name = input.Name.Trim(), Category = input.Category.Trim(),
        Description = input.Description.Trim(), Language = input.Language.Trim(), Capacity = input.Capacity, IsOpen = true };
    db.Circles.Add(circle); await db.SaveChangesAsync();
    return Results.Ok(new { circle.Id, circle.Name, circle.IsOpen });
});
app.MapPatch("/api/admin/circles/{id:int}", async (int id, CircleManageIn input, AppDb db) =>
{
    var circle = await db.Circles.FindAsync(id); if (circle is null) return Results.NotFound();
    if (input.Name is not null) { if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 100) return Results.BadRequest(new { error = "Circle name is invalid." }); circle.Name = input.Name.Trim(); }
    if (input.Description is not null) { if (string.IsNullOrWhiteSpace(input.Description) || input.Description.Trim().Length > 600) return Results.BadRequest(new { error = "Circle description is invalid." }); circle.Description = input.Description.Trim(); }
    if (input.IsOpen.HasValue) circle.IsOpen = input.IsOpen.Value;
    await db.SaveChangesAsync(); return Results.Ok(new { circle.Id, circle.Name, circle.IsOpen });
});

// --------------------------------------------------
// MINDSPACE PROFESSIONAL
// --------------------------------------------------

app.MapPost("/api/referrals",
    async (ReferralIn input, ClaimsPrincipal principal, UserManager<AppUser> users, AppDb db) =>
{
    var user = await users.GetUserAsync(principal);
    if (user is null) return Results.Unauthorized();
    if (!input.Consent ||
        string.IsNullOrWhiteSpace(input.Contact) ||
        string.IsNullOrWhiteSpace(input.Reason))
    {
        return Results.BadRequest(new
        {
            error = "Consent, contact preference and reason are required."
        });
    }

    ProfessionalProfile? selectedProfile = null;
    if (input.ProfessionalId.HasValue)
    {
        selectedProfile = await db.ProfessionalProfiles.FirstOrDefaultAsync(p => p.Id == input.ProfessionalId.Value && p.VerificationStatus == "Approved" && p.Available);
        if (selectedProfile is null) return Results.BadRequest(new { error = "The selected verified specialist is no longer available." });
    }
    else
    {
        var candidates = await db.ProfessionalProfiles.Where(p => p.VerificationStatus == "Approved" && p.Available).ToListAsync();
        var terms = input.Reason.ToLowerInvariant()
            .Split(new[] { ' ', ',', '.', ';', ':', '/', '-', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(term => term.Length >= 4).Distinct().ToArray();
        selectedProfile = candidates
            .Select(profile => new { Profile = profile, Score = terms.Count(term =>
                (profile.Specialty + " " + profile.ProfessionalTitle + " " + profile.Bio)
                    .Contains(term, StringComparison.OrdinalIgnoreCase)) })
            .Where(match => match.Score > 0)
            .OrderByDescending(match => match.Score)
            .ThenBy(match => match.Profile.CreatedUtc)
            .Select(match => match.Profile)
            .FirstOrDefault();
        if (selectedProfile is null)
            return Results.BadRequest(new { error = "We could not find a clear expertise match. Please choose a verified specialist from the directory instead." });
    }
    if (selectedProfile is null) return Results.BadRequest(new { error = "No verified specialists are currently available. Please try again later." });
    var referral = new Referral
    {
        UserId = user.Id,
        ProfessionalId = null,
        AssignedProfessionalUserId = selectedProfile.UserId,
        Name = Cut(input.Name, 60),
        Contact = Cut(input.Contact, 100)!,
        Reason = Cut(input.Reason, 1000)!,
        Consent = true,
        Created = DateTime.UtcNow,
        Status = "Pending"
    };

    db.Referrals.Add(referral);
    await db.SaveChangesAsync();

    return Results.Ok(new
    {
        referral.Id,
        referral.Status,
        message = "Your referral request has been sent to the selected verified specialist. You will be able to chat if they accept."
    });
});

// --------------------------------------------------
// VERIFIED PROFESSIONAL PORTAL, REFERRALS AND PRIVATE CHAT
// --------------------------------------------------

app.MapPost("/api/professionals/register", async (
    ProfessionalRegisterIn input, UserManager<AppUser> users, AppDb db) =>
{
    if (string.IsNullOrWhiteSpace(input.DisplayName) || string.IsNullOrWhiteSpace(input.Email) ||
        string.IsNullOrWhiteSpace(input.Password) || string.IsNullOrWhiteSpace(input.ProfessionalTitle) ||
        string.IsNullOrWhiteSpace(input.Specialty) || string.IsNullOrWhiteSpace(input.Qualifications) ||
        string.IsNullOrWhiteSpace(input.Location) || string.IsNullOrWhiteSpace(input.Languages) ||
        string.IsNullOrWhiteSpace(input.Bio))
        return Results.BadRequest(new { error = "Complete all required professional and account details." });
    if (input.Bio.Trim().Length > 1200 || input.Qualifications.Trim().Length > 500)
        return Results.BadRequest(new { error = "Please shorten your biography or qualifications." });

    var user = new AppUser { UserName = input.Email.Trim(), Email = input.Email.Trim(),
        DisplayName = input.DisplayName.Trim(), CreatedUtc = DateTime.UtcNow };
    var created = await users.CreateAsync(user, input.Password);
    if (!created.Succeeded)
        return Results.BadRequest(new { error = string.Join(" ", created.Errors.Select(e => e.Description)) });
    var role = await users.AddToRoleAsync(user, "Professional");
    if (!role.Succeeded) { await users.DeleteAsync(user); return Results.Problem("Could not create the professional role."); }

    db.ProfessionalProfiles.Add(new ProfessionalProfile {
        UserId = user.Id, ProfessionalTitle = Cut(input.ProfessionalTitle, 100)!,
        Specialty = Cut(input.Specialty, 160)!, Qualifications = Cut(input.Qualifications, 500)!,
        LicenseNumber = Cut(input.LicenseNumber, 120), Location = Cut(input.Location, 120)!,
        Languages = Cut(input.Languages, 160)!, Bio = Cut(input.Bio, 1200)!,
        VerificationStatus = "Pending", Available = true, CreatedUtc = DateTime.UtcNow
    });
    await db.SaveChangesAsync();
    return Results.Ok(new { message = "Application submitted. Your professional account is pending administrator verification.", verificationStatus = "Pending" });
}).RequireRateLimiting("auth");

app.MapGet("/api/professionals", async (AppDb db) =>
    await db.ProfessionalProfiles.Where(p => p.VerificationStatus == "Approved" && p.Available)
        .Select(p => new { p.Id, name = p.User!.DisplayName, p.ProfessionalTitle, p.Specialty,
            p.Qualifications, p.Location, p.Languages, p.Bio, p.VerificationStatus })
        .ToListAsync());

app.MapGet("/api/professional/profile", async (ClaimsPrincipal principal, UserManager<AppUser> users, AppDb db) =>
{
    if (!principal.IsInRole("Professional")) return Results.Forbid();
    var user = await users.GetUserAsync(principal); if (user is null) return Results.Unauthorized();
    var profile = await db.ProfessionalProfiles.FirstOrDefaultAsync(p => p.UserId == user.Id);
    if (profile is null) return Results.NotFound();
    return Results.Ok(new { profile.Id, user.DisplayName, user.Email, profile.ProfessionalTitle, profile.Specialty,
        profile.Qualifications, profile.LicenseNumber, profile.Location, profile.Languages, profile.Bio,
        profile.VerificationStatus, profile.Available });
});

app.MapPatch("/api/professional/availability", async (AvailabilityIn input, ClaimsPrincipal principal,
    UserManager<AppUser> users, AppDb db) =>
{
    if (!principal.IsInRole("Professional")) return Results.Forbid();
    var user = await users.GetUserAsync(principal); if (user is null) return Results.Unauthorized();
    var profile = await db.ProfessionalProfiles.FirstOrDefaultAsync(p => p.UserId == user.Id);
    if (profile is null) return Results.NotFound();
    profile.Available = input.Available; await db.SaveChangesAsync();
    return Results.Ok(new { profile.Available });
});

app.MapGet("/api/professional/referrals", async (ClaimsPrincipal principal, UserManager<AppUser> users, AppDb db) =>
{
    if (!principal.IsInRole("Professional")) return Results.Forbid();
    var user = await users.GetUserAsync(principal); if (user is null) return Results.Unauthorized();
    var profile = await db.ProfessionalProfiles.FirstOrDefaultAsync(p => p.UserId == user.Id);
    if (profile is null || profile.VerificationStatus != "Approved") return Results.Forbid();
    return Results.Ok(await db.Referrals.Where(r => r.AssignedProfessionalUserId == user.Id)
        .OrderByDescending(r => r.Created).Select(r => new { r.Id, r.Reason, r.Status, r.Created,
            preferredName = r.Name, contactPreference = r.Contact }).ToListAsync());
});

app.MapPost("/api/professional/referrals/{id:int}/respond", async (int id, ReferralResponseIn input,
    ClaimsPrincipal principal, UserManager<AppUser> users, AppDb db) =>
{
    if (!principal.IsInRole("Professional")) return Results.Forbid();
    var user = await users.GetUserAsync(principal); if (user is null) return Results.Unauthorized();
    var profile = await db.ProfessionalProfiles.FirstOrDefaultAsync(p => p.UserId == user.Id);
    if (profile is null || profile.VerificationStatus != "Approved") return Results.Forbid();
    var referral = await db.Referrals.FirstOrDefaultAsync(r => r.Id == id && r.AssignedProfessionalUserId == user.Id);
    if (referral is null) return Results.NotFound();
    if (referral.Status != "Pending") return Results.BadRequest(new { error = "This referral has already been actioned." });
    if (input.Accept)
    {
        referral.Status = "Accepted";
        var conversation = new ChatConversation { ReferralId = referral.Id, UserId = referral.UserId!,
            ProfessionalUserId = user.Id, Status = "Active", CreatedUtc = DateTime.UtcNow, UpdatedUtc = DateTime.UtcNow };
        db.ChatConversations.Add(conversation);
    }
    else referral.Status = "Declined";
    await db.SaveChangesAsync();
    return Results.Ok(new { referral.Status, message = input.Accept ? "Referral accepted. A private chat is now available." : "Referral declined." });
});

app.MapGet("/api/my/referrals", async (ClaimsPrincipal principal, UserManager<AppUser> users, AppDb db) =>
{
    var user = await users.GetUserAsync(principal); if (user is null) return Results.Unauthorized();
    return Results.Ok(await db.Referrals.Where(r => r.UserId == user.Id).OrderByDescending(r => r.Created)
        .Select(r => new { r.Id, r.Reason, r.Status, r.Created,
            specialist = db.ProfessionalProfiles.Where(p => p.UserId == r.AssignedProfessionalUserId)
                .Select(p => p.User!.DisplayName).FirstOrDefault(),
            conversationId = db.ChatConversations.Where(c => c.ReferralId == r.Id).Select(c => (int?)c.Id).FirstOrDefault() })
        .ToListAsync());
});

app.MapGet("/api/chat/conversations", async (ClaimsPrincipal principal, UserManager<AppUser> users, AppDb db) =>
{
    var user = await users.GetUserAsync(principal); if (user is null) return Results.Unauthorized();
    return Results.Ok(await db.ChatConversations.Where(c => c.UserId == user.Id || c.ProfessionalUserId == user.Id)
        .OrderByDescending(c => c.UpdatedUtc).Select(c => new { c.Id, c.Status, c.UpdatedUtc,
            otherParty = c.UserId == user.Id
                ? db.Users.Where(u => u.Id == c.ProfessionalUserId).Select(u => u.DisplayName).FirstOrDefault()
                : db.Users.Where(u => u.Id == c.UserId).Select(u => u.DisplayName).FirstOrDefault(),
            referralId = c.ReferralId }).ToListAsync());
});

app.MapGet("/api/chat/settings", async (ClaimsPrincipal principal, UserManager<AppUser> users,
    ChatSettingsService settingsService, CancellationToken cancellationToken) =>
{
    var user = await users.GetUserAsync(principal); if (user is null) return Results.Unauthorized();
    return Results.Ok(await settingsService.GetAsync(user.Id, cancellationToken));
});

app.MapPut("/api/chat/settings", async (ChatSettingsIn input, ClaimsPrincipal principal,
    UserManager<AppUser> users, ChatSettingsService settingsService, CancellationToken cancellationToken) =>
{
    var user = await users.GetUserAsync(principal); if (user is null) return Results.Unauthorized();
    return Results.Ok(await settingsService.UpdateAsync(user.Id, input, cancellationToken));
});

app.MapGet("/api/chat/notifications", async (DateTimeOffset? sinceUtc, ClaimsPrincipal principal,
    UserManager<AppUser> users, AppDb db) =>
{
    var user = await users.GetUserAsync(principal); if (user is null) return Results.Unauthorized();
    var checkedAtUtc = DateTimeOffset.UtcNow;
    if (!sinceUtc.HasValue)
        return Results.Ok(new { checkedAtUtc, messages = Array.Empty<object>() });

    var messages = await db.ChatMessages.AsNoTracking()
        .Where(m => m.SenderUserId != user.Id &&
            m.CreatedUtc > sinceUtc.Value.UtcDateTime &&
            m.CreatedUtc <= checkedAtUtc.UtcDateTime &&
            db.ChatConversations.Any(c => c.Id == m.ConversationId &&
                (c.UserId == user.Id || c.ProfessionalUserId == user.Id)))
        .OrderBy(m => m.CreatedUtc)
        .Select(m => new { m.Id, m.ConversationId, m.CreatedUtc })
        .ToListAsync();

    return Results.Ok(new { checkedAtUtc, messages });
});

// Clients heartbeat while active; presence expires after 60 seconds without a heartbeat.
app.MapPut("/api/chat/presence", async (ClaimsPrincipal principal, UserManager<AppUser> users, AppDb db) =>
{
    var user = await users.GetUserAsync(principal); if (user is null) return Results.Unauthorized();
    var now = DateTimeOffset.UtcNow;
    var presence = await db.UserChatPresence.FindAsync(user.Id);
    if (presence is null)
    {
        db.UserChatPresence.Add(new UserChatPresence { UserId = user.Id, LastSeenUtc = now });
    }
    else
    {
        presence.LastSeenUtc = now;
    }

    await db.SaveChangesAsync();
    return Results.Ok(new { lastSeenUtc = now });
});

app.MapGet("/api/chat/conversations/{id:int}/presence", async (int id, ClaimsPrincipal principal,
    UserManager<AppUser> users, AppDb db, ChatConversationAccessService conversationAccess,
    CancellationToken cancellationToken) =>
{
    var user = await users.GetUserAsync(principal); if (user is null) return Results.Unauthorized();
    var conversation = await conversationAccess.FindParticipantAsync(id, user.Id, cancellationToken);
    if (conversation is null) return Results.NotFound();

    var peerId = conversation.UserId == user.Id ? conversation.ProfessionalUserId : conversation.UserId;
    var settings = await db.UserChatSettings.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == peerId);
    var presence = await db.UserChatPresence.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == peerId);
    var isActuallyOnline = presence is not null &&
        presence.LastSeenUtc >= DateTimeOffset.UtcNow.AddSeconds(-60);
    var showOnlineStatus = settings?.ShowOnlineStatus ?? true;
    var showLastSeen = settings?.ShowLastSeen ?? true;
    var isOnline = isActuallyOnline && showOnlineStatus;

    return Results.Ok(new
    {
        isOnline,
        lastSeenUtc = !isActuallyOnline && showLastSeen ? presence?.LastSeenUtc : null,
        statusHidden = isActuallyOnline ? !showOnlineStatus : !showLastSeen
    });
});

// E2EE public-key registration. Private keys never leave the user's browser.
app.MapPut("/api/chat/keys", async (ChatPublicKeyIn input, ClaimsPrincipal principal, UserManager<AppUser> users, AppDb db) =>
{
    var user = await users.GetUserAsync(principal); if (user is null) return Results.Unauthorized();
    if (string.IsNullOrWhiteSpace(input.PublicKey) || input.PublicKey.Length > 3000 ||
        string.IsNullOrWhiteSpace(input.Fingerprint) || input.Fingerprint.Length > 128)
        return Results.BadRequest(new { error = "The public encryption key is invalid." });
    var existing = await db.UserEncryptionKeys.FindAsync(user.Id);
    if (existing is not null && existing.PublicKey != input.PublicKey)
        return Results.Conflict(new { error = "An encryption identity already exists for this account. Use the original browser profile; key migration and recovery are not enabled in this prototype." });
    if (existing is null)
    {
        db.UserEncryptionKeys.Add(new UserEncryptionKey { UserId = user.Id, PublicKey = input.PublicKey,
            Fingerprint = input.Fingerprint, CreatedUtc = DateTime.UtcNow });
        await db.SaveChangesAsync();
    }
    return Results.Ok(new { fingerprint = existing?.Fingerprint ?? input.Fingerprint });
});

app.MapGet("/api/chat/conversations/{id:int}/keys", async (int id, ClaimsPrincipal principal,
    UserManager<AppUser> users, AppDb db, ChatConversationAccessService conversationAccess,
    CancellationToken cancellationToken) =>
{
    var user = await users.GetUserAsync(principal); if (user is null) return Results.Unauthorized();
    var conversation = await conversationAccess.FindParticipantAsync(id, user.Id, cancellationToken);
    if (conversation is null) return Results.NotFound();
    var peerId = conversation.UserId == user.Id ? conversation.ProfessionalUserId : conversation.UserId;
    var own = await db.UserEncryptionKeys.FindAsync(user.Id);
    var peer = await db.UserEncryptionKeys.FindAsync(peerId);
    return Results.Ok(new { ownPublicKey = own?.PublicKey, ownFingerprint = own?.Fingerprint,
        peerPublicKey = peer?.PublicKey, peerFingerprint = peer?.Fingerprint,
        peerName = await db.Users.Where(u => u.Id == peerId).Select(u => u.DisplayName).FirstOrDefaultAsync() });
});

app.MapGet("/api/chat/conversations/{id:int}/messages", async (int id, ClaimsPrincipal principal,
    UserManager<AppUser> users, AppDb db, ChatConversationAccessService conversationAccess,
    CancellationToken cancellationToken) =>
{
    var user = await users.GetUserAsync(principal); if (user is null) return Results.Unauthorized();
    var conversation = await conversationAccess.FindParticipantAsync(id, user.Id, cancellationToken);
    if (conversation is null) return Results.NotFound();
    return Results.Ok(await db.ChatMessages.Where(m => m.ConversationId == id).OrderBy(m => m.Id)
        .Select(m => new { m.Id, m.SenderUserId, m.Body, m.Iv, m.EncryptionVersion, m.CreatedUtc, isMine = m.SenderUserId == user.Id }).ToListAsync());
});

app.MapPost("/api/chat/conversations/{id:int}/messages", async (int id, ChatMessageIn input,
    ClaimsPrincipal principal, UserManager<AppUser> users, AppDb db,
    ChatConversationAccessService conversationAccess, CancellationToken cancellationToken) =>
{
    var user = await users.GetUserAsync(principal); if (user is null) return Results.Unauthorized();
    var conversation = await conversationAccess.FindParticipantAsync(id, user.Id, cancellationToken);
    if (conversation is null) return Results.NotFound();
    if (conversation.Status != "Active") return Results.BadRequest(new { error = "This conversation is closed." });
    if (input.EncryptionVersion != 1 || string.IsNullOrWhiteSpace(input.Body) || input.Body.Length > 12000 ||
        string.IsNullOrWhiteSpace(input.Iv) || input.Iv.Length > 64)
        return Results.BadRequest(new { error = "Only version 1 encrypted messages are accepted. Message content must be encrypted in your browser." });
    if (!await db.UserEncryptionKeys.AnyAsync(k => k.UserId == user.Id) ||
        !await db.UserEncryptionKeys.AnyAsync(k => k.UserId == (conversation.UserId == user.Id ? conversation.ProfessionalUserId : conversation.UserId)))
        return Results.Conflict(new { error = "Both participants must set up encryption before messaging." });
    var message = new ChatMessage { ConversationId = id, SenderUserId = user.Id,
        Body = input.Body, Iv = input.Iv, EncryptionVersion = 1, CreatedUtc = DateTime.UtcNow };
    db.ChatMessages.Add(message); conversation.UpdatedUtc = DateTime.UtcNow; await db.SaveChangesAsync();
    return Results.Ok(new { message.Id, message.CreatedUtc, message.EncryptionVersion });
});

app.MapPost("/api/chat/conversations/{id:int}/close", async (int id, ClaimsPrincipal principal,
    UserManager<AppUser> users, AppDb db, ChatConversationAccessService conversationAccess,
    CancellationToken cancellationToken) =>
{
    var user = await users.GetUserAsync(principal); if (user is null) return Results.Unauthorized();
    var conversation = await conversationAccess.FindParticipantAsync(id, user.Id, cancellationToken);
    if (conversation is null) return Results.NotFound();
    conversation.Status = "Closed"; conversation.UpdatedUtc = DateTime.UtcNow; await db.SaveChangesAsync();
    return Results.Ok(new { conversation.Status });
});

// A user may explicitly disclose a selected decrypted message to safeguarding staff.
// Ordinary E2EE messages remain ciphertext and are not available to administrators.
app.MapPost("/api/safety/reports", async (SafetyReportIn input, ClaimsPrincipal principal,
    UserManager<AppUser> users, AppDb db, ChatConversationAccessService conversationAccess,
    CancellationToken cancellationToken) =>
{
    var user = await users.GetUserAsync(principal); if (user is null) return Results.Unauthorized();
    if (!input.Consent || string.IsNullOrWhiteSpace(input.SharedContent) || input.SharedContent.Length > 4000 ||
        string.IsNullOrWhiteSpace(input.Reason) || input.Reason.Trim().Length > 500 ||
        string.IsNullOrWhiteSpace(input.Category) || input.Category.Trim().Length > 80)
        return Results.BadRequest(new { error = "Select a category, explain the concern and explicitly consent to sharing the selected message." });
    var conversation = await conversationAccess.FindParticipantAsync(
        input.ConversationId, user.Id, cancellationToken);
    if (conversation is null) return Results.NotFound();
    var message = await db.ChatMessages.FirstOrDefaultAsync(m => m.Id == input.MessageId && m.ConversationId == input.ConversationId);
    if (message is null) return Results.NotFound();
    var report = new SafetyReport { ReporterUserId = user.Id, ConversationId = input.ConversationId,
        MessageId = input.MessageId, Category = input.Category.Trim(), SharedContent = input.SharedContent,
        Reason = input.Reason.Trim(), Status = "Open", CreatedUtc = DateTime.UtcNow };
    db.SafetyReports.Add(report); await db.SaveChangesAsync();
    return Results.Ok(new { report.Id, message = "Your selected message was shared with the authorised safeguarding team for review. This is not an emergency response service." });
});

app.MapGet("/api/admin/safety-reports", async (AppDb db) =>
    await db.SafetyReports.OrderByDescending(r => r.CreatedUtc).Select(r => new { r.Id, r.ReporterUserId,
        r.ConversationId, r.MessageId, r.Category, r.SharedContent, r.Reason, r.Status, r.CreatedUtc,
        r.ReviewedByUserId, r.ReviewedUtc }).ToListAsync());

app.MapPatch("/api/admin/safety-reports/{id:long}", async (long id, SafetyReportUpdate input,
    ClaimsPrincipal principal, UserManager<AppUser> users, AppDb db) =>
{
    var report = await db.SafetyReports.FindAsync(id); if (report is null) return Results.NotFound();
    if (input.Status is not ("Open" or "Reviewed" or "Referred" or "Resolved"))
        return Results.BadRequest(new { error = "Choose Open, Reviewed, Referred or Resolved." });
    var reviewer = await users.GetUserAsync(principal); if (reviewer is null) return Results.Unauthorized();
    report.Status = input.Status; report.ReviewedByUserId = reviewer.Id; report.ReviewedUtc = DateTime.UtcNow;
    await db.SaveChangesAsync(); return Results.Ok(new { report.Id, report.Status, report.ReviewedUtc });
});

app.MapGet("/api/admin/professionals", async (AppDb db) =>
    await db.ProfessionalProfiles.OrderBy(p => p.CreatedUtc).Select(p => new { p.Id,
        name = p.User!.DisplayName, email = p.User.Email, p.ProfessionalTitle, p.Specialty,
        p.Qualifications, p.LicenseNumber, p.Location, p.Languages, p.Bio,
        p.VerificationStatus, p.CreatedUtc }).ToListAsync());

app.MapPatch("/api/admin/professionals/{id:int}/verification", async (int id, VerificationIn input, AppDb db) =>
{
    var profile = await db.ProfessionalProfiles.FindAsync(id); if (profile is null) return Results.NotFound();
    if (input.Status is not ("Approved" or "Rejected" or "Pending"))
        return Results.BadRequest(new { error = "Choose Approved, Rejected or Pending." });
    profile.VerificationStatus = input.Status; await db.SaveChangesAsync();
    return Results.Ok(new { profile.Id, profile.VerificationStatus });
});

// --------------------------------------------------
// MINDSPACE INSIGHTS: ADMIN
// --------------------------------------------------

app.MapGet("/api/admin/reports", async (AppDb db) =>
    await db.Reports.OrderByDescending(x => x.Created)
        .Select(x => new { x.Id, x.CircleId, x.PostId, x.Nickname, x.Reason, x.Status, x.Created,
            postNickname = db.Posts.Where(p => p.Id == x.PostId).Select(p => p.Nickname).FirstOrDefault(),
            postContent = db.Posts.Where(p => p.Id == x.PostId).Select(p => p.Body).FirstOrDefault() })
        .ToListAsync()
);

app.MapPatch("/api/admin/reports/{id:int}",
    async (int id, ReportUpdate input, AppDb db) =>
{
    var report = await db.Reports.FindAsync(id);

    if (report is null)
    {
        return Results.NotFound();
    }

    if (input.Status is not ("Open" or "Reviewed" or "Resolved"))
    {
        return Results.BadRequest(new { error = "Choose Open, Reviewed or Resolved." });
    }

    report.Status = input.Status;

    if (input.HidePostId.HasValue)
    {
        var post = await db.Posts.FindAsync(input.HidePostId.Value);

        // A moderator may only hide a post belonging to the circle attached
        // to the report being reviewed.
        if (post is null || post.CircleId != report.CircleId || (report.PostId.HasValue && report.PostId.Value != post.Id))
        {
            return Results.BadRequest(new { error = "The selected post does not belong to this report's circle." });
        }

        post.Hidden = true;
    }

    await db.SaveChangesAsync();

    return Results.Ok(new { report.Id, report.CircleId, report.Nickname, report.Reason, report.Status, report.Created });
});

app.MapGet("/api/admin/insights", async (AppDb db) => new
{
    checkIns = await db.Moods.CountAsync(),
    assessments = await db.Assessments.CountAsync(),
    members = await db.Members.CountAsync(x => x.Status == "Active"),
    waitlist = await db.Members.CountAsync(x => x.Status == "Waitlisted"),
    referrals = await db.Referrals.CountAsync(),
    openReports = await db.Reports.CountAsync(x => x.Status == "Open"),

    moods = await db.Moods
        .GroupBy(x => x.Mood)
        // Suppress small groups to reduce the risk of exposing an individual's
        // mood through aggregate reporting.
        .Where(g => g.Count() >= 5)
        .Select(g => new
        {
            mood = g.Key,
            count = g.Count()
        })
        .ToListAsync(),

    circleCounts = await db.Circles
        .Select(c => new
        {
            name = c.Name,
            members = db.Members.Count(
                m => m.CircleId == c.Id && m.Status == "Active"
            )
        })
        .ToListAsync()
});

// --------------------------------------------------
// APPLICATION FALLBACK
// --------------------------------------------------

app.MapFallbackToFile("index.html");

app.Run();

// --------------------------------------------------
// HELPER METHODS
// --------------------------------------------------

static string? Cut(string? value, int maxLength)
{
    if (string.IsNullOrWhiteSpace(value))
    {
        return null;
    }

    value = value.Trim();

    return value[..Math.Min(value.Length, maxLength)];
}

// --------------------------------------------------
// SAFE SQLITE SCHEMA EXTENSION
// --------------------------------------------------
// INITIAL SEED DATA
// --------------------------------------------------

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

// --------------------------------------------------
// DATABASE CONTEXTS
// --------------------------------------------------

class AppDb(DbContextOptions<AppDb> options) : IdentityDbContext<AppUser>(options)
{
    public DbSet<MoodEntry> Moods => Set<MoodEntry>();
    public DbSet<Resource> Resources => Set<Resource>();
    public DbSet<Assessment> Assessments => Set<Assessment>();
    public DbSet<Circle> Circles => Set<Circle>();
    public DbSet<Member> Members => Set<Member>();
    public DbSet<CirclePost> Posts => Set<CirclePost>();
    public DbSet<Professional> Professionals => Set<Professional>();
    public DbSet<Referral> Referrals => Set<Referral>();
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<ProfessionalProfile> ProfessionalProfiles => Set<ProfessionalProfile>();
    public DbSet<ChatConversation> ChatConversations => Set<ChatConversation>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<UserEncryptionKey> UserEncryptionKeys => Set<UserEncryptionKey>();
    public DbSet<UserChatPresence> UserChatPresence => Set<UserChatPresence>();
    public DbSet<UserChatSettings> UserChatSettings => Set<UserChatSettings>();
    public DbSet<SafetyReport> SafetyReports => Set<SafetyReport>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<Referral>().Property(x => x.AssignedProfessionalUserId);
        modelBuilder.Entity<ProfessionalProfile>().ToTable("ProfessionalProfiles");
        modelBuilder.Entity<ChatConversation>().ToTable("ChatConversations");
        modelBuilder.Entity<ChatMessage>().ToTable("ChatMessages");
        modelBuilder.Entity<UserEncryptionKey>().ToTable("UserEncryptionKeys").HasKey(x => x.UserId);
        modelBuilder.Entity<UserChatPresence>().ToTable("UserChatPresence").HasKey(x => x.UserId);
        modelBuilder.Entity<UserChatSettings>().ToTable("UserChatSettings").HasKey(x => x.UserId);
        modelBuilder.Entity<SafetyReport>().ToTable("SafetyReports");

        var professionalProfiles = modelBuilder.Entity<ProfessionalProfile>();
        professionalProfiles.Property(x => x.ProfessionalTitle).HasMaxLength(100);
        professionalProfiles.Property(x => x.Specialty).HasMaxLength(160);
        professionalProfiles.Property(x => x.Qualifications).HasMaxLength(500);
        professionalProfiles.Property(x => x.LicenseNumber).HasMaxLength(120);
        professionalProfiles.Property(x => x.Location).HasMaxLength(120);
        professionalProfiles.Property(x => x.Languages).HasMaxLength(160);
        professionalProfiles.Property(x => x.Bio).HasMaxLength(1200);
        professionalProfiles.Property(x => x.VerificationStatus).HasMaxLength(30).HasDefaultValue("Pending");
        professionalProfiles.Property(x => x.Available).HasDefaultValue(true);
        professionalProfiles.HasIndex(x => x.UserId).IsUnique()
            .HasDatabaseName("ProfessionalProfiles_UserId_key");
        professionalProfiles.HasIndex(x => x.VerificationStatus);
        professionalProfiles.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("ProfessionalProfiles_UserId_fkey");

        var conversations = modelBuilder.Entity<ChatConversation>();
        conversations.Property(x => x.Status).HasMaxLength(24).HasDefaultValue("Active");
        conversations.HasIndex(x => x.ReferralId).IsUnique()
            .HasDatabaseName("ChatConversations_ReferralId_key");
        conversations.HasIndex(x => x.UserId);
        conversations.HasIndex(x => x.ProfessionalUserId);
        conversations.HasOne<Referral>().WithMany().HasForeignKey(x => x.ReferralId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("ChatConversations_ReferralId_fkey");
        conversations.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("ChatConversations_UserId_fkey");
        conversations.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ProfessionalUserId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("ChatConversations_ProfessionalUserId_fkey");

        var messages = modelBuilder.Entity<ChatMessage>();
        messages.Property(x => x.Body).HasColumnType("text");
        messages.Property(x => x.Iv).HasMaxLength(64);
        messages.Property(x => x.EncryptionVersion).HasDefaultValue(0);
        messages.HasIndex(x => new { x.ConversationId, x.Id })
            .HasDatabaseName("IX_ChatMessages_ConversationId_Id");
        messages.HasIndex(x => new { x.CreatedUtc, x.Id })
            .HasDatabaseName("IX_ChatMessages_CreatedUtc_Id");
        messages.HasOne<ChatConversation>().WithMany().HasForeignKey(x => x.ConversationId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("ChatMessages_ConversationId_fkey");
        messages.HasOne<AppUser>().WithMany().HasForeignKey(x => x.SenderUserId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("ChatMessages_SenderUserId_fkey");

        var encryptionKeys = modelBuilder.Entity<UserEncryptionKey>();
        encryptionKeys.Property(x => x.Fingerprint).HasMaxLength(128);
        encryptionKeys.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("UserEncryptionKeys_UserId_fkey");

        modelBuilder.Entity<UserChatPresence>().HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("UserChatPresence_UserId_fkey");
        modelBuilder.Entity<UserChatSettings>().HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("UserChatSettings_UserId_fkey");

        modelBuilder.Entity<UserChatSettings>(settings =>
        {
            settings.Property(x => x.ShowOnlineStatus).HasDefaultValue(true);
            settings.Property(x => x.ShowLastSeen).HasDefaultValue(true);
            settings.Property(x => x.NotificationsEnabled).HasDefaultValue(false);
        });

        var safetyReports = modelBuilder.Entity<SafetyReport>();
        safetyReports.Property(x => x.Category).HasMaxLength(80);
        safetyReports.Property(x => x.Reason).HasMaxLength(500);
        safetyReports.Property(x => x.Status).HasMaxLength(24).HasDefaultValue("Open");
        safetyReports.HasIndex(x => new { x.Status, x.CreatedUtc });
        safetyReports.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ReporterUserId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("SafetyReports_ReporterUserId_fkey");
        safetyReports.HasOne<ChatConversation>().WithMany().HasForeignKey(x => x.ConversationId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("SafetyReports_ConversationId_fkey");
        safetyReports.HasOne<ChatMessage>().WithMany().HasForeignKey(x => x.MessageId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("SafetyReports_MessageId_fkey");
    }
}


// --------------------------------------------------
// DATABASE MODELS
// --------------------------------------------------

class AppUser : IdentityUser
{
    public string DisplayName { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
}

class MoodEntry
{
    public int Id { get; set; }
    public string? UserId { get; set; }
    public string Mood { get; set; } = "";
    public int Score { get; set; }
    public string? Note { get; set; }
    public DateTime Created { get; set; }
}

class Resource
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string Category { get; set; } = "";
    public string Language { get; set; } = "";
    public string Body { get; set; } = "";
    public string Duration { get; set; } = "";
}

class Assessment
{
    public int Id { get; set; }
    public string? UserId { get; set; }
    public int Score { get; set; }
    public string Interpretation { get; set; } = "";
    public DateTime Created { get; set; }
}

class Circle
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public string Description { get; set; } = "";
    public string Language { get; set; } = "";
    public int Capacity { get; set; }
    public bool IsOpen { get; set; } = true;
}

class Member
{
    public int Id { get; set; }
    public string? UserId { get; set; }
    public int CircleId { get; set; }
    public string Nickname { get; set; } = "";
    public string Status { get; set; } = "";
    public DateTime Consented { get; set; }
}

class CirclePost
{
    public int Id { get; set; }
    public string? UserId { get; set; }
    public int CircleId { get; set; }
    public string Nickname { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTime Created { get; set; }
    public bool Hidden { get; set; }
}

class Professional
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
    public string Specialty { get; set; } = "";
    public string Location { get; set; } = "";
    public string Languages { get; set; } = "";
    public string Verification { get; set; } = "";
}

class Referral
{
    public int Id { get; set; }
    public string? UserId { get; set; }
    public int? ProfessionalId { get; set; }
    public string? AssignedProfessionalUserId { get; set; }
    public string? Name { get; set; }
    public string Contact { get; set; } = "";
    public string Reason { get; set; } = "";
    public bool Consent { get; set; }
    public string Status { get; set; } = "";
    public DateTime Created { get; set; }
}

class ProfessionalProfile
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public AppUser? User { get; set; }
    public string ProfessionalTitle { get; set; } = "";
    public string Specialty { get; set; } = "";
    public string Qualifications { get; set; } = "";
    public string? LicenseNumber { get; set; }
    public string Location { get; set; } = "";
    public string Languages { get; set; } = "";
    public string Bio { get; set; } = "";
    public string VerificationStatus { get; set; } = "Pending";
    public bool Available { get; set; } = true;
    public DateTime CreatedUtc { get; set; }
}

class ChatConversation
{
    public int Id { get; set; }
    public int ReferralId { get; set; }
    public string UserId { get; set; } = "";
    public string ProfessionalUserId { get; set; } = "";
    public string Status { get; set; } = "Active";
    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
}

class ChatMessage
{
    public long Id { get; set; }
    public int ConversationId { get; set; }
    public string SenderUserId { get; set; } = "";
    public string Body { get; set; } = ""; // Ciphertext for EncryptionVersion 1; legacy rows remain plaintext.
    public string? Iv { get; set; }
    public int EncryptionVersion { get; set; }
    public DateTime CreatedUtc { get; set; }
}

class UserEncryptionKey
{
    public string UserId { get; set; } = "";
    public string PublicKey { get; set; } = "";
    public string Fingerprint { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
}

class UserChatPresence
{
    public string UserId { get; set; } = "";
    public DateTimeOffset LastSeenUtc { get; set; }
}

class UserChatSettings
{
    public string UserId { get; set; } = "";
    public bool ShowOnlineStatus { get; set; } = true;
    public bool ShowLastSeen { get; set; } = true;
    public bool NotificationsEnabled { get; set; }
}

class SafetyReport
{
    public long Id { get; set; }
    public string ReporterUserId { get; set; } = "";
    public int ConversationId { get; set; }
    public long MessageId { get; set; }
    public string Category { get; set; } = "";
    public string SharedContent { get; set; } = "";
    public string Reason { get; set; } = "";
    public string Status { get; set; } = "Open";
    public DateTime CreatedUtc { get; set; }
    public string? ReviewedByUserId { get; set; }
    public DateTime? ReviewedUtc { get; set; }
}

class Report
{
    public int Id { get; set; }
    public string? UserId { get; set; }
    public int CircleId { get; set; }
    public int? PostId { get; set; }
    public string Nickname { get; set; } = "";
    public string Reason { get; set; } = "";
    public string Status { get; set; } = "";
    public DateTime Created { get; set; }
}

// --------------------------------------------------
// REQUEST MODELS
// --------------------------------------------------

record MoodIn(int Score, string Mood, string? Note);
record LeaveIn(string Nickname);
record AssessmentIn(int[] Answers);
record JoinIn(string Nickname, bool AcceptedRules, bool AcceptedPrivacy);
record PostIn(string Nickname, string Body);
record ReportIn(string? Nickname, string? Reason, int? PostId);
record ReferralIn(
    int? ProfessionalId,
    string? Name,
    string Contact,
    string Reason,
    bool Consent
);
record ReportUpdate(string Status, int? HidePostId);

record RegisterIn(string DisplayName, string Email, string Password);
record LoginIn(string Email, string Password);
record ProfessionalRegisterIn(string DisplayName, string Email, string Password, string ProfessionalTitle,
    string Specialty, string Qualifications, string? LicenseNumber, string Location, string Languages, string Bio);
record AvailabilityIn(bool Available);
record ReferralResponseIn(bool Accept);
record ChatMessageIn(string Body, string Iv, int EncryptionVersion);
record ChatPublicKeyIn(string PublicKey, string Fingerprint);
record ChatSettingsIn(bool ShowOnlineStatus, bool ShowLastSeen, bool NotificationsEnabled);
record CircleCreateIn(string Name, string Category, string Description, string Language, int Capacity);
record CircleManageIn(string? Name, string? Description, bool? IsOpen);
record SafetyReportIn(int ConversationId, long MessageId, string Category, string SharedContent, string Reason, bool Consent);
record SafetyReportUpdate(string Status);
record VerificationIn(string Status);


// Used by dotnet-ef to create the same PostgreSQL context at design time.
class AppDbFactory : Microsoft.EntityFrameworkCore.Design.IDesignTimeDbContextFactory<AppDb>
{
    public AppDb CreateDbContext(string[] args)
    {
        var cs = Environment.GetEnvironmentVariable("MINDSPACE_DB")
            ?? "Host=localhost;Port=5432;Database=mindspace;Username=mindspace_app;Password=CHANGE_ME";
        var options = new DbContextOptionsBuilder<AppDb>().UseNpgsql(cs).Options;
        return new AppDb(options);
    }
}

public partial class Program
{
}
