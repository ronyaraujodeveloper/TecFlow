<#
.SYNOPSIS
    Desliga a homologação (dev.ofertio.com.br) e fecha o Docker Desktop para liberar memória.

.DESCRIPTION
    Use quando terminar de testar. Na próxima atualização da branch "homologacao", a esteira
    (Vigiar-Homologacao.ps1) abre o Docker e publica de novo. Para ligar sem commit novo:
    abra o Docker Desktop (os containers sobem sozinhos, restart: always).

    "stop" só desliga os containers: banco, uploads, chaves e sessões continuam nos volumes.

.EXAMPLE
    .\Parar-Homologacao.ps1
    .\Parar-Homologacao.ps1 -ManterDocker     # só para os containers
#>
param(
    [string]$Pasta = 'C:\Programacao\Tecso.Ofertio.Homologacao',
    [switch]$ManterDocker
)

$ErrorActionPreference = 'Continue'

docker info *> $null
if ($LASTEXITCODE -eq 0) {
    Write-Host "Parando os containers da homologação..." -ForegroundColor Cyan
    Push-Location $Pasta
    docker compose -f docker-compose.yml -f docker-compose.local.yml -f docker-compose.hml.yml --profile app stop
    Pop-Location
}
else {
    Write-Host "Docker já está fechado." -ForegroundColor Gray
}

if ($ManterDocker) { return }

Write-Host "Fechando o Docker Desktop..." -ForegroundColor Cyan
docker desktop stop *> $null   # Docker Desktop 4.37+; nas versões antigas cai no Stop-Process abaixo
Start-Sleep -Seconds 3
Get-Process -Name 'Docker Desktop', 'com.docker.backend' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

# A memória só volta para o Windows quando a VM do WSL desliga (processo "Vmmem").
# Atenção: desliga também as outras distribuições WSL abertas.
wsl --shutdown
Write-Host "Homologação desligada. dev.ofertio.com.br fica fora do ar até a próxima publicação." -ForegroundColor Green
