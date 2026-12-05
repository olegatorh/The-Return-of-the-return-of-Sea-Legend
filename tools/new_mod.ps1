# Creates a new mod from the template mods\_example:  powershell -ExecutionPolicy Bypass -File tools\new_mod.ps1 my_mod "My mod" [-Author "me"]
# id = small latin letters, digits, _ ; the folder mods\<id> gets mod.ini (name, author, ids filled in) and scripts\<id>.c; see docs\MODDING.md
param([Parameter(Mandatory = $true)][string]$Id, [string]$Name = '', [string]$Author = 'you')
$root = Split-Path $PSScriptRoot -Parent
if ($Id -notmatch '^[a-z0-9_]+$' -or $Id.StartsWith('_')) { Write-Host 'id: small latin letters, digits and _, not starting with _' -ForegroundColor Red; exit 1 }
$src = "$root\mods\_example"; $dst = "$root\mods\$Id"
if (Test-Path $dst) { Write-Host "mods\$Id already exists" -ForegroundColor Red; exit 1 }
if ($Name -eq '') { $Name = $Id }
Copy-Item $src $dst -Recurse
$pascal = (($Id -split '_' | ForEach-Object { if ($_.Length -gt 0) { $_.Substring(0, 1).ToUpper() + $_.Substring(1) } }) -join '')
Move-Item "$dst\scripts\example.c" "$dst\scripts\$Id.c"
foreach ($f in @("$dst\mod.ini", "$dst\scripts\$Id.c")) {
    $t = [IO.File]::ReadAllText($f, [Text.Encoding]::UTF8)
    $t = $t.Replace('ModExample', "Mod$pascal").Replace('"_example"', "`"$Id`"").Replace('name = Example', "name = $Name").Replace('author = you', "author = $Author")
    [IO.File]::WriteAllText($f, $t, (New-Object Text.UTF8Encoding($false)))
}
Write-Host "mods\$Id created (name '$Name'). Edit mod.ini and scripts\$Id.c; the mod shows up in the main menu -> Mods after the next start." -ForegroundColor Green
