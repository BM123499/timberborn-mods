"""Local policy for staged Git objects and commit metadata. Print counts only."""
import os
import re
import subprocess
import sys
from pathlib import Path


def git(*args):
    return subprocess.check_output(['git', *args], stderr=subprocess.DEVNULL)


def check(condition):
    if not condition:
        sys.exit('Repository policy check failed. Check local setup and Git identity.')


identity = b'Timberborn Mods <mods@example.invalid>'
common = Path(os.fsdecode(git('rev-parse', '--git-common-dir').strip()))
rules = common / 'info' / 'blocked-terms'
check(rules.is_file())
terms = [v.lower() for v in rules.read_bytes().splitlines() if v]
user = os.environ.get('USERNAME', '')
if len(user) >= 4:
    terms.append(user.lower().encode())

allowed = {b'Beaver_Breeze', b'BeaverCurrents', b'BuildingRules', b'TimberProfiler',
           b'TimberReload', b'docs', b'tools', b'.gitignore', b'.gitattributes', b'README.md'}
blocked = re.compile(
    rb'(?i)(?:^|/)(?:\.env(?:\..*)?|\.local|\.worktrees|\.vscode|\.aws|\.ssh|'
    rb'\.codex|\.claude|\.agents|graphify-out|private|secrets?|credentials?|api[_-]?keys?)(?:/|\.|$)'
    rb'|\.(?:pfx|pem|p12|key|kdbx|timber|code-workspace|user\.props)$'
    rb'|/corpus\.sqlite\.gz$'
)
sensitive = re.compile(
    rb'(?i)-----BEGIN (?:[A-Z]+ )?PRIVATE KEY|(?:AKIA|ASIA)[A-Z0-9]{16}|'
    rb'gh[pousr]_[a-z0-9]{25,}|github_pat_\w{30,}|sk-[a-z0-9_-]{20,}|AIza[\w-]{35}|'
    rb'''(?:api[ _-]?key|password|access[ _-]?token|secret|authorization)["']?[ \t]*[:=][ \t]*["']?[a-z0-9_.+/=-]{8,}'''
    rb'|[a-z]:[\\/]+users[\\/]+(?!public|default|%|\$)[\w.-]+'
)
mail = re.compile(rb'[\w.+-]{1,80}@[\w.-]{1,100}\.[a-zA-Z]{2,}')


def unsafe(data):
    lower = data.lower()
    if any(term in lower for term in terms):
        return True
    if b'\0' in data[:8192]:
        if data.startswith((b'\xff\xfe', b'\xfe\xff')):
            data = data.decode('utf-16').encode()
        else:
            return False
    return sensitive.search(data) or mail.search(data.replace(b'mods@example.invalid', b''))


def validate():
    for kind in ('GIT_AUTHOR_IDENT', 'GIT_COMMITTER_IDENT'):
        check(git('var', kind).startswith(identity + b' '))
    check(not unsafe(git('rev-parse', '--abbrev-ref', 'HEAD')))
    mode = sys.argv[1]
    if mode == 'message':
        data = Path(sys.argv[2]).read_bytes()
        check(not re.search(rb'(?im)^\s*co-authored-by\s*:', data) and not unsafe(data))
        return
    check(mode in ('all', 'staged'))
    paths = (git('ls-files', '-z') if mode == 'all' else
             git('diff', '--cached', '--no-renames', '--name-only', '--diff-filter=ACMT', '-z'))
    failures = 0
    batch = subprocess.Popen(['git', 'cat-file', '--batch'], stdin=subprocess.PIPE,
                             stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
    try:
        for path in paths.split(b'\0'):
            if not path:
                continue
            if path.split(b'/', 1)[0] not in allowed or blocked.search(path) or unsafe(path) or b'\n' in path or b'\r' in path:
                failures += 1
                continue
            batch.stdin.write(b':' + path + b'\n')
            batch.stdin.flush()
            header = batch.stdout.readline().split()
            check(len(header) == 3 and header[1] == b'blob')
            data = batch.stdout.read(int(header[2]))
            check(batch.stdout.read(1) == b'\n')
            if unsafe(data):
                failures += 1
    finally:
        batch.stdin.close()
        batch.wait()
    if failures:
        sys.exit(f'Blocked {failures} file(s). Review staged paths and private data locally.')
    if mode == 'all':
        print('Index and identity checks passed.')


try:
    validate()
except Exception:
    sys.exit('Cannot complete repository checks. Review setup locally.')
