# Roteiro de desenvolvimento (IIS local + SQL Express)

> Instruções para o agente. Quando o usuário pedir para **rodar este arquivo**, **publicar no dev** ou **entregar no dev**, faça a fase 1: commitar tudo o que está pendente na branch da tarefa, levar para a branch `desenvolvimento` e publicar no IIS. As demais fases são para preparar ou validar o ambiente.

O desenvolvimento roda **na máquina local, sem Docker**: a API e a WebUi no **IIS**, o banco no **SQL Server Express** do Windows. É o ambiente mais leve. O que ele não cobre se testa na homologação (Docker, igual à produção), que recebe o que está na `desenvolvimento` ([`EXECUCAO_HOMOLOGACAO.md`](./EXECUCAO_HOMOLOGACAO.md)).

**Fluxo das branches:**

```
feat/xyz ──(este roteiro)──► desenvolvimento ──(roteiro da hml)──► homologacao ──► esteira
feat/xyz ──(roteiro da produção, depois de validada na hml)──────────────────► main ──► VPS
```

- Cada tarefa tem a sua branch (`feat/`, `fix/`, `docs/`, `chore/`), **criada a partir da `main`** (seção abaixo).
- `desenvolvimento` e `homologacao` são branches de **integração**: só recebem merge, nunca commit direto.
- A produção recebe a **tarefa**, não a `desenvolvimento` nem a `homologacao`. Assim uma tarefa aprovada pode ir sozinha, mesmo com outra ainda em teste.

## Começar uma tarefa nova

```powershell
git fetch origin
git switch -c feat/nome-da-tarefa origin/main
```

A tarefa nasce da `main` para poder ir sozinha para a produção. Se nascesse da `desenvolvimento`, levaria junto tudo o que ainda não foi aprovado.

| | Endereço | Site / pool do IIS |
|---|---|---|
| WebUi | `http://localhost:8102` | `Ofertio.Dev.WebUi` / `OfertioDevWebUiPool` |
| API | `http://localhost:8101` | `Ofertio.Dev.API` / `OfertioDevApiPool` |
| Banco | `.\SQLEXPRESS`, banco `Ofertio` | — |
| Arquivos | `C:\inetpub\Ofertio.Dev\{api,webui,uploads,App_Data}` | — |

As portas **80 e 7002 são do Docker da homologação** (Caddy + túnel do `dev.ofertio.com.br`) e não podem ser usadas no IIS.

**Fica de fora do dev (teste na homologação):**

- **Mais de 3 abas ao mesmo tempo.** O IIS do Windows 10 Home aceita só 3 requisições simultâneas, e cada aba do Blazor segura uma conexão; a quarta trava.
- **Rotinas em segundo plano** (disparos no WhatsApp/Telegram, Radar, UserBot, cobrança...): desligadas por `BackgroundWorkers__Enabled=false`. O banco do dev é uma cópia da homologação: ligadas, elas postariam de verdade nos mesmos grupos, e a sessão do Telegram brigaria com a da hml. Para testar uma rotina, veja a fase 3.
- **RabbitMQ** (resposta automática a comentários de redes sociais): desligado por `RabbitMq__Enabled=false`. A API usa um publicador que não faz nada.
- **Webhooks** (mensagens recebidas pelo WhatsApp e pelo Telegram): eles chamam um endereço público, que é o `dev.ofertio.com.br` (homologação). O `localhost` não é alcançável da internet.

Regra dos ambientes: [`rules/ambientes-docker.md`](./rules/ambientes-docker.md). Roteiros irmãos: [`EXECUCAO_HOMOLOGACAO.md`](./EXECUCAO_HOMOLOGACAO.md) e [`EXECUCAO_PRODUCAO.md`](./EXECUCAO_PRODUCAO.md).

## Fase 0 — Pré-requisitos (uma vez por máquina)

1. **IIS** com o **ASP.NET Core Hosting Bundle do .NET 8** (o mesmo que o IIS antigo usava). Para conferir: `Get-WebGlobalModule | Where-Object Name -like 'AspNetCore*'`.
2. **SQL Server Express** (`MSSQL$SQLEXPRESS`) rodando, em início automático: `Get-Service 'MSSQL$SQLEXPRESS'`. O `sqlcmd` vem junto (`C:\Program Files\Microsoft SQL Server\Client SDK\ODBC\170\Tools\Binn`).
3. **Sites antigos do IIS** (`Ofertio.API`, `Ofertio.WebUi`, `Default Web Site`), que ocupam as portas 80, 5000, 5001, 7001 e 7002. Remova-os, num PowerShell **como administrador**:

```powershell
Import-Module WebAdministration
'Ofertio.API', 'Ofertio.WebUi', 'Default Web Site' | ForEach-Object { if (Test-Path "IIS:\Sites\$_") { Remove-Website -Name $_ } }
'OfertioApiPool', 'OfertioWebUiPool' | ForEach-Object { if (Test-Path "IIS:\AppPools\$_") { Remove-WebAppPool -Name $_ } }
Set-Service W3SVC -StartupType Automatic
```

4. **Configuração do dev:** copie `.env.dev.example` para `.env.dev` (fora do git) e preencha. O script grava essas variáveis no `web.config` publicado. A `Encryption__Key` precisa ser **a mesma do banco restaurado** (a do `.env` da homologação), senão os segredos gravados no banco ficam ilegíveis.
5. **Banco `Ofertio` no SQLEXPRESS**, restaurado a partir do banco da homologação. Com o Docker da homologação aberto, num PowerShell **como administrador** (a pasta de backup fica em `Program Files`):

```powershell
# 1) backup dentro do container e cópia para a pasta de backup do SQLEXPRESS
"BACKUP DATABASE [Ofertio] TO DISK=N'/var/opt/mssql/data/Ofertio-para-dev.bak' WITH INIT, COPY_ONLY" |
  docker exec -i ofertio-db bash -c 'SQLCMDPASSWORD=$MSSQL_SA_PASSWORD /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b'
$pastaBackup = 'C:\Program Files\Microsoft SQL Server\MSSQL16.SQLEXPRESS\MSSQL\Backup'
docker cp ofertio-db:/var/opt/mssql/data/Ofertio-para-dev.bak "$pastaBackup\Ofertio-para-dev.bak"

# 2) nomes lógicos dos arquivos (hoje: AutomacaoSociais e AutomacaoSociais_log)
sqlcmd -S .\SQLEXPRESS -E -Q "RESTORE FILELISTONLY FROM DISK=N'$pastaBackup\Ofertio-para-dev.bak'"

# 3) restauração (substitui o banco Ofertio do SQLEXPRESS, se existir)
$dados = 'C:\Program Files\Microsoft SQL Server\MSSQL16.SQLEXPRESS\MSSQL\DATA'
sqlcmd -S .\SQLEXPRESS -E -b -Q "RESTORE DATABASE [Ofertio] FROM DISK=N'$pastaBackup\Ofertio-para-dev.bak' WITH MOVE N'AutomacaoSociais' TO N'$dados\Ofertio.mdf', MOVE N'AutomacaoSociais_log' TO N'$dados\Ofertio_log.ldf', REPLACE"
```

   No primeiro comando, o SQL vai pela entrada padrão e o `$MSSQL_SA_PASSWORD` (entre aspas simples) é lido **dentro** do container: a senha não aparece no comando, e não há aspas duplas no argumento, que o PowerShell 5.1 quebraria. **Nunca** crie o banco do zero com `dotnet ef database update`: a migration inicial altera `Usuarios` e falha em base vazia.

6. **Sites e pools novos** (PowerShell **como administrador**, na pasta de trabalho). O script cria as pastas em `C:\inetpub\Ofertio.Dev`, os pools, os sites nas portas 8101/8102, as permissões e o login `IIS APPPOOL\OfertioDevApiPool` no SQLEXPRESS (`db_owner` no banco `Ofertio`), e publica:

```powershell
.\Publicar-Desenvolvimento-IIS.ps1 -Configurar
```

## Fase 1 — Entregar no dev

PowerShell **como administrador**, na pasta de trabalho, na branch da tarefa (no exemplo, `feat/xyz`):

```powershell
# 1) commitar tudo o que está pendente na tarefa
.\NormalizarEncodingPrecoce.ps1
git status
git add -A
git commit -m "<mensagem que descreve a mudança>"
git push -u origin feat/xyz

# 2) levar a tarefa para a desenvolvimento
git switch desenvolvimento
git pull --ff-only
git merge --no-ff feat/xyz
git push origin desenvolvimento

# 3) publicar no IIS o que está na desenvolvimento
.\Publicar-Desenvolvimento-IIS.ps1             # build, testes, publish, migrations, troca e smoke test
.\Publicar-Desenvolvimento-IIS.ps1 -SemTestes  # mais rápido, para iterações pequenas

# 4) voltar para a tarefa
git switch feat/xyz
```

Regras para o agente:

- Antes do `git add -A`, confira o `git status`: não inclua `.env`, `.env.dev`, `*.bak`, `*.pfx`, `App_Data` nem segredo. A mensagem do commit é escrita pelo agente, a partir das alterações.
- Sem nada pendente, pule o passo 1 e siga com o merge.
- **Na `desenvolvimento`, `homologacao` ou `main` com alterações pendentes:** não commite nelas. Pergunte o nome da tarefa e crie a branch antes (`git switch -c feat/<nome>`; as alterações vão junto).
- **Conflito no merge:** pare e mostre ao usuário os arquivos em conflito. Não resolva escolhendo um lado às cegas.
- Se a publicação no IIS falhar, a `desenvolvimento` já tem a tarefa: corrija na branch da tarefa e rode a fase 1 de novo.

O que o [`Publicar-Desenvolvimento-IIS.ps1`](../Publicar-Desenvolvimento-IIS.ps1) faz:

1. lê o `.env.dev`;
2. encoding, `dotnet build -c Release` e testes (pulados com `-SemTestes`);
3. `dotnet publish` da API e da WebUi numa pasta temporária, com `ASPNETCORE_ENVIRONMENT=Development` e as variáveis do `.env.dev` no `web.config`;
4. migrations pendentes no SQLEXPRESS, com backup `Ofertio-pre-dev.bak` antes (fase 2);
5. para os pools, espelha os arquivos (`robocopy /MIR`, preservando `logs` e `App_Data`) e religa os pools;
6. smoke test: WebUi `200`, API `401` sem login.

## Fase 2 — Mudanças no banco (migrations)

As mudanças de tabela são **migrations do EF**, criadas aqui e versionadas no git. Cada ambiente aplica só as pendentes:

| Ambiente | Quem aplica | Proteção |
|---|---|---|
| Dev | `Publicar-Desenvolvimento-IIS.ps1`, a cada publicação | `Ofertio-pre-dev.bak` (pasta Backup do SQLEXPRESS) antes, se houver pendente |
| Homologação | a esteira, antes de subir a API nova | `Ofertio-pre-hml.bak` no container; se falhar, a versão antiga continua no ar |
| Produção | script idempotente em `scripts/producao/`, testado antes no banco da homologação | `Ofertio-pre-deploy.bak` |

Criar uma migration:

```powershell
$env:ConnectionStrings__DefaultConnection = 'Server=.\SQLEXPRESS;Database=Ofertio;Trusted_Connection=True;TrustServerCertificate=True;'
$env:Encryption__Key = ((Get-Content .env.dev | Where-Object { $_ -like 'API:Encryption__Key=*' }) -replace '^API:Encryption__Key=', '')
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet ef migrations add <NomeDaMigration> --project .\Ofertio.Data\Ofertio.Data.csproj --startup-project .\Ofertio.API\Ofertio.API.csproj --context AppDbContext
```

O `dotnet ef` lê os appsettings e as **variáveis de ambiente**, mas não os user-secrets nem o `web.config`. Por isso a connection string e a `Encryption:Key` vão por variável. Migrations SQL Server: `Ofertio.Data` + `AppDbContext`. Não use `Ofertio.Infrastructure` (PostgreSQL legado).

**Regras:**

- Enquanto a migration só existe na sua branch, pode refazer: `dotnet ef migrations remove` (depois de `dotnet ef database update <MigrationAnterior>` no SQLEXPRESS).
- **Depois que ela chegou na `homologacao`, não edite mais.** O banco da hml já a aplicou. Para corrigir, crie uma migration nova.
- Bloco de `migrationBuilder.Sql` que cita coluna removida depois vai dentro de `EXEC(N'...')`, senão o script idempotente da produção falha.

## Fase 3 — Testar uma rotina em segundo plano

Acrescente no `.env.dev` a linha da rotina e publique de novo (o nome é o da classe em `Ofertio.API/Workers`):

```ini
API:BackgroundWorkers__Workers__TelegramBroadcastWorker=true
```

Cuidado: ela age sobre os grupos e canais reais que estão no banco do dev. Se a homologação estiver aberta, a mesma rotina roda lá também. Ao terminar, apague a linha e publique de novo. O log da API avisa no início quando as rotinas estão desligadas.

## Fase 4 — Depurar no Visual Studio (opcional)

Para breakpoints, rode a API pelo Visual Studio (perfil `https`, `https://localhost:7001`). Ela usa os **user-secrets**, que precisam apontar para o SQLEXPRESS e desligar as rotinas, como no `.env.dev`:

```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=.\SQLEXPRESS;Database=Ofertio;Trusted_Connection=True;TrustServerCertificate=True;" --project .\Ofertio.API\Ofertio.API.csproj
dotnet user-secrets set "BackgroundWorkers:Enabled" "false" --project .\Ofertio.API\Ofertio.API.csproj
dotnet user-secrets set "RabbitMq:Enabled" "false" --project .\Ofertio.API\Ofertio.API.csproj
```

A WebUi do Visual Studio usa a 7002 por padrão, que é a porta do Caddy da homologação. Com a homologação aberta, rode a WebUi em outra porta (`$env:Kestrel__Endpoints__Https__Url = 'https://localhost:7012'`) ou feche a homologação antes.

## Fase 5 — Verificação

- `http://localhost:8102` abre e o login com usuário e senha funciona.
- `http://localhost:8101/api/sistema/avisos` responde `401` (API no ar, sem login).
- **SSMS:** servidor `.\SQLEXPRESS`, autenticação do Windows, banco `Ofertio`.
- Se a API não subir (erro 500.30 no navegador): Visualizador de Eventos → Logs do Windows → Aplicativo, origem `IIS AspNetCore Module V2`. Para mais detalhe, ligue `stdoutLogEnabled="true"` no `C:\inetpub\Ofertio.Dev\api\web.config` (o log vai para `api\logs`).
- **Login com Google:** só funciona se `http://localhost:8102/signin-google` estiver cadastrado no Google Console e o `Authentication__Google__*` estiver preenchido no `.env.dev`.

## Diferenças em relação à produção

O dev **não segue o Docker de propósito**: ele troca fidelidade por leveza. A paridade com a produção fica com a homologação.

| Item | Produção | Desenvolvimento | Motivo |
|---|---|---|---|
| API e WebUi | containers `ofertio-api` / `ofertio-webui` (Linux) | IIS do Windows, portas 8101/8102 | ambiente leve, sem Docker |
| Banco | SQL Server Express em container | SQL Server Express do Windows (`.\SQLEXPRESS`) | consome bem menos memória que o Docker |
| `ASPNETCORE_ENVIRONMENT` | `Production` | `Development` | appsettings e logs de desenvolvimento |
| Segredos | `.env` da VPS | `.env.dev` → `web.config` publicado | o IIS não lê o `.env` |
| Requisições simultâneas | sem limite | 3 (IIS do Windows 10 Home) | limite da edição Home |
| Rotinas em segundo plano | ligadas | desligadas (`BackgroundWorkers__Enabled=false`) | banco é cópia da hml; evitar posts reais duplicados |
| RabbitMQ | container | desligado (`RabbitMq__Enabled=false`) | só os comentários de redes sociais usam |
| Webhooks WhatsApp/Telegram | chegam | não chegam | o `localhost` não é público |
| Data Protection | Linux, chaves no volume | Windows, chaves em `C:\inetpub\Ofertio.Dev\App_Data` | tokens `DP1:` gravados pela hml não abrem no dev, e vice-versa |

## O que não fazer

- Não usar as portas 80 e 7002 no IIS.
- Não versionar o `.env.dev`, `.bak` nem senhas em `appsettings*.json`.
- Não ligar todas as rotinas em segundo plano no dev.
- Não usar `api:8080` ou `sqlserver` no Development. Esses nomes só existem dentro da rede Docker.
- Não rodar `dotnet ef database update` em base vazia.
- Não editar uma migration que já chegou na `homologacao`.
- Não commitar direto na `desenvolvimento`, na `homologacao` nem na `main`: elas só recebem merge.
- Não criar tarefa nova a partir da `desenvolvimento`: ela nasce da `main`.
