"""Publish only the identical tree and ZIP validated in the read-only build job."""
import hashlib
import json
import os
import subprocess
import tempfile
import zipfile
from pathlib import Path

from policy import next_tag, require
from prepare import apply, base_tag, output
from readme import sync

REPO = 'Kuschel-code/JellyfinUpscalerPlugin'


def command(*args):
    subprocess.run(args, check=True)


def check_zip(path):
    names = {'JellyfinUpscalerPlugin.dll', 'FFMpegCore.dll', 'CliWrap.dll', 'Instances.dll',
             'SixLabors.ImageSharp.dll', 'System.IO.Hashing.dll', 'meta.json'}
    with zipfile.ZipFile(path) as z:
        require(len(z.namelist()) == len(names) and set(z.namelist()) == names, 'ZIP payload')
        require(not z.testzip() and json.loads(z.read('meta.json')) == json.loads(Path('meta.json').read_text()), 'ZIP metadata')
    return hashlib.sha256(path.read_bytes()).hexdigest()


def branch_for(tag):
    return 'refs/heads/alpha/'+tag.split('-alpha.')[0]


def release():
    base = os.environ['BASE']
    rehearsal = os.environ['MODE'] == 'rehearse'
    tag = next_tag(base)
    require(os.environ['GITHUB_REPOSITORY'] == REPO and os.environ['GITHUB_REF'] == 'refs/heads/main', 'wrong repository or branch')
    require(base_tag() == base and output('git', 'rev-parse', 'HEAD') == os.environ['SOURCE'], 'base moved')
    choice = json.loads(Path('../verified/decision.json').read_text())
    apply(base, choice, rehearsal)
    tree = output('git', 'write-tree')
    require(tree == os.environ['TREE'], 'tested tree differs')
    package = Path('../verified/plugin.zip')
    digest = check_zip(package)
    require(digest == os.environ['DIGEST'], 'untested binary')
    if rehearsal:
        print('Rehearsal complete. Tree, decision and package match. Publishing disabled.')
        return
    require(os.environ['MODE'] == 'publish', 'publication disabled')
    ref = branch_for(tag)
    archive = package.with_name(f'JellyfinUpscalerPlugin-{tag}.zip')
    package.rename(archive)
    sums = package.with_name('SHA256SUMS.txt')
    sums.write_text(f'{digest}  {archive.name}\n')
    command('git', 'config', 'user.name', 'github-actions[bot]')
    command('git', 'config', 'user.email', '41898282+github-actions[bot]@users.noreply.github.com')
    command('git', 'commit', '-m', f'feat: add verified ONNX import for {tag}')
    commit = output('git', 'rev-parse', 'HEAD')
    require(not output('git', 'ls-remote', 'origin', 'refs/tags/'+tag, ref), 'existing tag or branch, inspect before retry')
    command('git', 'tag', tag)
    command('git', 'push', '--atomic', 'origin', 'HEAD:'+ref, 'refs/tags/'+tag)
    files = [archive, sums, Path('CHANGELOG-alpha.md')]
    command('gh', 'release', 'create', tag, '--verify-tag', '--prerelease', '--draft', '--latest=false',
            '--title', tag+' — tested ONNX import', '--notes-file', 'CHANGELOG-alpha.md', *files)
    def verify():
        row = json.loads(output('gh', 'release', 'view', tag, '--json', 'isDraft,isPrerelease,assets'))
        require(row['isPrerelease'] and sorted(x['name'] for x in row['assets']) == sorted(p.name for p in files), 'release flags or assets')
        with tempfile.TemporaryDirectory() as tmp:
            command('gh', 'release', 'download', tag, '-D', tmp)
            require(all((Path(tmp)/p.name).read_bytes() == p.read_bytes() for p in files), 'release round trip')
        return row['isDraft']
    require(verify(), 'expected unpublished draft')
    require(base_tag() == base and output('git', 'ls-remote', 'origin', 'refs/tags/'+tag).split()[0] == commit, 'release race')
    command('gh', 'release', 'edit', tag, '--draft=false', '--prerelease', '--latest=false')
    require(not verify() and base_tag() == tag, 'release verification')
    sync(tag)


if __name__ == '__main__':
    release()
