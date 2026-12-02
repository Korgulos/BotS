# Local PostgreSQL

## Current deployment (22 November 2026)

The Render API is back on the original Neon inspector database. Both database
environment variables were restored privately, and deploy
`dep-dc144d9ksfps73fp8cog` is live on the same application commit as before.
The 5,440 Render events were merged into the 2,923-event Neon history, resulting
in 8,335 unique events (5,412 inserted and 28 updated). The mutable TB schedule
keeps its newer Render status. A final source snapshot required no further updates.

Complete private JSON/gzip archives of both pre-migration databases and the final
Render database are in `cloud/.state/migrations/`. They include every public table,
including identity, keys and encrypted session records. The original Neon data was
merged rather than replaced. The Render database is suspended, and its temporary
single-IP external-access rule has been removed.

Local collection state was also reconciled from both archives. The hourly
observation mirror now copies authenticated server-created status rows directly
instead of rejecting them through the public-ingestion validation rules. It does
not execute mirrored commands or game requests. The local test database is unchanged.

## Previous deployment (29 October 2026)

The public API now uses the existing Render `swgoh-inspector-db` through its
internal connection. Both Render database URLs were changed in the Dashboard;
the Blueprint keeps `sync: false`, so it preserves these manually managed secrets.
The collector's 87 observations, account/source UUIDs, keys and projections were
copied transactionally and verified. The bridge, reader and controller point to
the public API again. The local API is still available for backup inspection.

The hourly backup first mirrors new or changed observations from the authenticated
Render read API, then writes a local pg_dump archive. It does not mirror remote
authentication sessions or command journals. Failed remote reads still produce an
archive of the last local state and fail the backup job visibly. This mirror runs
while the computer/user service is running. Experimental tests belong in `swgoh_test`.

PostgreSQL external access was enabled for this computer's single IP only during
the transfer, then removed. Render database access is internal-only again.
The free Render database expires on **23 November 2026**. Move data before then.
Neon history is still pending restoration; the original Neon connection URLs are
stored privately in `cloud/.state/render-connections.local.json`.

The sections below describe the temporary local collector and its tools.

The active collector and panel run at http://127.0.0.1:18183. The existing
reader/control keys still work. The inspector watcher uploads to this local API.
The remote Render panel still points to Neon; use the local panel during this period.

`swgoh-local.service` starts PostgreSQL and the API at user login. The database
accepts Unix socket connections only, in a private directory, and the API binds
only to loopback. The installed pgserver 0.1.4 runtime supplies PostgreSQL 16.2.
Keep this virtual environment until the cluster is deliberately upgraded.

Private state, excluded from Git:

- `cloud/.state/postgres/`: persistent PostgreSQL cluster.
- `cloud/.state/postgres.local.json`: collector/test connection URLs and admin token.
- `cloud/.state/neon-original/`: original Neon client configuration and pre-switch outbox copy.
- `cloud/.state/backups/`: custom-format pg_dump archives, hourly and on demand.

`swgoh_inspector` is the collector; `swgoh_test` is a separate database for experiments.
Read the test URL from the private configuration; never run destructive tests on
the collector. Existing pytest fixtures continue using disposable clusters.
The initial local database contains the original account/source identities and
locally queued/new observations, not the inaccessible older Neon history.

From the repository root:

```bash
systemctl --user status swgoh-local.service swgoh-local-backup.timer
PYTHONPATH=cloud work/cloud-pg-venv/bin/python -m swgoh_cloud.local_postgres backup
```

Backups currently retain every archive. Check disk usage periodically. These are
same-machine backups; copy an archive to another disk for protection against disk failure.
To restore an archive into an empty test database, use the bundled `pg_restore`
under `work/cloud-pg-venv/lib/python3.12/site-packages/pgserver/pginstall/bin/`,
with `--no-owner --no-privileges --dbname` set to the private test URL.

## Return observations to Neon when available

First take another local backup, stop the watcher briefly to finish ingestion,
and explicitly run:

```bash
PYTHONPATH=cloud work/cloud-pg-venv/bin/python -m swgoh_cloud.local_postgres sync
```

The command uses the saved original source token and replays observations through
the existing ingestion API. The source/session/event key and revision prevent
duplicates. It rebuilds projections and keeps all local rows. A failed or conflicting
acknowledgement stops replay; resolve it before switching collection back.
Purchase command queues and encrypted authentication sessions are never replayed.
This is an observation merge, not a full historical backup of Neon.

Only after successful replay and checking remote counts, restore the three saved
client JSON configs from `neon-original/` and restart the watcher. Keep the local
database and backup timer. A future full Neon-to-local backup needs access to the
Neon database; it has not been scheduled or enabled automatically.
