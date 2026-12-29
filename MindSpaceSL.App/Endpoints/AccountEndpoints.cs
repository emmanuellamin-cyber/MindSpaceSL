using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

internal static class AccountEndpoints
{
    public static void MapAccountEndpoints(this WebApplication app)
    {
        app.MapPost("/api/mobile/auth/register",
            async (RegisterIn input, UserManager<AppUser> users, SignInManager<AppUser> signIn) =>
            {
                if (string.IsNullOrWhiteSpace(input.Email) ||
                    string.IsNullOrWhiteSpace(input.DisplayName) ||
                    string.IsNullOrWhiteSpace(input.Password) ||
                    input.DisplayName.Trim().Length > 60 ||
                    input.Email.Trim().Length > 254)
                {
                    return Results.BadRequest(new { error = "Enter a valid name, email and password." });
                }

                var email = input.Email.Trim();
                var user = new AppUser
                {
                    UserName = email,
                    Email = email,
                    DisplayName = input.DisplayName.Trim(),
                    CreatedUtc = DateTime.UtcNow
                };

                var result = await users.CreateAsync(user, input.Password);
                if (!result.Succeeded)
                {
                    return Results.BadRequest(new
                    {
                        error = string.Join(" ", result.Errors.Select(error => error.Description))
                    });
                }

                var roleResult = await users.AddToRoleAsync(user, "User");
                if (!roleResult.Succeeded)
                {
                    await users.DeleteAsync(user);
                    return Results.Problem(
                        "The account could not be assigned its default role. Please try again.");
                }

                signIn.AuthenticationScheme = IdentityConstants.BearerScheme;
                await signIn.SignInAsync(user, isPersistent: false);
                return Results.Empty;
            })
            .RequireRateLimiting("auth");

        app.MapPost("/api/mobile/auth/login",
            async (LoginIn input, SignInManager<AppUser> signIn) =>
            {
                if (string.IsNullOrWhiteSpace(input.Email) ||
                    string.IsNullOrWhiteSpace(input.Password))
                {
                    return Results.Unauthorized();
                }

                signIn.AuthenticationScheme = IdentityConstants.BearerScheme;
                var result = await signIn.PasswordSignInAsync(
                    input.Email.Trim(),
                    input.Password,
                    isPersistent: false,
                    lockoutOnFailure: true);

                return result.Succeeded
                    ? Results.Empty
                    : Results.Unauthorized();
            })
            .RequireRateLimiting("auth");

        app.MapPost("/api/mobile/auth/refresh",
            async (
                MobileRefreshIn input,
                SignInManager<AppUser> signIn,
                IOptionsMonitor<BearerTokenOptions> bearerOptions,
                TimeProvider timeProvider) =>
            {
                var refreshTokenProtector = bearerOptions
                    .Get(IdentityConstants.BearerScheme)
                    .RefreshTokenProtector;
                var refreshTicket = refreshTokenProtector.Unprotect(input.RefreshToken);

                if (refreshTicket?.Properties?.ExpiresUtc is not { } expiresUtc ||
                    timeProvider.GetUtcNow() >= expiresUtc ||
                    await signIn.ValidateSecurityStampAsync(refreshTicket.Principal) is not AppUser user)
                {
                    return Results.Unauthorized();
                }

                var principal = await signIn.CreateUserPrincipalAsync(user);
                return Results.SignIn(
                    principal,
                    authenticationScheme: IdentityConstants.BearerScheme);
            })
            .RequireRateLimiting("auth");

        app.MapPatch("/api/auth/profile",
            async (
                ProfileUpdateIn input,
                ClaimsPrincipal principal,
                UserManager<AppUser> users,
                CancellationToken cancellationToken) =>
            {
                var displayName = input.DisplayName?.Trim();
                if (string.IsNullOrWhiteSpace(displayName) || displayName.Length > 60)
                {
                    return Results.BadRequest(new
                    {
                        error = "Display name must contain between 1 and 60 characters."
                    });
                }

                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();

                user.DisplayName = displayName;
                var result = await users.UpdateAsync(user);
                if (!result.Succeeded)
                {
                    return Results.BadRequest(new
                    {
                        error = string.Join(" ", result.Errors.Select(error => error.Description))
                    });
                }

                return Results.Ok(new { user.Id, user.Email, user.DisplayName });
            });
    }
}
