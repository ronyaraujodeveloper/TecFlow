using System.Security.Claims;
using Ofertio.Business.Dto;
using Ofertio.Business.Service.Master;
using Ofertio.Core.Enums;
using Ofertio.SharedUi.Services.Auth;
using Ofertio.SharedUi.Services.Navigation;

namespace Ofertio.Tests.Unit.Master;

public class MenuTreeEditRulesTests
{
    [Theory]
    [InlineData(4, 1, false, new[] { 4, 1, 2, 3 })]
    [InlineData(4, 1, true, new[] { 1, 4, 2, 3 })]
    [InlineData(1, 3, true, new[] { 2, 3, 1 })]
    [InlineData(3, 1, false, new[] { 3, 1, 2 })]
    public void InsertRelativeTo_ShouldPlaceItemAroundTarget(int itemId, int targetId, bool after, int[] expected)
    {
        var siblings = new[] { 1, 2, 3 };

        Assert.Equal(expected, MenuTreeEditRules.InsertRelativeTo(siblings, itemId, targetId, after));
    }

    [Fact]
    public void IsSelfOrDescendant_ShouldDetectCycles()
    {
        var parents = new Dictionary<int, int?> { [1] = null, [2] = 1, [3] = 2, [4] = null };

        Assert.True(MenuTreeEditRules.IsSelfOrDescendant(parents, 3, 1));
        Assert.True(MenuTreeEditRules.IsSelfOrDescendant(parents, 1, 1));
        Assert.False(MenuTreeEditRules.IsSelfOrDescendant(parents, 4, 1));
        Assert.False(MenuTreeEditRules.IsSelfOrDescendant(parents, 1, 3));
    }

    [Theory]
    [InlineData(null, "Informe")]
    [InlineData("   ", "Informe")]
    public void ValidateFolderTitle_ShouldRequireTitle(string? title, string expected)
    {
        Assert.Contains(expected, MenuTreeEditRules.ValidateFolderTitle(title));
        Assert.Null(MenuTreeEditRules.ValidateFolderTitle("Ferramentas"));
        Assert.NotNull(MenuTreeEditRules.ValidateFolderTitle(new string('x', MenuTreeEditRules.FolderTitleMaxLength + 1)));
    }
}

public class MasterRoutesTests
{
    [Theory]
    [InlineData("/master", true)]
    [InlineData("/master/", true)]
    [InlineData("/Master/Tenants", true)]
    [InlineData("master/menu-permissions?x=1", true)]
    [InlineData("/mastermind", false)]
    [InlineData("/marketplace-accounts", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsMasterRoute_ShouldMatchOnlyMasterPrefix(string? path, bool expected)
    {
        Assert.Equal(expected, MasterRoutes.IsMasterRoute(path));
    }

    [Fact]
    public void ImpersonationExit_ShouldBeTheOnlyGuardExemption()
    {
        Assert.True(MasterRoutes.IsGuardExempt("/master/emular/sair"));
        Assert.True(MasterRoutes.IsGuardExempt("/master/emular/sair?x=1"));
        Assert.False(MasterRoutes.IsGuardExempt("/master/tenants"));
        Assert.False(MasterRoutes.IsGuardExempt("/master/emular/0b5c1c2e-0000-0000-0000-000000000000"));
    }

    [Fact]
    public void Links_ShouldAllLiveUnderMasterPrefixAndBeUnique()
    {
        Assert.All(MasterRoutes.Links, link => Assert.True(MasterRoutes.IsMasterRoute(link.Href)));
        Assert.Equal(MasterRoutes.Links.Count, MasterRoutes.Links.Select(link => link.Href).Distinct().Count());
        Assert.Contains(MasterRoutes.Links, link => link.Href == MasterRoutes.DeveloperAccounts);
        Assert.Contains(MasterRoutes.Links, link => link.Href == MasterRoutes.MenuPermissions);
    }

    [Fact]
    public void SuporteTecnico_ShouldNotSeeKeyOrPlanLinks()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, MasterRoles.SuporteTecnico)], "test"));

        var visible = MasterRoutes.Links
            .Where(link => link.Permission is null || MasterAccess.Has(user, link.Permission))
            .Select(link => link.Href)
            .ToList();

        Assert.DoesNotContain(MasterRoutes.DeveloperAccounts, visible);
        Assert.DoesNotContain(MasterRoutes.MenuPermissions, visible);
        Assert.Contains(MasterRoutes.Tenants, visible);
    }
}

public class MenuCatalogTests
{
    [Fact]
    public void Catalog_ShouldHaveUniqueKeysAndValidParents()
    {
        var keys = DefaultMenuCatalog.All.Select(item => item.Key).ToList();

        Assert.Equal(keys.Count, keys.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(DefaultMenuCatalog.All.Where(item => item.ParentKey is not null), item =>
        {
            var parentIndex = keys.IndexOf(item.ParentKey!);
            Assert.True(parentIndex >= 0 && parentIndex < keys.IndexOf(item.Key), $"Pai de {item.Key} deve vir antes no catálogo.");
        });
    }

    [Fact]
    public void Catalog_ShouldNotExposeRoadmapItemsToClients()
    {
        var roadmap = DefaultMenuCatalog.Find(DefaultMenuCatalog.Roadmap)!;
        var fallbackRoutes = AllRoutes(DefaultMenuCatalog.BuildDefaultTree()).ToList();

        Assert.True(roadmap.IsFolder);
        Assert.True(roadmap.HiddenForAllPlans);
        Assert.Equal(6, DefaultMenuCatalog.All.Count(item => item.ParentKey == DefaultMenuCatalog.Roadmap));
        Assert.Equal("EM BREVE", DefaultMenuCatalog.All.Single(item => item.Route == "/fila-engajamento").Badge);
        Assert.DoesNotContain("/campanhas", fallbackRoutes);
        Assert.DoesNotContain("/saude-sistema", fallbackRoutes);
        Assert.Contains("/dashboard", fallbackRoutes);
        Assert.Contains("/minha-conta", fallbackRoutes);
    }

    private static IEnumerable<string> AllRoutes(IEnumerable<ClientMenuNodeDto> nodes) =>
        nodes.SelectMany(node => new[] { node.Route }.Concat(AllRoutes(node.Children))).OfType<string>();

    [Fact]
    public void Radar_ShouldBeHiddenByDefaultOnlyForStarter()
    {
        var radar = DefaultMenuCatalog.Find(DefaultMenuCatalog.RadarOffers)!;

        Assert.Equal([SaasPlanCodes.Starter], radar.HiddenForPlans);
    }

    [Fact]
    public void CustomPublicSlug_ShouldSitUnderPublicPagesAndStartHiddenForEveryPlan()
    {
        var permission = DefaultMenuCatalog.Find(DefaultMenuCatalog.CustomPublicSlug)!;

        Assert.Equal("integracoes.paginas", permission.ParentKey);
        Assert.Equal(MenuItemKind.Component, permission.Kind);
        Assert.Equal(ComponentTypes.Feature, permission.ComponentType);
        Assert.True(permission.HiddenForAllPlans);
        Assert.Null(permission.Route);
        Assert.DoesNotContain(DefaultMenuCatalog.CustomPublicSlug, Keys(DefaultMenuCatalog.BuildDefaultTree()));
    }

    private static IEnumerable<string> Keys(IEnumerable<ClientMenuNodeDto> nodes) =>
        nodes.SelectMany(node => new[] { node.Key }.Concat(Keys(node.Children)));

    [Fact]
    public void BuildDefaultTree_ShouldNestChildrenInOrder()
    {
        var tree = DefaultMenuCatalog.BuildDefaultTree();

        Assert.Equal("painel", tree[0].Key);
        var integracoes = tree.Single(node => node.Key == "integracoes");
        Assert.Equal(DefaultMenuCatalog.MarketplaceAccounts, integracoes.Children[0].Key);
        Assert.Equal("/marketplace-accounts", integracoes.Children[0].Route);
        Assert.Equal(4, integracoes.Children.Count);
        var links = integracoes.Children.Single(node => node.Key == "integracoes.links");
        Assert.Equal(["/gerador-links", "/busca", "/radar-ofertas", "/radar/perfil"], links.Children.Select(node => node.Route));
    }

    [Fact]
    public void Catalog_ShouldGroupChannelsAndKeepCategoriesWithoutRoute()
    {
        var tree = DefaultMenuCatalog.BuildDefaultTree();

        var categories = tree.Where(node => node.Route is null).Select(node => node.Key).ToList();
        Assert.Equal(["mensageria", "canais", "integracoes", DefaultMenuCatalog.MyAccount], categories);
        var canais = tree.Single(node => node.Key == "canais");
        Assert.Equal(["whatsapp", "telegram"], canais.Children.Select(node => node.Key));
        Assert.All(canais.Children, parent => Assert.Equal(3, parent.Children.Count));
    }

    [Fact]
    public void Catalog_ConnectionShouldLiveInsideEachChannel()
    {
        var tree = DefaultMenuCatalog.BuildDefaultTree();
        var canais = tree.Single(node => node.Key == "canais");
        var whatsapp = canais.Children.Single(node => node.Key == "whatsapp");
        var telegram = canais.Children.Single(node => node.Key == "telegram");

        Assert.Equal(
            ["/integracoes/whatsapp/agendador", "/integracoes/whatsapp/grupos/monitorados", "/integracoes/whatsapp"],
            whatsapp.Children.Select(node => node.Route));
        Assert.Equal(
            ["/integracoes/telegram/agendador", "/integracoes/telegram/grupos/monitorados", "/integracoes/telegram"],
            telegram.Children.Select(node => node.Route));
        Assert.Equal("Conexão WhatsApp", whatsapp.Children.Single(node => node.Key == DefaultMenuCatalog.WhatsAppConnection).Title);
        Assert.Equal("Conexão Telegram", telegram.Children.Single(node => node.Key == DefaultMenuCatalog.TelegramConnection).Title);

        var mensageria = tree.Single(node => node.Key == "mensageria");
        Assert.DoesNotContain(mensageria.Children, node => node.Route == "/integracoes/conexoes");
        Assert.All(DefaultMenuCatalog.RetiredKeys, key => Assert.Null(DefaultMenuCatalog.Find(key)));
        Assert.Equal(["/integracoes/conexoes"], DefaultMenuCatalog.RouteAliases["/integracoes/whatsapp"]);
    }

    [Fact]
    public void Catalog_MyAccountFolder_ShouldGroupSecurityDataAndPlan()
    {
        var account = DefaultMenuCatalog.BuildDefaultTree().Single(node => node.Key == DefaultMenuCatalog.MyAccount);

        Assert.True(account.IsFolder);
        Assert.Equal(["/minha-conta", "/meus-dados", "/meu-plano"], account.Children.Select(node => node.Route));
    }
}

public class MenuVisibilityRulesTests
{
    private static readonly MenuNodeSource[] Items =
    [
        new(1, "painel", "Painel", "/dashboard", "bi", null, 10, true),
        new(2, "grupo", "Grupo", null, "bi", null, 20, true),
        new(3, "grupo.a", "A", "/a", "bi", 2, 20, true),
        new(4, "grupo.b", "B", "/b", "bi", 2, 10, true),
        new(5, "vazio", "Vazio", null, "bi", null, 30, true),
        new(6, "inativo", "Inativo", "/x", "bi", null, 40, false)
    ];

    [Fact]
    public void BuildTree_ShouldDropEmptyGroupsAndInactiveItems()
    {
        var tree = MenuVisibilityRules.BuildTree(Items, new HashSet<int>());

        Assert.Equal(["painel", "grupo"], tree.Select(node => node.Key));
        Assert.Equal(["grupo.b", "grupo.a"], tree[1].Children.Select(node => node.Key));
    }

    [Fact]
    public void BuildTree_HiddenGroup_ShouldHideItsChildren()
    {
        var tree = MenuVisibilityRules.BuildTree(Items, new HashSet<int> { 2 });

        Assert.Equal(["painel"], tree.Select(node => node.Key));
    }

    [Fact]
    public void BuildTree_GroupWithAllChildrenHidden_ShouldDisappear()
    {
        var tree = MenuVisibilityRules.BuildTree(Items, new HashSet<int> { 3, 4 });

        Assert.DoesNotContain(tree, node => node.Key == "grupo");
    }

    [Fact]
    public void Flatten_ShouldListParentBeforeChildrenWithDepth()
    {
        var flat = MenuVisibilityRules.Flatten(Items);

        var keys = flat.Select(entry => entry.Item.Key).ToList();
        Assert.True(keys.IndexOf("grupo") < keys.IndexOf("grupo.b"));
        Assert.Equal(1, flat.Single(entry => entry.Item.Key == "grupo.a").Depth);
        Assert.Equal(Items.Length, flat.Count);
    }

    [Fact]
    public void BuildTree_ShouldNeverPutComponentsInTheSidebar()
    {
        MenuNodeSource[] items =
        [
            .. Items,
            new(7, "painel.grafico", "Gráfico", null, "bi", 1, 10, true, Kind: MenuItemKind.Component, ComponentType: ComponentTypes.Chart)
        ];

        var tree = MenuVisibilityRules.BuildTree(items, new HashSet<int>());

        var painel = tree.Single(node => node.Key == "painel");
        Assert.Empty(painel.Children);
        Assert.False(painel.IsFolder);
    }
}

public class MenuHierarchyRulesTests
{
    private static readonly MenuNodeSource[] Items =
    [
        new(1, "grupo", "Grupo", null, "bi", null, 10, true, IsFolder: true, Kind: MenuItemKind.Group),
        new(2, "grupo.tela", "Tela", "/tela", "bi", 1, 10, true, Kind: MenuItemKind.Page),
        new(3, "grupo.tela.grafico", "Gráfico", null, "bi", 2, 10, true, Kind: MenuItemKind.Component, ComponentType: ComponentTypes.Chart),
        new(4, "grupo.tela.campo", "Campo", null, "bi", 2, 20, false, Kind: MenuItemKind.Component, ComponentType: ComponentTypes.Input),
        new(5, "solta", "Solta", "/solta", "bi", null, 20, true, Kind: MenuItemKind.Page)
    ];

    [Theory]
    [InlineData(MenuItemKind.Component, MenuItemKind.Page, true)]
    [InlineData(MenuItemKind.Component, MenuItemKind.Group, false)]
    [InlineData(MenuItemKind.Component, null, false)]
    [InlineData(MenuItemKind.Page, MenuItemKind.Group, true)]
    [InlineData(MenuItemKind.Page, null, true)]
    [InlineData(MenuItemKind.Page, MenuItemKind.Page, false)]
    [InlineData(MenuItemKind.Group, MenuItemKind.Component, false)]
    [InlineData(MenuItemKind.Group, MenuItemKind.Group, true)]
    [InlineData(MenuItemKind.Feature, MenuItemKind.Group, false)]
    [InlineData(MenuItemKind.Feature, null, true)]
    public void ValidateParent_ShouldEnforceGroupPageComponent(MenuItemKind kind, MenuItemKind? parent, bool valid)
    {
        Assert.Equal(valid, MenuHierarchyRules.ValidateParent(kind, parent) is null);
    }

    [Fact]
    public void ResolveDeniedKeys_HiddenPage_ShouldDenyItsComponents()
    {
        var denied = MenuHierarchyRules.ResolveDeniedKeys(Items, new HashSet<int> { 2 });

        Assert.Contains("grupo.tela", denied);
        Assert.Contains("grupo.tela.grafico", denied);
        Assert.DoesNotContain("grupo", denied);
        Assert.DoesNotContain("solta", denied);
    }

    [Fact]
    public void ResolveDeniedKeys_HiddenGroup_ShouldCascadeToPagesAndComponents()
    {
        var denied = MenuHierarchyRules.ResolveDeniedKeys(Items, new HashSet<int> { 1 });

        Assert.Equal(["grupo", "grupo.tela", "grupo.tela.campo", "grupo.tela.grafico"], denied.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ResolveDeniedKeys_InactiveComponent_ShouldBeDeniedAlone()
    {
        var denied = MenuHierarchyRules.ResolveDeniedKeys(Items, new HashSet<int>());

        Assert.Equal(["grupo.tela.campo"], denied);
    }

    [Fact]
    public void ResolveDeniedKeys_FeatureOff_ShouldDenyDependentPages()
    {
        var items = new[]
        {
            new MenuNodeSource(1, DefaultMenuCatalog.GlobalIntegrations, "Integrações Globais", null, "bi", null, 10, true, Kind: MenuItemKind.Feature),
            new MenuNodeSource(2, DefaultMenuCatalog.OfferSearch, "Buscar", "/busca", "bi", null, 20, true, Kind: MenuItemKind.Page)
        };

        var denied = MenuHierarchyRules.ResolveDeniedKeys(items, new HashSet<int> { 1 });

        Assert.Contains(DefaultMenuCatalog.OfferSearch, denied);
    }

    [Theory]
    [InlineData("/radar-ofertas", true)]
    [InlineData("/radar-ofertas/123", true)]
    [InlineData("/RADAR-OFERTAS?x=1", true)]
    [InlineData("/radar-ofertas-extra", false)]
    [InlineData("/integracoes/conexoes", false)]
    [InlineData("/integracoes/secreta/sub", true)]
    [InlineData("/", false)]
    public void IsRouteDenied_ShouldUseMostSpecificRoute(string path, bool expected)
    {
        string[] allowed = ["/integracoes/conexoes", "/dashboard"];
        string[] denied = ["/radar-ofertas", "/integracoes/secreta"];

        Assert.Equal(expected, MenuHierarchyRules.IsRouteDenied(path, allowed, denied));
    }

    [Fact]
    public void IsRouteDenied_AllowedChildOfDeniedRoute_ShouldPass()
    {
        Assert.False(MenuHierarchyRules.IsRouteDenied("/saude/ofertas", ["/saude/ofertas"], ["/saude"]));
        Assert.True(MenuHierarchyRules.IsRouteDenied("/saude/outra", ["/saude/ofertas"], ["/saude"]));
    }
}

public class MenuCatalogHierarchyTests
{
    [Fact]
    public void EveryComponent_ShouldSitUnderAPageWithPrefixedKey()
    {
        var byKey = DefaultMenuCatalog.All.ToDictionary(item => item.Key, StringComparer.OrdinalIgnoreCase);

        foreach (var component in DefaultMenuCatalog.All.Where(item => item.IsComponent))
        {
            Assert.NotNull(component.ParentKey);
            var parent = byKey[component.ParentKey!];
            Assert.Equal(MenuItemKind.Page, parent.Kind);
            Assert.StartsWith(parent.Key + ".", component.Key);
            Assert.Null(component.Route);
        }
    }

    [Fact]
    public void CatalogKeys_ShouldBeUnique()
    {
        var duplicates = DefaultMenuCatalog.All.GroupBy(item => item.Key, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1);

        Assert.Empty(duplicates);
    }

    [Fact]
    public void ScreenComponentConstants_ShouldAllExistInCatalog()
    {
        var keys = typeof(ScreenComponents).GetNestedTypes()
            .SelectMany(type => type.GetFields())
            .Where(field => field.IsLiteral)
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToList();

        Assert.NotEmpty(keys);
        Assert.All(keys, key => Assert.NotNull(DefaultMenuCatalog.Find(key)));
    }

    [Fact]
    public void Painel_ShouldExposeItsChartsAsComponents()
    {
        var components = DefaultMenuCatalog.All.Where(item => item.ParentKey == "painel").ToList();

        Assert.Equal(9, components.Count);
        Assert.All(components, item => Assert.Equal(MenuItemKind.Component, item.Kind));
        Assert.Contains(components, item => item.Key == ScreenComponents.Painel.Regions && item.ComponentType == ComponentTypes.Chart);
    }

    [Fact]
    public void RouteAliases_ShouldPointToCatalogRoutes()
    {
        var routes = DefaultMenuCatalog.All.Select(item => item.Route).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.All(DefaultMenuCatalog.RouteAliases.Keys, route => Assert.Contains(route, routes));
    }
}

public class DeveloperAccountRulesTests
{
    private static readonly DateTime Now = new(2026, 10, 12, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void ExpirationStatus_ShouldFlagExpiringWindow()
    {
        Assert.Equal(SecretExpirationStatus.None, DeveloperAccountRules.ExpirationStatus(null, Now));
        Assert.Equal(SecretExpirationStatus.Expired, DeveloperAccountRules.ExpirationStatus(Now.AddMinutes(-1), Now));
        Assert.Equal(SecretExpirationStatus.Expiring, DeveloperAccountRules.ExpirationStatus(Now.AddDays(10), Now));
        Assert.Equal(SecretExpirationStatus.Valid, DeveloperAccountRules.ExpirationStatus(Now.AddDays(60), Now));
    }

    [Theory]
    [InlineData("Tiktok", "App", "x", "id", true, "Plataforma")]
    [InlineData("Shopee", "Outro", "x", "id", true, "Tipo")]
    [InlineData("Shopee", "App", " ", "id", true, "nome")]
    [InlineData("Shopee", "App", "x", "", true, "exigem")]
    [InlineData("Shopee", "App", "x", "id", false, "exigem")]
    public void Validate_ShouldExplainProblem(string platform, string kind, string label, string clientId, bool hasSecret, string expected)
    {
        Assert.Contains(expected, DeveloperAccountRules.Validate(platform, kind, label, clientId, hasSecret));
    }

    [Fact]
    public void Validate_TestAccount_ShouldNotRequireCredentials()
    {
        Assert.Null(DeveloperAccountRules.Validate(DeveloperPlatforms.Amazon, DeveloperAccountKinds.Test, "QA", null, false));
    }
}
