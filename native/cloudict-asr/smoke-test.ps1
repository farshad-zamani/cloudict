#Requires -Version 7
<#
.SYNOPSIS
    Recognizes a synthesized English sentence with a real model, end to end. Windows only
    (the speech is synthesized with Windows' own voices).
#>
param([Parameter(Mandatory)][string] $Engine)

$ErrorActionPreference = 'Stop'
$work = Join-Path ([IO.Path]::GetTempPath()) "cloudict-asr-test"
New-Item -ItemType Directory -Force $work | Out-Null

# The same pinned files Cloudict downloads (OfflineModels.cs).
$source = "https://github.com/dkaraush/tinyasr/raw/fe093cb214523821999dc66caca0a5ba0d87c07e/models"
foreach ($name in 'en-ru-uk.tzf', 'silero_vad.onnx') {
    $target = Join-Path $work $name
    if (Test-Path $target) { continue }
    Invoke-WebRequest "$source/$name.gz" -OutFile "$target.gz"
    $in = [IO.Compression.GZipStream]::new([IO.File]::OpenRead("$target.gz"), [IO.Compression.CompressionMode]::Decompress)
    $out = [IO.File]::Create($target)
    $in.CopyTo($out); $out.Dispose(); $in.Dispose()
}

$wav = Join-Path $work 'speech.wav'
powershell -NoProfile -Command @"
Add-Type -AssemblyName System.Speech
`$voice = New-Object System.Speech.Synthesis.SpeechSynthesizer
`$format = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(22050, 'Sixteen', 'Mono')
`$voice.SetOutputToWaveFile('$wav', `$format)
`$voice.Speak('Hello. The weather is very nice today, and we are going to the park.')
`$voice.Dispose()
"@
if ($LASTEXITCODE -ne 0) { throw 'Speech synthesis failed.' }

$start = [Diagnostics.ProcessStartInfo]::new((Resolve-Path $Engine))
$start.RedirectStandardInput = $true
$start.RedirectStandardOutput = $true
$start.StandardInputEncoding = [Text.UTF8Encoding]::new($false)
$start.StandardOutputEncoding = [Text.Encoding]::UTF8
$process = [Diagnostics.Process]::Start($start)

function Send($command) { $process.StandardInput.WriteLine(($command | ConvertTo-Json -Compress)); $process.StandardInput.Flush() }

Send @{ cmd = 'load'; model = (Join-Path $work 'en-ru-uk.tzf'); vad = (Join-Path $work 'silero_vad.onnx'); lang = 'en' }
Send @{ cmd = 'start'; file = $wav; realtime = $true }

$words = [Collections.Generic.List[string]]::new()
$deadline = [DateTime]::UtcNow.AddSeconds(120)
while ([DateTime]::UtcNow -lt $deadline) {
    $read = $process.StandardOutput.ReadLineAsync()
    if (-not $read.Wait(60000)) { throw 'The engine went quiet.' }
    $line = $read.Result
    if ($null -eq $line) { throw "The engine exited with $($process.ExitCode)." }
    Write-Host $line
    $event = $line | ConvertFrom-Json
    if ($event.event -eq 'error') { throw $event.message }
    if ($event.event -eq 'commit') { $words.AddRange([string[]]@($event.words.t)) }
    if ($event.event -eq 'stopped') { break }
}
$process.StandardInput.Close()
if (-not $process.WaitForExit(10000)) { $process.Kill(); throw 'The engine did not exit when its input closed.' }

$text = ($words -join ' ').ToLowerInvariant()
Write-Host "Recognized: $text"
foreach ($expected in 'weather', 'nice', 'today', 'park') {
    if ($text -notmatch $expected) { throw "Missing '$expected' in: $text" }
}
Write-Host 'OK'
