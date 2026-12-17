param(
    [string]$ResponseDirectory = ''
)

$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$assemblies = @{}

if ([string]::IsNullOrWhiteSpace($ResponseDirectory)) {
    $artifactRoot = Join-Path $projectRoot 'Library/Bee/artifacts'
    $responseFile = Get-ChildItem -LiteralPath $artifactRoot -Directory |
        ForEach-Object {
            $newAssemblyResponse = Join-Path $_.FullName 'Nova.ImagePro.rsp'
            $previousAssemblyResponse = Join-Path $_.FullName 'Nova.IMGPro.rsp'
            if (Test-Path -LiteralPath $newAssemblyResponse) { $newAssemblyResponse }
            elseif (Test-Path -LiteralPath $previousAssemblyResponse) { $previousAssemblyResponse }
        } |
        Select-Object -First 1
    if (-not $responseFile) {
        throw 'Unity 尚未为 Nova.ImagePro 生成编译参数，请等待编辑器完成程序集重载后再扫描。'
    }
    $ResponseDirectory = [IO.Path]::GetRelativePath($projectRoot, (Split-Path -Parent $responseFile))
}

# 复用 Unity 生成的引用和条件编译参数，只做 Roslyn 语义扫描，不输出程序集。
foreach ($assemblyName in @('Nova.ImagePro', 'Nova.ImagePro.Editor', 'Nova.ImagePro.CompositionLab', 'Nova.ImagePro.CompositionLab.Editor')) {
    $previousAssemblyName = switch ($assemblyName) {
        'Nova.ImagePro' { 'Nova.IMGPro' }
        'Nova.ImagePro.Editor' { 'Nova.IMGPro.Editor' }
        'Nova.ImagePro.CompositionLab' { 'Nova.IMGPro.CompositionLab' }
        'Nova.ImagePro.CompositionLab.Editor' { 'Nova.IMGPro.CompositionLab.Editor' }
        default { $assemblyName }
    }
    $responsePath = Join-Path $projectRoot "$ResponseDirectory/$assemblyName.rsp"
    if (-not (Test-Path -LiteralPath $responsePath))
    {
        $responsePath = Join-Path $projectRoot "$ResponseDirectory/$previousAssemblyName.rsp"
    }
    if (-not (Test-Path -LiteralPath $responsePath)) {
        throw "Unity response file missing: $responsePath"
    }
    $parseMethod = [Microsoft.CodeAnalysis.CSharp.CSharpCommandLineParser].GetMethods() |
        Where-Object { $_.Name -eq 'Parse' -and $_.ReturnType -eq [Microsoft.CodeAnalysis.CSharp.CSharpCommandLineArguments] }
    $arguments = $parseMethod.Invoke([Microsoft.CodeAnalysis.CSharp.CSharpCommandLineParser]::Default,
        [object[]]@([string[]](Get-Content -LiteralPath $responsePath), $projectRoot, $null, $null))
    $references = [System.Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]]::new()
    $sourceDirectory = switch ($assemblyName) {
        'Nova.ImagePro' { 'Assets/ImagePro/Runtime' }
        'Nova.ImagePro.Editor' { 'Assets/ImagePro/Editor' }
        'Nova.ImagePro.CompositionLab' { 'Assets/ImageProLab/Runtime' }
        'Nova.ImagePro.CompositionLab.Editor' { 'Assets/ImageProLab/Editor' }
    }
    $definition = Get-Content -LiteralPath (Join-Path $projectRoot "$sourceDirectory/$assemblyName.asmdef") -Raw | ConvertFrom-Json
    $referencedNames = [System.Collections.Generic.HashSet[string]]::new()
    foreach ($reference in $arguments.MetadataReferences) {
        $referencePath = $reference.Reference
        if (-not [IO.Path]::IsPathRooted($referencePath)) { $referencePath = Join-Path $projectRoot $referencePath }
        $referenceName = [IO.Path]::GetFileNameWithoutExtension($referencePath)
        if ($referenceName.EndsWith('.ref')) { $referenceName = $referenceName.Substring(0, $referenceName.Length - 4) }
        $referenceName = switch ($referenceName) {
            'Nova.IMGPro' { 'Nova.ImagePro' }
            'Nova.IMGPro.Editor' { 'Nova.ImagePro.Editor' }
            'Nova.IMGPro.CompositionLab' { 'Nova.ImagePro.CompositionLab' }
            'Nova.IMGPro.CompositionLab.Editor' { 'Nova.ImagePro.CompositionLab.Editor' }
            'MPUIKit' { 'Nova.ImagePro' }
            'MPUIKit.Editor' { 'Nova.ImagePro.Editor' }
            'Assembly-CSharp' { 'Nova.ImagePro.CompositionLab' }
            'Assembly-CSharp-Editor' { 'Nova.ImagePro.CompositionLab.Editor' }
            default { $referenceName }
        }
        # 新程序集尚未生成参数时复用原默认程序集参数，但只保留 Lab 明确声明的源码程序集依赖。
        if ($assemblyName.StartsWith('Nova.ImagePro.CompositionLab') -and
            $referencePath.Replace('\', '/').Contains('/Library/Bee/') -and
            $referenceName -notin $definition.references) { continue }
        if (-not $referencedNames.Add($referenceName)) { continue }
        if ($assemblies.ContainsKey($referenceName)) {
            $references.Add($assemblies[$referenceName].ToMetadataReference())
        }
        else {
            $references.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($referencePath))
        }
    }
    foreach ($referenceName in $definition.references) {
        if (-not $referencedNames.Contains($referenceName)) {
            throw "程序集 $assemblyName 缺少引用参数：$referenceName，请等待 Unity 刷新程序集后重试。"
        }
    }
    $sourcePaths = Get-ChildItem (Join-Path $projectRoot $sourceDirectory) -Filter '*.cs' -Recurse
    $trees = [System.Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]]::new()
    foreach ($sourcePath in $sourcePaths) {
        $trees.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText(
            [IO.File]::ReadAllText($sourcePath.FullName), $arguments.ParseOptions, $sourcePath.FullName))
    }
    $compilation = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create(
        $assemblyName, $trees, $references, $arguments.CompilationOptions)
    $errors = @($compilation.GetDiagnostics() | Where-Object Severity -eq 'Error')
    foreach ($diagnostic in $errors) { Write-Output $diagnostic.ToString() }
    Write-Output "$assemblyName : $($trees.Count) sources, $($errors.Count) errors"
    if ($errors.Count -gt 0) { exit 1 }
    $assemblies[$assemblyName] = $compilation
}
