param([string]$AssemblyPath = 'Majik.Core.Tests/bin/Debug/net10.0/Majik.Core.dll')
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $AssemblyPath))
$holders = 'Card','Permanent','Creature','Planeswalker','Battle','ManifestedCreature',
    'ObjectState','PermanentState','CastStamps','SpellStamps','CastPermissions','ExileStatus','ChoiceSlots'
$types = @($holders | ForEach-Object { $assembly.GetType("Majik.Core.Cards.$_") })
$types += $assembly.GetType('Majik.Core.Players.Player')
$fields = $types | ForEach-Object { $_.GetFields('Instance,Public,NonPublic,DeclaredOnly') }
$current = $fields | Where-Object { $_.CustomAttributes.AttributeType.Name -contains 'NotCopiedAttribute' } |
    ForEach-Object { "$($_.DeclaringType.Name).$($_.Name -replace '^<([^>]+)>k__BackingField$', '$1')" }
$older = git show origin/main:Majik.Core.Tests/Simulation/MutableFieldTripwireTests.cs
$previous = foreach ($line in $older) {
    if ($line -match '\[typeof\(([^)]+)\)\] =') { $holder = $Matches[1] }
    if ($line -match '^\s+"([^"]+)"\s*,\s*//\s*(NOT COPIED|SKIPPED|DERIVED-CACHE|SET BY)' -or
        $line -match '^\s+"(RemovedFrom)"') { "$holder.$($Matches[1])" }
}
$differences = Compare-Object ($previous | Sort-Object) ($current | Sort-Object)
$differences | Format-Table -AutoSize
$actual = $differences | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" }
$expected = @(
    '=> Card._battlefieldRegistrations',
    '<= Card._mdfcState',
    '<= Permanent._faceDownIntrinsicAbilities',
    '<= PermanentState.GrantedTriggers',
    '<= PermanentState.LeftAtClassLevel',
    '<= PermanentState.LeftWithBackFaceUp',
    '<= PermanentState.LostAbilities',
    '<= PermanentState.Power',
    '<= PermanentState.Toughness',
    '<= Player._costSpend'
)
if (@(Compare-Object ($actual | Sort-Object) ($expected | Sort-Object)).Count -ne 0) {
    throw 'The declared exceptions differ from the old table in more fields than planned.'
}
Write-Output "$($fields.Count) fields, $($current.Count) declared exceptions. The differences match the plan."
