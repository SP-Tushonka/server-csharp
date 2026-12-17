using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI;
using SPTarkov.Server;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Loaders;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Hosted;
using SPTarkov.Server.Helpers;
using UnitTests.Mock;

namespace UnitTests;

[TestFixture]
public class DI
{
    private static IServiceProvider _serviceProvider = default!;

    private static DI? _instance;

    private DI()
    {
        ConfigureServices();
    }

    public static DI GetInstance()
    {
        return _instance ??= new DI();
    }

    private DatabaseTables SetupDB(IReadOnlyDictionary<Type, BaseConfig> configuration, LocaleTable locales, ILogger logger)
    {
        var services = new ServiceCollection();

        services.AddSingleton(locales);
        foreach (var configEntry in configuration)
        {
            services.AddSingleton(configEntry.Key, configEntry.Value);
        }
        services.AddSingleton(logger);
        services.AddSingleton(typeof(ILogger<>), typeof(MockLogger<>));
        services.AddSingleton(typeof(ISptLogger<>), typeof(MockLogger<>));

        var diHandler = new DependencyInjectionHandler(services);
        diHandler.AddInjectableTypesFromAssembly(typeof(Program).Assembly);
        diHandler.AddInjectableTypesFromAssembly(typeof(SPTStartupHostedService).Assembly);
        diHandler.InjectAll();
        services.AddSingleton<DatabaseImporter>();

        var serviceProvider = services.BuildServiceProvider();
        var dbImporter = serviceProvider.GetRequiredService<DatabaseImporter>();
        var tables = dbImporter.LoadDatabaseAsync().GetAwaiter().GetResult();

        return tables is null ? throw new InvalidOperationException("Tables aren't loaded lol") : tables;
    }

    private void ConfigureServices()
    {
        if (_serviceProvider != null)
        {
            return;
        }

        var mockLogger = new MockLogger<DI>();
        var configuration = ConfigLoader.Initialize(true, mockLogger).GetAwaiter().GetResult();

        // Events would otherwise switch on by the date the tests run and change bot and loot data, tests that need one force it
        ((SeasonalEventConfig)configuration[typeof(SeasonalEventConfig)]).EnableSeasonalEventDetection = false;

        // The "system" locale would follow the language of the machine running the tests, tests expect English text
        var localeConfig = (LocaleConfig)configuration[typeof(LocaleConfig)];
        localeConfig.GameLocale = "en";
        localeConfig.ServerLocale = "en";

        var services = new ServiceCollection();
        services.AddSingleton(mockLogger);
        services.AddSingleton(typeof(ILogger<>), typeof(MockLogger<>));
        services.AddSingleton(typeof(ISptLogger<>), typeof(MockLogger<>));
        services.AddHttpContextAccessor();
        services.AddHttpClient();

        var locales = ProgramHelpers.CreateEarlyLocaleTable() ?? throw new InvalidOperationException("Locales aren't loaded lmao");
        var db = SetupDB(configuration, locales, mockLogger);
        db.AddToServices(services);

        foreach (var configEntry in configuration)
        {
            services.AddSingleton(configEntry.Key, configEntry.Value);
        }

        var diHandler = new DependencyInjectionHandler(services);

        diHandler.AddInjectableTypesFromTypeAssembly(typeof(SPTStartupHostedService));

        diHandler.InjectAll();

        services.AddSingleton<IReadOnlyList<SptMod>>(_ => []);

        _serviceProvider = services.BuildServiceProvider();

        var cancellationTokenSource = new CancellationTokenSource();

        foreach (var onLoad in _serviceProvider.GetServices<IOnLoad>())
        {
            onLoad.OnLoadAsync(cancellationTokenSource.Token).Wait();
        }
    }

    public T GetService<T>()
        where T : notnull
    {
        return _serviceProvider.GetRequiredService<T>();
    }
}
