<#
.SYNOPSIS
    Cria (ou recria) a tarefa agendada da esteira da homologação.

.DESCRIPTION
    A tarefa "Ofertio - Esteira da homologacao" roda o Vigiar-Homologacao.ps1 a cada N minutos,
    só com o seu usuário logado (o Docker Desktop precisa da sua sessão), sem abrir janela.
    Rode uma vez, a partir da pasta da homologação, depois do clone (docs/EXECUCAO_HOMOLOGACAO.md, fase 0).

.EXAMPLE
    C:\Programacao\Tecso.Ofertio.Homologacao\Registrar-TarefaHomologacao.ps1
    .\Registrar-TarefaHomologacao.ps1 -IntervaloMinutos 5
    .\Registrar-TarefaHomologacao.ps1 -Remover
#>
param(
    [string]$Pasta = 'C:\Programacao\Tecso.Ofertio.Homologacao',
    [int]$IntervaloMinutos = 3,
    [switch]$Remover
)

$ErrorActionPreference = 'Stop'
$nome = 'Ofertio - Esteira da homologacao'

if (Get-ScheduledTask -TaskName $nome -ErrorAction SilentlyContinue) {
    Unregister-ScheduledTask -TaskName $nome -Confirm:$false
    Write-Host "Tarefa anterior removida." -ForegroundColor Gray
}
if ($Remover) { return }

foreach ($arquivo in 'Vigiar-Homologacao.ps1', 'scripts\homologacao\Executar-Oculto.vbs', '.env') {
    if (-not (Test-Path (Join-Path $Pasta $arquivo))) {
        throw "Falta $arquivo em $Pasta. Faça antes o clone na branch 'homologacao' e copie o .env (fase 0 do roteiro)."
    }
}

$acao = New-ScheduledTaskAction -Execute 'wscript.exe' `
    -Argument ('"{0}" "{1}" "{2}"' -f (Join-Path $Pasta 'scripts\homologacao\Executar-Oculto.vbs'), (Join-Path $Pasta 'Vigiar-Homologacao.ps1'), $Pasta) `
    -WorkingDirectory $Pasta

# Começa agora e repete a cada N minutos; também roda ao entrar no Windows.
$repeticao = New-ScheduledTaskTrigger -Once -At (Get-Date) `
    -RepetitionInterval (New-TimeSpan -Minutes $IntervaloMinutos) `
    -RepetitionDuration (New-TimeSpan -Days 3650)
$logon = New-ScheduledTaskTrigger -AtLogOn -User "$env:USERDOMAIN\$env:USERNAME"

$usuario = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Limited

$config = New-ScheduledTaskSettingsSet `
    -MultipleInstances IgnoreNew `
    -ExecutionTimeLimit (New-TimeSpan -Hours 1) `
    -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
    -StartWhenAvailable

Register-ScheduledTask -TaskName $nome -Action $acao -Trigger $repeticao, $logon -Principal $usuario -Settings $config `
    -Description "Publica o Docker de dev.ofertio.com.br quando a branch homologacao muda. Ver docs/EXECUCAO_HOMOLOGACAO.md." | Out-Null

Write-Host "Tarefa '$nome' criada: a cada $IntervaloMinutos min, pasta $Pasta." -ForegroundColor Green
Write-Host "Ver no Agendador de Tarefas (taskschd.msc) ou: Get-ScheduledTaskInfo -TaskName '$nome'" -ForegroundColor Gray
