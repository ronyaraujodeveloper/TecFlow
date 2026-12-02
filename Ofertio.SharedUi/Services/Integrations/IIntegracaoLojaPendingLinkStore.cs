using Ofertio.Core.Enums;

namespace Ofertio.SharedUi.Services.Integrations;

/// <summary>Contexto temporário para concluir vinculação OAuth de marketplace.</summary>
public sealed class IntegracaoLojaPendingLink
{
    public required MarketplaceType PlatformType { get; init; }
    public required string FriendlyName { get; init; }

    /// <summary>Callback OAuth da origem onde o usuário iniciou (sessão autenticada).</summary>
    public string? CallbackUri { get; init; }

    /// <summary>Usuário (NameIdentifier) que iniciou o OAuth: o retorno só vale para ele (anti-CSRF).</summary>
    public string? OwnerUserId { get; init; }
}

public interface IIntegracaoLojaPendingLinkStore
{
    string Create(MarketplaceType platformType, string friendlyName, string? callbackUri, string? ownerUserId);

    IntegracaoLojaPendingLink? Peek(string ticketId);

    IntegracaoLojaPendingLink? Consume(string ticketId);
}
