namespace Ofertio.Business.Service.Groups;

public static class MonitoredGroupSyncRules
{
    public const string BackgroundStartedMessage =
        "Sincronização iniciada! Os links estão sendo capturados em segundo plano.";

    public const string FiltersResetMessage = "Filtros redefinidos com sucesso.";

    public const string TelegramNotConfiguredMessage =
        "Você ainda não configurou o Telegram para capturar ofertas. Cadastre o ApiId/ApiHash e confirme o código (PIN) em Gerenciamento de conexões.";

    public const string TelegramUserBotNotAuthenticatedMessage =
        "Seu Telegram ainda não foi autenticado. Confirme o código (PIN) em Gerenciamento de conexões para começar a capturar ofertas.";

    public const string WhatsAppNotConnectedMessage =
        "Você ainda não conectou o WhatsApp para capturar ofertas. Leia o QR Code em Gerenciamento de conexões.";

    public const string ConnectionsPath = "/integracoes/conexoes";

    /// <summary>
    /// Mensagem que bloqueia a sincronização do Telegram, ou null quando o UserBot está pronto.
    /// </summary>
    public static string? ResolveTelegramBlock(bool hasUserBotCredentials, bool hasUserBotSession) =>
        !hasUserBotCredentials
            ? TelegramNotConfiguredMessage
            : !hasUserBotSession
                ? TelegramUserBotNotAuthenticatedMessage
                : null;

    /// <summary>
    /// Mensagem que bloqueia a sincronização do WhatsApp, ou null quando a instância está conectada.
    /// </summary>
    public static string? ResolveWhatsAppBlock(bool isConnected) =>
        isConnected ? null : WhatsAppNotConnectedMessage;

    public static string ConnectionsUrl(string? channel) =>
        string.Equals(channel, GroupOfferCaptureRules.TelegramChannel, StringComparison.OrdinalIgnoreCase)
            ? $"{ConnectionsPath}?tab=telegram"
            : $"{ConnectionsPath}?tab=whatsapp";

    public static readonly TimeSpan ClientTimeout = TimeSpan.FromMinutes(3);

    public static readonly TimeSpan StatusClockTolerance = TimeSpan.FromSeconds(5);

    public static TimeSpan ResolveHttpTimeout(int configuredSeconds) =>
        configuredSeconds > ClientTimeout.TotalSeconds
            ? TimeSpan.FromSeconds(configuredSeconds)
            : ClientTimeout;

    public static string BuildCompletionMessage(int groupsBefore, int groupsAfter, int offersBefore, int offersAfter)
    {
        var newGroups = Math.Max(0, groupsAfter - groupsBefore);
        var newOffers = Math.Max(0, offersAfter - offersBefore);
        var groupsLabel = newGroups == 1 ? "novo grupo" : "novos grupos";
        var offersLabel = newOffers == 1 ? "nova mensagem atualizada" : "novas mensagens atualizadas";
        return $"Sincronização concluída! {newGroups} {groupsLabel} e {newOffers} {offersLabel}.";
    }

    public static bool IsStatusFromCurrentRun(DateTime? statusUpdatedAtUtc, DateTime syncStartedAtUtc) =>
        statusUpdatedAtUtc is { } updatedAt
        && updatedAt >= syncStartedAtUtc - StatusClockTolerance;
}
