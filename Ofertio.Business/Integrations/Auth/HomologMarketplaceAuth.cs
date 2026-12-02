namespace Ofertio.Business.Integrations.Auth;

public static class HomologMarketplaceAuth
{
    public const string StubAuthorizationCode = "code_teste";
    public const string StubAccessToken = "homolog-test-access-token";
    public const string StubRefreshToken = "homolog-test-refresh-token";
    public const int StubAccessTokenLifetimeSeconds = 60 * 60 * 24 * 30;
    public const string ManualLinkSuccessMessage =
        "Loja vinculada manualmente com sucesso em modo de homologação.";

    /// <summary>UserId usado em IIS/homologação quando o JWT não traz NameIdentifier.</summary>
    public const int FallbackUserId = 1;

    public const string StubCodePrefix = "code_";

    public static bool IsStubAuthorizationCode(string? code) => IsHomologStubCode(code);

    public static bool IsStubToken(string? token)
    {
        var value = token?.Trim();
        return string.Equals(value, StubAccessToken, StringComparison.Ordinal)
            || string.Equals(value, StubRefreshToken, StringComparison.Ordinal);
    }

    public static bool IsHomologStubCode(string? code)
    {
        var value = code?.Trim();
        return !string.IsNullOrEmpty(value)
            && value.StartsWith(StubCodePrefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Pula o OAuth remoto e grava tokens fictícios? Só em Development e Homologacao:
    /// em qualquer outro ambiente (produção) é sempre <c>false</c>, mesmo com code <c>code_*</c>.
    /// Na homologação com credenciais reais (ex.: partner de teste da Shopee), só o code <c>code_*</c> pula.
    /// </summary>
    public static bool ShouldSkipRemoteOAuth(
        string? environmentName,
        string? authorizationCode,
        bool hasLiveCredentials = false)
    {
        var isDevelopment = string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase);
        var isHomolog = string.Equals(environmentName, "Homologacao", StringComparison.OrdinalIgnoreCase);
        if (!isDevelopment && !isHomolog)
        {
            return false;
        }

        if (IsHomologStubCode(authorizationCode))
        {
            return true;
        }

        return !(isHomolog && hasLiveCredentials);
    }
}
