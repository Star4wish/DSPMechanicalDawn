$ErrorActionPreference = 'Continue'
$managed = 'C:\Program Files (x86)\Steam\steamapps\common\Dyson Sphere Program\DSPGAME_Data\Managed'

# Preload every assembly in the Managed folder so dependencies resolve without a Resolve handler.
$loaded = 0
$failed = 0
foreach ($f in Get-ChildItem -LiteralPath $managed -Filter '*.dll') {
    try {
        [void][System.Reflection.Assembly]::LoadFrom($f.FullName)
        $loaded++
    }
    catch {
        $failed++
    }
}
Write-Host ("Preloaded assemblies: ok=$loaded failed=$failed")

$asm = [System.Reflection.Assembly]::LoadFrom((Join-Path $managed 'Assembly-CSharp.dll'))
Write-Host ("Assembly: " + $asm.FullName)

$BF = [System.Reflection.BindingFlags]
$flags = $BF::Public -bor $BF::NonPublic -bor $BF::Instance -bor $BF::Static

function CheckType([string]$name) {
    $t = $asm.GetType($name, $false)
    if ($null -eq $t) { Write-Host ("MISSING TYPE   " + $name); return $null }
    Write-Host ("OK   TYPE      " + $t.FullName)
    return $t
}

function CheckMethod([Type]$t, [string]$name, [Type[]]$sig) {
    if ($null -eq $t) { return }
    $m = $t.GetMethod($name, $flags, $null, $sig, $null)
    if ($null -eq $m) {
        Write-Host ("MISSING METHOD " + $t.Name + "." + $name + "(" + (($sig | ForEach-Object { $_.Name }) -join ', ') + ")")
        return
    }
    $ps = ($m.GetParameters() | ForEach-Object { $_.ParameterType.Name + ' ' + $_.Name }) -join ', '
    Write-Host ("OK   METHOD    " + $t.Name + "." + $m.Name + "(" + $ps + ") -> " + $m.ReturnType.Name)
}

function CheckField([Type]$t, [string]$name, [string]$expectType) {
    if ($null -eq $t) { return }
    $f = $t.GetField($name, $flags)
    if ($null -eq $f) { Write-Host ("MISSING FIELD  " + $t.Name + "." + $name); return }
    $actual = $f.FieldType.Name
    $mark = if ($actual -eq $expectType) { 'OK  ' } else { 'WARN' }
    Write-Host ("$mark FIELD     " + $t.Name + "." + $name + " : " + $actual + " (expect " + $expectType + ")")
}

$byteRef = [byte].MakeByRefType()
$intArray = [int[]]

$pf = CheckType 'PlanetFactory'
CheckMethod $pf 'InsertInto' ([Type[]]@([int], [int], [int], [byte], [byte], $byteRef))
CheckMethod $pf 'InsertInto' ([Type[]]@([uint32], [int], [int], [byte], [byte], $byteRef))
CheckMethod $pf 'PickFrom'   ([Type[]]@([int], [int], [int], $intArray, $byteRef, $byteRef))
CheckMethod $pf 'PickFrom'   ([Type[]]@([uint32], [int], [int], $intArray, $byteRef, $byteRef))

$fs = CheckType 'FactorySystem'
CheckMethod $fs 'SetInserterInsertTarget' ([Type[]]@([int], [int], [int]))
CheckMethod $fs 'GameTick'                ([Type[]]@([long], [bool]))
CheckMethod $fs 'Export'                  ([Type[]]@([System.IO.BinaryWriter]))
CheckMethod $fs 'Import'                  ([Type[]]@([System.IO.BinaryReader]))
CheckMethod $fs 'NewAssemblerComponent'   ([Type[]]@([int], [int]))

$ui = CheckType 'UIAssemblerWindow'
CheckMethod $ui '_OnUpdate'            ([Type[]]@())
CheckMethod $ui 'OnSelectRecipeClick'  ([Type[]]@())
CheckMethod $ui 'OnAssemblerIdChange'  ([Type[]]@())

CheckField $ui 'stateText' 'Text'
CheckField $ui 'titleText' 'Text'
CheckField $ui 'recipeGroup' 'RectTransform'
CheckField $ui 'produceGroup' 'RectTransform'
CheckField $ui 'productButton0' 'UIButton'
CheckField $ui 'productButton1' 'UIButton'
CheckField $ui 'productIcon0' 'Image'
CheckField $ui 'productIcon1' 'Image'
CheckField $ui 'productCountText0' 'Text'
CheckField $ui 'productCountText1' 'Text'
CheckField $ui 'workNormalColor' 'Color'
CheckField $ui 'workStoppedColor' 'Color'
CheckField $ui 'idleColor' 'Color'
CheckField $ui 'factorySystem' 'FactorySystem'
CheckField $ui 'assemblerId' 'Int32'

$sign = CheckType 'SignData'
CheckField $sign 'signType' 'UInt32'

CheckField $fs 'assemblerPool' 'AssemblerComponent[]'
CheckField $fs 'assemblerCursor' 'Int32'
CheckField $fs 'inserterPool' 'InserterComponent[]'
CheckField $fs 'factory' 'PlanetFactory'
CheckField $fs 'powerSystem' 'PowerSystem'

$pc = CheckType 'PowerConsumerComponent'
CheckField $pc 'requiredEnergy' 'Int64'
CheckField $pc 'workEnergyPerTick' 'Int64'
CheckField $pc 'idleEnergyPerTick' 'Int64'
CheckField $pc 'networkId' 'Int32'
CheckField $pc 'pcId' 'Int32'

$asmc = CheckType 'AssemblerComponent'
CheckField $asmc 'replicating' 'Boolean'
CheckField $asmc 'recipeId' 'Int32'
CheckField $asmc 'pcId' 'Int32'
CheckField $asmc 'entityId' 'Int32'

$pd = CheckType 'PrefabDesc'
CheckField $pd 'isAssembler' 'Boolean'
CheckField $pd 'assemblerSpeed' 'Int32'
CheckField $pd 'assemblerRecipeType' 'ERecipeType'
CheckField $pd 'workEnergyPerTick' 'Int64'
CheckField $pd 'idleEnergyPerTick' 'Int64'

$eio = CheckType 'EFactoryIOTargetType'
if ($null -ne $eio) {
    $names = $eio.GetEnumNames() | ForEach-Object { $_ + '=' + [int][Enum]::Parse($eio, $_) }
    Write-Host ("ENUM           EFactoryIOTargetType: " + ($names -join ', '))
}

