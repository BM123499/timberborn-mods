"""Local policy for staged Git objects and commit metadata. Print counts only."""
import json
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


# Use each contributor's GitHub handle and no-reply address. Never impersonate
# the repository owner when a contributor runs setup in a fresh clone.
github_ident = re.compile(
    rb'([a-z0-9-]+) <(?:[0-9]+\+)?\1@users\.noreply\.github\.com> [0-9]+ [+-][0-9]{4}',
    re.I,
)
common = Path(os.fsdecode(git('rev-parse', '--git-common-dir').strip()))
rules = common / 'info' / 'blocked-terms'
check(rules.is_file())
terms = [v.lower() for v in rules.read_bytes().splitlines() if v]
user = os.environ.get('USERNAME', '')
if len(user) >= 4:
    terms.append(user.lower().encode())

allowed = {b'Beaver_Breeze', b'BeaverCurrents', b'BuildingRules', b'TimberProfiler',
           b'TimberReload', b'docs', b'tools', b'.gitignore', b'.gitattributes', b'README.md', b'LICENSE'}
blocked = re.compile(
    rb'(?i)(?:^|/)(?:\.env(?:\..*)?|\.local|\.worktrees|\.vscode|\.aws|\.ssh|'
    rb'\.codex|\.claude|\.agents|\.openai|claude\.md|agents\.md|graphify-out|private|secrets?|credentials?|api[_-]?keys?)(?:/|\.|$)'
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


projects = {
    'Beaver_Breeze': 'beaver-breeze',
    'BeaverCurrents': 'beaver-currents',
    'BuildingRules': 'building-rules',
    'TimberProfiler': 'timber-profiler',
    'TimberReload': 'timber-reload',
}
scopes = set(projects.values()) | {'tools', 'docs', 'repo'}
types = {'feat', 'fix', 'perf', 'refactor', 'test', 'docs', 'build', 'chore', 'release'}
# Co-author trailers carry an address by design; the rest of the line is still checked.
coauthor_address = re.compile(rb'(?im)^([ \t]*co-authored-by[ \t]*:[^<\n]*)<[^<>\n]*>')


def unsafe_message(data):
    return unsafe(coauthor_address.sub(rb'\1', data))


def validate_message(data):
    check(not unsafe_message(data))
    subject = data.decode('utf-8').strip().split('\n', 1)[0]
    if subject.startswith(('Merge ', 'Revert "', 'fixup! ', 'squash! ', 'amend! ')):
        return
    match = re.fullmatch(r'([a-z]+)(?:\(([a-z-]+)\))?!?: \S.*', subject)
    if not match or match[1] not in types or (match[2] and match[2] not in scopes):
        sys.exit('Use type(scope): description or type: description. '
                 'Example: fix(beaver-breeze): correct wind direction. See docs/development.md.')


def check_path(path):
    if (path.split(b'/', 1)[0] not in allowed or blocked.search(path)
            or unsafe(path) or b'\n' in path or b'\r' in path):
        sys.exit('Blocked a restricted file path. Review changes locally.')


def read_object(batch, ref):
    batch.stdin.write(ref + b'\n')
    batch.stdin.flush()
    header = batch.stdout.readline().split()
    check(len(header) == 3)
    data = batch.stdout.read(int(header[2]))
    check(batch.stdout.read(1) == b'\n')
    return header[1], data


def check_blob(batch, ref):
    kind, data = read_object(batch, ref)
    if kind != b'blob' or unsafe(data):
        sys.exit('Blocked a file with sensitive content or an unsupported object type.')


def metadata(data, roles):
    headers, sep, message = data.partition(b'\n\n')
    check(sep and not unsafe_message(message))
    for role in roles:
        fields = [line for line in headers.splitlines() if line.startswith(role + b' ')]
        check(len(fields) == 1 and github_ident.fullmatch(fields[0][len(role) + 1:]))


def check_push(batch):
    tips, bases = set(), set()
    for line in sys.stdin.buffer:
        _, oid, destination, old = line.split()
        if not oid.strip(b'0'):
            continue  # Deletions transmit no new objects.
        check(not unsafe(destination))
        kind, data = read_object(batch, oid)
        while kind == b'tag':
            metadata(data, (b'tagger',))
            headers = data.partition(b'\n\n')[0].splitlines()
            check(not unsafe(b'\n'.join(h for h in headers if not h.startswith(b'tagger '))))
            oid = data.splitlines()[0].split()[1]
            kind, data = read_object(batch, oid)
        check(kind == b'commit')
        tips.add(oid.decode())
        if old.strip(b'0'):
            # An unknown remote base requires checking the whole reachable history.
            base = subprocess.run(['git', 'rev-parse', '--verify', '-q', old.decode() + '^{commit}'],
                                  capture_output=True)
            if base.returncode == 0:
                bases.add('^' + base.stdout.strip().decode())
    if not tips:
        return
    # Raw NUL-delimited diffs preserve unusual names. Inspect every intermediate
    # commit, including merge resolutions and files later removed from the tip.
    records = git('log', '--format=%H', '--raw', '--root', '-z', '--no-renames',
                  '--no-abbrev', '--diff-merges=first-parent', *tips, *bases, '--')
    seen = set()
    fields = iter(records.split(b'\0'))
    for record in fields:
        record = record.lstrip(b'\n')
        if not record:
            continue
        if record.startswith(b':'):
            _, _, _, blob, status = record.split()
            path = next(fields)
            if status == b'D':
                continue
            check_path(path)
            if blob not in seen:
                check_blob(batch, blob)
                seen.add(blob)
        else:
            kind, data = read_object(batch, record)
            check(kind == b'commit')
            metadata(data, (b'author', b'committer'))


def release(folder):
    if folder not in projects:
        sys.exit('Specify a mod folder. Choose from ' + ', '.join(projects))
    if git('status', '--porcelain', '--untracked-files=normal'):
        sys.exit('Commit or set aside pending changes before tagging a release.')
    commit = git('rev-parse', 'HEAD').strip().decode()
    manifest = git('show', f'{commit}:{folder}/mod/manifest.json')
    version = json.loads(manifest.decode('utf-8-sig'))['Version']
    pattern = r'(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}'
    if not isinstance(version, str) or not re.fullmatch(pattern, version):
        sys.exit('Expected a numeric major.minor.patch version in the committed manifest.')
    prefix = projects[folder] + '/v'
    tag = prefix + version
    tags = git('tag', '--list', prefix + '*').decode().splitlines()
    if tag in tags:
        sys.exit('That release tag already exists. No tags changed.')
    current = tuple(map(int, version.split('.')))
    for existing in tags:
        prior = existing[len(prefix):]
        if re.fullmatch(pattern, prior) and tuple(map(int, prior.split('.'))) >= current:
            sys.exit('The release version must exceed previous local releases.')
    git('tag', '-a', tag, commit, '-m', f'release({projects[folder]}): v{version}')
    print(f'Created local tag {tag} on {commit[:10]}. To publish this tag: git push origin refs/tags/{tag}')


def validate():
    for kind in ('GIT_AUTHOR_IDENT', 'GIT_COMMITTER_IDENT'):
        if not github_ident.fullmatch(git('var', kind).strip()):
            sys.exit('Use your GitHub login and matching no-reply address. See docs/development.md.')
    branch = subprocess.run(['git', 'symbolic-ref', '-q', '--short', 'HEAD'], capture_output=True)
    check(branch.returncode in (0, 1) and not unsafe(branch.stdout))
    mode = sys.argv[1]
    if mode == 'message':
        validate_message(Path(sys.argv[2]).read_bytes())
        return
    if mode == 'release':
        release(sys.argv[2])
        return
    check(mode in ('all', 'staged', 'push'))
    batch = subprocess.Popen(['git', 'cat-file', '--batch'], stdin=subprocess.PIPE,
                             stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
    try:
        if mode == 'push':
            check_push(batch)
            return
        paths = (git('ls-files', '-z') if mode == 'all' else
                 git('diff', '--cached', '--no-renames', '--name-only', '--diff-filter=ACMT', '-z'))
        for path in paths.split(b'\0'):
            if path:
                check_path(path)
                check_blob(batch, b':' + path)
    finally:
        batch.stdin.close()
        batch.wait()
    if mode == 'all':
        print('Index and identity checks passed.')


try:
    validate()
except Exception:
    sys.exit('Cannot complete repository checks. Review setup locally.')
