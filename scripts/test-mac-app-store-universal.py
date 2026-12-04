#!/usr/bin/env python3
"""Check universal Store merge gates without requiring Apple build tools."""
import importlib.util
from pathlib import Path
import plistlib
import subprocess
import tempfile
import unittest
from unittest.mock import patch

SPEC = importlib.util.spec_from_file_location('store_merge', Path(__file__).with_name('merge-mac-app-store.py'))
MERGE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MERGE)


class UniversalStoreTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.arm = self.root / 'arm64' / 'VideoScrap 2000.app'
        self.intel = self.root / 'x64' / 'VideoScrap 2000.app'
        self.output = self.root / 'universal' / 'VideoScrap 2000.app'
        for app in (self.arm, self.intel):
            binary = app / 'Contents/MacOS'
            binary.mkdir(parents=True)
            for name in ('VideoScrap2000', 'libAvaloniaNative.dylib', 'libcoreclr.dylib'):
                (binary / name).write_bytes(b'\xcf\xfa\xed\xfe' + app.parent.name.encode())
            (app / 'Contents/Info.plist').write_bytes(plistlib.dumps({
                'CFBundleIdentifier': 'de.gruetze-software.VideoScrap2000',
                'CFBundleExecutable': 'VideoScrap2000', 'CFBundleVersion': '1.5.6'}))
            (binary / 'LICENSE').write_text('Shared license')
            signature = app / 'Contents/_CodeSignature'
            signature.mkdir()
            (signature / 'CodeResources').write_text(app.parent.name)
        self.calls = []

    def run_tool(self, args, **kwargs):
        self.calls.append(args)
        if args[:2] == ['lipo', '-create']:
            Path(args[-1]).write_bytes(b'\xca\xfe\xba\xbeUniversal')
        return subprocess.CompletedProcess(args, 0)

    def architectures(self, args, **kwargs):
        if 'arm64' in Path(args[-1]).parts:
            return 'arm64\n'
        if 'x64' in Path(args[-1]).parts:
            return 'x86_64\n'
        return 'x86_64 arm64\n'

    def merge(self):
        with patch.object(MERGE.subprocess, 'run', side_effect=self.run_tool), \
             patch.object(MERGE.subprocess, 'check_output', side_effect=self.architectures):
            MERGE.merge_app(self.arm, self.intel, self.output)

    def test_merges_executable_and_all_native_libraries_before_bundle_signing(self):
        self.merge()
        self.assertEqual(sum(call[:2] == ['lipo', '-create'] for call in self.calls), 3)
        self.assertEqual(self.calls[-1][:4], ['codesign', '--verify', '--deep', '--strict'])
        self.assertFalse((self.output / 'Contents/_CodeSignature').exists())
        self.assertEqual((self.output / 'Contents/MacOS/LICENSE').read_text(), 'Shared license')

    def test_rejects_mismatched_builds(self):
        path = self.intel / 'Contents/Info.plist'
        info = plistlib.loads(path.read_bytes())
        info['CFBundleVersion'] = '1.5.7'
        path.write_bytes(plistlib.dumps(info))
        with self.assertRaisesRegex(ValueError, 'metadata, version and build'):
            self.merge()
        self.assertFalse(self.output.exists())

    def test_supports_single_file_runtime_without_separate_coreclr(self):
        for app in (self.arm, self.intel):
            (app / 'Contents/MacOS/libcoreclr.dylib').unlink()
        self.merge()
        self.assertEqual(sum(call[:2] == ['lipo', '-create'] for call in self.calls), 2)
        self.assertEqual(self.calls[-1][:4], ['codesign', '--verify', '--deep', '--strict'])

    def test_preserves_matching_relative_library_links(self):
        for app in (self.arm, self.intel):
            (app / 'Contents/MacOS/libcoreclr-alias.dylib').symlink_to('libcoreclr.dylib')
        self.merge()
        link = self.output / 'Contents/MacOS/libcoreclr-alias.dylib'
        self.assertTrue(link.is_symlink())
        self.assertEqual(link.resolve().read_bytes(), b'\xca\xfe\xba\xbeUniversal')
        self.assertEqual(sum(call[:2] == ['lipo', '-create'] for call in self.calls), 3)

    def test_rejects_links_outside_bundle(self):
        outside = self.root / 'outside.dylib'
        outside.write_bytes(b'Outside')
        (self.arm / 'Contents/MacOS/outside.dylib').symlink_to('../../../../outside.dylib')
        with self.assertRaisesRegex(ValueError, 'unsafe or broken symbolic link'):
            self.merge()

    def test_rejects_mismatched_library_links(self):
        (self.arm / 'Contents/MacOS/alias.dylib').symlink_to('libcoreclr.dylib')
        (self.intel / 'Contents/MacOS/alias.dylib').symlink_to('libAvaloniaNative.dylib')
        with self.assertRaisesRegex(ValueError, 'symbolic links must match'):
            self.merge()

    def test_rejects_mismatched_file_lists(self):
        (self.intel / 'Contents/MacOS/libcoreclr.dylib').unlink()
        with self.assertRaisesRegex(ValueError, 'file lists differ'):
            self.merge()

    def test_rejects_differing_non_native_resources(self):
        (self.intel / 'Contents/MacOS/LICENSE').write_text('Different license')
        with self.assertRaisesRegex(ValueError, 'resource differs'):
            self.merge()

    def test_rejects_missing_architecture_in_merged_output(self):
        def missing_slice(args, **kwargs):
            return 'arm64' if 'universal' in Path(args[-1]).parts else self.architectures(args)

        with patch.object(MERGE.subprocess, 'run', side_effect=self.run_tool), \
             patch.object(MERGE.subprocess, 'check_output', side_effect=missing_slice):
            with self.assertRaisesRegex(ValueError, 'missing an architecture'):
                MERGE.merge_app(self.arm, self.intel, self.output)

    def test_native_startup_failure_prevents_archiving(self):
        output = self.root / 'store.zip'

        def fail_intel(args, **kwargs):
            self.calls.append(args)
            if args[:2] == ['arch', '-x86_64']:
                raise subprocess.CalledProcessError(1, args)

        with patch.object(MERGE.sys, 'platform', 'darwin'), \
             patch.object(MERGE.sys, 'argv', ['merge', 'arm.zip', 'intel.zip', str(output)]), \
             patch.object(MERGE, 'merge_app'), \
             patch.object(MERGE.subprocess, 'run', side_effect=fail_intel):
            with self.assertRaises(subprocess.CalledProcessError):
                MERGE.main()
        self.assertEqual([call[1] for call in self.calls if call[0] == 'arch'], ['-arm64', '-x86_64'])
        self.assertFalse(any(call[:3] == ['ditto', '-c', '-k'] for call in self.calls))
        self.assertFalse(output.exists())


if __name__ == '__main__':
    unittest.main(verbosity=2)
