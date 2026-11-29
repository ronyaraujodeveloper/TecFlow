namespace Ofertio.API.Workers;

/// <summary>
/// Liga ou desliga as rotinas em segundo plano da API pela configuração.
/// Sem nada configurado, todas ficam ligadas (homologação e produção não mudam).
/// No desenvolvimento local (IIS) o padrão é desligar tudo, porque o banco é uma cópia da
/// homologação: as rotinas disparariam posts reais nos mesmos grupos e a sessão do Telegram
/// brigaria com a da homologação.
/// </summary>
/// <remarks>
/// <c>BackgroundWorkers:Enabled</c> (padrão <c>true</c>) vale para todas.
/// <c>BackgroundWorkers:Workers:&lt;NomeDaClasse&gt;</c> sobrepõe uma rotina específica,
/// por exemplo <c>BackgroundWorkers__Workers__TelegramBroadcastWorker=true</c>.
/// </remarks>
public static class BackgroundWorkerRegistration
{
    public const string SectionName = "BackgroundWorkers";

    public static IServiceCollection AddOfertioBackgroundWorker<TWorker>(
        this IServiceCollection services,
        IConfiguration configuration)
        where TWorker : class, IHostedService
    {
        if (IsEnabled(configuration, typeof(TWorker).Name))
        {
            services.AddHostedService<TWorker>();
        }

        return services;
    }

    public static bool AllEnabledByDefault(IConfiguration configuration) =>
        configuration.GetSection(SectionName).GetValue("Enabled", true);

    public static bool IsEnabled(IConfiguration configuration, string workerName)
    {
        var specific = configuration.GetSection(SectionName).GetValue<bool?>($"Workers:{workerName}");
        return specific ?? AllEnabledByDefault(configuration);
    }
}
