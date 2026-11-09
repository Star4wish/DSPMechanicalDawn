$ErrorActionPreference = 'Continue'
$managed = 'C:\Program Files (x86)\Steam\steamapps\common\Dyson Sphere Program\DSPGAME_Data\Managed'
foreach ($f in Get-ChildItem -LiteralPath $managed -Filter '*.dll') {
    try { [void][System.Reflection.Assembly]::LoadFrom($f.FullName) } catch { }
}
$asm = [System.Reflection.Assembly]::LoadFrom((Join-Path $managed 'Assembly-CSharp.dll'))
$BF = [System.Reflection.BindingFlags]
$flags = $BF::Public -bor $BF::NonPublic -bor $BF::Instance -bor $BF::Static

function Decl([Type]$t, [string]$name) {
    $m = $t.GetMethod($name, $flags)
    if ($null -eq $m) { Write-Host ("MISSING  " + $t.Name + "." + $name); return }
    Write-Host ("DECLARED " + $t.Name + "." + $name + " -> DeclaringType=" + $m.DeclaringType.FullName +
        ", IsVirtual=" + $m.IsVirtual + ", IsFinal=" + $m.IsFinal)
}

$ui = $asm.GetType('UIAssemblerWindow', $false)
Decl $ui '_OnUpdate'
Decl $ui 'OnSelectRecipeClick'
Decl $ui 'OnAssemblerIdChange'
Decl $ui '_OnOpen'

$p = $ui.GetProperty('assemblerId', $flags)
if ($null -eq $p) { Write-Host 'MISSING PROPERTY UIAssemblerWindow.assemblerId' }
else { Write-Host ("PROPERTY UIAssemblerWindow.assemblerId : " + $p.PropertyType.Name + " get=" + ($null -ne $p.GetGetMethod($true)) + " set=" + ($null -ne $p.GetSetMethod($true))) }

# The patch classes we ship (name + declaring type check for the methods Harmony will resolve)
$checks = @(
    @('FactorySystem', 'GameTick'),
    @('FactorySystem', 'Export'),
    @('FactorySystem', 'Import'),
    @('FactorySystem', 'SetInserterInsertTarget'),
    @('PlanetFactory', 'InsertInto'),
    @('PlanetFactory', 'PickFrom')
)
foreach ($c in $checks) {
    $t = $asm.GetType($c[0], $false)
    $ms = $t.GetMethods($flags) | Where-Object { $_.Name -eq $c[1] }
    foreach ($m in $ms) {
        if ($m.DeclaringType.FullName -eq $c[0]) {
            $ps = ($m.GetParameters() | ForEach-Object { $_.ParameterType.Name }) -join ','
            Write-Host ("OK       " + $c[0] + "." + $c[1] + "(" + $ps + ") declared on " + $m.DeclaringType.Name)
        }
    }
}

# PlanetFactory.powerSystem field (used by logic)
$pf = $asm.GetType('PlanetFactory', $false)
$fld = $pf.GetField('powerSystem', $flags)
Write-Host ("PlanetFactory.powerSystem : " + $(if ($null -eq $fld) { 'MISSING' } else { $fld.FieldType.Name }))
