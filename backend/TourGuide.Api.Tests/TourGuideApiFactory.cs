using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using TourGuide.Api.Data;

namespace TourGuide.Api.Tests;

// Starts the API with SQLite in memory instead of MySQL, so tests need no database server.
public class TourGuideApiFactory : WebApplicationFactory<Program>
{
    // The in-memory database lives as long as this connection is open.
    private readonly SqliteConnection connection = new("DataSource=:memory:");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:TourGuide", "server=unused-in-tests");
        builder.ConfigureServices(services =>
        {
            // Remove the MySQL registration (EF Core 9+ also stores it as IDbContextOptionsConfiguration).
            services.RemoveAll<DbContextOptions<TourGuideDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<TourGuideDbContext>>();
            services.AddDbContext<TourGuideDbContext>(options => options.UseSqlite(connection));
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        // WithWebHostBuilder copies share this method and connection, so open it only once.
        if (connection.State != System.Data.ConnectionState.Open)
        {
            connection.Open();
        }
        // Through our own connection, not the host's DbContext, which a test may have replaced.
        using var db = CreateDbContext();
        db.Database.EnsureCreated();
        return host;
    }

    // A fresh context to check what the API saved.
    public TourGuideDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<TourGuideDbContext>().UseSqlite(connection).Options);

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            connection.Dispose();
        }
    }
}
