param(
    [string]$Game = 'D:\EFT 5.0',
    [string]$Csc = 'D:\VS 2022\MSBuild\Current\Bin\Roslyn\csc.exe',
    [switch]$Check
)
$ErrorActionPreference = 'Stop'
# Compress-Archive otherwise probes the console buffer even in a non-interactive build.
$ProgressPreference = 'SilentlyContinue'
$Game = (Resolve-Path -LiteralPath $Game).Path
$root = $PSScriptRoot
$dir = Join-Path $root 'dist\BepInEx\plugins\EnhancedGunsmith'
$null = New-Item -Force -ItemType Directory -Path $dir
if (!(Test-Path -LiteralPath $Csc)) { throw 'Pass -Csc with a Roslyn csc.exe path (C# 12 or later).' }
function Ref([string]$subdir, [string[]]$names) {
    foreach ($name in $names) {
        $file = Join-Path $Game "$subdir\$name.dll"
        if (!(Test-Path -LiteralPath $file)) { throw "Missing reference: $file" }
        "/reference:$file"
    }
}
$net = Ref dotnet @('System.Private.CoreLib','System.Runtime','netstandard','System.Runtime.Extensions','System.Numerics.Vectors','System.Text.Json','System.Text.Encoding.Extensions','System.IO.FileSystem','System.Runtime.InteropServices','System.Collections','System.Linq','System.Console','System.Threading','System.Memory','System.Text.Encodings.Web','System.ComponentModel','System.ObjectModel','System.Collections.Concurrent','System.Runtime.Loader','System.Diagnostics.Process','System.Diagnostics.FileVersionInfo')
$core = Ref 'BepInEx\core' @('BepInEx.Core','BepInEx.Unity.Common','BepInEx.Unity.IL2CPP','0Harmony','Il2CppInterop.Runtime','Il2CppInterop.Common')
$interop = Ref 'BepInEx\interop' @('Assembly-CSharp','Assembly-CSharp-firstpass','Il2Cppmscorlib','Il2CppSystem','Il2CppSystem.Core','UnityEngine','UnityEngine.CoreModule','UnityEngine.ImageConversionModule','UnityEngine.UI','UnityEngine.UIModule','UnityEngine.InputLegacyModule','UnityEngine.TextCoreTextEngineModule','UnityEngine.TextCoreFontEngineModule','UnityEngine.TextRenderingModule','UnityEngine.AnimationModule','UnityEngine.PhysicsModule','Unity.TextMeshPro','Cinemachine','ItemTemplate.Types','ItemComponent.Types','Comfort','Comfort.Unity','Diz.Binding','BitPacking','Diz.Jobs','Diz.Resources','Sirenix.Serialization','Sirenix.OdinInspector.Attributes','Sirenix.Utilities')
$opts = @('/nologo','/noconfig','/nostdlib+','/langversion:latest','/utf8output','/codepage:65001','/optimize+','/deterministic+')
# Keep the plugin source set identical to the SDK project. Never include tests or backups.
function Sources([string]$folder) {
    Get-ChildItem -LiteralPath (Join-Path $root $folder) -Filter '*.cs' -File -Recurse |
        Sort-Object FullName | ForEach-Object { $_.FullName }
}
$files = @(Sources 'src')
$scene = "/resource:$root\assets\Bay06.egscene,EnhancedGunsmith.Bay06.egscene"
& $Csc @opts /target:library "/out:$dir\EnhancedGunsmith.dll" $scene @net @core @interop @files
if ($LASTEXITCODE) { throw 'Plugin compilation failed' }
Copy-Item -LiteralPath "$root\attachments.json" -Destination $dir -Force
if ($Check) {
    $tmp = Join-Path $root 'obj'
    $null = New-Item -Force -ItemType Directory -Path $tmp
    $server = Ref 'SPT_Runtime' @('SPTarkov.Server.Core','SPTarkov.Common','SPTarkov.DI')
    $checks = @(Sources 'tests\Offline')
    $checks += 'Stats\Rules','Stats\Stat','Stats\AttachmentProfile','Workshop\SceneData','Workshop\OrbitGeometry',`
        'Workshop\LightingPlan','Workshop\NativeLoadWindow' | ForEach-Object { Join-Path $root "src\$_.cs" }
    & $Csc @opts /target:exe "/out:$tmp\Check.dll" @net @server @core @interop @checks
    if ($LASTEXITCODE) { throw 'Check compilation failed' }
    '{"runtimeOptions":{"tfm":"net10.0","framework":{"name":"Microsoft.NETCore.App","version":"10.0.0"}}}' | Set-Content -Encoding Ascii "$tmp\Check.runtimeconfig.json"
    & dotnet "$tmp\Check.dll" "$dir\attachments.json" "$Game\SPT_Runtime\SPT_Data\database\templates\items.json" "$Game\SPT_Runtime" `
        "$dir\EnhancedGunsmith.dll" "$root\assets\Bay06.egscene"
    if ($LASTEXITCODE) { throw 'Offline checks failed' }
    # Run the real range and workbench handlers against a deterministic simulated client.
    $range = @(Sources 'src\Range') + @(Sources 'tests\Range') + "$root\src\Hideout\HideoutEntry.cs" + "$root\src\Editor\Language.cs"
    & $Csc @opts /target:exe "/out:$tmp\RangeCheck.dll" @net @range
    if ($LASTEXITCODE) { throw 'Range check compilation failed' }
    & dotnet exec --runtimeconfig "$tmp\Check.runtimeconfig.json" "$tmp\RangeCheck.dll" "$Game\SPT_Runtime\SPT_Data\database"
    if ($LASTEXITCODE) { throw 'Range checks failed' }

    # Compile each feature against the real client without the other two features.
    # Keep the common host free of feature-specific types, including UI rows and snapshots.
    $editor = @(Sources 'src\Editor')
    $shared = @($editor | Where-Object { (Split-Path $_ -Leaf) -notlike 'Panel*.cs' }) + "$root\tests\Isolation\Plugin.cs"
    $slices = [ordered]@{
        Background = @(Sources 'src\Workshop') + "$root\src\Hideout\HideoutView.cs" + "$root\src\Hideout\BenchAnchor.cs"
        Stats = @(Sources 'src\Stats') + @($editor | Where-Object { (Split-Path $_ -Leaf) -like 'Panel*.cs' })
        Presets = @(Sources 'src\Range') + @(Sources 'src\Hideout' | Where-Object { (Split-Path $_ -Leaf) -ne 'HideoutView.cs' })
    }
    foreach ($name in $slices.Keys) {
        $part = $slices[$name]
        & $Csc @opts /target:library "/out:$tmp\Isolated.$name.dll" @net @core @interop @shared @part
        if ($LASTEXITCODE) { throw "Isolated compilation failed: $name" }
        Write-Host "PASS: $name compiles without sibling modules"
    }

    # Exercise the actual module dispatcher, switches and live stat hooks with a small game double.
    $modules = @(Sources 'src\Stats') + @(Sources 'tests\Modules')
    $modules += 'Editor\Language','Editor\ModuleSettings','Editor\EditorModule','Editor\Workbench','Workshop\BackgroundModule',`
        'Hideout\PresetModule' | ForEach-Object { Join-Path $root "src\$_.cs" }
    & $Csc @opts /target:exe "/out:$tmp\ModuleCheck.dll" @net @modules
    if ($LASTEXITCODE) { throw 'Module check compilation failed' }
    & dotnet exec --runtimeconfig "$tmp\Check.runtimeconfig.json" "$tmp\ModuleCheck.dll"
    if ($LASTEXITCODE) { throw 'Module checks failed' }
}
$version = [System.Diagnostics.FileVersionInfo]::GetVersionInfo("$dir\EnhancedGunsmith.dll").ProductVersion
$package = "$root\dist\EnhancedGunsmith-$version-SPT5.zip"
# Keep both guides at the archive root, outside the folder copied into SPT.
Copy-Item -LiteralPath "$root\readme_zh.md" -Destination "$root\dist\README.md" -Force
$contents = @("$root\dist\BepInEx", "$root\dist\README.md", "$root\readme_en.md")
Compress-Archive -LiteralPath $contents -DestinationPath $package -Force
# Keep the unversioned path for existing local installation scripts.
Copy-Item -LiteralPath $package -Destination "$root\dist\EnhancedGunsmith-SPT5.zip" -Force
Write-Host "Built: $package"
