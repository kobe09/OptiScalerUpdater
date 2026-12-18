$ErrorActionPreference="Stop"
$lib=[Reflection.Assembly]::LoadFrom((Resolve-Path 'bin/Release/net10.0-windows/win-x64/OptiScaler-Updater.dll').Path)
$v=$lib.GetType("OptiScalerUpdater.RunnerDirectoryValidator")
$m=$lib.GetType("OptiScalerUpdater.InstallationManager")
$f=[Reflection.BindingFlags]"NonPublic,Static"
$t=(New-Item -Type Directory -Path "$env:TEMP/$([guid]::NewGuid())").FullName
$d=(New-Item -Type Directory "$t/v2.4.0").FullName
if($v.GetMethod("ResolveSelection",$f).Invoke($null,@($d))){throw "empty"}
Set-Content "$d/renamed.exe" test
if($v.GetMethod("ResolveSelection",$f).Invoke($null,@($d)) -ne $d){throw "version"}
$b=(New-Item -Type Directory "$t/bin").FullName
Set-Content "$b/launch.ps1" test
if($v.GetMethod("FindInitialDirectory",$f).Invoke($null,@($b)) -ne $b){throw "bin"}
New-Item -Type Directory "$t/pkg/OptiScaler/dlssg_sm86" | Out-Null
foreach($n in "dxgi.dll","OptiScaler.ini","nvngx.dll_dlssnr.dll","nvngx_dlssnr.dll","OptiScaler/dlssg_sm86/dlssg_sm86.dll"){Set-Content "$t/pkg/$n" test}
[IO.Compression.ZipFile]::CreateFromDirectory("$t/pkg","$t/test.zip")
$m.GetMethod("ExtractBundle",$f).Invoke($null,@("$t/test.zip","$t/out"))
function Assert-InstalledSettings {
    $config = Get-Content "$d/OptiScaler.ini" -Raw
    foreach ($pattern in @('(?m)^FGInput\s*=\s*upscaler\b','(?m)^FGOutput\s*=\s*xefg\b','(?m)^Fsr4Preset\s*=\s*0\b')){
        if ([regex]::Matches($config,$pattern).Count -ne 1) {throw "Missing or duplicate $pattern in $config"}
    }
}
$install=$m.GetMethod("InstallFiles",$f)
$install.Invoke($null,@($d,"$t/out",$null,$null))
Assert-InstalledSettings
$backup=$m.GetMethod("GetLatestBackupDirectory",$f).Invoke($null,@($d,$true))
if(!$backup){throw "backup"}
Set-Content "$d/OptiScaler.ini" @'
[FrameGen]
FGInput = dlssg
FGOutput = auto
[FSR]
Fsr4Preset = auto ; preserve comment
Fsr4Model=3
[XeFG]
InterpolationCount=4
'@
$install.Invoke($null,@($d,"$t/out",$null,$null))
Assert-InstalledSettings
$expected = Get-Content "$d/OptiScaler.ini" -Raw
if(!$expected.Contains("Fsr4Preset = 0 ; preserve comment") -or !$expected.Contains("Fsr4Model=3") -or !$expected.Contains("InterpolationCount=4") -or $expected.Contains("LoadAsiPlugins")){throw "settings"}
Move-Item "$t/out/OptiScaler.dll" "$t/out/missing.dll"
$failed=$false
try { $install.Invoke($null,@($d,"$t/out",$null,$null)) } catch { $failed=$true }
if(!$failed -or !(Test-Path "$d/OptiScaler/dlssg_sm86/dlssg_sm86.dll") -or
    !(Test-Path "$d/dxgi.dll") -or (Get-Content "$d/OptiScaler.ini" -Raw) -ne $expected){throw "rollback"}
if(Get-ChildItem $d -Filter ".OptiScaler*"){throw "leftover staging"}
New-Item -Type Directory "$t/std" | Out-Null
Set-Content "$t/std/OptiScaler.dll" test
Set-Content "$t/std/OptiScaler.ini" "[Plugins]"
$install.Invoke($null,@($d,"$t/std","$t/std/OptiScaler.dll",$null))
Assert-InstalledSettings
if((Get-Content "$d/OptiScaler.ini" -Raw) -notmatch "LoadAsiPlugins=true"){throw "missing plugin setting"}
if((Test-Path "$d/nvngx_dlssnr.dll") -or !(Test-Path "$d/OptiScaler/plugins/MFGUnlocker.asi")){throw "switch"}
if(@(Get-ChildItem "$d/OptiScalerUpdaterBackups" -Directory).Count -ne 1){throw "bundle backup"}
if(Get-ChildItem "$d/OptiScalerUpdaterBackups" -Recurse -Filter "*.dll"){throw "saved DLLs"}
$m.GetMethod("RestoreSnapshot",$f).Invoke($null,@($d,$backup))
if(Test-Path "$d/dxgi.dll"){throw "restore"}
"PASS"
