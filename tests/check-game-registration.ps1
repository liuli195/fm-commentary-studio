param(
    [Parameter(Mandatory)][string] $PluginPath,
    [string] $GameDir = $env:FM27GameDir
)

$ErrorActionPreference = 'Stop'
Add-Type -Path (Join-Path $GameDir 'BepInEx/core/Mono.Cecil.dll')
$assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Resolve-Path -LiteralPath $PluginPath).Path)
try {
    $probe = $assembly.MainModule.GetType('FmAiCommentary.MatchPlaybackProbe')
    if (!$probe) { throw 'Playback component missing from plugin.' }
    foreach ($method in $probe.Methods) {
        if ($method.IsStatic -or $method.IsConstructor -or
            $method.CustomAttributes.AttributeType.FullName -contains 'Il2CppInterop.Runtime.Attributes.HideFromIl2CppAttribute') {
            continue
        }
        foreach ($parameter in $method.Parameters) {
            $type = $parameter.ParameterType
            # The loader accepts value types, then requires a native type for each by-reference parameter.
            if ($type.IsByReference -and $type.ElementType.IsValueType -and $type.ElementType.Scope -eq $assembly.MainModule) {
                throw "Game registration cannot resolve the plugin-defined by-reference parameter in $($method.FullName)"
            }
        }
    }
    Write-Output 'No instance of the known plugin-defined by-reference parameter issue was found in the playback component.'
} finally {
    $assembly.Dispose()
}
