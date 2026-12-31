# Read-only metadata inspection for the installed SPT build. Does not load client code.
param([string]$Game = 'D:\EFT 5.0', [string]$Assembly = 'BepInEx\interop\Assembly-CSharp.dll', [string]$Types = '^(WeaponTemplate|ModTemplate|Weapon|ShotEffector|NewRecoilShotEffect)$', [string]$Members = 'Recol|Recoil|Damping|Weapon|Dispersion|ReturnSpeed|Template|Init|Parameter', [switch]$IL)
$ErrorActionPreference = 'Stop'
Add-Type -Path (Join-Path $Game 'BepInEx\core\Mono.Cecil.dll')
$a = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $Game $Assembly))
function Short($type){ $type.FullName -replace '([a-zA-Z_0-9]+\.)+','' -replace '`[0-9]+','' }
try {
 foreach($t in $a.MainModule.Types.Where({$_.Name -match $Types})) {
  "[$($t.FullName) : $(Short $t.BaseType)]"
  foreach($p in $t.Properties.Where({$_.Name -match $Members})){" $(Short $p.PropertyType) $($p.Name) $(if($p.SetMethod){'rw'}) $($p.CustomAttributes.AttributeType.Name -join ',')"}
  foreach($f in $t.Fields.Where({$_.Name -notmatch '^Native|BackingField' -and $_.Name -match $Members})){" field $(Short $f.FieldType) $($f.Name)"}
  foreach($m in $t.Methods.Where({$_.Name -notmatch '^get_|^set_|^\.cctor|^Method_' -and $_.Name -match $Members})){
   " $(if($m.IsStatic){'static '})$(Short $m.ReturnType) $($m.Name)($(($m.Parameters | ForEach-Object {"$(Short $_.ParameterType) $($_.Name)"}) -join ', '))"
   if($IL -and $m.HasBody){ $m.Body.Instructions | ForEach-Object ToString }
  }
 }
} finally { $a.Dispose() }
