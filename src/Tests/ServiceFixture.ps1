# Run locally in Windows PowerShell. All service sources below use a tiny synthetic fixture.
$ErrorActionPreference = 'Stop'
$src = [IO.File]::ReadAllText((Join-Path $PSScriptRoot '..\Services.cs'))
$code = [regex]::Match($src, '(?s)const string script="""\s*(.+?)\s*""";').Groups[1].Value
if (!$code) { throw 'Expected static services query' }
$tokens = $null
$errors = $null
$parsed = [System.Management.Automation.Language.Parser]::ParseInput($code,[ref]$tokens,[ref]$errors)
if ($errors.Count) { throw ($errors -join ', ') }
$commands = $parsed.FindAll({param($n) $n -is [System.Management.Automation.Language.CommandAst]},$true)
foreach ($command in $commands) {
    if ($command.GetCommandName() -notin @('Get-Service','Get-CimInstance','ForEach-Object','Select-Object','ConvertTo-Json')) {
        throw 'Unexpected operation in query'
    }
}
function Get-Service {
    [CmdletBinding()]
    param()
    [pscustomobject]@{ Name='TestOne'; ServicesDependedOn=@([pscustomobject]@{ Name='TestTwo' }); DependentServices=@() }
    [pscustomobject]@{ Name='TestTwo'; ServicesDependedOn=@(); DependentServices=@([pscustomobject]@{ Name='TestOne' }) }
}
function Get-CimInstance {
    param([string] $ClassName)
    if ($ClassName -ne 'Win32_Service') { throw 'Wrong class' }
    foreach ($id in @('TestOne','TestTwo','Unreadable')) {
        [pscustomobject]@{ Name=$id; DisplayName='Example'; Description='Notes'; State='Stopped'; StartMode='Auto'; DelayedAutoStart=$true }
    }
}
if ((Get-Command Get-Service).CommandType -ne 'Function' -or (Get-Command Get-CimInstance).CommandType -ne 'Function') { throw 'Fixture setup' }
$data = & ($parsed.GetScriptBlock()) | ConvertFrom-Json
if ($data.Count -ne 3 -or $data[0].Needs -ne 'TestTwo' -or $data[1].RequiredBy -ne 'TestOne' -or
    $data[0].RequiredBy -ne '' -or !$data[0].DependencyList -or $data[2].DependencyList -or
    !$data[0].DelayedAutoStart) { throw 'Unexpected dependency or mode' }
Write-Output 'PowerShell service fixture passed'
