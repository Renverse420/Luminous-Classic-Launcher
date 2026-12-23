# Installing the launcher, making it portable, moving and uninstalling it, as a player does it: placement.ps1 <folder with the program> <folder for pictures> first|settings|uninstall|back
# Only for GitHub's machines: it uses the real AppData, registry, Start menu and Downloads of the user it runs as.
param([Parameter(Mandatory)][string]$Programs, [Parameter(Mandatory)][string]$Pictures, [Parameter(Mandatory)][ValidateSet('first', 'settings', 'uninstall', 'back')][string]$Part)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This would change the launcher that is installed here.' }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
$ae = [Windows.Automation.AutomationElement]; $all = [Windows.Automation.Condition]::TrueCondition
$name = 'LuminousClassicLauncher'; $appData = "$env:APPDATA\$name"; $installed = "$env:LOCALAPPDATA\Programs\$name"; $key = 'HKCU:\Software\LuminousClassicLauncher'
$downloads = "$env:USERPROFILE\Downloads"; $downloaded = "$downloads\LuminousClassicLauncher.exe"; $portable = "$downloads\$name"
$links = "$([Environment]::GetFolderPath('Programs'))\Luminous & Classic Launcher.lnk", "$([Environment]::GetFolderPath('DesktopDirectory'))\Luminous & Classic Launcher.lnk"
$clock = [Diagnostics.Stopwatch]::StartNew(); $script:bad = 0; $script:shots = 0; $script:p = $null
New-Item -ItemType Directory -Force $Pictures, $downloads | Out-Null

function Write-Section($text) { "== $text ($([int]$clock.Elapsed.TotalSeconds) s)" }
function Save-Picture($what) {
    $script:shots++; $b = [Windows.Forms.SystemInformation]::VirtualScreen; $image = New-Object Drawing.Bitmap $b.Width, $b.Height
    try { [Drawing.Graphics]::FromImage($image).CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size); $image.Save(("$Pictures\{0:00}-$what.png" -f $script:shots)) } catch { "no picture: $_" }
}
function Test-That($what, $value) { if ($value) { "ok      $what" } else { $script:bad++; "FAILED  $what"; Save-Picture 'FAILED' } }
function Get-Elements { @($ae::RootElement.FindAll('Children', (New-Object Windows.Automation.PropertyCondition($ae::ProcessIdProperty, $script:p.Id))) | ForEach-Object { $_.FindAll('Descendants', $all) }) }
function Wait-Element($what, [scriptblock]$match, $seconds = 25) {
    $t = [Diagnostics.Stopwatch]::StartNew()
    while ($t.Elapsed.TotalSeconds -lt $seconds) {
        try { $found = @(Get-Elements | Where-Object $match)[0]; if ($found) { return $found } } catch { }
        Start-Sleep -Milliseconds 300
    }
    Save-Picture 'missing'
    $seen = try { (Get-Elements | Where-Object { $_.Current.Name } | ForEach-Object { "$($_.Current.Name)[$($_.Current.AutomationId)]" } | Select-Object -Unique -First 60) -join ' | ' } catch { "$_" }
    throw "'$what' did not come. On screen: $seen"
}
function Wait-Text($text) { [void](Wait-Element $text { $_.Current.Name -like $text }); "ok      on screen: $text" }
function Test-Text($text) { [bool]@(try { Get-Elements | Where-Object { $_.Current.Name -like $text } } catch { }) }
function Push-Button($id) {
    for ($n = 1; ; $n++) {
        $button = Wait-Element $id { $_.Current.AutomationId -eq $id -and $_.Current.IsEnabled }
        try { $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); "        press $id"; return } catch { if ($n -ge 5) { throw }; Start-Sleep -Milliseconds 500 }
    }
}
# (without the invisible characters that let a long path continue in a new line)
function Get-Folder($id) { (Wait-Element $id { $_.Current.AutomationId -eq $id }).Current.Name -replace '[\u200B\u2060]', '' }
# The launcher that runs from this program, once it shows a window
function Wait-Launcher($program, $not = 0) {
    $t = [Diagnostics.Stopwatch]::StartNew()
    while ($t.Elapsed.TotalSeconds -lt 60) {
        $found = @(Get-Process $name -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $program -and $_.Id -ne $not -and $_.MainWindowHandle -ne 0 })[0]
        if ($found) { $script:p = $found; "ok      runs: $program ($([int]$t.Elapsed.TotalSeconds) s)"; return }
        Start-Sleep -Milliseconds 300
    }
    Save-Picture 'not-running'
    throw "no launcher runs from $program; running: $((Get-Process $name -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Path) window $($_.MainWindowHandle)" }) -join ', ')"
}
function Start-Launcher($program) { Start-Process $program; Wait-Launcher ($program -replace '.*\.lnk$', "$installed\$name.exe") }
function Stop-Launcher { [void]$script:p.CloseMainWindow(); if (-not $script:p.WaitForExit(15000)) { $script:bad++; 'FAILED  it did not close'; $script:p.Kill(); $script:p.WaitForExit() } }
function Get-Saved { (Get-ItemProperty $key -ErrorAction SilentlyContinue).AppDataLocation }
function Test-NothingElsewhere {
    Test-That 'nothing in AppData' (-not (Test-Path $appData))
    Test-That "nothing in the registry ($(Get-Saved))" (-not (Get-Saved))
}
function Get-Config($folder) { Get-Content "$folder\config.json" -Raw | ConvertFrom-Json }
function Set-Config($folder, [hashtable]$values) {
    $file = "$folder\config.json"; $config = if (Test-Path $file) { Get-Config $folder } else { New-Object PSObject }
    foreach ($k in $values.Keys) { $config | Add-Member -Force -NotePropertyName $k -NotePropertyValue $values[$k] }
    New-Item -ItemType Directory -Force $folder | Out-Null; [IO.File]::WriteAllText($file, ($config | ConvertTo-Json -Depth 20))
}
# What a pack leaves in the data folder, in small
function Add-Pack($folder) {
    New-Item -ItemType Directory -Force "$folder\Packs\Luminous\LumReduxBETA\Binaries" | Out-Null
    Set-Content "$folder\Packs\Luminous\LumReduxBETA\Binaries\Version.txt" "148`nBeta 148"
    foreach ($i in 1..40) { [IO.File]::WriteAllBytes("$folder\Packs\Luminous\LumReduxBETA\$i.szs", (New-Object byte[] 2000000)) }
}
function Test-Pack($folder) { Test-That "the pack is in $folder" (@(Get-ChildItem "$folder\Packs\Luminous\LumReduxBETA" -Filter *.szs -ErrorAction SilentlyContinue).Count -eq 40) }
# Windows' own window for folders. Its text field can't be reached the way of the launcher's buttons, only by its number.
function Select-Folder($title, $folder) {
    Add-Type -Namespace Win -Name Api -MemberDefinition @'
[DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string kind, string title);
[DllImport("user32.dll")] public static extern IntPtr GetDlgItem(IntPtr window, int id);
[DllImport("user32.dll")] public static extern bool IsWindow(IntPtr window);
[DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr a, string text);
[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window, uint message, IntPtr a, IntPtr b);
'@
    $t = [Diagnostics.Stopwatch]::StartNew()
    do { Start-Sleep -Milliseconds 300; $window = [Win.Api]::FindWindow('#32770', $title) } while ($window -eq [IntPtr]::Zero -and $t.Elapsed.TotalSeconds -lt 25)
    if ($window -eq [IntPtr]::Zero) { throw "Windows' window for folders did not come" }
    Start-Sleep 1
    [void][Win.Api]::SendMessage([Win.Api]::GetDlgItem($window, 1152), 0xC, [IntPtr]::Zero, $folder)
    Save-Picture 'picker'
    for ($n = 1; $n -le 4 -and [Win.Api]::IsWindow($window); $n++) { [void][Win.Api]::PostMessage([Win.Api]::GetDlgItem($window, 1), 0xF5, [IntPtr]::Zero, [IntPtr]::Zero); Start-Sleep 2 }
    Test-That "Windows' window for folders took $folder" (-not [Win.Api]::IsWindow($window))
}
function Install-Launcher([switch]$Look) {
    Start-Launcher $downloaded
    Wait-Text 'Install it or keep it portable?'
    if ($Look) { Save-Picture 'question' }
    Push-Button 'InstallTile'
    $folder = Get-Folder 'PlacementFolderText'
    Test-That "it suggests $folder" ($folder -eq $installed)
    if ($Look) { Start-Sleep 1; Save-Picture 'install-folder' }
    Push-Button 'PlaceButton'
    Wait-Launcher "$installed\$name.exe"
    Wait-Text 'Which pack do you want to start with?'
}
$entry = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$name"; $unpacked = "$env:TEMP\.net\$name"
function Get-Entry { Get-ItemProperty $entry -ErrorAction SilentlyContinue }
function Test-Entry($program) {
    $e = Get-Entry; $version = (Get-Item $downloaded).VersionInfo.FileVersion -replace '^(\d+\.\d+\.\d+).*', '$1'
    Test-That "in the list of installed apps: $($e.DisplayName) $($e.DisplayVersion), $($e.Publisher), $($e.EstimatedSize) KB, $($e.InstallDate)" ($e.DisplayName -eq 'Luminous & Classic Launcher' -and $e.DisplayVersion -eq $version -and $e.EstimatedSize -gt 10000)
    Test-That "it uninstalls with $($e.UninstallString)" ($e.UninstallString -eq "`"$program`" --uninstall" -and $e.InstallLocation -eq (Split-Path $program))
}
function Wait-Gone($what, [scriptblock]$is, $seconds = 40) { $t = [Diagnostics.Stopwatch]::StartNew(); while ((& $is) -and $t.Elapsed.TotalSeconds -lt $seconds) { Start-Sleep -Milliseconds 300 }; Test-That "$what ($([int]$t.Elapsed.TotalSeconds) s)" (-not (& $is)) }
function Test-Uninstalled {
    Wait-Gone 'the program is gone' { Test-Path "$installed\$name.exe" }
    Test-That 'it closed' (-not (Get-Process $name -ErrorAction SilentlyContinue))
    Test-That 'the shortcuts are gone' (-not (Test-Path $links[0]) -and -not (Test-Path $links[1]))
    Test-That 'it is not in the list of installed apps' (-not (Get-Entry))
    Test-That 'its key in the registry is gone' (-not (Test-Path $key))
    Wait-Gone 'its unpacked libraries are gone' { @(Get-ChildItem $unpacked -ErrorAction SilentlyContinue).Count -gt 0 } 10
    Test-That 'nothing in AppData' (-not (Test-Path $appData))
}
# As Windows does it: through the list, or with the command that is in it
function Start-Uninstall([switch]$FromTheList) {
    if (-not $FromTheList) { $c = (Get-Entry).UninstallString; Start-Process cmd -ArgumentList "/c `"$c`"" -WindowStyle Hidden; return }
    # "Programs and Features": its window can't be read from outside, but Windows gives its rows and their menus
    Start-Process control.exe -ArgumentList 'appwiz.cpl'; Start-Sleep 6; Save-Picture 'windows-list'
    $row = @((New-Object -ComObject Shell.Application).NameSpace('shell:::{7b81be6a-ce2b-4676-a29e-eb907a5126c5}').Items() | Where-Object { $_.Name -eq 'Luminous & Classic Launcher' })[0]
    if (-not $row) { throw "Windows' list does not show the launcher" }
    $verbs = @($row.Verbs()); "ok      Windows' list shows it, with: $(($verbs | ForEach-Object { $_.Name }) -join ', ')"
    @($verbs | Where-Object { $_.Name -like '*Uninstall*' })[0].DoIt()
}
# Windows' own question about a program that it takes for an old one. It comes some seconds after the uninstaller has ended.
function Test-NoAssistant {
    Start-Sleep 8
    $seen = @($ae::RootElement.FindAll('Children', $all) | ForEach-Object { try { $_.Current.Name } catch { } } | Where-Object { $_ -like '*Compatib*' })
    Test-That "Windows does not ask whether it was uninstalled correctly $seen" (-not $seen)
}
function Set-Tick($id) { (Wait-Element $id { $_.Current.AutomationId -eq $id }).GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle(); Start-Sleep -Milliseconds 500 }
function Open-Settings { (Wait-Element "Home's button to Settings" { $_.Current.IsEnabled -and $_.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' -and $_.Current.Name -match 'ettings|onfig|inish|et up' }).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
# A portable launcher that is in use, with a pack
function New-Portable($folder) {
    New-Item -ItemType Directory -Force "$folder\Data" | Out-Null
    Copy-Item "$Programs\$name.exe" "$folder\$name.exe"; Set-Content "$folder\portable-lcl.txt" 'portable'
    Set-Config "$folder\Data" @{ OnboardingCompleted = $true }
    Add-Pack "$folder\Data"
}
function Test-Installed($folder) {
    Test-Pack "$folder\Data"
    Test-That 'it is not portable anymore' (-not (Test-Path "$folder\portable-lcl.txt"))
    Test-That "the registry names its data ($(Get-Saved))" ((Get-Saved) -eq "$folder\Data")
    Test-That 'nothing in AppData' (-not (Test-Path $appData))
    $shell = New-Object -ComObject WScript.Shell
    foreach ($link in $links) { Test-That "the shortcut $link" ((Test-Path $link) -and $shell.CreateShortcut($link).TargetPath -eq "$folder\$name.exe") }
    Test-Entry "$folder\$name.exe"
}
function Open-Portable {
    (Wait-Element "Home's button to Settings" { $_.Current.IsEnabled -and $_.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' -and $_.Current.Name -match 'ettings|onfig|inish|et up' }).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Push-Button 'MakePortableButton'
    [void](Wait-Element 'ConvertButton' { $_.Current.AutomationId -eq 'ConvertButton' }); Start-Sleep 1
}

Copy-Item "$Programs\LuminousClassicLauncher.exe" $downloaded
Set-Content "$downloads\holiday.txt" 'another file'
Set-Content -LiteralPath $downloaded -Stream Zone.Identifier "[ZoneTransfer]`r`nZoneId=3" # as a browser leaves it; Unblock is what "Run anyway" comes to
Test-That 'this machine has no launcher yet' (-not (Test-Path $appData) -and -not (Test-Path $installed) -and -not (Get-Saved))
$env:SEE_MASK_NOZONECHECKS = '1' # Windows' own question about a downloaded file, which nobody could answer here

try {
if ($Part -eq 'first') {
    Write-Section 'Install'
    Install-Launcher -Look
    Start-Sleep 1; Save-Picture 'installed'
    Test-That 'the data is next to it' (Test-Path "$installed\Data\config.json")
    Test-That "the registry names it ($(Get-Saved))" ((Get-Saved) -eq "$installed\Data")
    Test-That 'nothing in AppData' (-not (Test-Path $appData))
    Test-That 'it has no "downloaded" mark' (-not (Get-Item "$installed\$name.exe" -Stream Zone.Identifier -ErrorAction SilentlyContinue))
    Test-That 'it is not portable' (-not (Test-Path "$installed\portable-lcl.txt"))
    $shell = New-Object -ComObject WScript.Shell
    foreach ($link in $links) { Test-That "the shortcut $link" ((Test-Path $link) -and $shell.CreateShortcut($link).TargetPath -eq "$installed\$name.exe") }
    Test-Entry "$installed\$name.exe"
    Get-ChildItem $installed -Recurse -File | ForEach-Object { "        $($_.FullName.Substring($installed.Length + 1)) $($_.Length)" } | Select-Object -First 15
    Stop-Launcher

    Write-Section 'From the Start menu'
    Start-Launcher $links[0]
    Wait-Text 'Which pack do you want to start with?'
    Stop-Launcher
    Test-That 'still nothing in AppData' (-not (Test-Path $appData))

    Write-Section 'It updates itself'
    New-Item -ItemType Directory -Force C:\server | Out-Null
    $new = "C:\server\LuminousClassicLauncher.exe"; Copy-Item "$Programs\LuminousClassicLauncher.exe" $new
    $end = [IO.File]::Open($new, 'Append'); $end.WriteByte(0); $end.Close() # to tell it from the old one
    $server = Start-Process python -ArgumentList '-I', "$PSScriptRoot\fake_github.py", 8765, 9.9.9, $new -PassThru -WindowStyle Hidden
    $env:LCL_GITHUB_API_URL = 'http://127.0.0.1:8765'
    Start-Launcher "$installed\$name.exe"
    $old = $script:p.Id
    Push-Button 'YesButton'
    Wait-Launcher "$installed\$name.exe" $old
    Test-That 'the program is the new one' ((Get-FileHash "$installed\$name.exe").Hash -eq (Get-FileHash $new).Hash)
    Test-That 'its data stayed' (Test-Path "$installed\Data\config.json")
    Stop-Launcher
    $env:LCL_GITHUB_API_URL = $null; Stop-Process -Id $server.Id

    Write-Section 'Deleted by hand, then portable'
    Remove-Item $installed -Recurse -Force
    Remove-Item $links
    Start-Launcher $downloaded
    Wait-Text 'Install it or keep it portable?'
    Push-Button 'PortableTile'
    $folder = Get-Folder 'PlacementFolderText'
    Test-That "it suggests $folder" ($folder -eq $portable)
    Start-Sleep 1; Save-Picture 'portable-folder'
    Push-Button 'PlaceButton'
    Wait-Launcher "$portable\$name.exe"
    Wait-Text 'Which pack do you want to start with?'
    Test-That 'the marker and the data are there' ((Test-Path "$portable\portable-lcl.txt") -and (Test-Path "$portable\Data\config.json"))
    Test-That 'no shortcuts' (-not (Test-Path $links[0]) -and -not (Test-Path $links[1]))
    Test-NothingElsewhere
    Stop-Launcher

    Write-Section 'On a stick, with another drive letter each time'
    New-Item -ItemType Directory C:\stick, "$portable\Games", 'C:\elsewhere' | Out-Null
    Set-Content "$portable\Games\game.iso" 'x'
    Set-Config "$portable\Data" @{ OnboardingCompleted = $true; GameLocation = "$portable\Games\game.iso" }
    Move-Item $portable C:\stick\
    foreach ($letter in 'X:', 'Y:') {
        subst $letter C:\stick
        Start-Launcher "$letter\$name\$name.exe"
        Start-Sleep 4
        Save-Picture "stick-$($letter[0])"
        Stop-Launcher
        $config = Get-Config "$letter\$name\Data"
        Test-That "the game file moved along: $($config.GameLocation)" ($config.GameLocation -eq "$letter\$name\Games\game.iso")
        subst $letter /D
    }
    Test-NothingElsewhere
}
elseif ($Part -eq 'uninstall') {
    Write-Section 'The entry in Windows'' list of installed apps'
    Install-Launcher
    Stop-Launcher
    Set-Config "$installed\Data" @{ OnboardingCompleted = $true }
    Add-Pack "$installed\Data"
    $small = (Get-Entry).EstimatedSize
    Start-Launcher "$installed\$name.exe"
    Start-Sleep 3
    Test-Entry "$installed\$name.exe"
    Test-That "its size grew with the pack: $small to $((Get-Entry).EstimatedSize) KB" ((Get-Entry).EstimatedSize -gt $small + 75000)
    Stop-Launcher

    Write-Section 'Uninstall, and think again'
    Start-Uninstall -FromTheList
    Wait-Launcher "$installed\$name.exe"
    Wait-Text 'Uninstall the launcher?'
    Wait-Text 'They stay in *'
    Start-Sleep 1; Save-Picture 'uninstall'
    Push-Button 'CancelButton'
    Test-That 'the launcher closes again' ($script:p.WaitForExit(15000))
    Test-NoAssistant
    Test-Entry "$installed\$name.exe"
    Test-Pack "$installed\Data"
    Test-That 'the shortcuts are still there' ((Test-Path $links[0]) -and (Test-Path $links[1]))

    Write-Section 'Uninstall, and keep the packs and saves'
    Start-Uninstall -FromTheList
    Wait-Launcher "$installed\$name.exe"
    Push-Button 'UninstallButton'
    Test-Uninstalled
    Test-Pack "$installed\Data"
    Test-That 'the settings are still there' ((Get-Config "$installed\Data").OnboardingCompleted)
    Test-NoAssistant
    $about = (Get-Item $downloaded).VersionInfo
    Test-That "Windows calls the program $($about.FileDescription), by $($about.CompanyName)" ($about.FileDescription -eq 'Luminous & Classic Launcher' -and $about.CompanyName -eq 'Renverse420')

    Write-Section 'Installed again, it uses them'
    Start-Launcher $downloaded
    Wait-Text 'Install it or keep it portable?'
    Push-Button 'InstallTile'
    Push-Button 'PlaceButton'
    Wait-Launcher "$installed\$name.exe"
    [void](Wait-Element "Home's button to Settings" { $_.Current.Name -match 'ettings' })
    Test-That 'no setup again' (-not (Test-Text 'Which pack do you want to start with?'))
    Test-Installed $installed
    Test-That 'it unpacked its libraries' (@(Get-ChildItem $unpacked -ErrorAction SilentlyContinue).Count -gt 0)

    Write-Section 'Uninstall everything, while the launcher is open'
    Set-Content "$installed\Data\Packs\Luminous\LumReduxBETA\locked.szs" 'x'; Set-ItemProperty "$installed\Data\Packs\Luminous\LumReduxBETA\locked.szs" IsReadOnly $true
    Start-Uninstall
    Wait-Text 'Uninstall the launcher?'
    Test-That 'the open launcher asks' (@(Get-Process $name).Count -eq 1)
    Set-Tick 'DeleteDataToggle'
    Wait-Text 'Everything in * is deleted*'
    Start-Sleep 1; Save-Picture 'uninstall-everything'
    Push-Button 'UninstallButton'
    Test-Uninstalled
    Wait-Gone 'the whole folder is gone' { Test-Path $installed }
    Test-That 'the downloaded file stays' (Test-Path $downloaded)
    Start-Launcher $downloaded
    Wait-Text 'Install it or keep it portable?'
    Stop-Launcher
}
elseif ($Part -eq 'back') {
    Write-Section 'A portable launcher on a stick is installed'
    New-Item -ItemType Directory C:\stick | Out-Null; subst X: C:\stick
    New-Portable "X:\$name"
    Start-Launcher "X:\$name\$name.exe"
    Open-Settings
    Wait-Text "Everything is in X:\$name.*"
    Start-Sleep 1; Save-Picture 'settings'
    Push-Button 'InstallButton'
    [void](Wait-Element 'ConvertButton' { $_.Current.AutomationId -eq 'ConvertButton' }); Start-Sleep 1
    Save-Picture 'window'
    $folder = Get-Folder 'FolderText'
    Test-That "it suggests $folder" ($folder -eq $installed)
    Push-Button 'ConvertButton'
    Wait-Launcher "$installed\$name.exe"
    Start-Sleep 4; Save-Picture 'installed-now'
    Test-That 'it asks nothing' (-not (Test-Text 'Install it or keep it portable?'))
    Test-Installed $installed
    Test-That 'the portable folder is gone' (-not (Test-Path "X:\$name"))

    Write-Section 'Another portable one leaves it alone'
    Stop-Launcher
    New-Portable "X:\$name"
    Start-Launcher "X:\$name\$name.exe"
    Open-Settings
    Push-Button 'InstallButton'
    Wait-Text 'There is a launcher on this PC already*'
    Start-Sleep 1; Save-Picture 'there-is-one'
    Test-That 'it can''t be pressed' (@(Get-Elements | Where-Object { $_.Current.AutomationId -eq 'ConvertButton' -and -not $_.Current.IsEnabled }).Count -eq 1)
    # Windows' list, while the portable one is open
    Push-Button 'CancelButton'
    Start-Uninstall
    Wait-Text 'Another copy of the launcher is open*'
    Save-Picture 'another-is-open'
    Test-Pack "$installed\Data"
    Test-Pack "X:\$name\Data"
    Stop-Launcher
    subst X: /D

    Write-Section 'Installed where it is'
    Start-Uninstall
    Wait-Launcher "$installed\$name.exe"
    Set-Tick 'DeleteDataToggle'
    Push-Button 'UninstallButton'
    Test-Uninstalled
    New-Portable 'C:\Games\My launcher'
    Start-Launcher "C:\Games\My launcher\$name.exe"
    $old = $script:p.Id
    Open-Settings
    Push-Button 'InstallButton'
    Push-Button 'ChangeButton'
    Select-Folder 'Where should it be installed?' 'C:\Games\My launcher'
    Start-Sleep 1
    $folder = Get-Folder 'FolderText'
    Test-That "it uses $folder" ($folder -eq 'C:\Games\My launcher')
    Push-Button 'ConvertButton'
    Wait-Launcher "C:\Games\My launcher\$name.exe" $old
    Start-Sleep 3
    Test-Installed 'C:\Games\My launcher'
    Stop-Launcher
}
else {
    Write-Section 'A launcher in use before there was a choice: no question'
    Set-Config $appData @{ OnboardingCompleted = $true }
    Add-Pack $appData
    Start-Launcher $downloaded
    Start-Sleep 4
    Save-Picture 'used'
    Test-That 'it asks nothing' (-not (Test-Text 'Install it or keep it portable?'))

    Write-Section 'It becomes portable'
    Open-Portable
    Save-Picture 'window-used'
    $folder = Get-Folder 'FolderText'
    Test-That "it suggests $folder" ($folder -eq $portable)
    $before = $clock.Elapsed.TotalSeconds
    Push-Button 'ConvertButton'
    Wait-Launcher "$portable\$name.exe"
    "        after $([int]($clock.Elapsed.TotalSeconds - $before)) s"
    Start-Sleep 4; Save-Picture 'portable-now'
    Test-That 'it asks nothing' (-not (Test-Text 'Install it or keep it portable?'))
    Test-Pack "$portable\Data"
    Test-NothingElsewhere
    Test-That 'the downloaded file stays' (Test-Path $downloaded)
    Stop-Launcher
    Remove-Item $portable -Recurse -Force

    Write-Section 'An installed one becomes portable where it is'
    Install-Launcher
    Stop-Launcher
    Set-Config "$installed\Data" @{ OnboardingCompleted = $true }
    Add-Pack "$installed\Data"
    Start-Launcher $links[1]
    Open-Portable
    Save-Picture 'window-installed'
    $folder = Get-Folder 'FolderText'
    Test-That "it suggests $folder" ($folder -eq $installed)
    $old = $script:p.Id
    Push-Button 'ConvertButton'
    Wait-Launcher "$installed\$name.exe" $old
    Test-That 'the marker is there' (Test-Path "$installed\portable-lcl.txt")
    Test-Pack "$installed\Data"
    Test-NothingElsewhere
    Test-That 'the shortcuts are gone' (-not (Test-Path $links[0]) -and -not (Test-Path $links[1]))
    Test-That 'it is not in the list of installed apps' (-not (Get-Entry))
    (Wait-Element "Home's button to Settings" { $_.Current.IsEnabled -and $_.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' -and $_.Current.Name -match 'ettings|onfig|inish|et up' }).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Wait-Text "Everything is in $installed.*"
    Start-Sleep 1; Save-Picture 'settings-portable'
    Test-That 'it is not offered again' (-not @(Get-Elements | Where-Object { $_.Current.AutomationId -eq 'MakePortableButton' }))
    Stop-Launcher
    Remove-Item $installed -Recurse -Force

    Write-Section 'An installed one moves to another drive'
    New-Item -ItemType Directory C:\stick | Out-Null; subst X: C:\stick
    Install-Launcher
    Stop-Launcher
    Set-Config "$installed\Data" @{ OnboardingCompleted = $true }
    Add-Pack "$installed\Data"
    Start-Launcher $links[0]
    Open-Portable
    Push-Button 'ChangeButton'
    Select-Folder 'Where should the portable folder be?' 'X:\'
    Start-Sleep 1
    Save-Picture 'window-stick'
    $folder = Get-Folder 'FolderText'
    Test-That "it uses $folder" ($folder -eq "X:\$name")
    Push-Button 'ConvertButton'
    Start-Sleep -Milliseconds 300; Save-Picture 'moving'
    Wait-Launcher "X:\$name\$name.exe"
    Start-Sleep 4; Save-Picture 'on-the-stick'
    Test-Pack "X:\$name\Data"
    Test-NothingElsewhere
    Test-That 'the shortcuts are gone' (-not (Test-Path $links[0]) -and -not (Test-Path $links[1]))
    Test-That 'the installed program is gone' (-not (Test-Path $installed))
    Stop-Launcher
    subst X: /D
}
}
catch { $script:bad++; "FAILED  $_"; $_.ScriptStackTrace; Save-Picture 'FAILED' }
finally {
    Get-Process $name -ErrorAction SilentlyContinue | ForEach-Object { $_.Kill() }
    foreach ($d in $appData, "$installed\Data", "$portable\Data", "C:\stick\$name\Data", 'C:\Games\My launcher\Data') { if (Test-Path "$d\logs") { New-Item -ItemType Directory -Force "$Pictures\logs" | Out-Null; Get-ChildItem "$d\logs" -File | ForEach-Object { Copy-Item $_.FullName ("$Pictures\logs\" + ($d -replace '[:\\]', '_') + "_$($_.Name)") } } }
}
Write-Section "Done: $($script:bad) failed"
exit [int]($script:bad -gt 0)
