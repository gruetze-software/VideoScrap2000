#!/usr/bin/env python3
"""Check Store identity selection and credential cleanup without real private keys."""
import base64
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
MOCK = r'''#!/usr/bin/env python3
import json, os, sys
from pathlib import Path
args = sys.argv[1:]
if Path(sys.argv[0]).name == 'uname':
    print('Darwin')
    sys.exit(0)
event = args if args[0] == 'list-keychains' else args[:1]
with Path(os.environ['TEST_LOG']).open('a') as stream:
    stream.write(json.dumps(event) + '\n')
if args[0] == 'list-keychains' and '-s' not in args:
    print('    "/original keychains/login.keychain-db"')
elif args[0] == 'create-keychain':
    Path(args[-1]).touch()
elif args[0] == 'delete-keychain':
    Path(args[-1]).unlink(missing_ok=True)
elif args[0] == 'import' and os.environ.get('MOCK_IMPORT_FAILURE'):
    sys.exit(1)
elif args[0] == 'find-identity':
    if 'codesigning' in args:
        if os.environ.get('MOCK_WRONG_APPLICATION'):
            print('  1) ' + 'C'*40 + ' "Developer ID Application: Test (TEAMID)"')
        else:
            print('  1) ' + 'A'*40 + ' "Apple Distribution: Test (TEAMID)"')
            if os.environ.get('MOCK_DUPLICATE_APPLICATION'):
                print('  2) ' + 'C'*40 + ' "Apple Distribution: Other (TEAMID)"')
    elif not os.environ.get('MOCK_MISSING_INSTALLER'):
        print('  1) ' + 'B'*40 + ' "3rd Party Mac Developer Installer: Test (TEAMID)"')
'''
CHILD = '''#!/usr/bin/env bash
set -euo pipefail
test "$MAC_APP_STORE_APPLICATION_IDENTITY" = AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA
test "$MAC_APP_STORE_INSTALLER_IDENTITY" = BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB
test -s "$2"
for name in MAC_APP_STORE_APPLICATION_P12_BASE64 MAC_APP_STORE_INSTALLER_P12_BASE64 MAC_APP_STORE_CERTIFICATE_PASSWORD MAC_APP_STORE_PROFILE_BASE64; do
  test -z "${!name+x}"
done
touch "$RUNNER_TEMP/package-ran"
test "${MOCK_PACKAGE_FAILURE:-0}" = 0 || exit 17
printf 'fake-signed-pkg' > "$3"
'''


class StoreSigningTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='videoscrap-store-test-')
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.scripts = self.root / 'repo' / 'scripts'
        self.scripts.mkdir(parents=True)
        shutil.copyfile(ROOT / 'scripts/build-mac-app-store-signed.sh', self.scripts / 'build-mac-app-store-signed.sh')
        (self.scripts / 'package-mac-app-store.sh').write_text(CHILD)
        mocks = self.root / 'bin'
        mocks.mkdir()
        for name in ('uname', 'security'):
            path = mocks / name
            path.write_text(MOCK)
            path.chmod(0o755)
        self.runner = self.root / 'runner'
        self.runner.mkdir()
        self.log = self.root / 'calls.jsonl'
        self.output = self.root / 'Store package.pkg'
        encoded = base64.b64encode(b'test-credential').decode()
        self.env = dict(os.environ, PATH=f'{mocks}{os.pathsep}{os.environ["PATH"]}',
                        RUNNER_TEMP=str(self.runner), TEST_LOG=str(self.log),
                        MAC_APP_STORE_APPLICATION_P12_BASE64=encoded,
                        MAC_APP_STORE_INSTALLER_P12_BASE64=encoded,
                        MAC_APP_STORE_CERTIFICATE_PASSWORD='fake-password',
                        MAC_APP_STORE_PROFILE_BASE64=encoded)

    def run_script(self, **overrides):
        result = subprocess.run(['bash', str(self.scripts / 'build-mac-app-store-signed.sh'),
                                 'Store input.zip', str(self.output)],
                                env=dict(self.env, **overrides), capture_output=True, text=True)
        self.assertNotIn('fake-password', result.stdout + result.stderr)
        self.assertNotIn(self.env['MAC_APP_STORE_PROFILE_BASE64'], result.stdout + result.stderr)
        return result

    def assert_cleaned(self):
        self.assertEqual(list(self.runner.glob('videoscrap-store-signing.*')), [])
        events = [json.loads(line) for line in self.log.read_text().splitlines()]
        self.assertIn(['delete-keychain'], events)
        self.assertIn(['list-keychains', '-d', 'user', '-s', '/original keychains/login.keychain-db'], events)

    def test_success_signs_with_store_identities_and_cleans_credentials(self):
        result = self.run_script()
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertTrue(self.output.is_file())
        self.assertTrue(Path(str(self.output) + '.sha256').is_file())
        self.assert_cleaned()

    def test_package_failure_preserves_error_and_cleans_credentials(self):
        result = self.run_script(MOCK_PACKAGE_FAILURE='1')
        self.assertEqual(result.returncode, 17, result.stderr)
        self.assertFalse(Path(str(self.output) + '.sha256').exists())
        self.assert_cleaned()

    def test_import_failure_never_packages_and_cleans_credentials(self):
        result = self.run_script(MOCK_IMPORT_FAILURE='1')
        self.assertNotEqual(result.returncode, 0)
        self.assertFalse((self.runner / 'package-ran').exists())
        self.assert_cleaned()

    def test_missing_wrong_or_ambiguous_identity_never_packages(self):
        for flag in ('MOCK_WRONG_APPLICATION', 'MOCK_DUPLICATE_APPLICATION', 'MOCK_MISSING_INSTALLER'):
            with self.subTest(flag=flag):
                result = self.run_script(**{flag: '1'})
                self.assertNotEqual(result.returncode, 0)
                self.assertFalse((self.runner / 'package-ran').exists())
                self.assert_cleaned()

    def test_missing_secret_fails_before_import(self):
        result = self.run_script(MAC_APP_STORE_INSTALLER_P12_BASE64='')
        self.assertNotEqual(result.returncode, 0)
        self.assertFalse(self.log.exists())


if __name__ == '__main__':
    unittest.main(verbosity=2)
