from datetime import timedelta
from json import loads

import httpx
from sqlalchemy import select

from swgoh_cloud import db
from swgoh_cloud.bridge import Outbox
from swgoh_cloud.purchase_worker import PurchaseWorker
from test_api import observation
from test_purchases import SESSION, prepare_fixture


POLICY = {"items": ["MATERIAL:GEAR"], "currencies": ["GRIND"]}
ROUTE = "/v1/gear/automation"
QUEUE = "/v1/bridge/purchases"


def publish(client, writer, event_key, rotation, **changes):
    event = observation(event_key=event_key, session=SESSION)
    board = event["payload"]["offers"]["shipments"][0]
    board["nextRefresh"] = str(rotation)
    offer = board["items"][0]
    offer["reward"]["type"] = "MATERIAL"
    offer["cost"]["type"] = "CURRENCY"
    offer.update(changes)
    assert client.post("/v1/ingest", headers=writer, json={"events": [event]}).status_code == 200


def test_owner_opt_in_requires_exact_gear_currency_and_live_bridge(engine):
    client, _, owner, writer, reader, _, _ = prepare_fixture(engine)
    rotation = int(db.now().timestamp()) + 3600
    publish(client, writer, "gear-seen", rotation)
    assert client.get(QUEUE, headers=writer).json() is None
    for headers in (reader, writer):
        assert client.post(ROUTE, headers=headers, json=POLICY).status_code == 403
    for currency in ("PREMIUM", "REAL_MONEY"):
        assert client.post(ROUTE, headers=owner, json={**POLICY, "currencies": [currency]}).status_code == 422
    assert client.post(ROUTE, headers=owner, json={**POLICY, "items": ["EQUIPMENT:GEAR"]}).status_code == 200
    assert client.get(QUEUE, headers=writer).json() is None
    assert client.post(ROUTE, headers=owner, json={**POLICY, "currencies": ["GUILD_CURRENCY"]}).status_code == 200
    assert client.get(QUEUE, headers=writer).json() is None
    assert client.post(ROUTE, headers=owner, json=POLICY).status_code == 200
    client.post("/v1/bridge/heartbeat", headers=writer, json=dict(session=SESSION, online=True, purchases_enabled=False))
    assert client.get(QUEUE, headers=writer).json() is None
    client.post("/v1/bridge/heartbeat", headers=writer, json=dict(session=SESSION, online=True, purchases_enabled=True))
    command = client.get(QUEUE, headers=writer).json()
    assert command["state"] == "queued_prepare"
    assert client.get(QUEUE, headers=writer).json()["id"] == command["id"]
    assert client.get("/v1/purchases", headers=reader).json()["gear_auto"]["items"] == POLICY["items"]


def test_gear_rule_edits_cancel_unsent_and_quote_must_match(engine):
    client, _, owner, writer, _, _, _ = prepare_fixture(engine)
    publish(client, writer, "gear-seen", int(db.now().timestamp()) + 3600)
    client.post(ROUTE, headers=owner, json=POLICY)
    command = client.get(QUEUE, headers=writer).json()
    command_url = QUEUE + "/" + command["id"]
    assert client.post(command_url+"/claim", headers=writer, json={"session": SESSION, "phase": "prepare"}).status_code == 200
    quote = {**command["expected"], "balance": 5000, "balanceAfter": 2300}
    report = {"session": SESSION, "state": "prepared", "quote": quote,
              "expires_at": (db.now() + timedelta(seconds=30)).isoformat()}
    assert client.post(command_url+"/report", headers=writer, json={**report, "quote": {**quote, "price": 1}}).status_code == 409
    assert client.post(command_url+"/report", headers=writer, json=report).json()["state"] == "queued_commit"
    client.post(ROUTE, headers=owner, json={**POLICY, "currencies": []})
    assert client.post(command_url+"/claim", headers=writer, json={"session": SESSION, "phase": "commit"}).status_code == 409
    assert client.get(QUEUE, headers=writer).json() is None


def test_bridge_executes_saved_rule_once_per_rotation(engine, tmp_path):
    client, _, owner, writer, _, _, source = prepare_fixture(engine)
    rotation = int(db.now().timestamp()) + 3600
    publish(client, writer, "gear-seen", rotation)
    client.post(ROUTE, headers=owner, json=POLICY)
    sends = []

    def transport(request):
        if request.url.host == "cloud.invalid":
            response = client.request(request.method, request.url.path,
                headers={"Authorization": request.headers["Authorization"]},
                json=loads(request.content) if request.content else None)
            return httpx.Response(response.status_code, content=response.content)
        if request.url.path == "/api/purchase/prepare":
            quote = {**loads(request.content), "balance": 5000, "balanceAfter": 2300}
            return httpx.Response(200, json={"token": "A"*48, "quote": quote,
                "expiresAt": (db.now() + timedelta(seconds=30)).isoformat()})
        assert request.url.path == "/api/purchase/commit"
        sends.append(loads(request.content))
        return httpx.Response(200, json={"state": "succeeded", "code": "OK"})

    outbox = Outbox(tmp_path/"gear.sqlite")
    try:
        worker = PurchaseWorker(outbox.conn)
        with httpx.Client(transport=httpx.MockTransport(transport)) as http:
            def tick():
                worker.tick(http, "https://cloud.invalid", source["ingest_token"],
                            "http://127.0.0.1:18181", "K"*48, SESSION, True, True)

            tick()
            tick()
            assert len(sends) == 1
            publish(client, writer, "gear-seen-again", rotation)
            tick()
            assert len(sends) == 1
            publish(client, writer, "gear-new-rotation", rotation + 3600)
            tick()
            tick()
            assert len(sends) == 2
        with engine.connect() as conn:
            assert set(conn.execute(select(db.purchases.c.state)).scalars()) == {"succeeded"}
    finally:
        outbox.close()
