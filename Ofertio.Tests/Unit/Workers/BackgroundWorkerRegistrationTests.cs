using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ofertio.API.Workers;

namespace Ofertio.Tests.Unit.Workers;

public class BackgroundWorkerRegistrationTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(v => v.Key, v => (string?)v.Value))
            .Build();

    [Fact]
    public void SemConfiguracao_TodasLigadas()
    {
        var config = Config();

        Assert.True(BackgroundWorkerRegistration.AllEnabledByDefault(config));
        Assert.True(BackgroundWorkerRegistration.IsEnabled(config, "TelegramBroadcastWorker"));
    }

    [Fact]
    public void DesligadoNoGeral_DesligaTodas()
    {
        var config = Config(("BackgroundWorkers:Enabled", "false"));

        Assert.False(BackgroundWorkerRegistration.IsEnabled(config, "TelegramBroadcastWorker"));
    }

    [Fact]
    public void DesligadoNoGeral_RotinaReligadaPorNomeRoda()
    {
        var config = Config(
            ("BackgroundWorkers:Enabled", "false"),
            ("BackgroundWorkers:Workers:TelegramBroadcastWorker", "true"));

        Assert.True(BackgroundWorkerRegistration.IsEnabled(config, "TelegramBroadcastWorker"));
        Assert.False(BackgroundWorkerRegistration.IsEnabled(config, "WhatsAppBroadcastWorker"));
    }

    [Fact]
    public void LigadoNoGeral_RotinaDesligadaPorNomeNaoRoda()
    {
        var config = Config(("BackgroundWorkers:Workers:TenantBillingWorker", "false"));

        Assert.False(BackgroundWorkerRegistration.IsEnabled(config, "TenantBillingWorker"));
        Assert.True(BackgroundWorkerRegistration.IsEnabled(config, "DataPurgeWorker"));
    }

    [Fact]
    public void AddOfertioBackgroundWorker_DesligadaNaoRegistraHostedService()
    {
        var services = new ServiceCollection();

        services.AddOfertioBackgroundWorker<FakeWorker>(Config(("BackgroundWorkers:Enabled", "false")));

        Assert.DoesNotContain(services, d => d.ServiceType == typeof(IHostedService));
    }

    [Fact]
    public void AddOfertioBackgroundWorker_LigadaRegistraHostedService()
    {
        var services = new ServiceCollection();

        services.AddOfertioBackgroundWorker<FakeWorker>(Config());

        Assert.Contains(services, d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(FakeWorker));
    }

    private sealed class FakeWorker : BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
    }
}
