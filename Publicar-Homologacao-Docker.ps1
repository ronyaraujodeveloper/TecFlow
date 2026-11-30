<#
.SYNOPSIS
    Publica a homologação (dev.ofertio.com.br) em Docker, espelhando a produção.

.DESCRIPTION
    Roteiro completo em docs/EXECUCAO_HOMOLOGACAO.md. Regra: docs/rules/ambientes-docker.md.
    Normalmente quem chama é a esteira (Vigiar-Homologacao.ps1), na pasta
    C:\Programacao\Tecso.Ofertio.Homologacao, depois de um push na branch "homologacao".

    1. Confere a árvore (só publica commit, nunca alteração solta).
    2. Build e testes (opcional: -SemTestes).
    3. Build das imagens api/webui (os containers em execução não mudam).
    4. Sobe só o banco.
    5. Se houver migration pendente: backup .bak e migration. Se falhar, para aqui:
       a API/WebUi antigas continuam no ar.
    6. Sobe todos os serviços (perfil "app").
    7. Smoke test e registro do commit publicado em logs\publicado.txt.

.EXAMPLE
    .\Publicar-Homologacao-Docker.ps1
    .\Publicar-Homologacao-Docker.ps1 -SemTestes
    .\Publicar-Homologacao-Docker.ps1 -Pasta C:\Programacao\Tecso.Ofertio.Homologacao
#>
param(
    [switch]$SemTestes,
    [string]$Pasta = $PSScriptRoot,
    # Contingência: publica mesmo com alteração sem commit (o commit registrado não corresponde ao que subiu).
    [switch]$PermitirAlteracoes
)

$ErrorActionPreference = 'Stop'
Set-Location $Pasta

$compose = @('-f', 'docker-compose.yml', '-f', 'docker-compose.local.yml', '-f', 'docker-compose.hml.yml', '--profile', 'app')

if (-not (Test-Path '.env')) {
    throw "Arquivo .env não encontrado em $Pasta. Copie o .env da homologação para esta pasta (docs/EXECUCAO_HOMOLOGACAO.md, fase 0)."
}

function Get-EnvValue([string]$nome) {
    (Get-Content .env | Where-Object { $_ -like "$nome=*" }) -replace "^$nome=", ''
}

Write-Host "1/7 Conferindo a árvore do git..." -ForegroundColor Cyan
$commit = (git rev-parse --short HEAD).Trim()
$branch = (git rev-parse --abbrev-ref HEAD).Trim()
$sujo = git status --porcelain
if ($sujo -and -not $PermitirAlteracoes) {
    throw "Há alterações sem commit em $Pasta. A homologação publica só commits (use a branch 'homologacao'). Contingência: -PermitirAlteracoes.`n$($sujo -join "`n")"
}
Write-Host "    $branch @ $commit" -ForegroundColor Gray

$WarningPreference = 'SilentlyContinue'
.\NormalizarEncodingPrecoce.ps1 *> $null
$WarningPreference = 'Continue'

if (-not $SemTestes) {
    Write-Host "2/7 Build e testes..." -ForegroundColor Cyan
    dotnet build -c Release
    if ($LASTEXITCODE -ne 0) { throw "Build falhou." }
    dotnet test .\Ofertio.Tests\Ofertio.Tests.csproj -c Release --no-build
    if ($LASTEXITCODE -ne 0) { throw "Testes falharam." }
}
else {
    Write-Host "2/7 Build e testes pulados (-SemTestes)." -ForegroundColor Yellow
}

Write-Host "3/7 Build das imagens api e webui..." -ForegroundColor Cyan
docker compose @compose build api webui
if ($LASTEXITCODE -ne 0) { throw "docker compose build falhou." }

Write-Host "4/7 Subindo o banco..." -ForegroundColor Cyan
docker compose @compose up -d sqlserver
if ($LASTEXITCODE -ne 0) { throw "docker compose up sqlserver falhou." }
# O SQL vai pela entrada padrão e a senha é lida DENTRO do container (SQLCMDPASSWORD), sem aspas duplas no
# argumento: o PowerShell 5.1 não escapa aspas internas ao chamar executáveis.
function Invoke-SqlNoContainer([string]$sql) {
    $sql | docker exec -i ofertio-db bash -c 'SQLCMDPASSWORD=$MSSQL_SA_PASSWORD /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b'
}
$pronto = $false
for ($i = 0; $i -lt 30 -and -not $pronto; $i++) {
    # Com stderr redirecionado e ErrorAction Stop, o PowerShell 5.1 transforma o erro do sqlcmd em exceção.
    $ErrorActionPreference = 'Continue'
    Invoke-SqlNoContainer 'SELECT 1' *> $null
    $codigo = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    if ($codigo -eq 0) { $pronto = $true } else { Start-Sleep -Seconds 4 }
}
if (-not $pronto) { throw "O SQL Server não respondeu em 2 minutos. Leia: docker logs ofertio-db --tail 80" }

Write-Host "5/7 Migrations no banco Ofertio (127.0.0.1,1433)..." -ForegroundColor Cyan
$env:ConnectionStrings__DefaultConnection = (Get-EnvValue 'SQL_CONNECTION') -replace 'Server=sqlserver,1433', 'Server=127.0.0.1,1433'   # o dotnet ef não lê user-secrets
$env:Encryption__Key = Get-EnvValue 'ENCRYPTION_KEY'   # não fica no appsettings.json
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$ef = @('--project', '.\Ofertio.Data\Ofertio.Data.csproj', '--startup-project', '.\Ofertio.API\Ofertio.API.csproj', '--context', 'AppDbContext')

$ErrorActionPreference = 'Continue'
$lista = dotnet ef migrations list @ef 2>&1
$codigo = $LASTEXITCODE
$ErrorActionPreference = 'Stop'
if ($codigo -ne 0) { throw "Não foi possível listar as migrations.`n$($lista -join "`n")" }
$pendentes = @($lista | Where-Object { "$_" -match '\(Pending\)\s*$' })

if ($pendentes.Count -gt 0) {
    Write-Host "    $($pendentes.Count) migration(s) pendente(s):" -ForegroundColor Yellow
    $pendentes | ForEach-Object { Write-Host "      $_" -ForegroundColor Yellow }
    Write-Host "    Backup antes da migration (/var/opt/mssql/data/Ofertio-pre-hml.bak)..." -ForegroundColor Cyan
    Invoke-SqlNoContainer "BACKUP DATABASE [Ofertio] TO DISK=N'/var/opt/mssql/data/Ofertio-pre-hml.bak' WITH INIT, COPY_ONLY, CHECKSUM"
    if ($LASTEXITCODE -ne 0) { throw "Backup falhou. Nenhuma migration foi aplicada." }

    dotnet ef database update @ef
    if ($LASTEXITCODE -ne 0) {
        throw "Migration falhou. A API e a WebUi antigas continuam no ar. Backup em /var/opt/mssql/data/Ofertio-pre-hml.bak. Não recrie o volume sqlserver_data; leia o erro."
    }
}
else {
    Write-Host "    Nenhuma migration pendente." -ForegroundColor Gray
}

Write-Host "6/7 Subindo os containers..." -ForegroundColor Cyan
docker compose @compose up -d
if ($LASTEXITCODE -ne 0) { throw "docker compose up falhou." }

Write-Host "7/7 Smoke test..." -ForegroundColor Cyan
Start-Sleep -Seconds 10
docker compose @compose ps --format "table {{.Name}}\t{{.Status}}"
# WebUi deve responder 200; a API (via Caddy em /api/*) responde 401 sem login, o que já prova que está no ar.
$falhas = @()
foreach ($url in 'http://localhost/', 'http://localhost/api/sistema/avisos') {
    $code = $null
    for ($i = 0; $i -lt 6 -and $code -notin 200, 401; $i++) {
        try {
            $code = (Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 30).StatusCode
        }
        catch {
            $code = if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { $_.Exception.Message }
            if ($code -notin 200, 401) { Start-Sleep -Seconds 10 }
        }
    }
    $ok = $code -in 200, 401
    Write-Host "$url -> $code" -ForegroundColor $(if ($ok) { 'Green' } else { 'Red' })
    if (-not $ok) { $falhas += "$url -> $code" }
}
if ($falhas) { throw "Smoke test falhou: $($falhas -join '; '). Leia: docker logs ofertio-api --tail 80" }

New-Item -ItemType Directory -Force -Path (Join-Path $Pasta 'logs') | Out-Null
$marcador = "$((git rev-parse HEAD).Trim()) $(Get-Date -Format 'yyyy-MM-dd HH:mm') $branch"
if ($sujo) { $marcador += ' (com alterações sem commit)' }
Set-Content -Path (Join-Path $Pasta 'logs\publicado.txt') -Value $marcador -Encoding utf8

Write-Host "Homologação publicada ($branch @ $commit). Abra https://dev.ofertio.com.br" -ForegroundColor Cyan
