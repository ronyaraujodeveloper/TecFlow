# Roteiro de homologação (Docker sob demanda)

> Instruções para o agente. Quando o usuário pedir para **rodar este arquivo**, **publicar a homologação** ou **entregar para homologação**, faça a fase 5: merge da branch `desenvolvimento` na `homologacao` + `git push`, e no fim deixe a pasta de trabalho na `desenvolvimento`. A esteira faz o resto. Não rode o `Publicar-Homologacao-Docker.ps1` na pasta de trabalho. A publicação manual existe só como contingência (fase 6), e sempre na pasta da homologação.

A homologação (`https://dev.ofertio.com.br`) roda **em Docker nesta máquina**, com o mesmo compose da produção mais dois overrides. Ela fica **desligada por padrão**. Uma tarefa agendada do Windows (a *esteira*) vigia a branch `homologacao` e, quando chega commit novo, abre o Docker e publica.

```
feat/xyz ──(roteiro do dev)──► desenvolvimento ──merge + push──► homologacao ──► esteira (a cada 3 min): git fetch
                                                       └─ commit novo? abre o Docker → publica → notificação
```

| O quê | Onde |
|---|---|
| Pasta da esteira | `C:\Programacao\Tecso.Ofertio.Homologacao` (clone só para a esteira; não edite nada nela) |
| Commit publicado | `C:\Programacao\Tecso.Ofertio.Homologacao\logs\publicado.txt` |
| Log de cada publicação | `C:\Programacao\Tecso.Ofertio.Homologacao\logs\AAAA-MM-DD_HHmm_<commit>.log` |
| Último commit que falhou | `logs\falhou.txt` (a esteira não tenta de novo até chegar outro commit) |
| Tarefa agendada | `Ofertio - Esteira da homologacao` (`taskschd.msc`) |

Regra obrigatória: [`rules/ambientes-docker.md`](./rules/ambientes-docker.md). Roteiros irmãos: [`EXECUCAO_DESENVOLVIMENTO.md`](./EXECUCAO_DESENVOLVIMENTO.md) (IIS local) e [`EXECUCAO_PRODUCAO.md`](./EXECUCAO_PRODUCAO.md).

> **Conceito Docker: imagem x container.** A *imagem* é o pacote gerado pelo `docker compose build` (SO mínimo + .NET + a aplicação publicada). O *container* é a imagem em execução. Publicar = gerar imagens novas e recriar os containers; os volumes (banco, uploads, chaves) continuam.

## Fase 0 — Pré-requisitos (uma vez)

1. **Docker Desktop** instalado, com WSL2. Em Settings → General, **desligue** "Start Docker Desktop when you sign in" (quem abre o Docker é a esteira) e ligue o "Resource Saver".
2. **Limite de recursos** em `%USERPROFILE%\.wslconfig` (depois rode `wsl --shutdown`):

```ini
[wsl2]
memory=5GB
processors=2
swap=2GB
```

3. **Pasta da esteira** (clone separado da pasta de trabalho):

```powershell
git clone -b homologacao https://github.com/ronyaraujodeveloper/TecFlow.git C:\Programacao\Tecso.Ofertio.Homologacao
Copy-Item C:\Programacao\Tecso.AutomacaoCusor\.env C:\Programacao\Tecso.Ofertio.Homologacao\.env
```

   O `.env` não vai para o git; o modelo é o `.env.example`. Ele precisa de `WEBHOOK_SECRET` (o compose não sobe sem ela). Ao gerar um novo, registre de novo o webhook do Telegram e o da Evolution (item C4 do [roteiro de segredos](./auditoria/ROTEIRO_BACKUP_E_SEGREDOS.md)).

   O compose tem `name: ofertio` fixo: os containers e volumes (`ofertio_sqlserver_data`, `ofertio_api_appdata`, `ofertio_uploads`, `ofertio_evolution_pg`) são os mesmos, seja qual for a pasta de onde o compose roda.

4. **Tarefa agendada:**

```powershell
C:\Programacao\Tecso.Ofertio.Homologacao\Registrar-TarefaHomologacao.ps1
```

5. **IIS:** os sites do dev (`Ofertio.Dev.API` 8101 e `Ofertio.Dev.WebUi` 8102) **não disputam porta** com o Caddy (80 e 7002). O serviço `W3SVC` pode ficar em início **automático**. Nenhum site do IIS pode usar a 80 ou a 7002. (Histórico: em 23/11/2026, o IIS antigo, nessas portas, subiu antes do Docker e o domínio serviu a versão velha.)

6. **Acesso público pelo túnel do Cloudflare:** `dev.ofertio.com.br` → Cloudflare → `cloudflared` → `https://127.0.0.1:7002` (config em `%USERPROFILE%\.cloudflared\config.yml`, túnel `9d81a4d1…`, `noTLSVerify`). O Caddy atende a 7002 (`HML_HTTPS_PORT=7002` no `.env`) com certificado interno; o certificado público é do Cloudflare.

   **Com o Docker fechado, o domínio responde erro (502).** É o esperado: a homologação está desligada.

   **O túnel é um serviço do Windows** (configurado em 23/11/2026) e sobe sozinho com o PC. Se o domínio responder **530** com o Docker no ar, confira `Get-Service cloudflared`. Para reconfigurar, use um PowerShell **como administrador**. O `--%` é obrigatório: sem ele, o PowerShell quebra as aspas no `(x86)`.

```powershell
sc.exe --% config cloudflared binPath= "\"C:\Program Files (x86)\cloudflared\cloudflared.exe\" tunnel --config \"C:\Users\rony_\.cloudflared\config.yml\" --protocol http2 run"
Restart-Service cloudflared
```

   Se o serviço travar em "Aguardando que o serviço seja parado": Ctrl + C e `Stop-Process -Id (Get-CimInstance Win32_Service -Filter "Name='cloudflared'").ProcessId -Force`. Para uma emergência, sem o serviço: `& "C:\Program Files (x86)\cloudflared\cloudflared.exe" tunnel --config "$env:USERPROFILE\.cloudflared\config.yml" run` (só funciona com a janela aberta).

## Fase 1 a 4 — O que a esteira executa

A cada 3 minutos, o [`Vigiar-Homologacao.ps1`](../Vigiar-Homologacao.ps1) faz `git fetch`. Sem commit novo em `origin/homologacao`, ele sai sem ligar nada. Com commit novo:

1. Abre o Docker Desktop, se estiver fechado, e espera até 5 min o `docker info` responder.
2. Alinha a pasta: `git reset --hard` + `git checkout -B homologacao origin/homologacao` + `git clean -fd` (sem `-x`: o `.env` e o `logs\` ficam).
3. Roda o [`Publicar-Homologacao-Docker.ps1`](../Publicar-Homologacao-Docker.ps1), nesta ordem:
   1. confere que a árvore está limpa (publica só commit);
   2. encoding, `dotnet build -c Release` e testes;
   3. `docker compose build api webui` (os containers em execução não mudam);
   4. `docker compose up -d sqlserver` e espera o banco responder;
   5. **se houver migration pendente:** backup `Ofertio-pre-hml.bak` e `dotnet ef database update`. **Se a migration falhar, para aqui:** a API e a WebUi antigas continuam no ar;
   6. `docker compose up -d` (recria só o que mudou);
   7. smoke test (WebUi `200`, API `401` sem login) e grava o commit em `logs\publicado.txt`.
4. Mostra uma notificação do Windows: **"Homologação pronta"** ou **"Homologação FALHOU"** (com o caminho do log).

A migration roda **antes** de subir a API nova. Assim, a API nova nunca fica no ar com o banco antigo.

O build usa `DOTNET_NUGET_SIGNATURE_VERIFICATION=false` e o `nuget.config` da raiz, igual à VPS (Refit `NU3012`).

O banco da homologação é **só dela** (volume `ofertio_sqlserver_data`). O desenvolvimento usa o SQLEXPRESS do Windows. Não rode `dotnet ef database update` em base vazia e não recrie o volume `sqlserver_data` se a migration falhar: leia o log, corrija com uma **migration nova** e entregue de novo.

### Verificação (depois da notificação)

- `https://dev.ofertio.com.br/` responde `200` e mostra a mudança.
- **5 ou mais abas** (cliente, master, visitante) navegam ao mesmo tempo. É aqui que se testa concorrência, porque o IIS do dev aceita só 3 requisições simultâneas.
- **WhatsApp:** `/integracoes/whatsapp` (Canais › WhatsApp › Conexão WhatsApp) mostra a instância conectada; uma mensagem com link é convertida e respondida.
- **Telegram:** o UserBot conecta com a sessão do volume, e o webhook do bot fica registrado em `https://dev.ofertio.com.br`.
- **Comentários de redes sociais** (RabbitMQ): só funcionam aqui; no dev, o RabbitMQ fica desligado.
- **Shopee** ([`rules/marketplaces-oauth.md`](./rules/marketplaces-oauth.md), seção 6.1):
  - a homologação usa o ambiente de **teste** da Shopee (`partner.test-stable.shopeemobile.com`). O Partner ID e a Partner Key de teste ficam no cofre do Master da homologação. Sem eles, a parte de loja roda em sandbox e o `ShopeeShopMaintenanceWorker` não faz nada;
  - a URL de push cadastrada no console da Shopee é `https://dev.ofertio.com.br/api/webhooks/shopee`, igual, caractere a caractere, a `Integrations:Shopee:WebhookCallbackUrl` (a assinatura usa a URL inteira);
  - Minhas Lojas → conectar Shopee mostra os campos AppId e Secret da Open API de afiliados. Com eles, o Gerador de Links devolve `https://s.shopee.com.br/...`; sem eles, o link sai direto, com o aviso de comissão não garantida;
  - ao salvar AppId/Secret errados, o modal recusa com a mensagem da Shopee; com as chaves certas, salva;
  - **venda por link:** a migration `AddAffiliateConversions` é aplicada pela esteira (backup `Ofertio-pre-hml.bak` antes). Uma hora depois de subir, o `ShopeeConversionSyncWorker` importa os últimos 30 dias; no Histórico de links, o link que vendeu mostra "N vendas · R$ X";
  - **Radar:** buscar com "Mais vendidos" ou "Maior comissão" muda a ordem dos itens da Shopee; "Carregar mais" traz itens novos da Shopee;
  - `docker logs ofertio-api --tail 200 | grep -i shopee`: sem `Invalid Signature`, `error_auth` nem `conversionReport` recusado.
- `docker logs ofertio-api --tail 50` sem erro de banco, RabbitMQ ou Data Protection.
- `docker stats --no-stream`: total perto de 2,5 a 3,5 GB.

Se a esteira falhar, leia o log indicado na notificação. Se um container reiniciar, leia `docker logs <nome> --tail 80` antes de mudar qualquer coisa.

## Fase 5 — Entregar uma tarefa para homologação

A homologação recebe **o que está na `desenvolvimento`**. As tarefas chegam lá pelo roteiro do dev ([`EXECUCAO_DESENVOLVIMENTO.md`](./EXECUCAO_DESENVOLVIMENTO.md), fase 1). Na pasta de trabalho, com a árvore limpa:

```powershell
git fetch origin
git switch homologacao
git pull --ff-only
git merge --no-ff origin/desenvolvimento
git push origin homologacao
git switch desenvolvimento
git pull --ff-only
```

**Ao terminar, a pasta de trabalho fica na `desenvolvimento`.** Para começar algo novo, crie a tarefa a partir da `main` ([`EXECUCAO_DESENVOLVIMENTO.md`](./EXECUCAO_DESENVOLVIMENTO.md), "Começar uma tarefa nova").

Em até ~3 minutos chega a notificação. A ida para a produção é **merge da tarefa na `main`** ([`EXECUCAO_PRODUCAO.md`](./EXECUCAO_PRODUCAO.md), fase 1), não da `homologacao`, que pode ter tarefas ainda não aprovadas.

**Alterações pendentes na pasta de trabalho:** se forem da tarefa atual, rode antes a fase 1 do roteiro do dev (ela commita e leva para a `desenvolvimento`). Se forem de outra sessão e não puderem ser commitadas agora, não use `git switch` (as alterações iriam junto ou o merge travaria). Faça o merge numa *worktree* temporária, que é uma segunda pasta do mesmo repositório, e não toque na pasta de trabalho:

```powershell
$wt = "$env:TEMP\ofertio-hml-merge"
git fetch origin
git worktree add $wt homologacao
git -C $wt pull --ff-only origin homologacao
git -C $wt merge --no-ff origin/desenvolvimento
dotnet build "$wt\Ofertio.CI.slnf" -c Release; dotnet test "$wt\Ofertio.Tests\Ofertio.Tests.csproj" -c Release --no-build
git -C $wt push origin homologacao
git worktree remove --force $wt
```

Neste caso a pasta de trabalho continua onde estava; troque para a `desenvolvimento` depois de resolver as alterações pendentes.

Para validar antes do push, use o `Ofertio.CI.slnf` (o mesmo filtro da CI): a `Ofertio.sln` referencia um projeto fora do repositório (`Tecso.LerArquivos`), que só existe na pasta de trabalho.

**Encoding:** todo arquivo `.cs`, `.razor`, `.json`, `.css`, `.html`, `.md` e `.ps1` vai para o git em UTF-8 **com BOM** ([`rules/encoding-standards.md`](./rules/encoding-standards.md)). A esteira roda o `NormalizarEncodingPrecoce.ps1` só na pasta dela; o que chegar sem BOM continua sem BOM no repositório. Antes do commit, rode `.\NormalizarEncodingPrecoce.ps1` na pasta de trabalho.

**Realinhar a `desenvolvimento` e a `homologacao` com a `main`** (quando acumularem tarefas recusadas ou abandonadas). São as únicas branches em que reescrever o histórico é permitido:

```powershell
git fetch origin
git switch desenvolvimento
git reset --hard origin/main
git push --force-with-lease origin desenvolvimento
git switch homologacao
git reset --hard origin/main
git push --force-with-lease origin homologacao
git switch desenvolvimento
```

Depois, faça de novo o merge das tarefas que ainda estão em teste na `desenvolvimento` (fase 1 do roteiro do dev) e publique a homologação (fase 5). A esteira publica o resultado.

## Fase 6 — Desligar e contingência

**Desligar ao terminar os testes** (libera a memória do Docker):

```powershell
C:\Programacao\Tecso.Ofertio.Homologacao\Parar-Homologacao.ps1
```

`stop` só desliga os containers; os volumes continuam. O script também fecha o Docker Desktop e roda `wsl --shutdown` (que desliga também outras distribuições WSL abertas). Para religar sem commit novo, abra o Docker Desktop: os containers sobem sozinhos (`restart: always`).

**Publicar de novo o mesmo commit** (por exemplo, depois de corrigir o `.env` ou quando a última tentativa falhou):

```powershell
C:\Programacao\Tecso.Ofertio.Homologacao\Vigiar-Homologacao.ps1 -Forcar
```

**Publicação manual** (contingência, com o Docker aberto), sempre na pasta da esteira:

```powershell
cd C:\Programacao\Tecso.Ofertio.Homologacao
.\Publicar-Homologacao-Docker.ps1            # ou -SemTestes
```

> **Conceito Docker: `stop` x `down` x `down -v`.** `stop` só desliga os containers. `down` apaga os containers, mas mantém os volumes. **`down -v` apaga também os volumes, ou seja, o banco.** Não use `-v`.

## Diferenças em relação à produção

| Item | Produção | Homologação | Motivo |
|---|---|---|---|
| Quando está no ar | sempre | só depois de um push na `homologacao`, até o `Parar-Homologacao.ps1` | economizar memória na máquina local |
| `ASPNETCORE_ENVIRONMENT` | `Production` | `Homologacao` | carrega `appsettings.Homologacao.json` (sandbox, URLs de teste) |
| Domínio do Caddy | `ofertio.com.br` | `dev.ofertio.com.br` + `:80` local | outro DNS; `:80` para `http://localhost` |
| Certificado | Let's Encrypt emitido pelo Caddy | `tls internal`; o público é do Cloudflare | o tráfego chega pelo túnel `cloudflared`, e o Let's Encrypt não alcança a máquina |
| Portas do Caddy no host | `80/443` | `80` e `7002` (`HML_HTTP_PORT` / `HML_HTTPS_PORT`) | o túnel aponta para `https://127.0.0.1:7002` |
| Cabeçalhos de proxy | Caddy é a borda | `trusted_proxies private_ranges` no Caddy | preserva o `X-Forwarded-Proto=https` do Cloudflare |
| Portas do banco e RabbitMQ | só rede interna | também em `127.0.0.1` | SSMS (`127.0.0.1,1433`) e painel do RabbitMQ |
| Migrations | script idempotente aplicado com `sqlcmd` | `dotnet ef database update` pela esteira, com `.bak` antes | a esteira roda no Windows, com o SDK |
| Memória do SQL Server | sem teto (Express nos dois) | `MSSQL_MEMORY_LIMIT_MB=1536` | máquina de 16 GB |
| Limites de memória | sem limite | `mem_limit` por serviço + `DOTNET_gcServer=0` | Docker limitado a 5 GB |
| Evolution API (WhatsApp) | não documentada na VPS | `ofertio-evolution` v2.3.7 + Postgres 15 | integração WhatsApp |
| URLs públicas da API | appsettings de produção | `Telegram__WebhookBaseUrl`, `Ofertio__ShortLinks__PublicBaseUrl`, `Email__PublicBaseUrl` = `https://dev.ofertio.com.br` | domínio de homologação |
| Shopee Open Platform | `partner.shopeemobile.com`, push em `https://ofertio.com.br/api/webhooks/shopee` | `partner.test-stable.shopeemobile.com`, push em `https://dev.ofertio.com.br/api/webhooks/shopee` (`appsettings.Homologacao.json`) | partner de teste da Shopee, sem lojas reais |
| Atalhos de homologação (`code_*`, tokens fictícios, URL sandbox) | desligados | ligados, exceto o OAuth da plataforma que tiver credencial real no cofre | testar telas sem conta real, sem risco na produção |
| Banco | `Ofertio` só da produção | `Ofertio` só da homologação (o dev usa o SQLEXPRESS) | cada ambiente com o seu banco |

## O que não fazer

- Não editar, commitar nem deixar arquivo dentro de `C:\Programacao\Tecso.Ofertio.Homologacao`: a esteira faz `reset --hard` e `clean -fd` e apaga o que estiver lá (exceto `.env` e `logs\`).
- Não editar uma migration que já chegou na `homologacao`: o banco da hml já a aplicou. Para corrigir, crie uma migration nova.
- Não rodar `docker compose down -v` nem apagar os volumes `ofertio_sqlserver_data`, `ofertio_api_appdata`, `ofertio_uploads` e `ofertio_evolution_pg`.
- Não editar `docker-compose.yml` para resolver algo da homologação. Use `docker-compose.hml.yml` e registre a diferença acima.
- Não usar as portas 80 e 7002 em sites do IIS.
- Não usar este roteiro para a produção. Produção é [`EXECUCAO_PRODUCAO.md`](./EXECUCAO_PRODUCAO.md), na VPS.
