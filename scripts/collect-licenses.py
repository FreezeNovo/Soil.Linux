"""Collect notices for Linux runtime assets from the actual restore and publish outputs."""
import base64
import csv
import hashlib
import json
from pathlib import Path
import sys
import xml.etree.ElementTree as ET

# Extra upstream texts for packages that omit a license file or bundle native code.
texts = {
    'CheapLoc': ['MIT'], 'DeviceId': ['DeviceId'], 'EmbedIO': ['EmbedIO'],
    'ImGui.NET': ['ImGui.NET', 'ImGui', 'cimgui'], 'Konscious': ['Konscious'],
    'Mono.Cecil': ['Cecil'], 'NativeLibraryLoader': ['NativeLibraryLoader'],
    'Serilog.Enrichers.Sensitive': ['SerilogSensitive'], 'SharedMemory': ['SharedMemory'],
    'SharpCompress': ['SharpCompress'], 'SharpGen': ['SharpGen'],
    'StbImageSharp': ['MIT', 'stb'], 'Unosquare.Swan.Lite': ['Swan'],
    'Veldrid': ['Veldrid'], 'Vk': ['Vk', 'MIT'], 'Vortice.Mathematics': ['VorticeMath'],
    'Vortice': ['Vortice'],
}
licenses = {
    'Castle.Core': 'Apache-2.0', 'Downloader': 'GPL-3.0', 'SourceGear.sqlite3': 'Public domain',
    'Serilog.Enrichers.Thread': 'Apache-2.0', 'Serilog.Sinks.Debug': 'Apache-2.0',
    'CommandLineParser': 'MIT', 'KeySharp': 'MIT', 'sqlite-net-pcl': 'MIT',
    'StbImageSharp': 'MIT (Unlicense OR MIT)',
}


def collect(dependencies, assets, output):
    deps = json.loads(dependencies.read_text())
    packages = json.loads(assets.read_text())['packageFolders']
    rows = []
    for key, record in sorted(deps['targets'][deps['runtimeTarget']['name']].items()):
        if not (record.get('native') or record.get('runtime')) or deps['libraries'][key]['type'] == 'project':
            continue
        name, version = key.removeprefix('runtimepack.').split('/')
        relative = Path(name.lower()) / version
        package = next(Path(root) / relative for root in packages if (Path(root) / relative).is_dir())
        meta = ET.parse(next(package.glob('*.nuspec'))).find('{*}metadata')
        def field(tag):
            return ' '.join(meta.findtext('{*}' + tag, '').split())
        extra = next((v for k, v in texts.items() if name == k or name.startswith(k + '.')), [])
        license_id = licenses.get(name, field('license') or ('MIT' if extra or name.startswith('Microsoft.') else ''))
        if license_id == 'Apache-2.0':
            extra = ['Apache-2.0']
        if name.startswith(('System.', 'Microsoft.')):
            extra = ['dotnet']
        notices = [Path('upstream') / (label + '.txt') for label in extra]
        for source in sorted(package.iterdir()):
            if source.is_file() and source.name.lower().startswith(('license', 'licence', 'copying', 'notice', 'third-party', 'asl -')):
                dest = Path('packages') / name / source.name
                (output / dest).parent.mkdir(parents=True, exist_ok=True)
                (output / dest).write_bytes(source.read_bytes())
                notices.append(dest)
        if not license_id or not notices or not all((output / path).is_file() for path in notices):
            raise SystemExit('Missing license material for ' + key)
        with next(package.glob('*.nupkg')).open('rb') as f:
            digest = base64.b64encode(hashlib.file_digest(f, 'sha512').digest()).decode()
        rows.append([name, version, license_id, field('authors'), field('copyright'),
                     ' | '.join(map(str, notices)), f'https://www.nuget.org/packages/{name}/{version}', digest])
    with (output / 'COMPONENTS.tsv').open('w', encoding='utf-8', newline='') as f:
        writer = csv.writer(f, delimiter='\t', lineterminator='\n')
        writer.writerow(['NuGet', 'Version', 'License', 'Authors', 'Copyright', 'Notices', 'Source', 'Package SHA512 (base64)'])
        writer.writerows(rows)
    print('Collected notices for', len(rows), 'runtime packages')


if __name__ == '__main__':
    collect(*map(Path, sys.argv[1:]))
