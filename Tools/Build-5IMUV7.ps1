param(
    [string]$UnityExe,
    [string]$Hospital,
    [switch]$ChooseHospital,
    [switch]$ListHospitals,
    [string]$HospitalRoot,
    [string]$JavaHome = $env:JAVA_HOME,
    [string]$OutputApk = 'Builds/5IMU.apk',
    [string]$Handoff
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'HospitalBrand.ps1')
$brand = Resolve-MobileHospital -Root $HospitalRoot -Hospital $Hospital -ChooseHospital:$ChooseHospital -ListHospitals:$ListHospitals
if ($ListHospitals) { return }
if (!$UnityExe) { throw 'Specify -UnityExe to build an APK.' }
if ($brand -and !$PSBoundParameters.ContainsKey('OutputApk')) { $OutputApk = "Builds/5IMU-$($brand.id).apk" }
$unity = (Resolve-Path -LiteralPath $UnityExe).Path
if (!$JavaHome -or !(Test-Path -LiteralPath (Join-Path $JavaHome 'bin/java.exe'))) { throw 'Set JAVA_HOME or pass -JavaHome with a JDK 17 or newer.' }
$project = Split-Path -Parent $PSScriptRoot
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputApk)
$work = Join-Path $project '.codex/v7-apk-build'
$gradle = Join-Path $work 'Gradle'
$log = Join-Path $work 'unity.log'
$asset = Join-Path $project 'Assets/StreamingAssets/fiveimu-runtime-v7.tgz'
if (!$Handoff) { $Handoff = Join-Path $project 'Models/live_2p7m_python_20261205' }
$Handoff = (Resolve-Path -LiteralPath $Handoff).Path
$base = Join-Path $PSScriptRoot 'MobileInference/fiveimu-runtime-v7-base.tgz'
if (!(Test-Path -LiteralPath $base) -or (Get-Item -LiteralPath $base).Length -lt 1024) { throw 'The V7 runtime base is missing or still a Git LFS pointer.' }
& python (Join-Path $PSScriptRoot 'FiveImu/package_v7_runtime.py') $base $Handoff $asset --model '2.7m'
if ($LASTEXITCODE -ne 0) { throw 'V7 runtime assembly failed.' }
New-Item -ItemType Directory -Path $work -Force | Out-Null
$previousOutput = $env:SPINE_APK_OUTPUT
$previousExport = $env:SPINE_GRADLE_EXPORT
try {
    $env:SPINE_APK_OUTPUT = $gradle
    $env:SPINE_GRADLE_EXPORT = '1'
    # UniVRM converts the coach textures with a shader during import.
    $arguments = @('-batchmode', '-force-d3d11', '-projectPath', $project, '-buildTarget', 'Android', '-executeMethod', 'SpineRecovery.Editor.BuildAndroidApk.PerformBuild', '-quit', '-logFile', $log)
    $build = Start-Process -FilePath $unity -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
    if ($build.ExitCode -ne 0) { throw "Unity export failed ($($build.ExitCode)). See $log" }
} finally {
    $env:SPINE_APK_OUTPUT = $previousOutput
    $env:SPINE_GRADLE_EXPORT = $previousExport
}
& (Join-Path $PSScriptRoot 'Build-Unity2022ExternalApk.ps1') -GradleProject $gradle -OutputApk $output -JavaHome $JavaHome -Hospital $brand.id -HospitalRoot $HospitalRoot
