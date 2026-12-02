#!/usr/bin/env python3
"""Open the local inspector without printing its per-run private URL key."""
import argparse,json,re,sys,webbrowser
from pathlib import Path
from urllib.parse import urlparse

ROOT=Path(__file__).resolve().parents[1]
def inspector_url(path):
    url=Path(path).read_text(encoding='utf-8-sig').strip();p=urlparse(url)
    if p.scheme!='http' or p.hostname!='127.0.0.1' or p.port!=18181 or p.username or p.password or not re.fullmatch(r'[a-fA-F0-9]{48}',p.fragment):raise ValueError('Unexpected inspector URL')
    return url

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--url-file',type=Path)
    parser.add_argument('--config',type=Path,default=ROOT/'cloud/.state/bridge.local.json')
    args=parser.parse_args()
    try:
        path=args.url_file or Path(json.loads(args.config.read_text(encoding='utf-8-sig'))['inspector_url_file'])
        url=inspector_url(path)
    except (OSError,ValueError,KeyError):raise SystemExit('Start SWGoH first and check --url-file or bridge.local.json. The inspector URL must be local.')
    if not webbrowser.open(url):raise SystemExit('Browser could not be opened; open external-inspector-url.txt locally.')
if __name__=='__main__':main()
