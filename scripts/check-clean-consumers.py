"""Build the real samples and protocol checks against freshly installed NuGet packages."""
from pathlib import Path
import json
import re
import shutil
import subprocess
import uuid
import xml.etree.ElementTree as ET
from xml.sax.saxutils import escape

root = Path(__file__).resolve().parents[1]
version = ET.parse(root / 'Directory.Build.props').findtext('./PropertyGroup/Version')
work = root / 'artifacts' / 'clean-consumers' / uuid.uuid4().hex
work.mkdir(parents=True)
cache = work / 'packages'
config = work / 'NuGet.Config'
config.write_text(f'''<configuration>
<config><add key="globalPackagesFolder" value="{escape(str(cache))}" /></config>
<fallbackPackageFolders><clear /></fallbackPackageFolders>
<packageSources><clear />
<add key="Candidate" value="{escape(str(root / 'artifacts' / 'packages'))}" />
<add key="NuGet" value="https://api.nuget.org/v3/index.json" />
</packageSources><packageSourceMapping>
<packageSource key="Candidate"><package pattern="XTR.Identity.*" /></packageSource>
<packageSource key="NuGet"><package pattern="*" /></packageSource>
</packageSourceMapping></configuration>
''', encoding='utf-8')

specs = [
    ('Desktop', 'dotnet-desktop/examples/WinFormsSample', None),
    ('Server', 'dotnet-blazor-server/examples/ServerSample', None),
    ('Wasm', 'dotnet-blazor-webassembly/examples/WasmSample', None),
    ('DesktopProtocol', 'dotnet-desktop/tests/XTR.Identity.Desktop.Checks', 'XTR.Identity.Desktop.Checks'),
    ('ServerProtocol', 'tests/XTR.Identity.Checks', 'XTR.Identity.Checks'),
]
results = []
for name, source, executable in specs:
    destination = work / name
    shutil.copytree(root / source, destination, ignore=shutil.ignore_patterns('bin', 'obj'))
    project = next(destination.glob('*.csproj'))
    text = project.read_text(encoding='utf-8-sig')
    text = re.sub(r'<ProjectReference\s+Include="[^"]*/(XTR\.Identity\.[^"]+)\.csproj"\s*/>',
                  lambda match: f'<PackageReference Include="{match[1]}" Version="{version}" />', text)
    assert 'ProjectReference' not in text, f'Unexpected source reference: {project}'
    if not executable:
        text = re.sub(r'\s*<Compile Include="[^"]*CombinedSample.cs" Link="CombinedSample.cs" />', '', text)
        shutil.copy2(root / 'examples/Shared/CombinedSample.cs', destination / 'CombinedSample.cs')
    project.write_text(text, encoding='utf-8')
    (destination / 'Directory.Build.props').write_text('''<Project><PropertyGroup>
<TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings>
</PropertyGroup></Project>''', encoding='utf-8')
    subprocess.run(['dotnet', 'restore', str(project), '--configfile', str(config), '--packages', str(cache), '--no-cache', '--disable-parallel'], check=True)
    subprocess.run(['dotnet', 'build', str(project), '-c', 'Release', '--no-restore', '-m:1', '--disable-build-servers'], check=True)
    assets = json.loads((destination / 'obj/project.assets.json').read_text(encoding='utf-8'))
    sdk_packages = {key: value for key, value in assets['libraries'].items() if key.startswith('XTR.Identity.')}
    assert sdk_packages and all(key.endswith('/' + version) and value['type'] == 'package' for key, value in sdk_packages.items())
    assert len(assets['packageFolders']) == 1 and Path(next(iter(assets['packageFolders']))).resolve() == cache.resolve()
    assert not any(key.startswith('Customer.Authentication.') for key in assets['libraries'])
    if executable:
        subprocess.run(['dotnet', str(destination / 'bin/Release/net10.0' / (executable + '.dll'))], check=True)
    results.append({'consumer': name, 'packages': list(sdk_packages), 'result': 'passed'})
    print(f'PASS isolated package consumer: {name}', flush=True)

(work.parent / 'current.json').write_text(json.dumps({'directory': str(work), 'version': version, 'results': results}, indent=2) + '\n', encoding='utf-8')
