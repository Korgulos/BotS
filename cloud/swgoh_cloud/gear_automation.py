"""Opt-in shipment buying through the connected game and its purchase journal."""
import json
from datetime import datetime, timedelta, timezone
from uuid import NAMESPACE_URL, uuid5

from fastapi import Depends
from pydantic import Field, field_validator
from sqlalchemy import select
from sqlalchemy.dialects.postgresql import insert

from . import db
from .currency_policy import ALLOWED
from .models import StrictModel

QUEUED = "AUTO_GEAR_QUEUED"
VALIDATED = "AUTO_GEAR_VALIDATED"
CODES = {QUEUED, VALIDATED}


class GearPolicy(StrictModel):
    items: list[str] = Field(max_length=1000)
    currencies: list[str] = Field(max_length=len(ALLOWED))

    @field_validator("items")
    @classmethod
    def validate_items(cls, items):
        for key in items:
            kind, _, definition = key.partition(":")
            if kind not in {"MATERIAL", "EQUIPMENT"} or not definition or len(definition) > 160 or definition == "[unavailable]":
                raise ValueError("Nepoznata oprema ili materijal")
        return sorted(set(items))

    @field_validator("currencies")
    @classmethod
    def validate_currencies(cls, currencies):
        if not set(currencies) <= ALLOWED:
            raise ValueError("Nepodržana valuta")
        return sorted(set(currencies))


def settings(conn, account):
    table = db.gear_purchase_policies
    row = conn.execute(select(table.c["items"], table.c.currencies).where(table.c.account_id == account)).mappings().first()
    return {**(dict(row) if row else {"items": [], "currencies": []}), "available_currencies": sorted(ALLOWED)}


def candidate(row, policy, now):
    reward, price = row["reward"] or {}, row["price"] or {}
    kind, definition = reward.get("type"), reward.get("definition")
    currency = price.get("definition")
    quantity, cost = reward.get("minQuantity"), price.get("minQuantity")
    try:
        rotation = int(row["refresh"])
    except (TypeError, ValueError):
        return None
    if (row["purchased"] is not False or not row["shop"] or not row["offer_id"] or rotation <= now.timestamp()
            or kind not in {"MATERIAL", "EQUIPMENT"} or not definition or definition != row["definition"]
            or f"{kind}:{definition}" not in policy["items"] or price.get("type") != "CURRENCY"
            or currency not in ALLOWED or currency not in policy["currencies"]
            or type(quantity) is not int or type(cost) is not int or not 0 < quantity <= 2147483647
            or not 0 < cost <= 2147483647 or reward.get("maxQuantity", quantity) != quantity
            or price.get("maxQuantity", cost) != cost):
        return None
    expected = dict(shop=row["shop"], itemId=row["offer_id"], reward=definition,
                    quantity=quantity, currency=currency, price=cost)
    return rotation, expected


def queue(conn, who, active):
    account, source = who["account_id"], who["source_id"]
    policy = settings(conn, account)
    if not policy["items"] or not policy["currencies"]:
        return
    agent = conn.execute(select(db.agents).where(db.agents.c.source_id == source)).mappings().first()
    now = db.now()
    if not agent or not agent["online"] or not agent["purchases_enabled"] or agent["last_seen"] < now - timedelta(seconds=20):
        return
    if conn.execute(select(db.purchases.c.id).where(db.purchases.c.account_id == account,
                    db.purchases.c.state.in_(active)).limit(1)).first():
        return
    snap = db.snapshots
    event = conn.execute(select(snap.c.event_id).where(snap.c.account_id == account, snap.c.source_id == source,
                         snap.c.topic == "shipments")).scalar_one_or_none()
    if event is None:
        return
    offers = conn.execute(select(db.offers).where(db.offers.c.event_id == event)
                          .order_by(db.offers.c.ordinal)).mappings()
    choices = []
    for row in offers:
        selected = candidate(row, policy, now)
        if selected is None:
            continue
        rotation, expected = selected
        identity = json.dumps([account, "auto-gear", expected["shop"], expected["itemId"], rotation])
        request = str(uuid5(NAMESPACE_URL, identity))
        choices.append((request, row["ordinal"], rotation, expected))
    if not choices:
        return
    attempted = set(conn.execute(select(db.purchases.c.request_id).where(db.purchases.c.account_id == account,
                     db.purchases.c.request_id.in_([choice[0] for choice in choices]))).scalars())
    for request, ordinal, rotation, expected in choices:
        if request not in attempted:
            expires = now + timedelta(seconds=45)
            if rotation < expires.timestamp():
                expires = datetime.fromtimestamp(rotation, timezone.utc)
            conn.execute(db.purchases.insert().values(id=db.uid(), account_id=account, source_id=source,
                session=agent["session"], request_id=request, event_id=event, ordinal=ordinal, state="queued_prepare",
                expected=expected, code=QUEUED, created_at=now, updated_at=now, expires_at=expires))
            return


def install(app, engine, controller):
    @app.post("/v1/gear/automation")
    def save(data: GearPolicy, who=Depends(controller)):
        account = who["account_id"]
        with engine.begin() as conn:
            conn.execute(select(db.accounts.c.id).where(db.accounts.c.id == account).with_for_update()).one()
            values = data.model_dump()
            previous = settings(conn, account)
            if all(previous[key] == value for key, value in values.items()):
                return previous
            table = db.gear_purchase_policies
            query = insert(table).values(account_id=account, **values)
            conn.execute(query.on_conflict_do_update(index_elements=[table.c.account_id], set_=values))
            conn.execute(db.purchases.update().where(db.purchases.c.account_id == account,
                db.purchases.c.code.in_(CODES), db.purchases.c.state.in_(["queued_prepare", "preparing", "queued_commit"]))
                .values(state="cancelled", code="AUTO_GEAR_RULE_CHANGED", updated_at=db.now()))
            return settings(conn, account)
