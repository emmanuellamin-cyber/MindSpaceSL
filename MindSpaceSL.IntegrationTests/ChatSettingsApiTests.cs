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

public sealed class ChatSettingsApiTests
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

    private sealed record ChatSettings(bool ShowOnlineStatus, bool ShowLastSeen, bool NotificationsEnabled);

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
