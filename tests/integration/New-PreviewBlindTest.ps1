param([string]$Directory = $env:TEMP)
$ErrorActionPreference = 'Stop'
$base = Join-Path $Directory ("cutie-blind-" + [guid]::NewGuid().ToString('N'))
$colors = Get-Random -InputObject @('red','blue','yellow','lime','white','magenta') -Count 6
$tones = Get-Random -InputObject @(300,300,300,1200,1200,1200) -Count 6
$inputs = @()
$streams = ''
for ($i = 0; $i -lt 6; $i++) {
    $inputs += @('-f','lavfi','-i',"color=c=$($colors[$i]):s=320x180:r=15:d=1")
    $inputs += @('-f','lavfi','-i',"sine=frequency=$($tones[$i]):sample_rate=24000:duration=1")
    $streams += "[$(2*$i):v][$($i*2+1):a]"
}
& ffmpeg -nostdin -v error -n @inputs -filter_complex "${streams}concat=n=6:v=1:a=1[v][a]" `
    -map '[v]' -map '[a]' -c:v libx264 -pix_fmt yuv420p -c:a aac "$base.mp4"
if ($LASTEXITCODE -ne 0) { throw 'FFmpeg failed to create the blind test.' }
$pitches = foreach ($tone in $tones) { if ($tone -eq 300) { 'low' } else { 'high' } }
@{video=$colors; audio=$pitches} | ConvertTo-Json | Set-Content "$base.json" -Encoding utf8
Write-Output "$base.mp4"
