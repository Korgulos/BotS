"""Read-only local inspector -> durable outbox -> HTTPS cloud ingestion."""
import argparse
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import sqlite3
import time
from urllib.parse import urlparse

import httpx
from .models import LARGE_SNAPSHOT_TOPICS, OPERATIONS, SECRET_KEYS, check_tree

RPC_NAME = re.compile(r"[A-Za-z0-9_]{1,80}")
STAT_NAME = re.compile(r"[A-Za-z0-9_:./-]{1,160}")
ARCHIVE_SECRET_KEYS = {"authid", "credentials", "requestbase64", "responsebase64", "bodybase64"}


def utc():
    return datetime.now(timezone.utc).isoformat()


def canonical(value):
    return json.dumps(value, sort_keys=True, separators=(",", ":"), allow_nan=False)


def sanitize(value):
    if isinstance(value, dict):
        return {k: sanitize(v) for k,v in value.items() if re.sub(r"[^a-z0-9]", "", k.lower()) not in SECRET_KEYS
                and re.sub(r"[^a-z0-9]", "", k.lower()) not in ARCHIVE_SECRET_KEYS
                and not re.sub(r"[^a-z0-9]", "", k.lower()).endswith(("token", "cookie"))}
    if isinstance(value, list):
        return [sanitize(v) for v in value]
    return value


def validate_cloud_url(url):
    parsed = urlparse(url)
    local_test = parsed.scheme == "http" and parsed.hostname == "127.0.0.1"
    if (parsed.scheme != "https" and not local_test) or not parsed.hostname or parsed.username or parsed.password or parsed.query or parsed.fragment:
        raise ValueError("Cloud URL must be HTTPS (HTTP only allowed on 127.0.0.1 for testing)")
    return url.rstrip("/")


class Outbox:
    def __init__(self, path):
        path = Path(path); path.parent.mkdir(parents=True, exist_ok=True)
        self.conn = sqlite3.connect(path)
        os.chmod(path, 0o600)
        self.conn.executescript('''
          PRAGMA journal_mode=WAL;
          CREATE TABLE IF NOT EXISTS checkpoints (
            session TEXT, name TEXT, digest TEXT, revision INTEGER, observed_at TEXT,
            PRIMARY KEY(session,name));
          CREATE TABLE IF NOT EXISTS conflicting_observations (
            id INTEGER PRIMARY KEY, body TEXT NOT NULL, reason TEXT NOT NULL, retained_at TEXT NOT NULL);
          CREATE TABLE IF NOT EXISTS outbox (
            id INTEGER PRIMARY KEY AUTOINCREMENT, body TEXT NOT NULL);
          CREATE TABLE IF NOT EXISTS rpc_history (
            session TEXT NOT NULL, request_id INTEGER NOT NULL, observed_at TEXT NOT NULL,
            service TEXT NOT NULL, operation TEXT NOT NULL, metadata_json TEXT NOT NULL,
            request_json TEXT, response_json TEXT, PRIMARY KEY(session, request_id));
          CREATE INDEX IF NOT EXISTS rpc_history_operation_time
            ON rpc_history(service, operation, observed_at);
        ''')

    def archive_rpc(self, session, request_id, service, operation, metadata, request, response, observed_at):
        safe_metadata = canonical(sanitize(metadata))
        safe_projections = []
        for projection in (request, response):
            value = sanitize(projection)
            check_tree(value, budget=[120000])
            safe_projections.append(canonical(value) if value is not None else None)
        with self.conn:
            self.conn.execute("""
                INSERT INTO rpc_history VALUES (?,?,?,?,?,?,?,?)
                ON CONFLICT(session, request_id) DO UPDATE SET
                    metadata_json = excluded.metadata_json,
                    request_json = coalesce(excluded.request_json, rpc_history.request_json),
                    response_json = coalesce(excluded.response_json, rpc_history.response_json)
                WHERE rpc_history.metadata_json <> excluded.metadata_json
                    OR (excluded.request_json IS NOT NULL AND rpc_history.request_json IS NOT excluded.request_json)
                    OR (excluded.response_json IS NOT NULL AND rpc_history.response_json IS NOT excluded.response_json)
                """, (session, request_id, observed_at or utc(), service, operation, safe_metadata, *safe_projections))

    def record(self, session, name, service, operation, metadata, payload, topic=None, observed_at=None):
        payload = sanitize(payload); metadata = sanitize(metadata)
        check_tree(payload,budget=[120000] if topic in LARGE_SNAPSHOT_TOPICS else None); check_tree(metadata)
        hashed = hashlib.sha256(canonical([service,operation,topic,metadata,payload]).encode()).hexdigest()
        with self.conn:
            prior = self.conn.execute("SELECT digest,revision,observed_at FROM checkpoints WHERE session=? AND name=?",(session,name)).fetchone()
            if prior and prior[0] == hashed:
                return False
            count, size = self.conn.execute("SELECT count(*),coalesce(sum(length(CAST(body AS BLOB))),0) FROM outbox").fetchone()
            if count >= 5000 or size > 128*1024*1024:
                raise RuntimeError("Outbox full; restore cloud connectivity before collecting more")
            revision = prior[1]+1 if prior else 1
            # RPC rows enrich in place. Snapshot changes are separate immutable events.
            snapshot = service == "Inspector"
            event_key = f"{name}:{revision}" if snapshot else name
            observed = (observed_at or utc()) if snapshot or not prior else prior[2]
            body = dict(session=session,event_key=event_key,revision=1 if snapshot else revision,
                observed_at=observed,service=service,operation=operation,topic=topic,metadata=metadata,payload=payload)
            encoded = canonical(body)
            if len(encoded.encode()) > 1024*1024:
                raise ValueError("Observation exceeds cloud limit")
            self.conn.execute("INSERT INTO outbox(body) VALUES (?)",(encoded,))
            self.conn.execute("INSERT INTO checkpoints VALUES (?,?,?,?,?) ON CONFLICT(session,name) DO UPDATE SET digest=excluded.digest,revision=excluded.revision,observed_at=excluded.observed_at",(session,name,hashed,revision,observed))
        return True

    def flush(self, client, base_url, token):
        rows = self.conn.execute("SELECT id,body FROM outbox ORDER BY id LIMIT 20").fetchall()
        if not rows:
            return 0
        chosen = []; size = 0
        for row in rows:
            if size + len(row[1].encode()) > 1500000:
                break
            chosen.append(row); size += len(row[1].encode())
        response = client.post(base_url+"/v1/ingest", headers={"Authorization":"Bearer "+token},
            json={"events":[json.loads(row[1]) for row in chosen]})
        if response.status_code == 409:
            # A stale/reused RPC identity must not block unrelated snapshots forever.
            # Isolate the conflicting observation without discarding its original body.
            completed = 0
            for row in chosen:
                single = json.loads(row[1])
                reply = client.post(base_url+"/v1/ingest", headers={"Authorization":"Bearer "+token}, json={"events":[single]})
                if reply.status_code == 409:
                    with self.conn:
                        self.conn.execute("INSERT OR IGNORE INTO conflicting_observations VALUES (?,?,?,?)", (row[0],row[1],"cloud_revision_conflict",utc()))
                        self.conn.execute("DELETE FROM outbox WHERE id=?",(row[0],))
                    completed += 1
                    continue
                reply.raise_for_status()
                ack = reply.json().get("acknowledged",[])
                if len(ack)!=1 or (ack[0].get("event_key"),ack[0].get("revision"))!=(single["event_key"],single["revision"]) or ack[0].get("state") not in {"inserted","updated","duplicate","stale"}:
                    raise RuntimeError("Incomplete cloud acknowledgement; outbox retained")
                with self.conn:self.conn.execute("DELETE FROM outbox WHERE id=?",(row[0],))
                completed += 1
            return completed
        response.raise_for_status()
        ack = response.json().get("acknowledged",[])
        expected = [(json.loads(row[1])["event_key"],json.loads(row[1])["revision"]) for row in chosen]
        if [(r.get("event_key"),r.get("revision")) for r in ack] != expected:
            raise RuntimeError("Incomplete cloud acknowledgement; outbox retained")
        if any(r.get("state") not in {"inserted","updated","duplicate","stale"} for r in ack):
            raise RuntimeError("Unknown acknowledgement; outbox retained")
        with self.conn:
            self.conn.executemany("DELETE FROM outbox WHERE id=?", [(row[0],) for row in chosen])
        return len(chosen)

    def close(self):
        self.conn.close()


def inspector_address(path):
    parsed = urlparse(Path(path).read_text().strip())
    if parsed.scheme != "http" or parsed.hostname != "127.0.0.1" or parsed.port != 18181 or parsed.path not in ("", "/") or parsed.query or parsed.username:
        raise ValueError("Unexpected inspector address")
    if len(parsed.fragment) != 48 or any(c not in "0123456789ABCDEFabcdef" for c in parsed.fragment):
        raise ValueError("Invalid inspector key")
    session = hashlib.sha256(parsed.fragment.encode()).hexdigest()
    return "http://127.0.0.1:18181", parsed.fragment, session


def collect(local, base, key, session, outbox, gear_enabled=False):
    headers = {"X-Inspector-Key": key}
    def get(path):
        response = local.get(base+path, headers=headers); response.raise_for_status()
        data = response.json()
        if data.get("error"):
            raise RuntimeError("Inspector data unavailable")
        return data
    monitor = get("/api/http?enabled=1")
    observations = []
    for row in monitor.get("requests", [])[:200]:
        service, operation = row.get("service"),row.get("operation")
        identifier = row.get("id")
        if (type(identifier) is not int or identifier < 0
                or not isinstance(service, str) or not RPC_NAME.fullmatch(service)
                or not isinstance(operation, str) or not RPC_NAME.fullmatch(operation)
                or service.endswith(("AuthRpc", "LoginRpc")) or service == "Inspector"):
            continue
        if row.get("state") not in {"Finished","Error","Aborted","ConnectionTimedOut","TimedOut"}:
            continue
        metadata = {k:row.get(k) for k in ("method","state","status","requestBytes","responseBytes","requestContentType","responseContentType","rpcCode")}
        # Ping's decoded result is inline in the monitor, unlike larger RPC details.
        payload = row.get("ping") if service == "PlayerRpc" and operation == "Ping" and isinstance(row.get("ping"), dict) else None
        upload = operation in OPERATIONS.get(service, set())
        request = None
        if upload and row.get("detailsAvailable"):
            try:
                decoded = get("/api/http-detail?id="+str(identifier))
            except (httpx.HTTPError, RuntimeError):
                # The entry can be evicted between the list and detail reads.
                decoded = {}
            if decoded.get("ready") and isinstance(decoded.get("details"), dict):
                payload = decoded["details"]
                request = payload.get("request")
        if service == "TerritoryRpc" and operation == "GetMapStats":
            params = row.get("requestParameters")
            if isinstance(params, dict):
                battle_key = params.get("battleKey")
                event_type = params.get("eventType")
                stat_id = params.get("statId")
                request = {}
                if isinstance(battle_key, str) and re.fullmatch(r"[0-9a-f]{32}", battle_key):
                    request["battleKey"] = battle_key
                if type(event_type) is int and 0 <= event_type <= 2**31 - 1:
                    request["eventType"] = event_type
                if isinstance(stat_id, str) and STAT_NAME.fullmatch(stat_id):
                    request["statId"] = stat_id
                if request:
                    metadata["request"] = request
                else:
                    request = None
        outbox.archive_rpc(session, identifier, service, operation, metadata, request, payload, row.get("firstSeen"))
        if not upload:
            continue
        topic = "guild" if service == "GuildRpc" and operation == "GetGuild" else None
        observations.append((session, "rpc:"+str(identifier), service, operation, metadata, payload, topic, row.get("firstSeen")))
    for observation in observations:
        outbox.record(*observation)
    topics = [("shipments","/api/shipments"),("inbox","/api/inbox"),("energy","/api/energy"),
              ("inventory","/api/inventory"),("territory","/api/territory"),("roster","/api/roster")]
    if gear_enabled:
        topics.append(("gear","/api/gear"))
    for topic,path in topics:
        try:
            data = get(path)
        except (httpx.HTTPError, RuntimeError):
            continue
        if topic == "territory" and not data.get("available"):
            # Map statistics can arrive before GetGuild supplies a roster.
            # The cloud projection can build rows from the observed stat players.
            runs = [
                run for run in data.get("runs", [])
                if run.get("statsObservedAt") and (run.get("stats") or {}).get("items")
            ]
            if not runs:
                continue
            data = {**data, "available": True, "members": [], "runs": runs}
        if topic == "shipments" and not data.get("available"):
            continue
        if topic == "inbox" and not data.get("captured"):
            continue
        if topic == "inventory":
            if not data.get("available") or not isinstance(data.get("inventory"),dict):continue
            data={**data["inventory"],"needsRefresh":data.get("needsRefresh",False)}
        if topic == "roster":
            if not data.get("available") or not isinstance(data.get("units"),list) or not data["units"]:
                continue
            # Keep changes plus a daily checkpoint when a long-running game session is unchanged.
            captured = utc()
            outbox.record(session,"snapshot:roster:"+captured[:10],"Inspector","Snapshot",{},data,topic,captured)
            continue
        if topic == "gear" and (not data.get("available") or not data.get("units")):
            continue
        # Keep original capture time inside payload; transport polling time is not server freshness.
        data.pop("readAt",None)
        outbox.record(session,"snapshot:"+topic,"Inspector","Snapshot",{},data,topic,data.get("observedAt") if topic in {"inventory","territory"} else None)


def run(config, once=False):
    # One uploader per outbox, including manually launched and automatic instances.
    lock_path = Path(config["outbox_path"] + ".bridge.lock")
    lock_path.parent.mkdir(parents=True, exist_ok=True)
    lock = lock_path.open("a")
    os.chmod(lock_path, 0o600)
    if os.name == "posix":
        import fcntl
        try:
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except BlockingIOError:
            lock.close()
            print("Bridge already running for this outbox", flush=True)
            return
    try:
        return run_locked(config, once)
    finally:
        lock.close()


def run_locked(config, once=False):
    cloud = validate_cloud_url(config["cloud_url"])
    if len(config.get("ingest_token", "")) < 32:
        raise ValueError("Configure the source ingest token")
    outbox = Outbox(config["outbox_path"])
    from .purchase_worker import PurchaseWorker
    worker = PurchaseWorker(outbox.conn)
    try:
        with httpx.Client(timeout=30, follow_redirects=False, trust_env=False) as client:
            gear_enabled = False
            next_feature_check = 0
            while True:
                if not gear_enabled and time.monotonic() >= next_feature_check:
                    next_feature_check = time.monotonic() + 60
                    try:
                        capabilities = client.get(cloud + "/healthz")
                        gear_enabled = capabilities.is_success and "gear" in capabilities.json().get("snapshot_topics", [])
                    except (httpx.HTTPError, ValueError):
                        pass
                # Only ingestion is retried; confirmed native actions use the durable journal.
                try:
                    outbox.flush(client,cloud,config["ingest_token"])
                except (httpx.HTTPError, RuntimeError):
                    print("Cloud upload unavailable; queued observations retained", flush=True)
                online=False
                base=key=session=None
                try:
                    base,key,session=inspector_address(config["inspector_url_file"])
                    collect(client,base,key,session,outbox,gear_enabled=gear_enabled)
                    online=True
                except (OSError, httpx.HTTPError, RuntimeError, ValueError):
                    print("Inspector unavailable; stored cloud snapshots remain historical", flush=True)
                try:
                    sent=outbox.flush(client,cloud,config["ingest_token"])
                    if sent:
                        print(f"Acknowledged {sent} observations",flush=True)
                except (httpx.HTTPError, RuntimeError):
                    print("Cloud upload unavailable; queued observations retained",flush=True)
                if session is not None:
                    try:
                        worker.tick(client,cloud,config["ingest_token"],base,key,session,online,config.get("enable_purchases") is True)
                    except (httpx.HTTPError, RuntimeError, ValueError, KeyError):
                        print("Purchase channel unavailable; no native commit is retried",flush=True)
                if once:
                    break
                time.sleep(max(2, min(int(config.get("interval_seconds",5)),60)))
    finally:
        outbox.close()


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--config",required=True); parser.add_argument("--once",action="store_true")
    args=parser.parse_args(); path=Path(args.config)
    if os.name == "posix" and path.stat().st_mode & 0o077:
        raise SystemExit("Bridge config contains a credential: chmod 600 the config file")
    run(json.loads(path.read_text()),args.once)


if __name__ == "__main__":
    main()
