param(
    [Parameter(Mandatory)][string]$PackageDirectory,
    [string]$Version = '0.1.0-rc.5'
)
$ErrorActionPreference = 'Stop'
$Root = Split-Path $PSScriptRoot -Parent
$Work = Join-Path $Root "artifacts/sample-error-checks/$Version"
New-Item -ItemType Directory -Force $Work | Out-Null
Copy-Item (Join-Path $Root 'tests/SampleErrorChecks/Program.cs') "$Work/Program.cs"
Copy-Item (Join-Path $Root 'tests/SampleErrorChecks/CombinedSampleChecks.cs') "$Work/CombinedSampleChecks.cs"
Copy-Item (Join-Path $Root 'dotnet-desktop/examples/WinFormsSample/Program.cs') "$Work/DesktopSample.cs"
Copy-Item (Join-Path $Root 'dotnet-blazor-server/examples/ServerSample/Components/Home.razor') "$Work/ServerProfile.razor"
Copy-Item (Join-Path $Root 'dotnet-blazor-webassembly/examples/WasmSample/Home.razor') "$Work/WasmProfile.razor"
Copy-Item (Join-Path $Root 'examples/Shared/CombinedSample.cs') "$Work/CombinedSample.cs"
$Project = @'
<Project Sdk="Microsoft.NET.Sdk.Razor">
  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
    <OutputType>Exe</OutputType>
    <UseWindowsForms>true</UseWindowsForms>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <RootNamespace>ErrorMessageChecks</RootNamespace>
    <StartupObject>ErrorMessageChecks.Program</StartupObject>
  </PropertyGroup>
  <ItemGroup>
    <FrameworkReference Include="Microsoft.AspNetCore.App" />
    <PackageReference Include="Customer.Authentication.Desktop" Version="VERSION" />
    <PackageReference Include="Customer.Authentication.BlazorServer" Version="VERSION" />
    <PackageReference Include="Customer.Authentication.BlazorWebAssembly" Version="VERSION" />
  </ItemGroup>
</Project>
'@
$Project.Replace('VERSION', [Security.SecurityElement]::Escape($Version)) | Set-Content "$Work/ErrorChecks.csproj" -Encoding utf8
@'
@using Customer.Authentication
@using Customer.Authentication.BlazorServer
@using Microsoft.AspNetCore.Components
@using Microsoft.AspNetCore.Components.Web
'@ | Set-Content "$Work/_Imports.razor" -Encoding utf8
$PackagePath = [Security.SecurityElement]::Escape([IO.Path]::GetFullPath($PackageDirectory))
$Configuration = @'
<?xml version="1.0" encoding="utf-8"?>
<configuration><packageSources><clear />
<add key="Candidate" value="PACKAGE_PATH" />
<add key="NuGet" value="https://api.nuget.org/v3/index.json" />
</packageSources><packageSourceMapping>
<packageSource key="Candidate"><package pattern="Customer.Authentication.*" /></packageSource>
<packageSource key="NuGet"><package pattern="*" /></packageSource>
</packageSourceMapping></configuration>
'@
$Configuration.Replace('PACKAGE_PATH', $PackagePath) | Set-Content "$Work/NuGet.Config" -Encoding utf8
& dotnet restore "$Work/ErrorChecks.csproj" --configfile "$Work/NuGet.Config" --packages "$Work/packages" --no-cache --disable-parallel
if ($LASTEXITCODE -ne 0) { throw 'Error-check dependency restore failed.' }
& dotnet build "$Work/ErrorChecks.csproj" --configuration Release --no-restore --disable-build-servers -m:1
if ($LASTEXITCODE -ne 0) { throw 'Error-check compilation failed.' }
& dotnet "$Work/bin/Release/net10.0-windows/ErrorChecks.dll"
if ($LASTEXITCODE -ne 0) { throw 'Sample error checks failed.' }
