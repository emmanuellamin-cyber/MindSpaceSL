using Microsoft.EntityFrameworkCore;

internal sealed class AppDbFactory : Microsoft.EntityFrameworkCore.Design.IDesignTimeDbContextFactory<AppDb>
{
    public AppDb CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("MINDSPACE_DB")
            ?? "Host=localhost;Port=5432;Database=mindspace;Username=mindspace_app;Password=CHANGE_ME";
        var options = new DbContextOptionsBuilder<AppDb>().UseNpgsql(connectionString).Options;
        return new AppDb(options);
    }
}
