# Tarea programada: unica forma de iniciar como administrador sin el aviso de Windows cada vez.
param([Parameter(Mandatory)][string]$Exe)
$ErrorActionPreference = 'Stop'
try {
    # El instalador puede haberse elevado con otra cuenta: la tarea es para quien tiene la sesion abierta.
    $usuario = (Get-CimInstance Win32_ComputerSystem).UserName
    if (-not $usuario) { $usuario = [Security.Principal.WindowsIdentity]::GetCurrent().Name }
    # Al actualizar se respeta a quien apago el inicio con Windows.
    $apagada = (Get-ScheduledTask -TaskName 'PCTempBar' -ErrorAction SilentlyContinue).Settings.Enabled -eq $false
    Register-ScheduledTask -TaskName 'PCTempBar' -Force `
        -Action (New-ScheduledTaskAction -Execute $Exe) `
        -Trigger (New-ScheduledTaskTrigger -AtLogOn -User $usuario) `
        -Principal (New-ScheduledTaskPrincipal -UserId $usuario -LogonType Interactive -RunLevel Highest) `
        -Settings (New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero)) | Out-Null
    Start-ScheduledTask -TaskName 'PCTempBar'
    if ($apagada) { Disable-ScheduledTask -TaskName 'PCTempBar' | Out-Null }
} catch { exit 1 }
