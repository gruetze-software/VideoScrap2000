#!/usr/bin/env python3
"""Combine both Store input bundles before applying the Store signatures."""
import hashlib
import os
from pathlib import Path
import plistlib
import shutil
import subprocess
import sys
import tempfile

MACHO_MAGICS = {b'\xcf\xfa\xed\xfe', b'\xfe\xed\xfa\xcf', b'\xca\xfe\xba\xbe', b'\xbe\xba\xfe\xca'}


def native(path):
    with path.open('rb') as stream:
        return stream.read(4) in MACHO_MAGICS


def merge_app(arm, intel, output):
    links = []
    for app in (arm, intel):
        if app.is_symlink():
            raise ValueError('Store input bundle root must not be a symbolic link.')
        app_links = {}
        for path in app.rglob('*'):
            if not path.is_symlink():
                continue
            target = Path(os.readlink(path))
            if target.is_absolute() or not path.resolve().is_relative_to(app.resolve()) or not path.exists():
                raise ValueError(f'Store input contains an unsafe or broken symbolic link: {path.relative_to(app)}')
            app_links[path.relative_to(app)] = target
        links.append(app_links)
    if links[0] != links[1]:
        raise ValueError('Store input symbolic links must match.')
    arm_info = plistlib.loads((arm / 'Contents/Info.plist').read_bytes())
    intel_info = plistlib.loads((intel / 'Contents/Info.plist').read_bytes())
    if arm_info != intel_info:
        raise ValueError('Store input bundle metadata, version and build must match.')
    if arm_info.get('CFBundleExecutable') != 'VideoScrap2000':
        raise ValueError('Unexpected Store application executable.')

    def files(app):
        return {path.relative_to(app) for path in app.rglob('*')
                if path.is_file() and not path.is_symlink() and '_CodeSignature' not in path.relative_to(app).parts}

    arm_files, intel_files = files(arm), files(intel)
    if arm_files != intel_files:
        raise ValueError(f'Store input file lists differ: {sorted(map(str, arm_files ^ intel_files))}')
    shutil.copytree(arm, output, symlinks=True)
    signature = output / 'Contents/_CodeSignature'
    if signature.exists():
        shutil.rmtree(signature)
    merged = set()
    for relative in sorted(arm_files):
        a, b, target = arm / relative, intel / relative, output / relative
        if native(a) != native(b):
            raise ValueError(f'Native file types differ: {relative}')
        if native(a):
            for path, architecture in ((a, 'arm64'), (b, 'x86_64')):
                architectures = subprocess.check_output(['lipo', '-archs', str(path)], text=True).split()
                if architectures != [architecture]:
                    raise ValueError(f'Expected {architecture} input: {relative}')
            subprocess.run(['lipo', '-create', str(a), str(b), '-output', str(target)], check=True)
            architectures = subprocess.check_output(['lipo', '-archs', str(target)], text=True).split()
            if set(architectures) != {'arm64', 'x86_64'}:
                raise ValueError(f'Universal binary is missing an architecture: {relative}')
            subprocess.run(['codesign', '--force', '--sign', '-', str(target)], check=True)
            merged.add(relative)
        elif a.read_bytes() != b.read_bytes():
            raise ValueError(f'Non-native Store resource differs: {relative}')
    # Single-file publishing may embed CoreCLR instead of shipping a separate dylib.
    for required in ('VideoScrap2000', 'libAvaloniaNative.dylib'):
        if Path('Contents/MacOS') / required not in merged:
            raise ValueError(f'Required universal binary missing: {required}')
    subprocess.run(['codesign', '--force', '--sign', '-', str(output)], check=True)
    subprocess.run(['codesign', '--verify', '--deep', '--strict', str(output)], check=True)


def main():
    if sys.platform != 'darwin' or len(sys.argv) != 4:
        raise SystemExit('Usage on macOS: merge-mac-app-store.py ARM_INPUT.zip INTEL_INPUT.zip UNIVERSAL_INPUT.zip')
    arm_zip, intel_zip, output_zip = map(lambda value: Path(value).resolve(), sys.argv[1:])
    if output_zip.exists():
        raise SystemExit('Universal output already exists.')
    output_zip.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='videoscrap-store-universal-') as folder:
        work = Path(folder)
        for archive, destination in ((arm_zip, work / 'arm64'), (intel_zip, work / 'x64')):
            subprocess.run(['ditto', '-x', '-k', str(archive), str(destination)], check=True)
        app = work / 'universal' / 'VideoScrap 2000.app'
        merge_app(work / 'arm64/VideoScrap 2000.app', work / 'x64/VideoScrap 2000.app', app)
        # Loading each merged apphost also checks the embedded .NET bundle offsets.
        for architecture in ('arm64', 'x86_64'):
            subprocess.run(['arch', f'-{architecture}', str(app / 'Contents/MacOS/VideoScrap2000'), '--startup-check'],
                           check=True, timeout=60)
        subprocess.run(['ditto', '-c', '-k', '--sequesterRsrc', '--keepParent', str(app), str(output_zip)], check=True)
    with output_zip.open('rb') as stream:
        digest = hashlib.file_digest(stream, 'sha256').hexdigest()
    Path(str(output_zip) + '.sha256').write_text(f'{digest}  {output_zip.name}\n')
    print(f'Universal Store input: {output_zip}')


if __name__ == '__main__':
    main()
