using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

internal static class DatabaseConfiguration
{
    public static string ResolveConnectionString(IConfiguration configuration, IHostEnvironment environment)
    {
        var configuredConnectionString = configuration.GetConnectionString("MindSpace")
            ?? configuration["MINDSPACE_DB"];
        if (!string.IsNullOrWhiteSpace(configuredConnectionString))
            return configuredConnectionString;

        if (environment.IsDevelopment())
            return "Host=localhost;Port=5432;Database=mindspace;Username=mindspace_app;Password=CHANGE_ME";

        throw new InvalidOperationException(
            "A database connection string is required outside Development. Configure ConnectionStrings:MindSpace or MINDSPACE_DB.");
    }
}
