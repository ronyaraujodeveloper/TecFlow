<#
.SYNOPSIS
    Esteira da homologação: publica o Docker de dev.ofertio.com.br quando a branch "homologacao" muda.

.DESCRIPTION
    Roda pela tarefa agendada "Ofertio - Esteira da homologacao" (Registrar-TarefaHomologacao.ps1)
    a cada poucos minutos, na pasta C:\Programacao\Tecso.Ofertio.Homologacao.

    Sem mudança na branch, só faz um "git fetch" e sai (não liga o Docker).
    Com mudança: abre o Docker Desktop se estiver fechado, alinha a pasta com origin/homologacao,
    roda o Publicar-Homologacao-Docker.ps1 e avisa com uma notificação do Windows.

    Arquivos em <Pasta>\logs:
      publicado.txt  commit publicado com sucesso (gravado pelo Publicar-Homologacao-Docker.ps1)
      falhou.txt     último commit que falhou (não tenta de novo até chegar outro commit ou -Forcar)
      esteira.lock   trava contra duas execuções ao mesmo tempo
      AAAA-MM-DD_HHmm_<commit>.log   saída de cada publicação (apagados depois de 30 dias)

.EXAMPLE
    .\Vigiar-Homologacao.ps1
    .\Vigiar-Homologacao.ps1 -Forcar     # publica de novo mesmo sem commit novo
#>
param(
    [string]$Pasta = $PSScriptRoot,
    [string]$Branch = 'homologacao',
    [switch]$Forcar,
    [switch]$SemTestes
)

$ErrorActionPreference = 'Stop'
Set-Location $Pasta
$logs = Join-Path $Pasta 'logs'
New-Item -ItemType Directory -Force -Path $logs | Out-Null

function Show-Notificacao([string]$titulo, [string]$texto, [switch]$Erro) {
    try {
        Add-Type -AssemblyName System.Windows.Forms, System.Drawing
        $icone = New-Object System.Windows.Forms.NotifyIcon
        $icone.Icon = if ($Erro) { [System.Drawing.SystemIcons]::Error } else { [System.Drawing.SystemIcons]::Information }
        $icone.Visible = $true
        $tipo = if ($Erro) { 'Error' } else { 'Info' }
        $icone.ShowBalloonTip(15000, $titulo, $texto, $tipo)
        Start-Sleep -Seconds 8
        $icone.Dispose()
    }
    catch { }   # sem sessão interativa não há onde mostrar; o log continua valendo
}

# --- Trava: uma execução por vez (a publicação leva alguns minutos e a tarefa roda a cada 3) ---
$lock = Join-Path $logs 'esteira.lock'
if (Test-Path $lock) {
    $pidAntigo = (Get-Content $lock -ErrorAction SilentlyContinue | Select-Object -First 1)
    if ($pidAntigo -and (Get-Process -Id $pidAntigo -ErrorAction SilentlyContinue)) { exit 0 }
    Remove-Item $lock -Force   # trava velha (execução interrompida)
}
Set-Content -Path $lock -Value $PID

try {
    # --- Tem commit novo? ---
    $ErrorActionPreference = 'Continue'
    git fetch origin $Branch --quiet 2>&1 | Out-Null
    $codigoFetch = $LASTEXITCODE
    $remoto = (git rev-parse "origin/$Branch" 2>$null)
    $ErrorActionPreference = 'Stop'
    if ($codigoFetch -ne 0 -or -not $remoto) { exit 0 }   # sem rede ou branch inexistente: tenta na próxima
    $remoto = $remoto.Trim()

    $publicado = if (Test-Path "$logs\publicado.txt") { ((Get-Content "$logs\publicado.txt" -First 1) -split ' ')[0] } else { '' }
    $falhou = if (Test-Path "$logs\falhou.txt") { ((Get-Content "$logs\falhou.txt" -First 1) -split ' ')[0] } else { '' }
    if (-not $Forcar -and ($remoto -eq $publicado -or $remoto -eq $falhou)) { exit 0 }

    $curto = $remoto.Substring(0, 7)
    $log = Join-Path $logs ("{0}_{1}.log" -f (Get-Date -Format 'yyyy-MM-dd_HHmm'), $curto)
    function Write-Log([string]$texto) {
        $linha = "[{0}] {1}" -f (Get-Date -Format 'HH:mm:ss'), $texto
        Add-Content -Path $log -Value $linha -Encoding utf8
        Write-Host $linha
    }

    Write-Log "Commit novo em origin/$Branch : $remoto (publicado antes: $(if ($publicado) { $publicado } else { 'nenhum' }))"

    # --- Docker Desktop: abre se estiver fechado ---
    $ErrorActionPreference = 'Continue'
    docker info *> $null
    $dockerOk = ($LASTEXITCODE -eq 0)
    $ErrorActionPreference = 'Stop'
    if (-not $dockerOk) {
        # Instalação para todos (Program Files) ou só para o usuário (AppData\Local\Programs, o caso desta máquina).
        $candidatos = @(
            (Join-Path $env:ProgramFiles 'Docker\Docker\Docker Desktop.exe'),
            (Join-Path $env:LOCALAPPDATA 'Programs\DockerDesktop\Docker Desktop.exe')
        )
        $cli = (Get-Command docker -ErrorAction SilentlyContinue).Source   # ...\resources\bin\docker.exe
        if ($cli) { $candidatos += Join-Path (Split-Path (Split-Path (Split-Path $cli))) 'Docker Desktop.exe' }
        $exe = $candidatos | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
        if (-not $exe) { throw "Docker Desktop não encontrado. Procurado em: $($candidatos -join '; ')" }
        Write-Log "Abrindo o Docker Desktop..."
        Start-Process -FilePath $exe
        $limite = (Get-Date).AddMinutes(5)
        while (-not $dockerOk -and (Get-Date) -lt $limite) {
            Start-Sleep -Seconds 5
            $ErrorActionPreference = 'Continue'
            docker info *> $null
            $dockerOk = ($LASTEXITCODE -eq 0)
            $ErrorActionPreference = 'Stop'
        }
        if (-not $dockerOk) { throw "O Docker não respondeu em 5 minutos." }
        Write-Log "Docker no ar."
    }

    # --- Alinha a pasta com o remoto (a pasta da esteira não recebe edição manual) ---
    Write-Log "git reset --hard origin/$Branch"
    $ErrorActionPreference = 'Continue'
    git reset --hard --quiet 2>&1 | ForEach-Object { Write-Log "$_" }   # descarta o que a publicação anterior mexeu (encoding)
    git checkout -B $Branch "origin/$Branch" --quiet 2>&1 | ForEach-Object { Write-Log "$_" }
    git clean -fd --quiet 2>&1 | ForEach-Object { Write-Log "$_" }   # sem -x: .env e logs\ (ignorados) ficam
    $ErrorActionPreference = 'Stop'

    # --- Publica (processo separado: usa a versão do script que acabou de chegar) ---
    Write-Log "Publicando..."
    $argumentos = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $Pasta 'Publicar-Homologacao-Docker.ps1'), '-Pasta', $Pasta)
    if ($SemTestes) { $argumentos += '-SemTestes' }
    $ErrorActionPreference = 'Continue'
    & powershell.exe @argumentos 2>&1 | ForEach-Object { Add-Content -Path $log -Value "$_" -Encoding utf8 }
    $codigo = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'

    if ($codigo -eq 0) {
        Remove-Item "$logs\falhou.txt" -ErrorAction SilentlyContinue
        Write-Log "Homologação publicada: $curto"
        Show-Notificacao 'Homologação pronta' "Commit $curto publicado em dev.ofertio.com.br."
    }
    else {
        Set-Content -Path "$logs\falhou.txt" -Value "$remoto $(Get-Date -Format 'yyyy-MM-dd HH:mm')" -Encoding utf8
        Write-Log "FALHOU (código $codigo). A versão anterior continua no ar. Log: $log"
        Show-Notificacao 'Homologação FALHOU' "Commit $curto não foi publicado. Veja $log" -Erro
        exit 1
    }
}
catch {
    if ($log) {
        Add-Content -Path $log -Value "ERRO: $($_.Exception.Message)" -Encoding utf8
        if ($remoto) { Set-Content -Path "$logs\falhou.txt" -Value "$remoto $(Get-Date -Format 'yyyy-MM-dd HH:mm')" -Encoding utf8 }
    }
    Show-Notificacao 'Homologação FALHOU' $_.Exception.Message -Erro
    exit 1
}
finally {
    Remove-Item $lock -Force -ErrorAction SilentlyContinue
    Get-ChildItem $logs -Filter '*.log' | Where-Object { $_.LastWriteTime -lt (Get-Date).AddDays(-30) } | Remove-Item -Force -ErrorAction SilentlyContinue
}
