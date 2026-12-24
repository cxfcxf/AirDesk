# Embedded in AirDesk.exe. The controller supplies numeric IDs and a random event suffix.
$ErrorActionPreference = 'Stop'
$owner = Get-Process -Id OWNER_PID
if ($owner.StartTime.ToFileTimeUtc() -ne OWNER_TIME -or $owner.Name -ne 'AirDesk') { exit 31 }
$exe = Join-Path (Split-Path -Parent $owner.Path) 'engine\uxplay.exe'
if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { exit 32 }
$adapter = Get-NetAdapter -InterfaceIndex LINK_INDEX
$alias = $adapter.Name
if (!$alias -or $alias -match '[*?\[\]]') { exit 33 }
$key = 'Local\AirDesk.SESSION_KEY'
$id = 'AirDesk.Session.SESSION_KEY'
$want = [Threading.EventWaitHandle]::OpenExisting($key+'.want')
$live = [Threading.EventWaitHandle]::OpenExisting($key+'.live')
$quit = [Threading.EventWaitHandle]::OpenExisting($key+'.quit')
$created = $false
function Remove-SessionAccess {
    if ($script:created) {
        Remove-NetFirewallRule -Name $id -PolicyStore ActiveStore
        $script:created = $false
        [void]$live.Reset()
    }
}
try {
    while (!$owner.HasExited -and !$quit.WaitOne(0)) {
        if ($want.WaitOne(0) -and !$created) {
            $profile = Get-NetConnectionProfile -InterfaceIndex LINK_INDEX
            if ($profile.NetworkCategory -ne 'Private' -or $profile.InterfaceAlias -ne $alias) { exit 34 }
            New-NetFirewallRule -PolicyStore ActiveStore -Name $id -DisplayName 'AirDesk temporary receiver' -Program $exe -Action Allow -Direction Inbound -Profile Private -InterfaceAlias $alias -RemoteAddress LocalSubnet4 -EdgeTraversalPolicy Block -Enabled True | Out-Null
            $created = $true
            [void]$live.Set()
        } elseif (!$want.WaitOne(0) -and $created) {
            Remove-SessionAccess
        }
        [void]$quit.WaitOne(120)
    }
} finally {
    Remove-SessionAccess
}
