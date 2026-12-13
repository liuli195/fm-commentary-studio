param([Parameter(Mandatory)][string]$Game,[Parameter(Mandatory)][string]$Output)
$g=(Resolve-Path -LiteralPath $Game -ErrorAction Stop).Path
$out=(Resolve-Path -LiteralPath $Output -ErrorAction Stop).Path
if(Test-Path "$out/FmReplayCheck.dll"){throw 'Remove the previous test build first'}
$ErrorActionPreference='Stop'
$paths=@((Get-ChildItem "$HOME/.nuget/packages/microsoft.netcore.app.ref/6.0.36/ref/net6.0/*.dll").FullName)
[xml]$proj=Get-Content "$PSScriptRoot/../src/FmAiCommentary.Game/FmAiCommentary.Game.csproj" -Raw
foreach($r in $proj.Project.ItemGroup.Reference.Include){if(!$r){continue};foreach($name in ($r -split ';')){$base=if($name -match '^BepInEx|^Il2CppInterop|^0Harmony'){'core'}else{'interop'};$paths+="$g/BepInEx/$base/$name.dll"}}
$refs=[Microsoft.CodeAnalysis.MetadataReference[]]@($paths|ForEach-Object {[Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($_)})
$opt=[Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary)
$code=(Get-Content "$PSScriptRoot/FmReplayCheck.cs" -Raw).Replace('OUTPUT_ROOT',$out.Replace('"','""'))
$tree=[Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($code)
$c=[Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create("FmReplayCheck",[Microsoft.CodeAnalysis.SyntaxTree[]]@($tree),$refs,$opt)
$ms=[IO.MemoryStream]::new();$emit=$c.Emit($ms);if(!$emit.Success){$emit.Diagnostics|ForEach-Object {$_.ToString()};throw 'compile'}
[IO.File]::WriteAllBytes("$out/FmReplayCheck.dll",$ms.ToArray());Get-FileHash "$out/FmReplayCheck.dll"
