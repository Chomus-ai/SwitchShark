# Compiles sketch_3301final.ino and uploads it to the Arduino Uno - no Arduino IDE needed.
#
#   Double-click upload.bat, or in VS Code: Terminal > Run Task > "Upload Arduino sketch".
#   Close Unity (or stop Play mode) first: only one program can use the Arduino's port.
#
#   First run on a new PC downloads the official Arduino CLI from arduino.cc into
#   %LOCALAPPDATA%\Programs\arduino-cli and installs the Arduino AVR board files.
#
#   Optional: .\upload.ps1 -Port COM5   (otherwise the Arduino's port is found automatically)

param([string]$Port = "")

$ErrorActionPreference = "Stop"
$sketchDir = $PSScriptRoot
$fqbn = "arduino:avr:uno"

# ---------- 1. Find (or install) the Arduino CLI ----------
$cli = (Get-Command arduino-cli -ErrorAction SilentlyContinue).Source
if (-not $cli) {
    $installDir = Join-Path $env:LOCALAPPDATA "Programs\arduino-cli"
    $cli = Join-Path $installDir "arduino-cli.exe"
    if (-not (Test-Path $cli)) {
        Write-Host "Arduino CLI not found - downloading it from arduino.cc ..."
        New-Item -ItemType Directory -Force $installDir | Out-Null
        $zip = Join-Path ([IO.Path]::GetTempPath()) ("arduino-cli-" + [guid]::NewGuid() + ".zip")
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest -Uri "https://downloads.arduino.cc/arduino-cli/arduino-cli_latest_Windows_64bit.zip" `
                          -OutFile $zip -UseBasicParsing
        Expand-Archive -Path $zip -DestinationPath $installDir -Force
        Remove-Item $zip
    }
}
Write-Host "Using $cli"

# ---------- 2. Make sure the Arduino Uno (AVR) board files are installed ----------
$cores = & $cli core list --format json | ConvertFrom-Json
$installed = @($cores.platforms) | Where-Object { $_.id -eq "arduino:avr" }
if (-not $installed) {
    Write-Host "Installing Arduino AVR board support (first run only) ..."
    & $cli core update-index
    & $cli core install arduino:avr
    if ($LASTEXITCODE -ne 0) { throw "Could not install arduino:avr" }
}

# ---------- 3. Find the Arduino's port ----------
if (-not $Port) {
    $list = & $cli board list --format json | ConvertFrom-Json
    $arduinoVids = @("0x2341", "0x2a03", "0x1a86", "0x10c4", "0x0403")   # Arduino, CH340, CP210x, FTDI
    $match = @($list.detected_ports) | Where-Object {
        (@($_.matching_boards) | Where-Object { $_.fqbn -eq $fqbn }) -or
        ($_.port.properties.vid -and $arduinoVids -contains $_.port.properties.vid.ToLower())
    } | Select-Object -First 1
    if (-not $match) { throw "No Arduino found. Is the USB cable plugged in? (Or pass -Port COMx)" }
    $Port = $match.port.address
}
Write-Host "Arduino port: $Port"

# ---------- 4. Compile and upload ----------
Write-Host "Compiling ..."
& $cli compile --fqbn $fqbn $sketchDir
if ($LASTEXITCODE -ne 0) { throw "Compile failed (see errors above)." }

Write-Host "Uploading to $Port ... (close Unity first if this fails with 'access denied')"
& $cli upload -p $Port --fqbn $fqbn $sketchDir
if ($LASTEXITCODE -ne 0) { throw "Upload failed. Close Unity / the Serial Monitor and try again." }

Write-Host ""
Write-Host "Done. The Arduino now waits for Unity with the pump OFF until the game is running."
