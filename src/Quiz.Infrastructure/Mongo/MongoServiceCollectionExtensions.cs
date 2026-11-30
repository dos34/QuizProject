using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using MongoDB.Driver.Core.Extensions.DiagnosticSources;

namespace Quiz.Infrastructure.Mongo;

public static class MongoServiceCollectionExtensions
{
    public static IServiceCollection AddQuizMongo(this IServiceCollection services, IConfiguration configuration)
    {
        MongoMappings.Register();

        services.AddOptions<MongoOptions>().Bind(configuration.GetSection(MongoOptions.Section));
        services.AddSingleton<IMongoClient>(sp =>
        {
            var settings = MongoClientSettings.FromConnectionString(
                sp.GetRequiredService<IOptions<MongoOptions>>().Value.ConnectionString);

            // Спан на каждую команду Mongo (find, update, aggregate...) — видно в трассе Jaeger.
            // Текст команды не пишем: в нём могут быть данные пользователей.
            settings.ClusterConfigurator = cb => cb.Subscribe(
                new DiagnosticsActivityEventSubscriber(new InstrumentationOptions { CaptureCommandText = false }));

            return new MongoClient(settings);
        });
        services.AddSingleton<MongoContext>();
        services.AddSingleton<GameEventLog>();
        services.AddHostedService<MongoIndexInitializer>();
        services.AddHealthChecks().AddCheck<MongoHealthCheck>("mongo", tags: ["ready"]);

        return services;
    }
}
