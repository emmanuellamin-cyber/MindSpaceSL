using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace MindSpaceSL.IntegrationTests;

public sealed class ApiAuthorizationTests
{
    [Fact]
    public async Task ChatSettingsRequireAuthentication()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/chat/settings");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task RegisteredUserCanReadAndUpdateChatSettings()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Origin", "http://localhost");

        var registration = await client.PostAsJsonAsync("/api/auth/register", new
        {
            displayName = "Test User",
            email = "chat-settings@example.test",
            password = "Test@Password123"
        });
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);

        var defaults = await client.GetFromJsonAsync<ChatSettings>("/api/chat/settings");
        Assert.Equal(new ChatSettings(true, true, false), defaults);

        var update = await client.PutAsJsonAsync("/api/chat/settings", new ChatSettings(false, false, true));
        Assert.True(update.StatusCode == HttpStatusCode.OK,
            $"Expected a successful settings update, received {(int)update.StatusCode}: {await update.Content.ReadAsStringAsync()}");

        var saved = await client.GetFromJsonAsync<ChatSettings>("/api/chat/settings");
        Assert.Equal(new ChatSettings(false, false, true), saved);
    }

    [Fact]
    public async Task ChatSettingsAreIsolatedBetweenUsers()
    {
        using var factory = new TestApplicationFactory();
        using var firstClient = factory.CreateClient();
        firstClient.DefaultRequestHeaders.Add("Origin", "http://localhost");

        var firstRegistration = await firstClient.PostAsJsonAsync("/api/auth/register", new
        {
            displayName = "First User",
            email = "first-chat-settings@example.test",
            password = "Test@Password123"
        });
        Assert.Equal(HttpStatusCode.OK, firstRegistration.StatusCode);

        var update = await firstClient.PutAsJsonAsync(
            "/api/chat/settings",
            new ChatSettings(false, false, true));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        using var secondClient = factory.CreateClient();
        secondClient.DefaultRequestHeaders.Add("Origin", "http://localhost");
        var secondRegistration = await secondClient.PostAsJsonAsync("/api/auth/register", new
        {
            displayName = "Second User",
            email = "second-chat-settings@example.test",
            password = "Test@Password123"
        });
        Assert.Equal(HttpStatusCode.OK, secondRegistration.StatusCode);

        var secondUserSettings = await secondClient.GetFromJsonAsync<ChatSettings>("/api/chat/settings");
        Assert.Equal(new ChatSettings(true, true, false), secondUserSettings);
    }

    [Fact]
    public async Task RegularUserCannotAccessProfessionalReferrals()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient();
        await RegisterUserAsync(client, "User", "regular-user@example.test");

        var response = await client.GetAsync("/api/professional/referrals");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ChatConversationMessagesAreHiddenFromNonParticipants()
    {
        using var factory = new TestApplicationFactory();
        using var ownerClient = factory.CreateClient();
        using var professionalClient = factory.CreateClient();
        using var outsiderClient = factory.CreateClient();

        var ownerId = await RegisterUserAsync(ownerClient, "Owner", "chat-owner@example.test");
        var professionalId = await RegisterUserAsync(
            professionalClient,
            "Professional",
            "chat-professional@example.test");
        await RegisterUserAsync(outsiderClient, "Outsider", "chat-outsider@example.test");

        int conversationId;
        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AppDb>();
            var referral = new Referral
            {
                UserId = ownerId,
                Contact = "Email",
                Reason = "Test referral",
                Consent = true,
                Status = "Accepted",
                Created = DateTime.UtcNow
            };
            database.Referrals.Add(referral);
            await database.SaveChangesAsync();

            var conversation = new ChatConversation
            {
                ReferralId = referral.Id,
                UserId = ownerId,
                ProfessionalUserId = professionalId,
                Status = "Active",
                CreatedUtc = DateTime.UtcNow,
                UpdatedUtc = DateTime.UtcNow
            };
            database.ChatConversations.Add(conversation);
            await database.SaveChangesAsync();
            conversationId = conversation.Id;
        }

        var ownerResponse = await ownerClient.GetAsync(
            $"/api/chat/conversations/{conversationId}/messages");
        var outsiderResponse = await outsiderClient.GetAsync(
            $"/api/chat/conversations/{conversationId}/messages");

        Assert.Equal(HttpStatusCode.OK, ownerResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, outsiderResponse.StatusCode);
    }

    [Fact]
    public async Task MyReferralsReturnsOnlyTheSignedInUsersRequests()
    {
        using var factory = new TestApplicationFactory();
        using var ownerClient = factory.CreateClient();
        using var otherClient = factory.CreateClient();

        var ownerId = await RegisterUserAsync(ownerClient, "Referral Owner", "referral-owner@example.test");
        var otherId = await RegisterUserAsync(otherClient, "Other User", "referral-other@example.test");

        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AppDb>();
            database.Referrals.AddRange(
                new Referral
                {
                    UserId = ownerId,
                    Contact = "Email",
                    Reason = "Owner request",
                    Consent = true,
                    Status = "Pending",
                    Created = DateTime.UtcNow
                },
                new Referral
                {
                    UserId = otherId,
                    Contact = "Email",
                    Reason = "Other request",
                    Consent = true,
                    Status = "Pending",
                    Created = DateTime.UtcNow
                });
            await database.SaveChangesAsync();
        }

        var referrals = await ownerClient.GetFromJsonAsync<ReferralSummary[]>("/api/my/referrals");

        Assert.NotNull(referrals);
        var referral = Assert.Single(referrals);
        Assert.Equal("Owner request", referral.Reason);
    }

    private static async Task<string> RegisterUserAsync(HttpClient client, string name, string email)
    {
        client.DefaultRequestHeaders.Add("Origin", "http://localhost");
        var response = await client.PostAsJsonAsync("/api/auth/register", new
        {
            displayName = name,
            email,
            password = "Test@Password123"
        });
        Assert.True(response.StatusCode == HttpStatusCode.OK,
            $"Expected registration to succeed, received {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");

        var registeredUser = await response.Content.ReadFromJsonAsync<RegisteredUser>();
        return registeredUser?.Id ?? throw new InvalidOperationException("Registration response did not include a user id.");
    }

    private sealed record ChatSettings(bool ShowOnlineStatus, bool ShowLastSeen, bool NotificationsEnabled);
    private sealed record RegisteredUser(string Id);
    private sealed record ReferralSummary(string Reason);

    private sealed class TestApplicationFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services =>
            {
                var databaseName = Guid.NewGuid().ToString();
                services.RemoveAll<AppDb>();
                services.RemoveAll<DbContextOptions<AppDb>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDb>>();
                services.AddDbContext<AppDb>(options =>
                    options.UseInMemoryDatabase(databaseName));
            });
        }
    }
}
