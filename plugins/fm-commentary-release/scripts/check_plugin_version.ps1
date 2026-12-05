param(
    [Parameter(Mandatory)][string] $PluginPath,
    [Parameter(Mandatory)][string] $CecilPath,
    [Parameter(Mandatory)][string] $ExpectedVersion
)

$ErrorActionPreference = 'Stop'
Add-Type -Path (Resolve-Path -LiteralPath $CecilPath).Path
$assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Resolve-Path -LiteralPath $PluginPath).Path)
try {
    $plugin = $assembly.MainModule.GetType('FmAiCommentary.Plugin')
    $entry = $plugin.CustomAttributes | Where-Object { $_.AttributeType.FullName -eq 'BepInEx.BepInPlugin' }
    if (!$entry -or $entry.ConstructorArguments[2].Value -ne $ExpectedVersion) {
        throw "The compiled plugin version does not match $ExpectedVersion."
    }
} finally {
    $assembly.Dispose()
}
