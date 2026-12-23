"""Exercise the real hooks and release script with disposable local repositories."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest


class WorkflowTests(unittest.TestCase):
    def run_command(self, *args, ok=True):
        result = subprocess.run(args, cwd=self.repo, capture_output=True, text=True,
                                env={k: v for k, v in os.environ.items()
                                     if not k.startswith('GIT_')})
        self.assertEqual(result.returncode == 0, ok, f'{args[0]} {args[1]} returned {result.returncode}')
        return result.stdout.strip()

    def git(self, *args, **kwargs):
        return self.run_command('git', *args, **kwargs)

    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.repo = Path(temp.name)
        tools = Path(__file__).resolve().parent
        for script in ('guard.py', 'release.ps1', 'projects.ps1', 'setup.ps1',
                       'hooks/pre-commit', 'hooks/commit-msg', 'hooks/pre-push'):
            dest = self.repo / 'tools' / script
            dest.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(tools / script, dest)
            if 'hooks/' in script:
                dest.chmod(0o755)
        self.git('init', '-b', 'main')
        address = '123+test-contributor' + '@' + 'users.noreply.github.com'
        self.git('config', 'user.name', 'test-contributor')
        self.git('config', 'user.email', address)
        self.git('config', 'commit.gpgsign', 'false')
        self.run_command('pwsh', '-NoProfile', '-File', 'tools/setup.ps1')
        self.assertEqual(self.git('config', 'user.name'), 'test-contributor')
        self.assertEqual(self.git('config', 'user.email'), address)
        (self.repo / '.git/info/blocked-terms').write_text('sample-restricted-term\n')
        self.manifest = self.repo / 'Beaver_Breeze/mod/manifest.json'
        self.manifest.parent.mkdir(parents=True)
        self.manifest.write_text(json.dumps({'Version': '1.2.0'}))
        self.git('add', 'tools', 'Beaver_Breeze/mod')
        self.git('commit', '-m', 'feat(beaver-breeze): first release')
        self.git('init', '--bare', '.git/target.git')
        self.git('remote', 'add', 'origin', str(self.repo / '.git/target.git'))
        self.git('push', 'origin', 'main')

    def test_subjects_and_intermediate_commit(self):
        self.git('-c', 'user.name=other', 'commit', '--allow-empty', '-m', 'docs: mismatch', ok=False)
        for subject in ('missing type', 'fix(typo): wrong scope', 'feat: '):
            self.git('commit', '--allow-empty', '-m', subject, ok=False)
        address = 'helper' + '@' + 'example.com'
        self.git('commit', '--allow-empty', '-m', f'docs: note\n\nCo-authored-by: Helper <{address}>')
        self.git('commit', '--allow-empty', '-m', f'docs: note\n\nReach {address}', ok=False)
        self.git('commit', '--allow-empty', '-m', 'docs: update instructions')
        self.git('push', 'origin', 'main')
        file = self.repo / 'README.md'
        file.write_text('sample-restricted-term')
        self.git('add', 'README.md')
        self.git('commit', '-m', 'docs: example', ok=False)
        self.git('commit', '--no-verify', '-m', 'docs: example')
        self.git('rm', 'README.md')
        self.git('commit', '-m', 'docs: remove example')
        self.git('push', 'origin', 'main', ok=False)

    def test_release_and_tag_privacy(self):
        def release(ok):
            self.run_command('pwsh', '-NoProfile', '-File', 'tools/release.ps1',
                             'Beaver_Breeze', ok=ok)

        release(True)
        tag = 'beaver-breeze/v1.2.0'
        self.assertEqual(self.git('cat-file', '-t', tag), 'tag')
        self.assertEqual(self.git('rev-parse', tag + '^{}'), self.git('rev-parse', 'HEAD'))
        self.assertFalse(self.git('ls-remote', '--tags', 'origin'))
        release(False)
        self.git('push', 'origin', tag)
        self.git('tag', '-a', 'unsafe-test', '-m', 'sample-restricted-term')
        self.git('push', 'origin', 'unsafe-test', ok=False)
        for version in ('1.1.0', 'invalid', '1.3.0'):
            self.manifest.write_text(json.dumps({'Version': version}))
            release(False)
            self.git('commit', '-am', 'release(beaver-breeze): change version')
            release(version == '1.3.0')


if __name__ == '__main__':
    unittest.main()
