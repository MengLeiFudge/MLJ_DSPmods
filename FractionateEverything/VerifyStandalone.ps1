$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Join-Path $PSScriptRoot 'bin\Debug\FractionateEverything.dll'))
$references = $assembly.GetReferencedAssemblies().Name
if ($references -match '^(Nebula|DSPCore\.NebulaAdapter)') { throw 'Unexpected multiplayer dependency' }
foreach ($dependency in 'CommonAPI', 'LDBTool', 'DSPModSave', 'BuildBarTool', 'TowerFactory', 'AchievementsEnabler') {
    if ($references -contains $dependency) { throw "Unexpected standalone reference: $dependency" }
}
if ($references -notcontains 'DSPCore') { throw 'Missing DSPCore reference' }
$migration = $assembly.GetType('FE.Compatibility.LegacySave.LegacyProtoMigration', $true)
$map = $migration.GetMethod('RemapBuildingModel', [Reflection.BindingFlags]'NonPublic,Static')
foreach ($item in 8121, 8122, 8123, 8124, 8125, 8131, 8132) {
    $old = [int16]($item - 7470)
    $current = [int16]($old + 300)
    if ($map.Invoke($null, @($item, $old)) -ne $current) { throw "Legacy FE building $item" }
    if ($map.Invoke($null, @($item, $current)) -ne $current) { throw "Repeated import of $item" }
    if ($map.Invoke($null, @(2302, $old)) -ne $old) { throw "Unrelated model $old" }
}
Write-Output 'PASS standalone references and building model migration'
