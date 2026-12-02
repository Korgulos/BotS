import json
import httpx
import pytest
from sqlalchemy import select, func
from test_api import setup
from swgoh_cloud import db, local_postgres
from swgoh_cloud.models import IngestBatch
from swgoh_cloud.store import ingest
from swgoh_cloud.local_maintenance import tick


def test_local_maintenance_destination(tmp_path):
    config=tmp_path/'controller.json'
    config.write_text(json.dumps(dict(cloud_url='http://127.0.0.1:18183',account_id='a',control_token='secret')))
    config.chmod(0o600)
    factory=lambda **kw:httpx.Client(transport=httpx.MockTransport(lambda r:httpx.Response(200,json={'state':'ok'})))
    assert tick(config,client_factory=factory,running=lambda:False)['state']=='ok'
    config.write_text(config.read_text().replace('18183','18184'))
    with pytest.raises(ValueError):tick(config,client_factory=factory,running=lambda:False)


def test_replay_is_idempotent_and_retains_local_data(engine,tmp_path,monkeypatch):
    api,admin,account,source=setup(engine)
    who={'account_id':account['account_id'],'source_id':source['source_id']}
    event=dict(session='local-session-12345',event_key='rpc:1',revision=1,
               observed_at=db.now().isoformat(),service='PlayerRpc',operation='Ping',metadata={},payload=None)
    with engine.begin() as c:ingest(c,who,IngestBatch(events=[event]))
    original=tmp_path/'neon-original';original.mkdir()
    cfg=original/'bridge.local.json';cfg.write_text(json.dumps({'cloud_url':'https://destination.invalid','ingest_token':source['ingest_token']}))
    (tmp_path/'local-identity.local.json').write_text(json.dumps(who))
    monkeypatch.setattr(local_postgres,'STATE',tmp_path)
    actual_client=httpx.Client
    def handler(request):
        response=api.post('/v1/ingest',json=json.loads(request.content),headers={'Authorization':request.headers['Authorization']})
        return httpx.Response(response.status_code,json=response.json())
    monkeypatch.setattr(local_postgres.httpx,'Client',lambda **kw:actual_client(transport=httpx.MockTransport(handler),**kw))
    local_postgres.sync(engine,cfg)
    local_postgres.sync(engine,cfg)
    with engine.connect() as c:assert c.execute(select(func.count()).select_from(db.events)).scalar()==1


def test_remote_mirror_inserts_updates_and_deduplicates(engine,tmp_path,monkeypatch):
    from swgoh_cloud.models import Observation
    from swgoh_cloud.store import content_hash
    api,admin,account,source=setup(engine)
    event=dict(session='remote-session-12345',event_key='rpc:42',revision=1,
               observed_at=db.now().isoformat(),service='PlayerRpc',operation='Ping',topic=None,metadata={},payload=None)
    row=dict(event,id=db.uid(),account_id=account['account_id'],source_id=source['source_id'])
    row['content_hash']=content_hash(Observation(**event))
    config=tmp_path/'remote.json'
    config.write_text(json.dumps({'cloud_url':'https://destination.invalid','read_token':'read-secret','account_id':account['account_id']}))
    def handler(request):
        assert request.headers['Authorization']=='Bearer read-secret'
        return httpx.Response(200,json=[row] if request.url.path=='/v1/events' else row)
    actual_client=httpx.Client
    monkeypatch.setattr(local_postgres.httpx,'Client',lambda **kw:actual_client(transport=httpx.MockTransport(handler),**kw))
    assert local_postgres.pull_observations(engine,config)==1
    assert local_postgres.pull_observations(engine,config)==0
    event.update(revision=2,payload={'updated':True})
    row.update(event,content_hash=content_hash(Observation(**event)))
    assert local_postgres.pull_observations(engine,config)==1
    with engine.connect() as c:
        assert c.execute(select(func.count()).select_from(db.events)).scalar()==1
        assert c.execute(select(db.events.c.revision)).scalar()==2
    row.update(id=db.uid(),session='territory-schedule-v1',event_key='hourly',revision=1,
               service='Inspector',operation='TerritorySchedule',payload={'enabled':False},content_hash='status-v1')
    assert local_postgres.pull_observations(engine,config)==1
    row.update(payload={'enabled':True},content_hash='status-v2')
    assert local_postgres.pull_observations(engine,config)==1
    assert local_postgres.pull_observations(engine,config)==0
    with engine.connect() as c:
        assert c.execute(select(func.count()).select_from(db.events)).scalar()==2
    row['account_id']='another-account'
    with pytest.raises(ValueError):local_postgres.pull_observations(engine,config)
