$ErrorActionPreference = 'Stop'
$SdkRoot = Split-Path $PSScriptRoot -Parent
$PackageOutput = Join-Path $SdkRoot 'artifacts/packages'
New-Item -ItemType Directory -Force -Path $PackageOutput | Out-Null
$Projects = @(
    'shared/Customer.Authentication.Core/Customer.Authentication.Core.csproj',
    'dotnet-desktop/Customer.Authentication.Desktop/Customer.Authentication.Desktop.csproj',
    'dotnet-blazor-server/src/Customer.Authentication.BlazorServer/Customer.Authentication.BlazorServer.csproj',
    'dotnet-blazor-webassembly/src/Customer.Authentication.BlazorWebAssembly/Customer.Authentication.BlazorWebAssembly.csproj'
)
foreach ($Project in $Projects)
{
    dotnet pack (Join-Path $SdkRoot $Project) --configuration Release --output $PackageOutput --verbosity minimal -m:1 --disable-build-servers
    if ($LASTEXITCODE -ne 0)
    {
        throw "Package build failed: $Project"
    }
}
