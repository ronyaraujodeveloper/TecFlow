# Roteiro de deploy em produção (Docker)

> Instruções para o agente. Execute as fases em sequência quando o usuário pedir para rodar este arquivo, publicar a produção ou implantar a nova versão na VPS. Ao terminar (fase 5), deixe a pasta de trabalho na branch `desenvolvimento`.

A configuração do ambiente está em [`CONFIGURACAO_PRODUCAO_DOCKER.md`](./CONFIGURACAO_PRODUCAO_DOCKER.md). Regra dos ambientes: [`rules/ambientes-docker.md`](./rules/ambientes-docker.md). Este arquivo substitui o fluxo antigo de [`BUILD_PRODUCAO.md`](./arquivo/BUILD_PRODUCAO.md), arquivado.

Não grave senha de root, connection string, JWT, chave de criptografia nem segredo OAuth neste repositório, no commit nem na resposta ao usuário. Use a credencial que o usuário informar na conversa, ou uma chave SSH já autorizada.

Diretório: `/var/www/ofertio`. Host: `root@138.199.212.202`. Compose sempre com caminho explícito:

```bash
C="-f /var/www/ofertio/docker-compose.yml --project-directory /var/www/ofertio"
```

> **Primeiro deploy com o compose do git?** Se a VPS ainda não tem `/var/www/ofertio/.env` ou o volume `ofertio_api_appdata`, faça antes a seção [Primeiro deploy com o compose do git (uma vez)](#primeiro-deploy-com-o-compose-do-git-uma-vez). Depois disso, os deploys seguintes usam só as fases 1 a 5.

## Fase 1 — Código local

**Pré-requisito:** a tarefa já foi **validada na homologação**. O commit dela precisa estar contido no que a esteira publicou (`C:\Programacao\Tecso.Ofertio.Homologacao\logs\publicado.txt`; ver [`EXECUCAO_HOMOLOGACAO.md`](./EXECUCAO_HOMOLOGACAO.md)). Não publique a homologação nesta fase: ela já deve ter validado este código. Para conferir (sem resposta = ok):

```powershell
$publicado = (Get-Content C:\Programacao\Tecso.Ofertio.Homologacao\logs\publicado.txt -TotalCount 1).Split(' ')[0]   # linha: <commit> <data> <hora> <branch>
git merge-base --is-ancestor feat/xyz $publicado; if (-not $?) { 'A tarefa NÃO está no que a homologação publicou' }
```

Se o usuário não disser qual tarefa, liste as que estão na `homologacao` e ainda não estão na `main` (`git log --oneline --first-parent origin/main..origin/homologacao`) e pergunte.

1. Confira `git status` na pasta de trabalho. Não inclua `.env`, `.env.dev`, `*.pfx`, `App_Data` nem segredo.
2. Leve a **tarefa** (não a branch `homologacao`, que pode ter outras tarefas ainda em teste) para a `main`, que é a branch que a VPS acompanha:

```powershell
git switch main
git pull
git merge --no-ff feat/xyz
git push origin main
```

   **Pasta de trabalho ocupada** (alterações de outra tarefa ou sessão, ou a `main` já aberta com arquivos no stage): faça o merge numa *worktree* temporária e depois só avance a pasta por fast-forward, que preserva o stage:

```powershell
$wt = "$env:TEMP\ofertio-main-merge"
git fetch origin
git worktree add --detach $wt origin/main
git -C $wt merge --no-ff feat/xyz
git -C $wt push origin HEAD:main
git worktree remove --force $wt
git merge --ff-only origin/main      # só se a pasta de trabalho estiver na main
```

3. Confira se o CI da `main` ficou verde (aba Actions do GitHub, ou `gh run list --branch main --limit 1`). Se ficou vermelho, corrija antes de seguir. Aviso amarelo (ex.: nulo, CS8604) não bloqueia, mas abra uma tarefa para corrigir.
4. Se houver migrations novas desde a última aplicada na produção, gere o script idempotente e versione em `scripts/producao/`. Os valores vêm do `.env` da **pasta da homologação**, porque a pasta de trabalho não tem mais `.env` (o dev usa o `.env.dev`):

```powershell
$envHml = 'C:\Programacao\Tecso.Ofertio.Homologacao\.env'
$env:ConnectionStrings__DefaultConnection = ((Get-Content $envHml | Where-Object { $_ -like 'SQL_CONNECTION=*' }) -replace '^SQL_CONNECTION=', '') -replace 'Server=sqlserver,1433', 'Server=127.0.0.1,1433'
$env:Encryption__Key = (Get-Content $envHml | Where-Object { $_ -like 'ENCRYPTION_KEY=*' }) -replace '^ENCRYPTION_KEY=', ''   # não fica no appsettings.json
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet ef migrations script <UltimaMigrationDaProducao> --idempotent --output .\scripts\producao\migrations-pendentes-<de>-ate-<ate>.sql --project .\Ofertio.Data\Ofertio.Data.csproj --startup-project .\Ofertio.API\Ofertio.API.csproj --context AppDbContext
```

Teste o script no **banco da homologação** antes (container `ofertio-db`, igual ao da produção; o Docker precisa estar aberto). Como lá a esteira já aplicou tudo, ele precisa rodar sem erro e sem alterar nada:

```powershell
docker cp .\scripts\producao\<script>.sql ofertio-db:/tmp/migrations.sql
docker exec ofertio-db bash -c 'SQLCMDPASSWORD=$MSSQL_SA_PASSWORD /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -I -d Ofertio -i /tmp/migrations.sql' ; if ($LASTEXITCODE -eq 0) { 'SCRIPT OK' }
```

Bloco de `migrationBuilder.Sql` que cita coluna removida depois precisa estar dentro de `EXEC(N'...')`, senão o script idempotente falha na compilação. Commit e push do script na `main` antes da fase 2.

## Fase 2 — Atualizar o código na VPS

**Acesso:** o agente só entra na VPS com uma chave SSH já autorizada em `/root/.ssh/authorized_keys`. Teste com `ssh -o BatchMode=yes root@138.199.212.202 'cd /var/www/ofertio && git rev-parse --short HEAD'`. Se responder `Permission denied`, pare e combine com o usuário: ou ele autoriza a chave pública da máquina, ou ele mesmo roda as fases 2 a 4 e cola a saída da fase 4 na conversa. Não peça a senha do root no chat (ela ficaria no histórico).

```bash
cd /var/www/ofertio
df -h / | tail -1                       # precisa de folga (o build usa ~10 GB de cache)
eval "$(ssh-agent -s)"
ssh-add ~/.ssh/id_ed25519_ofertio
git pull origin main
```

Se o disco estiver acima de 80%, antes do pull: `docker builder prune -af && docker image prune -af` (não toca em containers rodando nem em volumes).

**Variáveis novas no `.env`:** a partir do commit que tirou os segredos dos `appsettings` (27/11/2026), o compose exige `WEBHOOK_SECRET` e não sobe sem ela. Confira antes de subir:

```bash
grep -c '^WEBHOOK_SECRET=.\{16,\}' .env   # esperado: 1 (sem mostrar o valor)
```

Se der 0, siga o item C4 do [roteiro de segredos](./auditoria/ROTEIRO_BACKUP_E_SEGREDOS.md): gerar o valor, gravar no `.env` e registrar de novo o webhook do Telegram (e da Evolution, se houver).

## Fase 3 — Backup, migrations e subida

1. **Backup do banco** antes de qualquer migration:

```bash
docker exec ofertio-db bash -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C -b -Q "BACKUP DATABASE [Ofertio] TO DISK=N'\''/var/opt/mssql/data/Ofertio-pre-deploy.bak'\'' WITH INIT, COPY_ONLY, CHECKSUM"'
```

2. **Migrations** (script idempotente e transacional; se falhar, nada é aplicado). O `-I` liga `QUOTED_IDENTIFIER`: sem ele, índice filtrado falha com `Msg 1934` (aconteceu no deploy de 23/11/2026; o rollback foi automático):

```bash
docker cp scripts/producao/<script>.sql ofertio-db:/tmp/migrations.sql
docker exec ofertio-db bash -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C -b -I -d Ofertio -i /tmp/migrations.sql' && echo "MIGRATIONS OK"
docker exec ofertio-db bash -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C -h -1 -W -Q "SELECT TOP 1 MigrationId FROM Ofertio.dbo.__EFMigrationsHistory ORDER BY 1 DESC"'
```

3. **Build e subida:**

```bash
docker compose $C build api webui
docker compose $C up -d
```

O build usa `DOTNET_NUGET_SIGNATURE_VERIFICATION=false` e o `nuget.config` (Refit `NU3012`). Use `--no-cache` só quando o restore ou a imagem base estiver corrompido.

Não apague o volume `sqlserver_data`. Nunca rode `dotnet ef database update` numa base vazia (a migration inicial falha).

## Fase 4 — Verificação

```bash
docker ps --format 'table {{.Names}}\t{{.Status}}'
curl -s -o /dev/null -w 'home:%{http_code}\n' --max-time 20 https://ofertio.com.br/
curl -s -o /dev/null -w 'api:%{http_code}\n' --max-time 20 https://ofertio.com.br/api/sistema/avisos
docker logs ofertio-api --tail 300 2>&1 | grep -E "Hosting environment|Bus started|CryptographicException|SqlException|fail:"
du -h $(docker inspect -f '{{.LogPath}}' ofertio-api)
```

O esperado:

- os 5 containers em `Up`, sem reinício em loop;
- home `200`, API `401` (no ar, sem login);
- `Hosting environment: Production`, `Bus started: rabbitmq://rabbitmq/`, sem `CryptographicException` (as chaves do Data Protection foram preservadas);
- o login com Google funciona; uma imagem enviada aparece (`/uploads/...` responde `200`);
- o log da API fica pequeno (limite 3 × 50 MB; o exportador de console do OpenTelemetry está desligado).

**Shopee** ([`rules/marketplaces-oauth.md`](./rules/marketplaces-oauth.md), seção 6.1). Com `Hosting environment: Production`, os atalhos de homologação ficam desligados: sem credencial real, a Shopee falha com erro claro em vez de simular sucesso.

```bash
docker logs ofertio-api --tail 500 2>&1 | grep -iE "Shopee Open Platform sem credenciais|Invalid Signature|error_auth|Loja Shopee .* desativada"
curl -s -o /dev/null -w 'webhook-shopee:%{http_code}\n' -X POST https://ofertio.com.br/api/webhooks/shopee -d '{}'
```

- Sem linhas no primeiro comando, ou só a de credenciais se o app da Shopee ainda não foi cadastrado.
- O webhook sem assinatura responde `401`: a rota está no ar e recusa push falso.
- O console da Shopee (open.shopee.com → app → Push Mechanism) tem a URL `https://ofertio.com.br/api/webhooks/shopee`, e o cofre do Master da produção tem o Partner ID e a Partner Key de **produção** (os de teste ficam só na homologação).

Migrations: a última aplicada na produção é `20261119225813_AddMenuItemKindAndComponents`. A fase 5 da Shopee (venda por link, 02/12/2026) criou `20261202214144_AddAffiliateConversions` (só a tabela `AffiliateConversions` e 3 índices). O script é `scripts/producao/migrations-pendentes-20261119-ate-20261202.sql`; teste-o no banco da homologação (fase 1, item 4) depois que a esteira publicar essa entrega. Depois do deploy, o `ShopeeConversionSyncWorker` (1 h) começa a importar as vendas das contas Shopee com AppId/Secret.

Se um container reiniciar, leia `docker logs <nome> --tail 80` antes de alterar outra coisa. Se o login Google devolver 500, leia o log da API no horário do `POST /api/auth/tiktok/login`.

**Voltar atrás:** na VPS, `git checkout <tag anterior>` (lista: `git tag --sort=-creatordate | head`) + `docker compose $C build api webui && docker compose $C up -d`. Se a migration tiver causado o problema, restaure `/var/opt/mssql/data/Ofertio-pre-deploy.bak`. Depois de corrigir, volte a VPS para a `main` (`git checkout main && git pull origin main`).

## Fase 5 — Tag da versão

Depois da verificação, marque o commit que está rodando na produção. Assim sempre se sabe o que está no ar e para onde voltar. Na pasta de trabalho:

```powershell
git switch main
git pull
$tag = 'v' + (Get-Date -Format 'yyyy.MM.dd')        # segundo deploy no mesmo dia: acrescente -2, -3...
git tag -a $tag -m "Deploy de produção $(Get-Date -Format 'dd/MM/yyyy HH:mm')"
git push origin $tag
```

Confira se o commit da tag é o mesmo da VPS: `git rev-parse --short $tag` aqui e `git rev-parse --short HEAD` em `/var/www/ofertio`. O changelog é o `git log <tag anterior>..<tag>`.

**Voltar para a `desenvolvimento`** (último passo). Se a `main` ganhou commit que a `desenvolvimento` não tem (por exemplo, o script de migration em `scripts/producao/`), leve-o junto:

```powershell
git switch desenvolvimento
git pull --ff-only
git merge --no-ff origin/main     # "Already up to date" = nada a levar
git push origin desenvolvimento
```

**Ao terminar, a pasta de trabalho fica na `desenvolvimento`.** Para começar algo novo, crie a tarefa a partir da `main` ([`EXECUCAO_DESENVOLVIMENTO.md`](./EXECUCAO_DESENVOLVIMENTO.md), "Começar uma tarefa nova").

## Fase 6 — O que não fazer

- Não commitar a partir da VPS.
- Não colocar senha no `docker-compose.yml` versionado. Segredo fica no `.env` da VPS.
- Não usar `docker compose down -v` nem remover os volumes `ofertio_sqlserver_data`, `ofertio_api_appdata` e `ofertio_uploads`.
- Não usar `docker compose up --force-recreate` sem antes conferir que as chaves estão no volume `ofertio_api_appdata`.
- Não apontar `OrquestradorApi:BaseUrl` de Development para `http://api:8080`. Esse host só existe na rede Docker.

---

## Primeiro deploy com o compose do git (uma vez)
> **Feito em 23/11/2026.** A VPS já está no compose do git, com `.env`, volume `ofertio_api_appdata` (chave `key-9b6516f4…` migrada) e migrations até `20261119225813_AddMenuItemKindAndComponents`. Esta seção fica como histórico. Diferenças encontradas: além dos arquivos listados no passo C, a VPS tinha `Ofertio.API/appsettings.json` alterado (versão antiga reduzida) e `appsettings.Production.json` (API e WebUi) e `Ofertio.WebUi/wwwroot/appsettings.json` não rastreados, com o segredo do Google. O último era **servido publicamente** em `/appsettings.json`. Todos foram para `/root/ofertio-config-backup` e saíram da pasta. Não recriar arquivos com segredo dentro de `wwwroot`.

Até 20/11/2026 a VPS rodava um compose próprio: segredos escritos no arquivo, sem `.env`, sem volumes na API e na WebUi, chave do Data Protection **dentro do container** em `/usr/share/Ofertio/DataProtectionKeys/` (caminho padrão, porque `DataProtection:KeysPath` não era definido) e log sem limite (19 GB, que derrubou o site em 16/11). Estado conferido em 20/11/2026: nenhuma imagem em `/app/wwwroot/uploads` e nenhuma sessão do Telegram, ou seja, **só a chave precisa ser migrada**.

Faça na ordem. Os passos A a D não mexem nos containers em execução: o site continua no ar até o passo E.

**A. Guardar as cópias atuais da VPS**

```bash
cd /var/www/ofertio
mkdir -p /root/ofertio-config-backup
cp docker-compose.yml Caddyfile nuget.config /root/ofertio-config-backup/
cp Ofertio.API/Dockerfile /root/ofertio-config-backup/Dockerfile.api
cp Ofertio.WebUi/Dockerfile /root/ofertio-config-backup/Dockerfile.webui
```

**B. Criar o `.env` com os valores que a produção usa hoje** (lidos do compose antigo; nada é exibido na tela):

```bash
OLD=/root/ofertio-config-backup/docker-compose.yml
val() { grep -m1 -E "^\s*-\s*$1=" "$OLD" | sed -E "s/^\s*-\s*$1=//"; }
umask 077
cat > /var/www/ofertio/.env <<EOF
MSSQL_SA_PASSWORD=$(val MSSQL_SA_PASSWORD)
SQL_CONNECTION=$(val ConnectionStrings__DefaultConnection)
RABBITMQ_USER=$(val RABBITMQ_DEFAULT_USER)
RABBITMQ_PASSWORD=$(val RABBITMQ_DEFAULT_PASS)
ENCRYPTION_KEY=$(val Encryption__Key)
JWT_KEY=$(val Jwt__Key)
GOOGLE_CLIENT_ID=$(val Authentication__Google__ClientId)
GOOGLE_CLIENT_SECRET=$(val Authentication__Google__ClientSecret)
EOF
grep -E '^[A-Z_]+=$' /var/www/ofertio/.env && echo "ATENÇÃO: há variável vazia acima" || echo ".env completo"
```

`ENCRYPTION_KEY` e `JWT_KEY` **têm que ser os mesmos de hoje**: com outra chave, os segredos criptografados no banco ficam ilegíveis e todos os usuários são deslogados.

**C. Atualizar o código** (as cópias antigas viram rastreadas pelo git, então remova-as antes; o backup está no passo A):

```bash
cd /var/www/ofertio
rm docker-compose.yml Caddyfile nuget.config Ofertio.API/Dockerfile Ofertio.WebUi/Dockerfile
eval "$(ssh-agent -s)"; ssh-add ~/.ssh/id_ed25519_ofertio
git pull origin main
diff /root/ofertio-config-backup/Caddyfile Caddyfile      # esperado: só a remoção do www.ofertio.com.br
docker compose $C config --quiet && echo "compose OK"
```

**D. Copiar a chave do Data Protection para o volume novo** (o container atual continua rodando):

```bash
mkdir -p /root/ofertio-dpkeys
docker cp ofertio-api:/usr/share/Ofertio/DataProtectionKeys/. /root/ofertio-dpkeys/
ls /root/ofertio-dpkeys                                   # esperado: key-*.xml
docker volume create ofertio_api_appdata
docker run --rm -v ofertio_api_appdata:/data -v /root/ofertio-dpkeys:/src:ro alpine \
  sh -c 'mkdir -p /data/OfertioDataProtectionKeys /data/telegram-sessions && cp /src/*.xml /data/OfertioDataProtectionKeys/ && ls -R /data'
```

**E. Backup, migrations, build e subida:** fase 3 completa, com o script `scripts/producao/migrations-pendentes-20261028-ate-20261119.sql` (8 migrations: de `20261108203538_AddTermsVersionsAndAcceptance` até `20261119225813_AddMenuItemKindAndComponents`). O `up -d` recria `ofertio-api`, `ofertio-webui`, `ofertio-rabbitmq` e `ofertio-caddy` com a configuração nova. O `ofertio-db` mantém o volume e os dados. O site fica fora por cerca de 1 minuto.

**F. Verificação:** fase 4. Confira especialmente:
- nenhuma `CryptographicException` no log da API (a chave foi lida do volume);
- `docker exec ofertio-api ls /app/App_Data/OfertioDataProtectionKeys` mostra a mesma `key-*.xml` do passo D.

**G. Depois de validado**, apagar as cópias temporárias: `rm -rf /root/ofertio-dpkeys` (o backup do compose antigo em `/root/ofertio-config-backup` contém senhas; apague quando não precisar mais voltar atrás).
