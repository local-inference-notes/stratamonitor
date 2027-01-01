param([string]$OutputDirectory=(Join-Path $PSScriptRoot 'build'))
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
    $out=(New-Item -ItemType Directory -Force $OutputDirectory).FullName
    $work=Join-Path $out 'work'
    $payload=Join-Path $work 'payload'
    $fonts=Join-Path $payload 'ArenaAssets'
    New-Item -ItemType Directory -Path $fonts -Force|Out-Null
    $cpp=(Resolve-Path -LiteralPath 'source\Studio.DirectText.Native.cpp').Path
    & cl.exe /nologo /O2 /EHsc /utf-8 /LD /MT "/Fo:$work\Native.obj" $cpp /link "/out:$payload\Studio.DirectText.Native.dll" "/implib:$work\Native.lib" /Brepro d2d1.lib dwrite.lib windowscodecs.lib ole32.lib
    if($LASTEXITCODE){throw 'Native build failed'}
    Copy-Item -LiteralPath 'adapter-wing.py' -Destination $payload
    Get-ChildItem -LiteralPath 'ArenaAssets' -File|Where-Object {$_.Extension -eq '.ttf' -or $_.Name -eq 'SourceHanSans-OFL.txt'}|Copy-Item -Destination $fonts
    $bundle=Join-Path $work 'payload.zip'
    Compress-Archive -LiteralPath "$payload\Studio.DirectText.Native.dll","$payload\adapter-wing.py",$fonts -DestinationPath $bundle -Force
    $res=@("/resource:$bundle,StrataMonitor.Runtime.zip",'/resource:ArenaAssets\Wing.png,StudioWing.png','/resource:ArenaAssets\Phosphor\LICENSE,Phosphor-LICENSE.txt')
    $res+=@(Get-ChildItem -LiteralPath 'ArenaAssets\Phosphor' -Filter '*.png' -File|ForEach-Object {"/resource:$($_.FullName),ph.$($_.Name)"})
    $csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $files=@(Get-ChildItem -LiteralPath 'source' -File -Filter '*.cs'|ForEach-Object FullName)
    & $csc /nologo /warn:0 /codepage:65001 /target:winexe /platform:x64 /optimize+ /define:STRATAMONITOR_RUNTIME /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll /win32icon:Studio.ico /win32manifest:Mocha.manifest @res "/out:$out\StrataMonitor.exe" @files
    if($LASTEXITCODE){throw 'Monitor build failed'}
    Compress-Archive -LiteralPath "$out\StrataMonitor.exe",'README.md' -DestinationPath "$out\StrataMonitor-v0.1-win-x64.zip" -Force
}finally{Pop-Location}
