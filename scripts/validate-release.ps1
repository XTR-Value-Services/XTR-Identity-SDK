$ErrorActionPreference = 'Stop'
$SdkRoot = Split-Path $PSScriptRoot -Parent

function Invoke-Checked
{
    param([string]$Executable, [string[]]$Arguments)
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0)
    {
        throw "Command failed: $Executable $($Arguments -join ' ')"
    }
}

Push-Location $SdkRoot
try
{
    [xml]$Properties = Get-Content Directory.Build.props
    $Version = $Properties.Project.PropertyGroup.Version
    Invoke-Checked python @('-m', 'pip', 'install', 'build', 'twine')
    Push-Location dotnet-blazor-webassembly
    try
    {
        Invoke-Checked npm @('ci')
        Invoke-Checked npm @('run', 'build')
        Invoke-Checked npm @('test')
        foreach ($Provider in @('MCS', 'XTR'))
        {
            $env:XTR_IDENTITY_PROVIDER = $Provider
            Invoke-Checked node @('tests/browser-checks.mjs')
        }
        Invoke-Checked node @('tests/combined-browser-checks.mjs')
    }
    finally
    {
        Remove-Item Env:XTR_IDENTITY_PROVIDER -ErrorAction SilentlyContinue
        Pop-Location
    }

    Invoke-Checked dotnet @('build', 'XTR.Identity.slnx', '-c', 'Release', '-m:1', '--disable-build-servers')
    Invoke-Checked dotnet @('run', '--project', 'tests/XTR.Identity.Checks', '-c', 'Release', '--no-build')
    Invoke-Checked dotnet @('run', '--project', 'dotnet-desktop/tests/XTR.Identity.Desktop.Checks', '-c', 'Release', '--no-build')
    & ./scripts/build.ps1
    Invoke-Checked python @('scripts/check-clean-consumers.py')
    & ./scripts/check-sample-errors.ps1 -PackageDirectory (Join-Path $SdkRoot 'artifacts/packages') -Version $Version
    Invoke-Checked python @('-m', 'build', 'python-desktop', '--outdir', 'artifacts/packages')
    $Distributions = @(Get-ChildItem artifacts/packages | Where-Object { $_.Name -like '*.whl' -or $_.Name -like '*.tar.gz' })
    if ($Distributions.Count -ne 2)
    {
        throw 'Expected one Python wheel and one source distribution; use a clean checkout.'
    }
    Invoke-Checked python (@('-m', 'twine', 'check') + @($Distributions.FullName))
    foreach ($Distribution in $Distributions)
    {
        $EnvironmentPath = Join-Path $SdkRoot "artifacts/python-consumers/$($Distribution.Name)"
        Invoke-Checked python @('-m', 'venv', $EnvironmentPath)
        $Python = Join-Path $EnvironmentPath 'Scripts/python.exe'
        Invoke-Checked $Python @('-m', 'pip', 'install', $Distribution.FullName)
        Invoke-Checked $Python @('-m', 'pip', 'check')
        Invoke-Checked $Python @('-m', 'unittest', 'discover', '-s', 'python-desktop/tests', '-v')
    }
    Invoke-Checked python @('scripts/check-packages.py')
    if (@(Get-ChildItem artifacts/packages/*.nupkg).Count -ne 4)
    {
        throw 'Expected four NuGet packages; use a clean checkout.'
    }
}
finally
{
    Pop-Location
}
