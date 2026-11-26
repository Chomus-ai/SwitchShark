"""Download the licensed public assets; verify their pinned source hashes.

Run from any directory with Python 3. Downloads stay in ignored python/work.
Licences and attribution: THIRD_PARTY_ASSETS.md and the committed asset manifest.
No account, API key, website scraping or viewer extraction is used.
"""
import argparse
import hashlib
import json
import uuid
from pathlib import Path
from urllib.request import urlopen, Request

root = Path(__file__).resolve().parents[2]
parser = argparse.ArgumentParser()
parser.add_argument('--cache', type=Path, default=root / 'python/work/asset_search')
args = parser.parse_args()
manifest = json.loads((root / 'unity/LanternShark/Assets/MarineLife/ThirdParty/AssetSources.json').read_text())


def fetch(url, path, sha):
    path.parent.mkdir(parents=True, exist_ok=True)
    if not path.exists():
        request = Request(url, headers={'User-Agent': 'OceanExhibitAssetPreparation/1.0'})
        with urlopen(request, timeout=120) as response:
            data = response.read()
        if hashlib.sha256(data).hexdigest() != sha:
            raise ValueError('Source changed: ' + url)
        path.write_bytes(data)
    if hashlib.sha256(path.read_bytes()).hexdigest() != sha:
        raise ValueError('Cached source differs from manifest: ' + str(path))
    print('Verified', path.name, flush=True)


for asset in manifest['assets']:
    if asset['license'] not in ('cc0', 'by', 'CC0-1.0'):
        raise ValueError('Unapproved licence: ' + asset['asset'])
    download = asset['download']
    if asset.get('download_api') and not (args.cache / asset['cache_file']).exists():
        # This free asset explicitly allows anonymous downloads via the official
        # service. Resolve its temporary URL without saving it or using credentials.
        request = Request(download + '?scene_uuid=' + str(uuid.uuid4()),
                          headers={'User-Agent': 'OceanExhibitAssetPreparation/1.0'})
        with urlopen(request, timeout=30) as response:
            download = json.load(response)['filePath']
    fetch(download, args.cache / asset['cache_file'], asset['original_sha256'])
    for item in asset.get('dependencies', []):
        fetch(item['url'], args.cache / item['cache_file'], item['sha256'])
