' Roda um script PowerShell sem abrir janela (a tarefa agendada da esteira roda a cada 3 minutos;
' com powershell.exe direto, uma janela piscaria na tela toda vez).
' Uso: wscript.exe Executar-Oculto.vbs "<script.ps1>" "<pasta>"
Dim script, pasta
script = WScript.Arguments(0)
pasta = WScript.Arguments(1)
CreateObject("WScript.Shell").Run "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File """ & script & """ -Pasta """ & pasta & """", 0, True
