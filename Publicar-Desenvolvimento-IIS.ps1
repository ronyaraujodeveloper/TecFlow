#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Publica a API e a WebUi no IIS local (ambiente de desenvolvimento, sem Docker).

.DESCRIPTION
    Roteiro completo em docs/EXECUCAO_DESENVOLVIMENTO.md.
      API   -> http://localhost:8101  (site Ofertio.Dev.API,   pool OfertioDevApiPool)
      WebUi -> http://localhost:8102  (site Ofertio.Dev.WebUi, pool OfertioDevWebUiPool)
    As portas 80 e 7002 são do Docker da homologação (Caddy + túnel do dev.ofertio.com.br).

    1. Lê o .env.dev (modelo: .env.dev.example).
    2. Build e testes (opcional: -SemTestes).
    3. dotnet publish da API e da WebUi numa pasta temporária, com as variáveis do .env.dev no web.config.
    4. Migrations pendentes no SQLEXPRESS, com backup .bak antes.
    5. Para os pools, copia os arquivos, religa os pools.
    6. Smoke test.

    -Configurar (uma vez): cria pastas, pools, sites e o login do pool no SQL Server.

.EXAMPLE
    .\Publicar-Desenvolvimento-IIS.ps1 -Configurar
    .\Publicar-Desenvolvimento-IIS.ps1
    .\Publicar-Desenvolvimento-IIS.ps1 -SemTestes
#>
param(
    [switch]$Configurar,
    [switch]$SemTestes,
    [switch]$SemMigrations,
    [string]$Raiz = 'C:\inetpub\Ofertio.Dev',
    [int]$PortaApi = 8101,
    [int]$PortaWebUi = 8102,
    [string]$InstanciaSql = '.\SQLEXPRESS'
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
Import-Module WebAdministration

$apps = @(
    @{ Nome = 'API';   Projeto = '.\Ofertio.API\Ofertio.API.csproj';     Site = 'Ofertio.Dev.API';   Pool = 'OfertioDevApiPool';   Porta = $PortaApi;   Pasta = Join-Path $Raiz 'api' },
    @{ Nome = 'WEBUI'; Projeto = '.\Ofertio.WebUi\Ofertio.WebUi.csproj'; Site = 'Ofertio.Dev.WebUi'; Pool = 'OfertioDevWebUiPool'; Porta = $PortaWebUi; Pasta = Join-Path $Raiz 'webui' }
)

# --- 1. .env.dev ---------------------------------------------------------------------------------
Write-Host "1/6 Lendo o .env.dev..." -ForegroundColor Cyan
if (-not (Test-Path '.env.dev')) {
    throw "Arquivo .env.dev não encontrado. Copie .env.dev.example para .env.dev e preencha (docs/EXECUCAO_DESENVOLVIMENTO.md, fase 0)."
}
$variaveis = @{ API = [ordered]@{ ASPNETCORE_ENVIRONMENT = 'Development' }; WEBUI = [ordered]@{ ASPNETCORE_ENVIRONMENT = 'Development' } }
foreach ($linha in Get-Content '.env.dev' -Encoding UTF8) {
    $linha = $linha.Trim()
    if (-not $linha -or $linha.StartsWith('#')) { continue }
    $alvos = @('API', 'WEBUI')
    if ($linha -match '^(API|WEBUI):(.*)$') { $alvos = @($Matches[1]); $linha = $Matches[2] }
    $i = $linha.IndexOf('=')
    if ($i -lt 1) { continue }
    $chave = $linha.Substring(0, $i).Trim()
    $valor = $linha.Substring($i + 1).Trim()
    foreach ($alvo in $alvos) { $variaveis[$alvo][$chave] = $valor }
}
foreach ($obrigatoria in 'ConnectionStrings__DefaultConnection', 'Encryption__Key', 'Jwt__Key') {
    if (-not $variaveis.API[$obrigatoria]) { throw "Preencha API:$obrigatoria no .env.dev (a API não sobe sem ela)." }
}
# HMAC-SHA256 exige chave de no mínimo 256 bits (32 bytes); mais curta, a API sobe mas o login falha (IDX10720).
$bytesJwt = [System.Text.Encoding]::UTF8.GetByteCount($variaveis.API['Jwt__Key'])
if ($bytesJwt -lt 32) {
    throw "API:Jwt__Key no .env.dev tem $bytesJwt bytes; o mínimo é 32. Gere outra com: " + '$b = New-Object byte[] 64; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); [Convert]::ToBase64String($b)'
}

# --- -Configurar: pastas, pools, sites, login SQL --------------------------------------------------
if ($Configurar) {
    Write-Host "Configurando o IIS e o SQL Server (uma vez)..." -ForegroundColor Cyan
    foreach ($sub in 'api', 'webui', 'uploads', 'App_Data\OfertioDataProtectionKeys') {
        New-Item -ItemType Directory -Force -Path (Join-Path $Raiz $sub) | Out-Null
    }
    foreach ($app in $apps) {
        $ocupada = Get-WebBinding | Where-Object { $_.bindingInformation -like "*:$($app.Porta):*" -and $_.ItemXPath -notlike "*'$($app.Site)'*" }
        if ($ocupada) { throw "A porta $($app.Porta) já está em uso por outro site do IIS: $($ocupada.ItemXPath)" }

        if (-not (Test-Path "IIS:\AppPools\$($app.Pool)")) { New-WebAppPool -Name $app.Pool | Out-Null }
        Set-ItemProperty "IIS:\AppPools\$($app.Pool)" -Name managedRuntimeVersion -Value ''   # ASP.NET Core: sem CLR clássico
        Set-ItemProperty "IIS:\AppPools\$($app.Pool)" -Name processModel.idleTimeout -Value ([TimeSpan]::Zero)   # sem "partida a frio" após 20 min

        if (-not (Test-Path "IIS:\Sites\$($app.Site)")) {
            New-Website -Name $app.Site -Port $app.Porta -PhysicalPath $app.Pasta -ApplicationPool $app.Pool | Out-Null
        }
        Write-Host "    $($app.Site) -> http://localhost:$($app.Porta) (pool $($app.Pool))" -ForegroundColor Gray
    }
    # Escrita em uploads, chaves do Data Protection e logs para as identidades dos pools.
    foreach ($app in $apps) {
        icacls $Raiz /grant "IIS AppPool\$($app.Pool):(OI)(CI)M" /T /Q | Out-Null
    }

    # Login do pool da API no SQLEXPRESS (Trusted_Connection usa a identidade do pool).
    $loginSql = "IIS APPPOOL\OfertioDevApiPool"
    $sqlLogin = @"
IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'$loginSql') CREATE LOGIN [$loginSql] FROM WINDOWS;
IF DB_ID(N'Ofertio') IS NOT NULL
BEGIN
    EXEC(N'USE [Ofertio];
        IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N''$loginSql'') CREATE USER [$loginSql] FOR LOGIN [$loginSql];
        ALTER ROLE db_owner ADD MEMBER [$loginSql];');
END
ELSE PRINT 'Banco Ofertio ainda não existe no SQLEXPRESS: restaure o .bak e rode -Configurar de novo.';
"@
    sqlcmd -S $InstanciaSql -E -b -Q $sqlLogin
    if ($LASTEXITCODE -ne 0) { throw "Não foi possível criar o login do pool no $InstanciaSql. O serviço MSSQL`$SQLEXPRESS está rodando?" }
}

foreach ($app in $apps) {
    if (-not (Test-Path "IIS:\Sites\$($app.Site)")) { throw "Site $($app.Site) não existe. Rode uma vez com -Configurar." }
}

# Serviço do IIS: precisa estar no ar para os sites ligarem ("O servidor RPC não está disponível").
# Antes, confere que nenhum site usa as portas do Caddy da homologação (80 e 7002).
$portasHml = Get-WebBinding | Where-Object { $_.bindingInformation -match ':(80|7002):' }
if ($portasHml) {
    throw "Há site do IIS nas portas 80/7002, que são do Docker da homologação: $($portasHml.ItemXPath -join '; '). Remova-o (docs/EXECUCAO_DESENVOLVIMENTO.md, fase 0)."
}
$w3svc = Get-Service W3SVC
if ($w3svc.StartType -ne 'Automatic') { Set-Service W3SVC -StartupType Automatic }
if ($w3svc.Status -ne 'Running') {
    Write-Host "Ligando o serviço do IIS (W3SVC)..." -ForegroundColor Cyan
    Start-Service W3SVC
}

# --- 2. Build e testes ---------------------------------------------------------------------------
$WarningPreference = 'SilentlyContinue'
.\NormalizarEncodingPrecoce.ps1 *> $null
$WarningPreference = 'Continue'
if (-not $SemTestes) {
    Write-Host "2/6 Build e testes..." -ForegroundColor Cyan
    dotnet build -c Release
    if ($LASTEXITCODE -ne 0) { throw "Build falhou." }
    dotnet test .\Ofertio.Tests\Ofertio.Tests.csproj -c Release --no-build
    if ($LASTEXITCODE -ne 0) { throw "Testes falharam." }
}
else {
    Write-Host "2/6 Build e testes pulados (-SemTestes)." -ForegroundColor Yellow
}

# --- 3. Publish com as variáveis no web.config ---------------------------------------------------
Write-Host "3/6 dotnet publish..." -ForegroundColor Cyan
$temp = Join-Path $env:TEMP "ofertio-dev-publish"
if (Test-Path $temp) { Remove-Item $temp -Recurse -Force }
foreach ($app in $apps) {
    $saida = Join-Path $temp $app.Nome
    dotnet publish $app.Projeto -c Release -o $saida
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish de $($app.Nome) falhou." }

    $arquivo = Join-Path $saida 'web.config'
    [xml]$xml = Get-Content $arquivo -Raw
    $modulo = $xml.SelectSingleNode('//aspNetCore')
    if (-not $modulo) { throw "web.config de $($app.Nome) sem o nó aspNetCore." }
    $lista = $modulo.SelectSingleNode('environmentVariables')
    if (-not $lista) { $lista = $modulo.AppendChild($xml.CreateElement('environmentVariables')) }
    foreach ($par in $variaveis[$app.Nome].GetEnumerator()) {
        $item = $xml.CreateElement('environmentVariable')
        $item.SetAttribute('name', $par.Key)
        $item.SetAttribute('value', $par.Value)
        $lista.AppendChild($item) | Out-Null
    }
    $xml.Save($arquivo)
}

# --- 4. Migrations no SQLEXPRESS ------------------------------------------------------------------
if (-not $SemMigrations) {
    Write-Host "4/6 Migrations no $InstanciaSql..." -ForegroundColor Cyan
    $env:ConnectionStrings__DefaultConnection = $variaveis.API['ConnectionStrings__DefaultConnection']   # o dotnet ef não lê user-secrets
    $env:Encryption__Key = $variaveis.API['Encryption__Key']
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $ef = @('--project', '.\Ofertio.Data\Ofertio.Data.csproj', '--startup-project', '.\Ofertio.API\Ofertio.API.csproj', '--context', 'AppDbContext')

    $ErrorActionPreference = 'Continue'
    $lista = dotnet ef migrations list @ef 2>&1
    $codigo = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    if ($codigo -ne 0) { throw "Não foi possível listar as migrations (o SQLEXPRESS está rodando e o banco Ofertio existe?).`n$($lista -join "`n")" }
    $pendentes = @($lista | Where-Object { "$_" -match '\(Pending\)\s*$' })

    if ($pendentes.Count -gt 0) {
        Write-Host "    $($pendentes.Count) migration(s) pendente(s):" -ForegroundColor Yellow
        $pendentes | ForEach-Object { Write-Host "      $_" -ForegroundColor Yellow }
        # Sem caminho: vai para a pasta de backup padrão da instância (o serviço do SQL tem permissão nela).
        sqlcmd -S $InstanciaSql -E -b -Q "BACKUP DATABASE [Ofertio] TO DISK=N'Ofertio-pre-dev.bak' WITH INIT, COPY_ONLY, CHECKSUM"
        if ($LASTEXITCODE -ne 0) { throw "Backup falhou. Nenhuma migration foi aplicada." }
        Write-Host "    Backup: pasta Backup do MSSQL16.SQLEXPRESS\Ofertio-pre-dev.bak" -ForegroundColor Gray

        dotnet ef database update @ef
        if ($LASTEXITCODE -ne 0) { throw "Migration falhou. Os sites não foram atualizados. Backup em Ofertio-pre-dev.bak; leia o erro." }
    }
    else {
        Write-Host "    Nenhuma migration pendente." -ForegroundColor Gray
    }
}
else {
    Write-Host "4/6 Migrations puladas (-SemMigrations)." -ForegroundColor Yellow
}

# --- 5. Troca dos arquivos -----------------------------------------------------------------------
Write-Host "5/6 Atualizando os sites..." -ForegroundColor Cyan
foreach ($app in $apps) {
    if ((Get-WebAppPoolState -Name $app.Pool).Value -ne 'Stopped') { Stop-WebAppPool -Name $app.Pool }
}
foreach ($app in $apps) {
    for ($i = 0; $i -lt 30 -and (Get-WebAppPoolState -Name $app.Pool).Value -ne 'Stopped'; $i++) { Start-Sleep -Seconds 1 }
    # /MIR espelha a pasta publicada; logs e App_Data ficam (não vêm do publish).
    robocopy (Join-Path $temp $app.Nome) $app.Pasta /MIR /XD logs App_Data /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy de $($app.Nome) falhou (código $LASTEXITCODE)." }
}
foreach ($app in $apps) {
    Start-WebAppPool -Name $app.Pool
    if ((Get-WebsiteState -Name $app.Site).Value -ne 'Started') { Start-Website -Name $app.Site }
}
Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue

# --- 6. Smoke test -------------------------------------------------------------------------------
Write-Host "6/6 Smoke test..." -ForegroundColor Cyan
$falhas = @()
foreach ($url in "http://localhost:$PortaWebUi/", "http://localhost:$PortaApi/api/sistema/avisos") {
    $code = $null
    for ($i = 0; $i -lt 6 -and $code -notin 200, 401; $i++) {
        try { $code = (Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 60).StatusCode }
        catch {
            $code = if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { $_.Exception.Message }
            if ($code -notin 200, 401) { Start-Sleep -Seconds 5 }
        }
    }
    $ok = $code -in 200, 401
    Write-Host "$url -> $code" -ForegroundColor $(if ($ok) { 'Green' } else { 'Red' })
    if (-not $ok) { $falhas += "$url -> $code" }
}
if ($falhas) { throw "Smoke test falhou: $($falhas -join '; '). Veja o Visualizador de Eventos (Aplicativo) ou ative o stdoutLog no web.config." }

Write-Host "Dev publicado: http://localhost:$PortaWebUi (API em http://localhost:$PortaApi)" -ForegroundColor Cyan
