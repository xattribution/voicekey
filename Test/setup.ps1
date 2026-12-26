# Installs and uninstalls Voicekey and checks what is left. With the name Voicekey it deletes real settings, so do that only on a
# throwaway Windows. Elsewhere: copy dist/Voicekey.exe to dist/VoicekeyTest.exe, run makensis with -DNAME=VoicekeyTest, and pass that name.
param([string]$Setup, [string]$Name = 'Voicekey')
$env:VOICEKEY_NAME = $Name
$bad = 0; function Is($ok, $what) { if ($ok) { "ok    $what" } else { "WRONG $what"; $script:bad++ } }
$dir = "$env:LOCALAPPDATA\Programs\$Name"; $data = "$env:LOCALAPPDATA\$Name"; $link = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\$Name.lnk"
$key = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$Name"; $run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
function Startup { (Get-ItemProperty $run -ErrorAction SilentlyContinue).$Name }
function Running { @(Get-Process $Name -ErrorAction SilentlyContinue).Count }
function Until($what) { for ($i = 0; $i -lt 60 -and -not (& $what); $i++) { Start-Sleep -Milliseconds 500 } }
# What 0.2 left behind: a copy of itself that starts with Windows.
New-Item $data -ItemType Directory -Force | Out-Null; Set-Content "$data\$Name.exe" 'old'; Set-Content "$data\settings.json" '{"Words":["TrueNAS"]}'
if (-not (Test-Path $run)) { New-Item $run | Out-Null }; Set-ItemProperty $run $Name "`"$data\$Name.exe`" --tray"

$p = Start-Process $Setup '/S' -PassThru -Wait; Is ($p.ExitCode -eq 0) 'installs'
Is (Test-Path "$dir\$Name.exe") 'the program is in place'; Is (Test-Path $link) 'it is in the Start menu'
$e = Get-ItemProperty $key -ErrorAction SilentlyContinue; Is ($e.DisplayName -eq $Name) "Windows lists it: $($e.DisplayName) $($e.DisplayVersion), $([int]($e.EstimatedSize/1024)) MB, $($e.Publisher)"
Is ((Startup) -eq "`"$dir\$Name.exe`" --tray") 'starting with Windows points at the installed copy'
Is (-not (Test-Path "$data\$Name.exe")) 'the old copy is gone'; Is ((Get-Content "$data\settings.json") -match 'TrueNAS') 'settings are kept'

Start-Process "$dir\$Name.exe" '--tray'
function Icon { Get-ChildItem 'HKCU:\Control Panel\NotifyIconSettings' -ErrorAction SilentlyContinue | ForEach-Object { Get-ItemProperty $_.PSPath } | Where-Object { $_.ExecutablePath -match "\\$Name\.exe$" } }
Until { (Icon).IsPromoted -eq 1 }; Is ((Running) -eq 1) 'it runs'
if (Get-Process explorer -ErrorAction SilentlyContinue) { Is ((Icon).IsPromoted -eq 1) 'its icon is shown by the clock' }
$p = Start-Process $Setup '/S' -PassThru -Wait; Is ($p.ExitCode -eq 0 -and (Running) -eq 0) 'installing again closes the running one'

Start-Process "$dir\$Name.exe" '--tray'; Start-Sleep 6; Is ((Running) -eq 1) 'it runs after an update'
Start-Process "$dir\Uninstall.exe" '/S' -Wait; Until { -not (Test-Path $dir) }; Start-Sleep 1
Is ((Running) -eq 0) 'uninstalling closes it'; Is (-not (Test-Path $dir)) 'the program is gone'; Is (-not (Test-Path $link)) 'the Start menu entry is gone'
Is (-not (Test-Path $key)) 'Windows no longer lists it'; Is (-not (Startup)) 'it no longer starts with Windows'
Is (-not (Test-Path $data)) 'settings and model are gone'; Is (-not (Test-Path "$env:TEMP\.net\$Name")) 'temporary files are gone'
"setup checks done, $bad wrong"; exit $bad
