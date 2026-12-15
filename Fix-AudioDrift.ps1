#Requires -RunAsAdministrator
<#
.SYNOPSIS
Stops sound from drifting ahead of the picture on battery.

.DESCRIPTION
On battery, Windows lets the SSD sleep deeper than on the charger. On some laptops the
slow wake-ups make the audio skip a few milliseconds at a time, so the sound slowly
runs ahead of the picture in video players and calls.

This script gives five disk power settings the same value on battery as on the charger,
in every power plan. The original battery values are saved first.

.PARAMETER Undo
Restores the original battery values.

.EXAMPLE
.\Fix-AudioDrift.ps1
.\Fix-AudioDrift.ps1 -Undo
#>
param([switch]$Undo)

$diskSubgroup = '0012ee47-9041-4b5d-9b77-535fba8b1442'
$settings = [ordered]@{
    '80e3c60e-bb94-4ad8-bbe0-0d3195efc663' = 'Hard disk burst ignore time'
    'd3d55efd-c1ff-424e-9dc3-441be7833010' = 'Secondary NVMe Idle Timeout'
    'd639518a-e56d-4345-8af2-b9f32fb26109' = 'Primary NVMe Idle Timeout'
    'fc7372b6-ab2d-43ee-8797-15e9841f2cca' = 'NVMe NOPPME'
    'fc95af4d-40e7-4b6d-835a-56d131dbc80e' = 'Primary NVMe Power State Transition Latency Tolerance'
}
$backupFile = Join-Path $env:ProgramData 'AudioDriftFix\original-battery-values.csv'

# Reads the charger and battery value of one setting. Returns nothing if this PC doesn't have it.
function Get-Values($plan, $setting) {
    $hex = @(powercfg /qh $plan $diskSubgroup $setting 2>$null |
        Select-String '0x[0-9a-fA-F]{8}' | ForEach-Object { $_.Matches[0].Value })
    if ($hex.Count -lt 2) { return }

    # The last two numbers are the current charger and battery values, in any display language.
    [pscustomobject]@{
        Charger = [Convert]::ToInt64($hex[-2], 16)
        Battery = [Convert]::ToInt64($hex[-1], 16)
    }
}

if ($Undo) {
    if (-not (Test-Path $backupFile)) {
        'No saved values found. Nothing to undo.'
        return
    }

    foreach ($row in Import-Csv $backupFile) {
        powercfg /setdcvalueindex $row.Plan $diskSubgroup $row.Setting $row.Battery
        "Restored: $($row.Name) = $($row.Battery)"
    }
    Remove-Item $backupFile
}
else {
    $plans = powercfg /list | Select-String '[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}' | ForEach-Object { $_.Matches[0].Value }
    $changed = @()

    foreach ($plan in $plans) {
        foreach ($setting in $settings.Keys) {
            $values = Get-Values $plan $setting
            if (-not $values -or $values.Battery -eq $values.Charger) { continue }

            powercfg /setdcvalueindex $plan $diskSubgroup $setting $values.Charger
            "Changed: $($settings[$setting]): battery value $($values.Battery) -> $($values.Charger)"
            $changed += [pscustomobject]@{ Plan = $plan; Setting = $setting; Battery = $values.Battery; Name = $settings[$setting] }
        }
    }

    if (-not $changed) {
        'Nothing to change. The battery values already match the charger values.'
        return
    }

    # Appending keeps the first saved values, so running the fix twice never loses the originals.
    New-Item -ItemType Directory -Force (Split-Path $backupFile) | Out-Null
    $changed | Export-Csv $backupFile -Append -NoTypeInformation
    "Original values saved to $backupFile"
}

# Make Windows apply the new values now.
powercfg /setactive scheme_current
