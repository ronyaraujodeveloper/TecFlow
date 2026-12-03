# 🔑 Integrações, OAuth & Marketplaces

> Fluxo OAuth do Mercado Livre e do TikTok Shop (App de Criador), token Master, busca pela API oficial, sanitização de links de afiliado e novas plataformas. Segurança dos tokens em repouso: [backend-architecture.md](./backend-architecture.md#6-segurança-criptografia-e-lgpd).

## 1. Limites inegociáveis

- **Só API oficial do Mercado Livre** com `Authorization: Bearer` (token no cabeçalho, nunca na URL). Proibido raspar `lista.mercadolivre.com.br` ou páginas de anúncio e proibido busca anônima.
- **Desafios anti-robô e captchas** (Mercado Livre `account-verification` / `bot_challenge`, captcha da Amazon) **não são contornados** por código; a resposta é tratada como inconclusiva e os GETs públicos ficam suspensos por 15 min (`MercadoLivreAntiBotGuard`).
- **Logs** nunca registram `client_secret`, `code`, `code_verifier`, `AccessToken` ou `RefreshToken`.
- **Segredos** (Client Secret, AppSecret, senhas) ficam no cofre Master/User Secrets, nunca em `appsettings` versionado, código ou documentação.

## 2. OAuth do Mercado Livre

- **Redirect URI fixa:** `Integrations:MercadoLivre:RedirectUri` = `https://dev.ofertio.com.br/api/mercadolivre/callback` (API, `appsettings.json` e `appsettings.Homologacao.json`); a URL de autorização e a troca do `code` usam exatamente esse valor, idêntico ao cadastrado no app do ML.
- **PKCE obrigatório:** `code_verifier` de 64 caracteres (`MercadoLivrePkce`) guardado criptografado no `state`; a URL de autorização leva `code_challenge` (SHA-256 base64url) com `code_challenge_method=S256`, e o callback envia o verifier no `POST oauth/token`.
- **State selado:** `OAuthStateProtector` (AES-256-GCM, chave HKDF de `Encryption:Key`) guarda `UserId`, `TenantId`, apelido, origem e verifier; validade de 15 min e uso único. Por isso o callback é anônimo.
- **Rotas (`MercadoLivreController`, `api/mercadolivre`, anônimo):**
  - `GET callback?code=&state=`: abre o state, troca o code, grava os tokens em `MarketplaceAccounts` e redireciona para `/marketplace-accounts?status=success|error` da origem.
  - `POST notifications`: responde `200 OK` imediatamente, mesmo com payload inválido.
  - `POST api/marketplace-auth/mercadolivre/callback` (usado pela WebUi) compartilha o fluxo `MercadoLivreOAuthCallbackFlow`.
- **Host público:** a WebUi repassa `/api/mercadolivre/callback` e `/api/mercadolivre/notifications` para a API via YARP (`MercadoLivreProxyExtensions`). Não criar subaplicação `/api` no site `Ofertio.WebUi`.
- **Diagnóstico:** erro HTTP 400 na troca do code registra `error`, `message` e corpo do ML (`invalid_grant`, `redirect_uri_mismatch`...) com `redirect_uri` e `client_id`, sem segredos.
- **Ngrok:** `OAuthRedirectUriNormalizer` gera `https://{host}/integracoes/oauth/callback` sem porta, query ou fragmento.

## 3. Token Master e ordem dos tokens

- **Token Master (Integrações Globais):** autorizado pelo administrador em Master ➔ Integrações Globais ➔ API Mercado Livre (`/master/integracoes-globais/mercado-livre`) e salvo criptografado em `GlobalIntegrationTokens`.
- **Cliente final sem OAuth próprio:** basta o ID de afiliado/Tracking ID no card da loja (vira `matt_tool`/`matt_word` nos links); a busca usa o token Master.
- **Busca por palavra-chave:** token Master ➔ (recusa 401/403: `refresh_token` + nova tentativa) ➔ token OAuth da conta do tenant ➔ `Integrations:MercadoLivre:AccessToken` ➔ token do app (`client_credentials` com `AppId`/`SecretKey` do cofre).
- **Anúncio (`GetItemAsync`) e Gerador de Links:** conta OAuth do usuário logado ➔ `AccessToken` fixo ➔ token do app. Rotinas em segundo plano nunca usam a conta de outro tenant.
- **Refresh automático:** token expirado ou recusado dispara `grant_type=refresh_token`, grava o novo par na conta e repete a chamada uma vez.
- **Cache global de buscas:** consulta idêntica (texto + filtros + categoria) dentro do tempo configurado no Master (padrão 15 min, 0 desliga) não consome cota; cada cliente recebe o próprio `matt_tool`.

## 4. Busca de ofertas no Mercado Livre

- **Endpoint:** `GET /products/search?status=active&site_id=MLB&q=...` (o `/sites/MLB/search` responde 403 para apps de terceiros) ➔ `/products/{id}` para o preço: `buy_box_winner` ➔ faixa de preço ➔ `/products/{id}/items` ➔ variações (`children_ids`).
- **Varredura:** páginas de 20 até juntar a meta de ofertas ou 100 produtos analisados; sem ofertas, tenta termos mais curtos; "Carregar mais" continua do próximo offset.
- **Relevância:** a ordem da API é preservada; `/products/search` não aceita `sort` nem devolve `available_filters`.
- **Categorias:** chave = `domain_id` do produto de catálogo; nome em português pela categoria real do anúncio (`category_id` ➔ `/categories/{id}`, cache de 12 h) ou pelo `domain_discovery`. Categorias marcadas viram `domain_id` no `products/search` (até 3 por busca).
- **Timeout:** `Integrations:MercadoLivre:HttpTimeoutSeconds` (padrão 30 s, 15 a 120); produto lento é ignorado e página lenta mantém as ofertas já achadas.
- **Limite conhecido:** só aparecem produtos de catálogo com oferta ativa; anúncios fora do catálogo não são listados pela API oficial.

## 5. Sanitização de links e afiliado

- **`matt_tool` do Mercado Livre:** sempre o `TrackingId` / `AffiliateTrackingId` da conta ML ativa do tenant ou, sem conta, o oficial `97303724` (`MercadoLivreIntegrationOptions.OfficialAffiliateTrackingId`). `matt_tool`, `matt_tool_id`, `matt_word`, `matt_d2id` e `matt_tracing_id` de terceiros são removidos (`AffiliateUrlBuilderRules`), mantendo os demais parâmetros.
- **Vitrines de terceiros:** URLs com `/social/`, `affiliate-profile` ou `reco_client=home_affiliate-profile` viram a página direta do produto focado (`item_id` / `product_id` / `wid`); sem produto focado, a oferta fica `VitrineGenerica`.
- **Código MLB preservado:** catálogo (`/p/MLB...`, com ou sem o nome do produto) continua em `https://www.mercadolivre.com.br/.../p/MLB{id}?matt_tool=&matt_word=`. Anúncio que já está em `produto.mercadolivre.com.br/MLB-{id}-slug` permanece nesse endereço. Trocar o catálogo por `produto.mercadolivre.com.br/MLB-{id}` abre “página não existe”. Link sem código MLB é recusado com mensagem clara (nunca um ID fictício).
- **Encurtadores** (`meli.la`, `/sec/`, `amzn.to`, `a.co`, `kb.um`, `magalu.me`...) são expandidos só pelos cabeçalhos de redirect.
- **Link de rastreio Ofertio:** `{base}/{storeSlug}/{code}` (slug `^[A-Za-z0-9]{1,80}$`) ou `/r/{code}`, com base `NavigationManager.BaseUri`; a WebUi repassa para a API. A API consulta o código com `await` e devolve o 302 na hora; o clique entra numa fila limitada e um serviço em segundo plano grava no SQL Server.

## 6. TikTok Shop (App de Criador / Affiliate Creator)

- **Modelo:** o token Master (conta de criador autorizada em Master ➔ Integrações Globais ➔ API TikTok Shop, `/master/integracoes-globais/tiktok-shop`) **só busca** produtos em colaboração aberta. Cada cliente conecta a **própria conta de criador** no card TikTok de Minhas Lojas ("Conectar conta de criador TikTok"), e o link de promoção é gerado com o token dele.
- **Conta de vendedor é recusada:** a troca do code devolve `user_type`; só `1` (criador) é aceito, no Master e no cliente.
- **Credenciais no cofre:** `Integrations:TikTokShop:AppKey`, `AppSecret` (secreto), `ServiceId` e `RedirectUri` (= `https://dev.ofertio.com.br/integracoes/tiktok/callback`, idêntica à cadastrada no Partner Center). O TikTok não aceita `redirect_uri` na URL de autorização e sempre volta para a URL do app; a WebUi atende `/integracoes/tiktok/callback` com o mesmo handler de `/integracoes/oauth/callback`. Teste em Master ➔ Contas de teste / dev ("TikTok Shop (Criador)").
- **Autorização:** link de **criador** `https://shop.tiktok.com/alliance/creator/auth?app_key=&service_id=&redirect_uri=&state=` (`CreatorAuthorizeUrl`; `app_key` e `service_id` com `Trim()`, `service_id` só se preenchido no cofre, `redirect_uri` = `Integrations:TikTokShop:RedirectUri`) com o `state` selado (mesmo `OAuthStateProtector` do ML). Não use `services.tiktokshop.com/open/authorize?service_id=`: é o link de **vendedor** e leva à Central do Vendedor (`seller-br.tiktok.com`), que pede CNPJ/MEI. O link de criador não leva escopos: o TikTok volta para a Redirect URL cadastrada no app, e os escopos `creator.*` são os habilitados em Partner Center ➔ Manage API (o criador pode desmarcar alguns na tela de consentimento). A URL gerada sai no log da API como `[TikTok OAuth] URL de autorização de criador gerada`. O callback da WebUi chama `POST api/marketplace-auth/oauth/sealed-callback`, que despacha pela plataforma do state (`TikTokShopOAuthCallbackFlow` ou `MercadoLivreOAuthCallbackFlow`).
- **Tokens:** `GET auth.tiktok-shops.com/api/v2/token/get` (e `/refresh`) com `app_key`, `app_secret` e `auth_code`/`refresh_token` na query, como exige a API. Por isso os `HttpClient` do OAuth e do teste de saúde usam `RemoveAllLoggers()` (a URL nunca vai para o log). As expirações vêm como data Unix e são convertidas.
- **Assinatura 202309:** HMAC-SHA256 (chave = `app_secret`) de `app_secret + path + parâmetros da query em ordem alfabética (chave+valor, sem sign e access_token) + body + app_secret`, em hexadecimal minúsculo; o token vai no cabeçalho `x-tts-access-token`.
- **Busca:** `POST affiliate_creator/202405/open_collaborations/products/search` (`page_size` até 20, `title_keywords`, faixa de preço). Comissão em centésimos de ponto percentual (1250 = 12,5%). Token vencido ou recusado (401 ou código de token) ➔ `refresh_token` sob semáforo ➔ uma nova tentativa; falha grava `LastError` e pede reautorização no Master. Cache global igual ao do ML (padrão 15 min, 0 desliga).
- **Link do cliente:** com conta de criador conectada, `TikTokAffiliateLinkClient` gera o link de promoção (`AffiliatePromotionLinkPath`, `{product_id}`) com o token do cliente e renova o token na própria loja. Sem conta, ou se a API recusar, o link segue com `sub_id` e a mensagem avisa: "Conecte sua conta de criador TikTok em Minhas Lojas para garantir a comissão."
- **Paths configuráveis:** `AffiliateProductSearchPath` e `AffiliatePromotionLinkPath` ficam em `Integrations:TikTokShop` para ajuste sem deploy de código durante a homologação do app.

## 6.1. Shopee (Affiliate Open API e Open Platform v2)

São dois programas com cadastro e chaves diferentes. **Nunca misture as credenciais**: AppId/Secret de afiliado não servem na Partner API e vice-versa.

- **Afiliados (link com comissão):** endpoint único `POST https://open-api.affiliate.shopee.com.br/graphql`, header `Authorization: SHA256 Credential={AppId}, Timestamp={ts}, Signature={sha256_hex(AppId+ts+payload+Secret)}` (SHA256 simples, não HMAC; o payload assinado é exatamente o corpo enviado). Helper: `ShopeeAffiliateGraphQl`. A Shopee responde HTTP 200 com `errors[]` em caso de erro.
- **Link do cliente:** `generateShortLink(input:{originUrl, subIds})` assinado com o AppId/Secret **do próprio cliente** (a comissão vai para o dono do AppId). O cliente informa as duas chaves no card Shopee de Minhas Lojas (painel affiliate.shopee.com.br ➔ Open API); ficam em `MarketplaceAccount.AppKey/AppSecret` (Secret criptografado, nunca devolvido ao front). `ShopeeAffiliateLinkClient` só usa a conta do mesmo usuário e da mesma loja. Sem credencial, ou se a API recusar, sai o Universal Link com aviso de comissão não garantida. subIds: só letras e números, até 5.
- **Busca e relatório:** `productOfferV2` (`ShopeeAffiliateOfferService`) usa a credencial do usuário e, sem ela, a global do cofre (`Integrations:Shopee:AppKey/AppSecret`, rotuladas "Afiliados"). Comissões: `conversionReport` conta a conta (`ShopeeConversionReportReader`, usado pela conciliação e pela venda por link).
- **Schema do `conversionReport`:** `purchaseTimeStart/End` são `Int` (segundos), não `Int64`; `limit` até 500; o `scrollId` vale 30 s e é de uso único (próxima página na sequência). `hasNextPage` não é documentado: a página seguinte é pedida enquanto vier `scrollId` e a página vier cheia. Status: `UNPAID`, `PENDING`, `COMPLETED`, `CANCELLED` (cancelado não entra na comissão; só `COMPLETED` não é retido).
- **Venda por link:** o `generateShortLink` leva o grupo do link num subId (`g` + `LinkGroupId` sem hífens, `ShopeeLinkAttribution`). O `ShopeeConversionSyncWorker` (1 h) importa os últimos 30 dias de cada conta com AppId/Secret para `AffiliateConversions` (um pedido por conversão; reimportar atualiza status e comissão) e liga a venda ao link curto da mesma conta. O Histórico de links mostra vendas e comissão prevista (a confirmada fica no título).
- **Teste da credencial ao salvar:** AppId/Secret novos passam por uma consulta mínima (`productOfferV2`, 1 item). Recusa da Shopee bloqueia o salvamento e mantém as chaves anteriores; Shopee fora do ar salva com aviso (`ShopeeAffiliateCredentialValidator`).
- **Metadados do produto:** a reserva de nome/preço/imagem (`ShopeeService`) usa o `productOfferV2` (vale para produto de qualquer loja), não o `get_item_base_info` da Partner API.
- **Radar:** a busca passa o `sortType` à Shopee (2 mais vendidos, 4 menor preço, 5 maior comissão; o filtro "só mais vendidos" também usa 2) e o "carregar mais" pede a página seguinte.
- **Open Platform v2 (loja do vendedor):** `Integrations:Shopee:PartnerId/PartnerKey` no cofre. Produção `https://partner.shopeemobile.com/api/v2/`; homologação `https://partner.test-stable.shopeemobile.com/api/v2/` com o partner de **teste** do console open.shopee.com. Sem credencial real (PartnerId vazio ou `100000`) roda em sandbox só em Development/Homologacao; em produção falha visível.
- **Assinaturas:** chamadas de loja = HMAC-SHA256(PartnerKey, `partner_id + path + timestamp + access_token + shop_id`). Endpoints públicos (`shop/auth_partner`, `auth/token/get`, `auth/access_token/get`) = só `partner_id + path + timestamp`; no refresh, `shop_id` e `refresh_token` vão no corpo.
- **Tokens:** access_token 4 h, refresh_token 30 dias e de **uso único** (renovação sob trava por loja). `ShopeeShopMaintenanceWorker` (15 min) renova os que vencem em até 75 min e faz polling dos pedidos das últimas 24 h (`response_optional_fields=order_status`, com cursor).
- **Estoque:** variação importada grava `ExternalProductId = "itemId-modelId"` (o `update_stock` precisa do `model_id`, que o SKU do vendedor não carrega; produto antigo só tem variação quando o SKU é o gerado `itemId-modelId`). `location_id` vazio não é enviado. Erro com HTTP 200 (`error` ou `failure_list`) conta como falha. Pedido `CANCELLED`, `IN_CANCEL` ou `TO_RETURN` depois da baixa devolve o estoque (local e na Shopee) uma vez; se o cancelamento for recusado, baixa de novo.
- **Push (webhook):** URL cadastrada no console ➔ Push Mechanism, idêntica a `Integrations:Shopee:WebhookCallbackUrl` (a assinatura usa a URL inteira): `https://dev.ofertio.com.br/api/webhooks/shopee` (hml) e `https://ofertio.com.br/api/webhooks/shopee` (produção). Code 3 = pedido (baixa de estoque no primeiro status elegível, idempotente por status); 2 e 12 = loja desautorizada ➔ conta inativa; demais códigos e payload ilegível = 200 sem ação. O webhook confirma na hora e o `ShopeePushWorker` processa.
- **Atalhos de homologação:** `code_*`, tokens fictícios e URL sandbox valem **só** em Development e Homologacao (`HomologMarketplaceAuth.ShouldSkipRemoteOAuth`). Na homologação com partner de teste configurado, o OAuth é real. O ticket do OAuth guarda o usuário que iniciou e o retorno só vale para ele.

## 7. Plataformas suportadas (Strategy Pattern)

| Plataforma | Estratégia | Parâmetro de afiliado | Status |
| :--- | :--- | :--- | :--- |
| Shopee | `ShopeeLinkStrategy` | `generateShortLink` (AppId do cliente) / Universal Link | 🟢 Homologação (ver 6.1) |
| TikTok Shop | `TikTokShopLinkStrategy` | link de promoção oficial (conta de criador) ou `shop.tiktok.com/view/product/{id}?sub_id=` | 🟢 Homologação |
| Mercado Livre | `MercadoLivreLinkStrategy` | `matt_tool` + `matt_word` em `/MLB-{id}` e `/sec/` | 🟢 Concluído |
| Amazon | `AmazonLinkStrategy` | `tag` em `/dp/{ASIN}` | 🟢 Concluído |
| Kabum! | `KabumLinkStrategy` | `sub_id` + `utm_source=afiliado` | 🟢 Concluído |
| Casas Bahia | `CasasBahiaLinkStrategy` | `parceiro` + `sub_id` em `/p/{id}` | 🟢 Concluído |
| Magazine Luiza | `MagazineLuizaLinkStrategy` | Magazine Você `/{loja}/p/{id}/` ou `?parceiro=` | 🟢 Concluído |
| AliExpress | `AliExpressLinkStrategy` | em planejamento | ⏳ Backlog |

### Nova plataforma

1. Enum em `PlatformType.cs`; credenciais (`AppKey`, `AppSecret`, `TrackingId`) em `MarketplaceAccounts`.
2. Classe `NomePlataformaLinkStrategy` implementando `IPlatformLinkStrategy`: `CanHandle(string url)` por Regex, sanitização, injeção das tags de afiliado e encurtamento oficial.
3. Registro: `builder.Services.AddScoped<IPlatformLinkStrategy, NomePlataformaLinkStrategy>();`
4. Retorno no `ConvertLinkResponseDto`: `OriginalUrl`, `AffiliateUrl`, `ShortenedShopeeUrl` / `ShortenedPlatformUrl` e `OfertioTrackingUrl` (`/{storeSlug}/{code}`).

## 8. Telegram Client API (UserBot MTProto)

1. `App API ID` e `App API Hash` gerados pelo usuário em `https://my.telegram.org`.
2. Primeiro login por código (SMS/app do Telegram) gera a sessão em `C:\ProgramData\Ofertio\telegram-sessions`.
3. Depois disso a sessão permanece ativa sem novos logins.
