using MediTrack.Web.Data;
using MediTrack.Web.Services;
using MediTrack.Web.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using NSubstitute;

namespace MediTrack.Tests.Repositories;

/// <summary>
/// Gives the repository tests a throw-away database, with the app's real indexes, and drops it afterwards.
/// It never reads the app's connection string, so it cannot touch the project database. Server:
/// MEDITRAK_TEST_MONGO, or mongodb://localhost:27017. If that server is not running the tests are skipped.
/// Tests that need transactions (F2 booking) call <see cref="RequireTransactions"/>: they are skipped on a
/// standalone server, and run on a replica set (Atlas, or local mongod started with --replSet).
/// </summary>
public sealed class MongoFixture : IAsyncLifetime
{
    private readonly string _databaseName = "meditrak_test_" + Guid.NewGuid().ToString("N");
    private MongoDbContext? _context;
    private bool _available;

    /// <summary>True when the server is a replica set member or mongos, so transactions work.</summary>
    public bool SupportsTransactions { get; private set; }

    public MongoDbContext Context
    {
        get
        {
            Assert.SkipUnless(_available, "No MongoDB test server: start mongod, or set MEDITRAK_TEST_MONGO.");
            return _context!;
        }
    }

    /// <summary>Skips the calling test unless the test server can run transactions.</summary>
    public MongoDbContext RequireTransactions()
    {
        var context = Context;
        Assert.SkipUnless(SupportsTransactions,
            "The MongoDB test server is standalone; transactions need a replica set (see README section 2).");
        return context;
    }

    public async ValueTask InitializeAsync()
    {
        _context = new MongoDbContext(Options.Create(new MongoDbSettings
        {
            ConnectionString = Environment.GetEnvironmentVariable("MEDITRAK_TEST_MONGO") ?? "mongodb://localhost:27017",
            DatabaseName = _databaseName,
            ServerSelectionTimeoutSeconds = 2
        }));

        try
        {
            await _context.PingAsync();
        }
        catch (Exception ex) when (ex is TimeoutException or MongoException)
        {
            return;
        }
        _available = true;

        var hello = await _context.Client.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1));
        SupportsTransactions = hello.Contains("setName") || hello.GetValue("msg", "").ToString() == "isdbgrid";

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(_context);
        services.AddSingleton(Substitute.For<IAuthService>());
        await using var provider = services.BuildServiceProvider();
        await DbSeeder.SeedAsync(provider, new ConfigurationBuilder().Build(), isDevelopment: false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_available)
            await _context!.Client.DropDatabaseAsync(_databaseName);
    }
}

[CollectionDefinition("mongo")]
public class MongoCollection : ICollectionFixture<MongoFixture>;
