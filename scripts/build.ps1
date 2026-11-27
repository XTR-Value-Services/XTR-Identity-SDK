$ErrorActionPreference = 'Stop'
$SdkRoot = Split-Path $PSScriptRoot -Parent
$PackageOutput = Join-Path $SdkRoot 'artifacts/packages'
New-Item -ItemType Directory -Force -Path $PackageOutput | Out-Null
$Projects = @(
    'shared/XTR.Identity.Core/XTR.Identity.Core.csproj',
    'dotnet-desktop/XTR.Identity.Desktop/XTR.Identity.Desktop.csproj',
    'dotnet-blazor-server/src/XTR.Identity.BlazorServer/XTR.Identity.BlazorServer.csproj',
    'dotnet-blazor-webassembly/src/XTR.Identity.BlazorWebAssembly/XTR.Identity.BlazorWebAssembly.csproj'
)
foreach ($Project in $Projects)
{
    dotnet pack (Join-Path $SdkRoot $Project) --configuration Release --output $PackageOutput --verbosity minimal -m:1 --disable-build-servers
    if ($LASTEXITCODE -ne 0)
    {
        throw "Package build failed: $Project"
    }
}
