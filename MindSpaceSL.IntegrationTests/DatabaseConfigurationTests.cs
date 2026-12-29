using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace MindSpaceSL.IntegrationTests;

public sealed class DatabaseConfigurationTests
{
    [Fact]
    public void ProductionRequiresAnExplicitConnectionString()
    {
        var configuration = new ConfigurationBuilder().Build();
        var environment = new TestHostEnvironment(Environments.Production);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            DatabaseConfiguration.ResolveConnectionString(configuration, environment));

        Assert.Contains("database connection string is required", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DevelopmentUsesLocalFallbackWhenNoConnectionStringIsConfigured()
    {
        var configuration = new ConfigurationBuilder().Build();
        var environment = new TestHostEnvironment(Environments.Development);

        var connectionString = DatabaseConfiguration.ResolveConnectionString(configuration, environment);

        Assert.Contains("Database=mindspace", connectionString);
    }

    [Fact]
    public void ExplicitConnectionStringIsUsedOutsideDevelopment()
    {
        const string expected = "Host=db.example;Database=mindspace;Username=app;Password=provided";
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:MindSpace"] = expected
            })
            .Build();
        var environment = new TestHostEnvironment(Environments.Staging);

        var connectionString = DatabaseConfiguration.ResolveConnectionString(configuration, environment);

        Assert.Equal(expected, connectionString);
    }

    private sealed class TestHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "MindSpaceSL.IntegrationTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
