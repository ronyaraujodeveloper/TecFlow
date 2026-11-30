using Microsoft.Playwright;

namespace Ofertio.E2E;

/// <summary>
/// A home pública mostra a razão social e o CNPJ no rodapé: o TikTok Shop Partner Center
/// confere o nome da empresa no site informado no cadastro de parceiro.
/// </summary>
public class LandingFooterTests
{
    [RequiresE2EFact]
    public async Task Home_FooterShowsCompanyLegalNameAndCnpj()
    {
        Assert.True(E2ESettings.TryLoad(out var settings));
        await using var session = await PortalSession.OpenAsync(settings!);

        await session.Page.GotoAsync(new Uri(settings!.BaseUrl, "/").AbsoluteUri, new PageGotoOptions
        {
            WaitUntil = WaitUntilState.DOMContentLoaded
        });

        var footer = session.Page.Locator("#landing-footer-empresa");
        await Assertions.Expect(footer).ToContainTextAsync("TECSO TECNOLOGIA DE INFORMATICA LTDA");
        await Assertions.Expect(footer).ToContainTextAsync("CNPJ 52.609.371/0001-79");
    }
}
