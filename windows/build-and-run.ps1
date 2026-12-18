param(
    [switch]$Run,
    [switch]$Publish
)

$ErrorActionPreference = 'Stop'

$project = Join-Path $PSScriptRoot 'MonCenter.Windows.csproj'
$repoRoot = Split-Path -Parent $PSScriptRoot
$publishDir = Join-Path $PSScriptRoot 'publish'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw '.NET SDK not found. Install the .NET 8 SDK, then open a new PowerShell window.'
}

$sdks = & dotnet --list-sdks
if ($LASTEXITCODE -ne 0 -or -not ($sdks | Where-Object { $_ -match '^8\.' })) {
    throw '.NET 8 SDK is required.'
}

Push-Location $repoRoot
try {
    Write-Host 'Restoring Windows client...'
    & dotnet restore $project
    if ($LASTEXITCODE -ne 0) { throw "Restore failed ($LASTEXITCODE)." }

    Write-Host 'Building Windows client (Release, x64)...'
    & dotnet build $project -c Release -p:Platform=x64 --no-restore
    if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)." }

    if ($Publish) {
        $windowsRoot = [IO.Path]::GetFullPath($PSScriptRoot).TrimEnd('\')
        $resolvedPublishDir = [IO.Path]::GetFullPath($publishDir)
        if ($resolvedPublishDir -ne (Join-Path $windowsRoot 'publish') -or
            -not $resolvedPublishDir.StartsWith("$windowsRoot\", [StringComparison]::OrdinalIgnoreCase)) {
            throw "Refusing to clear unexpected publish path: $resolvedPublishDir"
        }
        $publishExe = Join-Path $resolvedPublishDir 'MonCenter.Windows.exe'
        $runningPublish = Get-Process -Name 'MonCenter.Windows' -ErrorAction SilentlyContinue |
            Where-Object { $_.Path -and [IO.Path]::GetFullPath($_.Path) -eq $publishExe }
        if ($runningPublish) { throw 'Close MonCenter running from windows\publish before publishing again.' }
        if (Test-Path -LiteralPath $resolvedPublishDir) {
            Remove-Item -LiteralPath $resolvedPublishDir -Recurse -Force
        }

        Write-Host "Publishing self-contained build to $publishDir ..."
        & dotnet publish $project -c Release -r win-x64 --self-contained true `
            -p:Platform=x64 -p:WindowsAppSDKSelfContained=true -o $publishDir
        if ($LASTEXITCODE -ne 0) { throw "Publish failed ($LASTEXITCODE)." }

        $xamlOutput = Join-Path $PSScriptRoot 'bin\x64\Release\net8.0-windows10.0.19041.0\win-x64'
        $xamlFiles = @(Get-ChildItem -LiteralPath $xamlOutput -Filter '*.xbf' -File)
        if ($xamlFiles.Count -eq 0) { throw "Compiled XAML files not found in $xamlOutput." }
        $xamlFiles | Copy-Item -Destination $resolvedPublishDir -Force
    }

    if ($Run) {
        if ($Publish) {
            $app = Join-Path $publishDir 'MonCenter.Windows.exe'
        }
        else {
            $app = Get-ChildItem -Path (Join-Path $PSScriptRoot 'bin\x64\Release') `
                -Filter 'MonCenter.Windows.exe' -File -Recurse |
                Select-Object -First 1 -ExpandProperty FullName
            if (-not $app) {
                throw 'Built executable not found under windows\bin\x64\Release.'
            }
        }
        if (-not (Test-Path -LiteralPath $app -PathType Leaf)) { throw "App executable not found: $app" }
        Write-Host 'Launching MonCenter. It will query the connected monitor.'
        Start-Process -FilePath $app -WorkingDirectory (Split-Path -Parent $app)
    }
}
finally {
    Pop-Location
}

if (-not $Run) {
    Write-Host 'Build succeeded. No automated hardware tests are included; use -Run for a manual monitor check.'
}
