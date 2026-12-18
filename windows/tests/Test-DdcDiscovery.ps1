param([Parameter(Mandatory)][string]$AssemblyPath)

$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $AssemblyPath).Path)
$controller = $assembly.GetType('MonCenter.Desktop.MonitorController', $true)
$retry = $controller.GetMethod('RetryDiscoveryAsync', [Reflection.BindingFlags]'Static,NonPublic').MakeGenericMethod([string])

foreach ($hit in @(1, 3, 0)) {
    $script:attempts = 0
    $probe = [Func[Threading.Tasks.Task[string]]] {
        $script:attempts++
        $value = if ($script:attempts -eq $hit) { 'monitor' }
        [Threading.Tasks.Task]::FromResult[string]($value)
    }
    $result = $retry.Invoke($null, @($probe, [TimeSpan]::Zero)).GetAwaiter().GetResult()
    $expectedAttempts = if ($hit -eq 0) { 4 } else { $hit }
    if ($script:attempts -ne $expectedAttempts -or (($result -eq 'monitor') -ne ($hit -ne 0))) {
        throw "Discovery retry regression (monitor responds on attempt $hit)"
    }
}
