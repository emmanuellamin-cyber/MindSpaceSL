using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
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
    public async Task VersionedOpenApiDocumentIncludesApiRoutes()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient();

        using var document = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, document.StatusCode);

        using var json = JsonDocument.Parse(await document.Content.ReadAsStringAsync());
        Assert.Equal("v1", json.RootElement.GetProperty("info").GetProperty("version").GetString());
        var paths = json.RootElement.GetProperty("paths");
        Assert.True(paths.EnumerateObject().Count() >= 35);
        Assert.True(paths.TryGetProperty("/api/health", out _));
        Assert.True(paths.TryGetProperty("/api/auth/login", out _));
        Assert.True(paths.TryGetProperty("/api/mobile/auth/login", out _));
        Assert.True(paths.TryGetProperty("/api/auth/profile", out _));
        Assert.True(paths.TryGetProperty("/api/journals", out _));
        Assert.True(paths.TryGetProperty("/api/journals/{id}", out _));
        Assert.True(paths.TryGetProperty("/api/circles/{id}/join", out _));
        Assert.True(paths.TryGetProperty("/api/chat/settings", out _));
        Assert.True(paths.TryGetProperty("/api/admin/professionals", out _));
        Assert.True(paths.TryGetProperty("/api/admin/resources", out _));
    }

    [Fact]
    public async Task CrossOriginApiWritesAreRejected()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Origin", "https://attacker.example");

        var response = await client.PostAsJsonAsync("/api/auth/register", new
        {
            displayName = "Blocked User",
            email = "blocked-write@example.test",
            password = "Test@Password123"
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AndroidBearerTokenCanAuthenticateWithoutCookieOrOrigin()
    {
        using var factory = new TestApplicationFactory();
        using var registrationClient = factory.CreateClient();
        registrationClient.DefaultRequestHeaders.Add("Origin", "http://localhost");

        var registration = await registrationClient.PostAsJsonAsync("/api/auth/register", new
        {
            displayName = "Mobile User",
            email = "mobile-auth@example.test",
            password = "Test@Password123"
        });
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);

        using var mobileClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false
        });
        var login = await mobileClient.PostAsJsonAsync("/api/mobile/auth/login", new
        {
            email = "mobile-auth@example.test",
            password = "Test@Password123"
        });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        using var tokenResponse = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        var accessToken = tokenResponse.RootElement.GetProperty("accessToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(accessToken));
        Assert.False(string.IsNullOrWhiteSpace(
            tokenResponse.RootElement.GetProperty("refreshToken").GetString()));

        mobileClient.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
        var settings = await mobileClient.GetAsync("/api/chat/settings");
        Assert.Equal(HttpStatusCode.OK, settings.StatusCode);

        var refresh = await mobileClient.PostAsJsonAsync("/api/mobile/auth/refresh", new
        {
            refreshToken = tokenResponse.RootElement.GetProperty("refreshToken").GetString()
        });
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        using var refreshedTokens = JsonDocument.Parse(await refresh.Content.ReadAsStringAsync());
        Assert.False(string.IsNullOrWhiteSpace(
            refreshedTokens.RootElement.GetProperty("accessToken").GetString()));
    }

    [Fact]
    public async Task SignedInUserCanUpdateOwnProfile()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Origin", "http://localhost");

        var registration = await client.PostAsJsonAsync("/api/auth/register", new
        {
            displayName = "Original Name",
            email = "profile-update@example.test",
            password = "Test@Password123"
        });
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);

        var update = await client.PatchAsJsonAsync("/api/auth/profile", new
        {
            displayName = "Updated Name"
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var profile = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal("Updated Name", profile.GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task JournalEntriesArePrivateAndOwnerCanUpdateAndDelete()
    {
        using var factory = new TestApplicationFactory();
        using var ownerClient = factory.CreateClient();
        using var otherClient = factory.CreateClient();
        await RegisterUserAsync(ownerClient, "Journal Owner", "journal-owner@example.test");
        await RegisterUserAsync(otherClient, "Journal Reader", "journal-reader@example.test");

        var create = await ownerClient.PostAsJsonAsync("/api/journals", new
        {
            title = "A private note",
            body = "Fictional test journal entry."
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        using var created = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
        var entryId = created.RootElement.GetProperty("id").GetInt32();

        Assert.Equal(HttpStatusCode.NotFound,
            (await otherClient.GetAsync($"/api/journals/{entryId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await otherClient.PutAsJsonAsync($"/api/journals/{entryId}", new
            {
                title = "Unauthorized edit",
                body = "This must not overwrite the owner's note."
            })).StatusCode);
        var otherEntries = await otherClient.GetFromJsonAsync<JsonElement[]>("/api/journals");
        Assert.Empty(otherEntries!);

        var update = await ownerClient.PutAsJsonAsync($"/api/journals/{entryId}", new
        {
            title = "Updated private note",
            body = "Owner-only update."
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var delete = await ownerClient.DeleteAsync($"/api/journals/{entryId}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        var ownerEntries = await ownerClient.GetFromJsonAsync<JsonElement[]>("/api/journals");
        Assert.Empty(ownerEntries!);
    }

    [Fact]
    public async Task MobileBearerLoginRejectsInvalidCredentials()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false
        });

        var response = await client.PostAsJsonAsync("/api/mobile/auth/login", new
        {
            email = "missing@example.test",
            password = "Wrong@Password123"
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AndroidRegistrationReturnsBearerTokensWithoutCookie()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false
        });

        var response = await client.PostAsJsonAsync("/api/mobile/auth/register", new
        {
            displayName = "New Mobile User",
            email = "new-mobile@example.test",
            password = "Test@Password123"
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var tokens = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(string.IsNullOrWhiteSpace(tokens.RootElement.GetProperty("accessToken").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(tokens.RootElement.GetProperty("refreshToken").GetString()));
        Assert.False(response.Headers.Contains("Set-Cookie"));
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
        Assert.Equal(new ChatSettings(false, false, false), defaults);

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
        Assert.Equal(new ChatSettings(false, false, false), secondUserSettings);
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
    public async Task RegularUserCannotAccessAdministratorInsights()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient();
        await RegisterUserAsync(client, "Regular User", "admin-insights-user@example.test");

        var response = await client.GetAsync("/api/admin/insights");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ResourceDraftsAreHiddenUntilAnAdministratorPublishesThem()
    {
        using var factory = new TestApplicationFactory();
        using var adminClient = factory.CreateClient();
        using var userClient = factory.CreateClient();
        await RegisterAdminAsync(factory, adminClient, "Resource Admin", "resource-admin@example.test");
        await RegisterUserAsync(userClient, "Resource Reader", "resource-reader@example.test");

        var create = await adminClient.PostAsJsonAsync("/api/admin/resources", new
        {
            title = "Grounding exercise",
            category = "Wellness",
            language = "en",
            body = "A short grounding exercise.",
            duration = "5 minutes"
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        using var created = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
        var resourceId = created.RootElement.GetProperty("id").GetInt32();
        Assert.False(created.RootElement.GetProperty("isPublished").GetBoolean());

        var hiddenResources = await userClient.GetFromJsonAsync<JsonElement[]>("/api/resources");
        Assert.DoesNotContain(hiddenResources!, resource =>
            resource.GetProperty("title").GetString() == "Grounding exercise");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await userClient.GetAsync("/api/admin/resources")).StatusCode);

        var publish = await adminClient.PatchAsJsonAsync($"/api/admin/resources/{resourceId}", new
        {
            isPublished = true
        });
        Assert.Equal(HttpStatusCode.OK, publish.StatusCode);

        var publishedResources = await userClient.GetFromJsonAsync<JsonElement[]>("/api/resources");
        Assert.Contains(publishedResources!, resource =>
            resource.GetProperty("title").GetString() == "Grounding exercise");
    }

    [Fact]
    public async Task SpecialistApprovalRequiresEvidenceAndEveryDecisionIsAudited()
    {
        using var factory = new TestApplicationFactory();
        using var adminClient = factory.CreateClient();
        using var outsiderClient = factory.CreateClient();
        using var specialistClient = factory.CreateClient();
        await RegisterAdminAsync(factory, adminClient, "Verification Admin", "verification-admin@example.test");
        await RegisterUserAsync(outsiderClient, "Ordinary User", "verification-outsider@example.test");
        var specialistId = await RegisterUserAsync(
            specialistClient,
            "Pending Specialist",
            "pending-specialist@example.test");

        int profileId;
        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AppDb>();
            var profile = new ProfessionalProfile
            {
                UserId = specialistId,
                ProfessionalTitle = "Test specialist",
                Specialty = "Wellbeing",
                Qualifications = "Fictional test qualification",
                Location = "Freetown",
                Languages = "English",
                Bio = "Fictional test profile.",
                VerificationStatus = "Pending",
                Available = true,
                CreatedUtc = DateTime.UtcNow
            };
            database.ProfessionalProfiles.Add(profile);
            await database.SaveChangesAsync();
            profileId = profile.Id;
        }

        var missingEvidence = await adminClient.PatchAsJsonAsync(
            $"/api/admin/professionals/{profileId}/verification",
            new { status = "Approved" });
        Assert.Equal(HttpStatusCode.BadRequest, missingEvidence.StatusCode);

        var approval = await adminClient.PatchAsJsonAsync(
            $"/api/admin/professionals/{profileId}/verification",
            new { status = "Approved", evidenceReference = "secure-evidence://case-123" });
        Assert.Equal(HttpStatusCode.OK, approval.StatusCode);

        var decisionHistory = await adminClient.GetFromJsonAsync<JsonElement[]>(
            $"/api/admin/professionals/{profileId}/reviews");
        var review = Assert.Single(decisionHistory!);
        Assert.Equal("Approved", review.GetProperty("status").GetString());
        Assert.Equal("secure-evidence://case-123", review.GetProperty("evidenceReference").GetString());
        Assert.True(review.TryGetProperty("reviewerUserId", out _));

        var deniedHistory = await outsiderClient.GetAsync(
            $"/api/admin/professionals/{profileId}/reviews");
        Assert.Equal(HttpStatusCode.Forbidden, deniedHistory.StatusCode);
    }

    [Fact]
    public async Task AppointmentBookingPreventsDoubleBookingAndHonorsCancellationWindow()
    {
        using var factory = new TestApplicationFactory();
        using var professionalClient = factory.CreateClient();
        using var firstClient = factory.CreateClient();
        using var secondClient = factory.CreateClient();
        var professionalId = await RegisterProfessionalAsync(
            factory,
            professionalClient,
            "Booking Specialist",
            "booking-specialist@example.test");
        var firstUserId = await RegisterUserAsync(firstClient, "First Client", "first-client@example.test");
        var secondUserId = await RegisterUserAsync(secondClient, "Second Client", "second-client@example.test");
        var firstReferralId = await CreateReferralAsync(factory, firstUserId, professionalId, "Accepted");
        var secondReferralId = await CreateReferralAsync(factory, secondUserId, professionalId, "Accepted");

        var timeZone = await professionalClient.PutAsJsonAsync(
            "/api/professional/time-zone",
            new { timeZoneId = "Africa/Freetown" });
        Assert.Equal(HttpStatusCode.OK, timeZone.StatusCode);

        var startsAtUtc = DateTimeOffset.UtcNow.AddDays(2);
        var endsAtUtc = startsAtUtc.AddMinutes(45);
        var slotResponse = await professionalClient.PostAsJsonAsync(
            "/api/professional/availability-slots",
            new { startsAtUtc, endsAtUtc });
        Assert.Equal(HttpStatusCode.Created, slotResponse.StatusCode);
        using var slotJson = JsonDocument.Parse(await slotResponse.Content.ReadAsStringAsync());
        var slotId = slotJson.RootElement.GetProperty("id").GetInt32();

        var firstBooking = await firstClient.PostAsJsonAsync("/api/appointments", new
        {
            referralId = firstReferralId,
            slotId
        });
        Assert.Equal(HttpStatusCode.Created, firstBooking.StatusCode);
        using var appointmentJson = JsonDocument.Parse(await firstBooking.Content.ReadAsStringAsync());
        var appointmentId = appointmentJson.RootElement.GetProperty("id").GetInt32();

        var conflictingBooking = await secondClient.PostAsJsonAsync("/api/appointments", new
        {
            referralId = secondReferralId,
            slotId
        });
        Assert.Equal(HttpStatusCode.Conflict, conflictingBooking.StatusCode);

        var rescheduleSlotStart = DateTimeOffset.UtcNow.AddDays(3);
        var rescheduleSlot = await professionalClient.PostAsJsonAsync(
            "/api/professional/availability-slots",
            new
            {
                startsAtUtc = rescheduleSlotStart,
                endsAtUtc = rescheduleSlotStart.AddMinutes(45)
            });
        Assert.Equal(HttpStatusCode.Created, rescheduleSlot.StatusCode);
        using var rescheduleSlotJson = JsonDocument.Parse(await rescheduleSlot.Content.ReadAsStringAsync());
        var rescheduleSlotId = rescheduleSlotJson.RootElement.GetProperty("id").GetInt32();

        var reschedule = await firstClient.PutAsJsonAsync(
            $"/api/appointments/{appointmentId}/reschedule",
            new { slotId = rescheduleSlotId });
        Assert.Equal(HttpStatusCode.OK, reschedule.StatusCode);

        var cancel = await firstClient.PostAsync($"/api/appointments/{appointmentId}/cancel", content: null);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

        var secondBooking = await secondClient.PostAsJsonAsync("/api/appointments", new
        {
            referralId = secondReferralId,
            slotId
        });
        Assert.Equal(HttpStatusCode.Created, secondBooking.StatusCode);

        var nearTermReferralId = await CreateReferralAsync(factory, firstUserId, professionalId, "Accepted");
        var nearTermStart = DateTimeOffset.UtcNow.AddHours(23);
        var nearTermSlot = await professionalClient.PostAsJsonAsync(
            "/api/professional/availability-slots",
            new { startsAtUtc = nearTermStart, endsAtUtc = nearTermStart.AddMinutes(45) });
        Assert.Equal(HttpStatusCode.Created, nearTermSlot.StatusCode);
        using var nearTermSlotJson = JsonDocument.Parse(await nearTermSlot.Content.ReadAsStringAsync());
        var nearTermSlotId = nearTermSlotJson.RootElement.GetProperty("id").GetInt32();
        var nearTermBooking = await firstClient.PostAsJsonAsync("/api/appointments", new
        {
            referralId = nearTermReferralId,
            slotId = nearTermSlotId
        });
        Assert.Equal(HttpStatusCode.Created, nearTermBooking.StatusCode);
        using var nearTermAppointmentJson = JsonDocument.Parse(await nearTermBooking.Content.ReadAsStringAsync());
        var nearTermAppointmentId = nearTermAppointmentJson.RootElement.GetProperty("id").GetInt32();
        var lateCancellation = await firstClient.PostAsync(
            $"/api/appointments/{nearTermAppointmentId}/cancel",
            content: null);
        Assert.Equal(HttpStatusCode.Conflict, lateCancellation.StatusCode);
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

    [Fact]
    public async Task ApprovedProfessionalAcceptanceCreatesChatAndCannotBeRepeated()
    {
        using var factory = new TestApplicationFactory();
        using var ownerClient = factory.CreateClient();
        using var professionalClient = factory.CreateClient();
        var ownerId = await RegisterUserAsync(ownerClient, "Referral Owner", "lifecycle-owner@example.test");
        var professionalId = await RegisterProfessionalAsync(
            factory,
            professionalClient,
            "Assigned Professional",
            "assigned-professional@example.test");
        var referralId = await CreateReferralAsync(factory, ownerId, professionalId);

        var accepted = await professionalClient.PostAsJsonAsync(
            $"/api/professional/referrals/{referralId}/respond",
            new { accept = true });
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

        var ownerReferrals = await ownerClient.GetFromJsonAsync<ReferralSummary[]>("/api/my/referrals");
        var referral = Assert.Single(ownerReferrals!);
        Assert.Equal("Accepted", referral.Status);
        Assert.NotNull(referral.ConversationId);

        var repeated = await professionalClient.PostAsJsonAsync(
            $"/api/professional/referrals/{referralId}/respond",
            new { accept = true });
        Assert.Equal(HttpStatusCode.BadRequest, repeated.StatusCode);
    }

    [Fact]
    public async Task ProfessionalCannotRespondToReferralAssignedToAnotherProfessional()
    {
        using var factory = new TestApplicationFactory();
        using var ownerClient = factory.CreateClient();
        using var assignedClient = factory.CreateClient();
        using var otherClient = factory.CreateClient();
        var ownerId = await RegisterUserAsync(ownerClient, "Referral Owner", "assigned-owner@example.test");
        var assignedId = await RegisterProfessionalAsync(
            factory,
            assignedClient,
            "Assigned Professional",
            "owner-professional@example.test");
        await RegisterProfessionalAsync(
            factory,
            otherClient,
            "Other Professional",
            "other-professional@example.test");
        var referralId = await CreateReferralAsync(factory, ownerId, assignedId);

        var response = await otherClient.PostAsJsonAsync(
            $"/api/professional/referrals/{referralId}/respond",
            new { accept = true });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task PendingProfessionalCannotRespondToReferral()
    {
        using var factory = new TestApplicationFactory();
        using var ownerClient = factory.CreateClient();
        using var professionalClient = factory.CreateClient();
        var ownerId = await RegisterUserAsync(ownerClient, "Pending Owner", "pending-owner@example.test");
        var professionalId = await RegisterProfessionalAsync(
            factory,
            professionalClient,
            "Pending Professional",
            "pending-professional@example.test",
            "Pending");
        var referralId = await CreateReferralAsync(factory, ownerId, professionalId);

        var response = await professionalClient.PostAsJsonAsync(
            $"/api/professional/referrals/{referralId}/respond",
            new { accept = true });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task DecliningReferralDoesNotCreateAConversation()
    {
        using var factory = new TestApplicationFactory();
        using var ownerClient = factory.CreateClient();
        using var professionalClient = factory.CreateClient();
        var ownerId = await RegisterUserAsync(ownerClient, "Decline Owner", "decline-owner@example.test");
        var professionalId = await RegisterProfessionalAsync(
            factory,
            professionalClient,
            "Declining Professional",
            "declining-professional@example.test");
        var referralId = await CreateReferralAsync(factory, ownerId, professionalId);

        var declined = await professionalClient.PostAsJsonAsync(
            $"/api/professional/referrals/{referralId}/respond",
            new { accept = false });

        Assert.Equal(HttpStatusCode.OK, declined.StatusCode);
        var ownerReferrals = await ownerClient.GetFromJsonAsync<ReferralSummary[]>("/api/my/referrals");
        var referral = Assert.Single(ownerReferrals!);
        Assert.Equal("Declined", referral.Status);
        Assert.Null(referral.ConversationId);
    }

    [Fact]
    public async Task PresenceRespectsPeerOnlineAndLastSeenPreferences()
    {
        using var factory = new TestApplicationFactory();
        using var ownerClient = factory.CreateClient();
        using var peerClient = factory.CreateClient();
        var ownerId = await RegisterUserAsync(ownerClient, "Presence Owner", "presence-owner@example.test");
        var peerId = await RegisterUserAsync(peerClient, "Presence Peer", "presence-peer@example.test");
        var conversationId = await CreateConversationAsync(factory, ownerId, peerId);

        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AppDb>();
            database.UserChatPresence.Add(new UserChatPresence
            {
                UserId = peerId,
                LastSeenUtc = DateTimeOffset.UtcNow
            });
            database.UserChatSettings.Add(new UserChatSettings
            {
                UserId = peerId,
                ShowOnlineStatus = false,
                ShowLastSeen = true,
                NotificationsEnabled = false
            });
            await database.SaveChangesAsync();
        }

        var hiddenOnline = await ownerClient.GetFromJsonAsync<PresenceSummary>(
            $"/api/chat/conversations/{conversationId}/presence");
        Assert.Equal(new PresenceSummary(false, null, true), hiddenOnline);

        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AppDb>();
            var settings = await database.UserChatSettings.FindAsync(peerId);
            settings!.ShowOnlineStatus = true;
            await database.SaveChangesAsync();
        }

        var visibleOnline = await ownerClient.GetFromJsonAsync<PresenceSummary>(
            $"/api/chat/conversations/{conversationId}/presence");
        Assert.Equal(new PresenceSummary(true, null, false), visibleOnline);

        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AppDb>();
            var settings = await database.UserChatSettings.FindAsync(peerId);
            settings!.ShowLastSeen = false;
            var presence = await database.UserChatPresence.FindAsync(peerId);
            presence!.LastSeenUtc = DateTimeOffset.UtcNow.AddMinutes(-3);
            await database.SaveChangesAsync();
        }

        var hiddenLastSeen = await ownerClient.GetFromJsonAsync<PresenceSummary>(
            $"/api/chat/conversations/{conversationId}/presence");
        Assert.Equal(new PresenceSummary(false, null, true), hiddenLastSeen);
    }

    [Fact]
    public async Task PresenceIsHiddenWhenPeerHasNotOptedIn()
    {
        using var factory = new TestApplicationFactory();
        using var ownerClient = factory.CreateClient();
        using var peerClient = factory.CreateClient();
        var ownerId = await RegisterUserAsync(ownerClient, "Private Presence Owner", "private-owner@example.test");
        var peerId = await RegisterUserAsync(peerClient, "Private Presence Peer", "private-peer@example.test");
        var conversationId = await CreateConversationAsync(factory, ownerId, peerId);

        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AppDb>();
            database.UserChatPresence.Add(new UserChatPresence
            {
                UserId = peerId,
                LastSeenUtc = DateTimeOffset.UtcNow
            });
            await database.SaveChangesAsync();
        }

        var presence = await ownerClient.GetFromJsonAsync<PresenceSummary>(
            $"/api/chat/conversations/{conversationId}/presence");
        Assert.Equal(new PresenceSummary(false, null, true), presence);
    }

    [Fact]
    public async Task NotificationPollingReturnsMessageMetadataWithoutMessageBody()
    {
        using var factory = new TestApplicationFactory();
        using var ownerClient = factory.CreateClient();
        using var peerClient = factory.CreateClient();
        var ownerId = await RegisterUserAsync(ownerClient, "Notification Owner", "notification-owner@example.test");
        var peerId = await RegisterUserAsync(peerClient, "Notification Peer", "notification-peer@example.test");
        var conversationId = await CreateConversationAsync(factory, ownerId, peerId);
        var createdUtc = DateTime.UtcNow;

        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AppDb>();
            database.ChatMessages.Add(new ChatMessage
            {
                ConversationId = conversationId,
                SenderUserId = peerId,
                Body = "Fictional encrypted message content",
                Iv = "test-iv",
                EncryptionVersion = 1,
                CreatedUtc = createdUtc
            });
            await database.SaveChangesAsync();
        }

        var sinceUtc = Uri.EscapeDataString(createdUtc.AddMinutes(-1).ToString("O"));
        var response = await ownerClient.GetAsync($"/api/chat/notifications?sinceUtc={sinceUtc}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var messages = payload.RootElement.GetProperty("messages");
        var message = Assert.Single(messages.EnumerateArray());
        Assert.Equal(conversationId, message.GetProperty("conversationId").GetInt32());
        Assert.False(message.TryGetProperty("body", out _));
    }

    [Fact]
    public async Task CirclePostsRequireMembershipAndAreHiddenFromNonMembers()
    {
        using var factory = new TestApplicationFactory();
        using var memberClient = factory.CreateClient();
        using var outsiderClient = factory.CreateClient();
        await RegisterUserAsync(memberClient, "Circle Member", "circle-member@example.test");
        await RegisterUserAsync(outsiderClient, "Circle Outsider", "circle-outsider@example.test");

        int circleId;
        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AppDb>();
            var circle = new Circle
            {
                Name = "Fictional test circle",
                Category = "Testing",
                Description = "An isolated integration-test circle.",
                Language = "English",
                Capacity = 10,
                IsOpen = true
            };
            database.Circles.Add(circle);
            await database.SaveChangesAsync();
            circleId = circle.Id;
        }

        var deniedPost = await memberClient.PostAsJsonAsync(
            $"/api/circles/{circleId}/posts",
            new { nickname = "TestMember", body = "Before joining" });
        Assert.Equal(HttpStatusCode.Forbidden, deniedPost.StatusCode);

        var join = await memberClient.PostAsJsonAsync(
            $"/api/circles/{circleId}/join",
            new
            {
                nickname = "TestMember",
                acceptedRules = true,
                acceptedPrivacy = true
            });
        Assert.Equal(HttpStatusCode.OK, join.StatusCode);

        var post = await memberClient.PostAsJsonAsync(
            $"/api/circles/{circleId}/posts",
            new { nickname = "Ignored nickname", body = "Fictional member post" });
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        using var postPayload = JsonDocument.Parse(await post.Content.ReadAsStringAsync());
        Assert.Equal("TestMember", postPayload.RootElement.GetProperty("nickname").GetString());
        Assert.False(postPayload.RootElement.TryGetProperty("userId", out _));
        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AppDb>();
            var storedPost = await database.Posts.SingleAsync(post => post.CircleId == circleId);
            Assert.NotNull(storedPost.UserId);
            Assert.Equal("TestMember", storedPost.Nickname);
        }

        var outsiderView = await outsiderClient.GetFromJsonAsync<CircleSummary>(
            $"/api/circles/{circleId}");
        Assert.NotNull(outsiderView);
        Assert.False(outsiderView.IsMember);
        Assert.Empty(outsiderView.Posts);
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

    private static async Task RegisterAdminAsync(
        TestApplicationFactory factory,
        HttpClient client,
        string name,
        string email)
    {
        var userId = await RegisterUserAsync(client, name, email);
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = await users.FindByIdAsync(userId)
                ?? throw new InvalidOperationException("Registered admin test user was not found.");
            var roleResult = await users.AddToRoleAsync(user, "Admin");
            Assert.True(roleResult.Succeeded, "Could not assign the admin role in the test database.");
        }

        await client.PostAsync("/api/auth/logout", content: null);
        var login = await client.PostAsJsonAsync("/api/auth/login", new
        {
            email,
            password = "Test@Password123"
        });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    private static async Task<string> RegisterProfessionalAsync(
        TestApplicationFactory factory,
        HttpClient client,
        string name,
        string email,
        string verificationStatus = "Approved")
    {
        var userId = await RegisterUserAsync(client, name, email);
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = await users.FindByIdAsync(userId)
            ?? throw new InvalidOperationException("Registered professional user was not found.");
        var roleResult = await users.AddToRoleAsync(user, "Professional");
        Assert.True(roleResult.Succeeded, "Could not assign the professional role in the test database.");

        var database = scope.ServiceProvider.GetRequiredService<AppDb>();
        database.ProfessionalProfiles.Add(new ProfessionalProfile
        {
            UserId = userId,
            ProfessionalTitle = "Test Specialist",
            Specialty = "Test support",
            Qualifications = "Test qualification",
            Location = "Freetown",
            Languages = "English",
            Bio = "Fictional integration-test professional.",
            VerificationStatus = verificationStatus,
            Available = true,
            CreatedUtc = DateTime.UtcNow
        });
        await database.SaveChangesAsync();

        await client.PostAsync("/api/auth/logout", content: null);
        var login = await client.PostAsJsonAsync("/api/auth/login", new
        {
            email,
            password = "Test@Password123"
        });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return userId;
    }

    private static async Task<int> CreateReferralAsync(
        TestApplicationFactory factory,
        string ownerId,
        string professionalId,
        string status = "Pending")
    {
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDb>();
        var referral = new Referral
        {
            UserId = ownerId,
            AssignedProfessionalUserId = professionalId,
            Contact = "Email",
            Reason = "Fictional referral for integration testing.",
            Consent = true,
            Status = status,
            Created = DateTime.UtcNow
        };
        database.Referrals.Add(referral);
        await database.SaveChangesAsync();
        return referral.Id;
    }

    private static async Task<int> CreateConversationAsync(
        TestApplicationFactory factory,
        string ownerId,
        string professionalId)
    {
        var referralId = await CreateReferralAsync(factory, ownerId, professionalId);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDb>();
        var conversation = new ChatConversation
        {
            ReferralId = referralId,
            UserId = ownerId,
            ProfessionalUserId = professionalId,
            Status = "Active",
            CreatedUtc = DateTime.UtcNow,
            UpdatedUtc = DateTime.UtcNow
        };
        database.ChatConversations.Add(conversation);
        await database.SaveChangesAsync();
        return conversation.Id;
    }

    private sealed record ChatSettings(bool ShowOnlineStatus, bool ShowLastSeen, bool NotificationsEnabled);
    private sealed record RegisteredUser(string Id);
    private sealed record ReferralSummary(string Reason, string Status, int? ConversationId);
    private sealed record PresenceSummary(bool IsOnline, DateTimeOffset? LastSeenUtc, bool StatusHidden);
    private sealed record CircleSummary(bool IsMember, CirclePostSummary[] Posts);
    private sealed record CirclePostSummary(int Id, string Nickname, string Body, DateTime Created);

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
