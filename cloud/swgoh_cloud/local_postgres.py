"""Persistent local PostgreSQL/API, backups, and explicit observation replay to Neon."""
import argparse
import json
import os
from pathlib import Path
import secrets
import subprocess
from datetime import datetime, timezone

import httpx
import psycopg
from psycopg import sql
from sqlalchemy import select

from . import db
from .bridge import validate_cloud_url

ROOT = Path(__file__).resolve().parents[2]
STATE = ROOT / 'cloud/.state'


def private_write(path, value):
    temporary = path.with_suffix('.tmp')
    fd = os.open(temporary, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
    with os.fdopen(fd, 'w') as stream:
        json.dump(value, stream, indent=2)
    temporary.replace(path)


def start():
    import fasteners
    import pgserver
    from pgserver.postgres_server import PostgresServer
    runtime = ROOT / 'work/local-pg-runtime'
    runtime.mkdir(parents=True, exist_ok=True, mode=0o700)
    PostgresServer.runtime_path = runtime
    PostgresServer._lock = fasteners.InterProcessLock(runtime / '.lockfile')
    # Keep the cluster across commands and service restarts. Systemd stops all
    # server processes on shutdown; pgserver performs crash recovery on restart.
    return pgserver.get_server(STATE / 'postgres', cleanup_mode=None)


def setup(server):
    with psycopg.connect(server.get_uri(), autocommit=True) as conn:
        names = {r[0] for r in conn.execute('SELECT datname FROM pg_database')}
        for name in ('swgoh_inspector', 'swgoh_test'):
            if name not in names:
                conn.execute(sql.SQL('CREATE DATABASE {}').format(sql.Identifier(name)))
    url = server.get_uri(database='swgoh_inspector')
    engine = db.engine_for(url)
    db.migrate(engine)
    config = STATE / 'postgres.local.json'
    if not config.exists():
        private_write(config, {'database_url': url, 'test_database_url': server.get_uri(database='swgoh_test'),
                               'admin_token': secrets.token_urlsafe(48)})
    else:
        current = json.loads(config.read_text())
        current.update(database_url=url, test_database_url=server.get_uri(database='swgoh_test'))
        private_write(config, current)
    return engine


def backup(server):
    from pgserver._commands import POSTGRES_BIN_PATH
    folder = STATE / 'backups'
    folder.mkdir(mode=0o700, exist_ok=True)
    stamp = datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S%fZ')
    target = folder / (stamp + '.dump')
    temporary = target.with_suffix('.partial')
    subprocess.run([str(POSTGRES_BIN_PATH / 'pg_dump'), '--format=custom', '--no-owner',
                    '--file', str(temporary), '--dbname', server.get_uri(database='swgoh_inspector')], check=True)
    temporary.chmod(0o600)
    temporary.replace(target)
    print('Backup saved:', target)


def pull_observations(engine, config):
    """Mirror observations through the read API without exposing PostgreSQL."""
    from types import SimpleNamespace
    from .store import project
    cfg = json.loads(config.read_text())
    url = validate_cloud_url(cfg['cloud_url'])
    if url == 'http://127.0.0.1:18183':
        raise ValueError('Backup source must be the remote API')
    fields = ('session', 'event_key', 'revision', 'observed_at', 'service', 'operation', 'topic', 'metadata', 'payload')
    copied = 0
    with httpx.Client(timeout=90, trust_env=False, follow_redirects=False,
                      headers={'Authorization': 'Bearer ' + cfg['read_token']}) as client:
        offset = 0
        while True:
            response = client.get(url + '/v1/events', params={'limit': 200, 'offset': offset})
            response.raise_for_status()
            rows = response.json()
            for summary in rows:
                if summary['account_id'] != cfg['account_id']:
                    raise ValueError('Remote observation belongs to another account')
                with engine.connect() as conn:
                    known = conn.execute(select(db.events.c.content_hash).where(
                        db.events.c.source_id == summary['source_id'],
                        db.events.c.session == summary['session'],
                        db.events.c.event_key == summary['event_key'])).scalar_one_or_none()
                if known == summary['content_hash']:
                    continue
                detail = client.get(url + '/v1/events/' + summary['id'])
                detail.raise_for_status()
                row = detail.json()
                if (row['account_id'], row['source_id']) != (cfg['account_id'], summary['source_id']):
                    raise ValueError('Remote observation identity changed')
                values = {key: row[key] for key in db.events.c.keys() if key in row}
                for key in ('observed_at', 'received_at'):
                    if isinstance(values.get(key), str):
                        values[key] = datetime.fromisoformat(values[key])
                values.setdefault('received_at', db.now())
                with engine.begin() as conn:
                    source_account = conn.execute(select(db.sources.c.account_id).where(
                        db.sources.c.id == row['source_id'])).scalar_one_or_none()
                    if source_account != cfg['account_id']:
                        raise ValueError('Enroll the new source locally before mirroring')
                    # This is an authenticated backup of stored rows, including
                    # server-created status records outside the ingest allowlist.
                    # Never replay these records as commands or game requests.
                    existing = conn.execute(select(db.events.c.id).where(
                        db.events.c.source_id == row['source_id'],
                        db.events.c.session == row['session'],
                        db.events.c.event_key == row['event_key'])).scalar_one_or_none()
                    if existing:
                        values['id'] = existing
                        conn.execute(db.events.update().where(db.events.c.id == existing).values(**values))
                    else:
                        conn.execute(db.events.insert().values(**values))
                    project(conn, values['id'], SimpleNamespace(**values))
                copied += 1
            if len(rows) < 200:
                break
            offset += 200
            if offset > 100000:
                raise RuntimeError('API pagination limit reached; full database export required')
    print('Mirrored remote observations:', copied)
    return copied


def sync(engine, config):
    """Replay data, never executable purchase commands or authentication sessions."""
    cfg = json.loads(config.read_text())
    url = validate_cloud_url(cfg['cloud_url'])
    if url == 'http://127.0.0.1:18183':
        raise ValueError('Use the saved Neon bridge configuration as destination')
    fields = ('session', 'event_key', 'revision', 'observed_at', 'service', 'operation', 'topic', 'metadata', 'payload')
    count = 0
    with httpx.Client(timeout=90, trust_env=False, follow_redirects=False,
                      headers={'Authorization': 'Bearer ' + cfg['ingest_token']}) as client:
        with engine.connect() as conn:
            # A single enrolled source per replay token; reject mixed identities.
            identities = conn.execute(select(db.events.c.source_id).distinct()).scalars().all()
            if len(identities) > 1:
                raise ValueError('Multiple sources require separate replay credentials')
            expected = json.loads((STATE / 'local-identity.local.json').read_text())
            original = json.loads((STATE / 'neon-original/bridge.local.json').read_text())
            if cfg != original or (identities and identities != [expected['source_id']]):
                raise ValueError('Replay requires the original enrolled Neon source and token')
            rows = conn.execution_options(stream_results=True).execute(
                select(db.events).order_by(db.events.c.observed_at, db.events.c.id))
            for row in rows.mappings():
                event = {key: row[key] for key in fields}
                event['observed_at'] = event['observed_at'].isoformat()
                response = client.post(url + '/v1/ingest', json={'events': [event]})
                response.raise_for_status()
                acknowledgements = response.json().get('acknowledged', [])
                if (len(acknowledgements) != 1 or acknowledgements[0].get('state') not in {'inserted', 'updated', 'duplicate', 'stale'}
                        or acknowledgements[0].get('event_key') != event['event_key']
                        or acknowledgements[0].get('revision') != event['revision']):
                    raise RuntimeError('Replay not acknowledged; local data retained')
                count += 1
    print('Acknowledged observations:', count)


def main():
    os.umask(0o077)
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('action', choices=['serve', 'backup', 'pull', 'sync', 'setup'])
    parser.add_argument('--destination', type=Path, default=STATE / 'neon-original/bridge.local.json')
    args = parser.parse_args()
    server = start()
    engine = setup(server)
    if args.action == 'backup':
        mirror = STATE / 'remote-backup.local.json'
        failure = None
        if mirror.exists():
            try:
                pull_observations(engine, mirror)
            except Exception as error:
                # Preserve an archive of the last available local state even
                # when the remote API is down; fail the job visibly afterward.
                failure = type(error).__name__
        backup(server)
        if failure:
            raise SystemExit('Remote observation mirror failed: ' + failure)
    elif args.action == 'pull':
        pull_observations(engine, STATE / 'remote-backup.local.json')
    elif args.action == 'sync':
        sync(engine, args.destination)
    elif args.action == 'serve':
        config = json.loads((STATE / 'postgres.local.json').read_text())
        os.environ['DATABASE_URL'] = config['database_url']
        os.environ['DATABASE_URL_UNPOOLED'] = config['database_url']
        os.environ['CLOUD_ADMIN_TOKEN'] = config['admin_token']
        auth = STATE / 'ea-server-env.local.json'
        if auth.exists():
            os.environ.update(json.loads(auth.read_text()))
        engine.dispose()
        import uvicorn
        uvicorn.run('swgoh_cloud.main:app', host='127.0.0.1', port=18183)
    else:
        print('Local collector and separate test database ready')


if __name__ == '__main__':
    main()
