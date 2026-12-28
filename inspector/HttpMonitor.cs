using BestHTTP;
using BestHTTP.Core;
using BestHTTP.Connections;
using BestHTTP.Connections.HTTP2;
using Il2CppInterop.Runtime;

namespace SwgohInspector;
internal sealed class HttpMonitor
{
    internal readonly InventoryReader InventoryState=new();
    internal readonly ModLayouts ModLayoutState=new();
    private readonly Dictionary<IntPtr, Entry> entries = new();
    // Capture the initial offers before the browser panel is opened.
    private DateTime lease=DateTime.UtcNow.AddMinutes(2);
    private DateTime nextPoll;
    private string? lastError;
    private int sequence;
    private int hostsSeen;
    private int budget;
    private bool running;
    private readonly ShipmentCatalog shipmentCatalog=new();
    internal readonly InboxSnapshot InboxState=new();
    internal object TerritorySnapshot(){lease=DateTime.UtcNow.AddSeconds(20);Tick();return TerritoryCapture.View();}
    internal object InboxSnapshot(){lease=DateTime.UtcNow.AddSeconds(10);Tick();LiveInboxReader.Sync(InboxState);return InboxState.View();}
    internal object ShipmentsSnapshot()
    {
        lease=DateTime.UtcNow.AddSeconds(10);Tick();
        if(shipmentCatalog.NeedsPurchaseSync&&GameShipmentGateway.SyncPurchased(shipmentCatalog))shipmentCatalog.NeedsPurchaseSync=false;
        GameModReader.Enrich(shipmentCatalog);
        return shipmentCatalog.Snapshot();
    }
    internal void MarkShipmentPurchased(string shop,string id,long refresh)=>shipmentCatalog.MarkPurchased(shop,id,refresh);
    internal void Tick()
    {
        if (DateTime.UtcNow > lease)
        {
            if(running)foreach(var entry in entries.Values)entry.Request=null;
            running=false;
            return;
        }
        running=true;
        if(DateTime.UtcNow < nextPoll)return;
        nextPoll = DateTime.UtcNow.AddMilliseconds(250);
        Poll();
    }
    internal object Snapshot(bool enabled)
    {
        lease = enabled ? DateTime.UtcNow.AddSeconds(10) : DateTime.MinValue;
        if (!enabled) { foreach(var entry in entries.Values)entry.Request=null; running=false; return new { enabled = false, requests = Array.Empty<object>() }; }
        Tick();
        return new { enabled = true, hostsSeen, samplingMs = 250, error = lastError,
            requests = entries.Values.OrderByDescending(e => e.Id).Select(e => new {
                id=e.Id, method=e.Method, url=e.Url, state=e.State, status=e.Status,
                service=e.Service, operation=e.Operation, operationSource=e.OperationSource,
                requestBytes=e.RequestBytes, responseBytes=e.ResponseBytes, requestFormat=e.RequestFormat, responseFormat=e.ResponseFormat,
                requestContentType=e.RequestContentType, responseContentType=e.ResponseContentType,
                requestParameters=e.MapStatsRequest,
                schema=RpcSchemaCatalog.TypeNames(e.Service,e.Operation),
                ping=e.Ping==null?null:new { requestType=e.Ping.RequestType,responseType=e.Ping.ResponseType,systemTime=e.Ping.SystemTime,valueSource=e.Ping.ValueSource },
                rpcCode=e.RpcCode, findPlayerAvailable=e.FindPlayer!=null, guildDonationsAvailable=e.GuildDonations!=null,
                detailsAvailable=e.Territory!=null||e.Energy!=null||e.Battle!=null||e.FindPlayer!=null||e.GuildDonations!=null||e.GuildData!=null||e.GuildLeaderboard!=null||e.Shipments!=null||e.InboxUpdate!=null||e.ChannelEvents!=null||e.InboxList!=null,
                firstSeen=e.FirstSeen.ToString("O"), lastSeen=e.LastSeen.ToString("O"), source=e.Source
            }).ToArray() };
    }
    internal object Detail(int id)
    {
        var entry=entries.Values.FirstOrDefault(x=>x.Id==id);
        object? details=entry?.Territory??entry?.Energy??entry?.Battle??entry?.FindPlayer??entry?.GuildDonations??entry?.GuildData??entry?.GuildLeaderboard??entry?.Shipments??entry?.InboxUpdate??entry?.ChannelEvents;
        if(entry?.InboxList!=null)details=new {kind="initialData",shipments=entry.Shipments,inbox=entry.InboxList};
        return new {ready=details!=null,details};
    }
    private void Poll()
    {
        try
        {
            lastError = null;
            hostsSeen = 0;
            budget = 512;
            var hosts = HostManager.hosts;
            if (hosts != null)
            foreach (var host in hosts.Values)
            {
                if (host == null || hostsSeen++ >= 50 || budget <= 0) break;
                var variants = host.hostConnectionVariant;
                if (variants == null) continue;
                foreach (var variant in variants.Values)
                {
                    if(budget <= 0)break;
                    if (variant == null) continue;
                    var queue=variant.Queue;
                    if (queue != null)
                        for (int i=0;i<Math.Min(queue.Count,100)&&budget>0;i++) Observe(queue[i], "queue");
                    var connections=variant.Connections;
                    if (connections == null) continue;
                    for(int i=0;i<Math.Min(connections.Count,50)&&budget>0;i++)
                    {
                        var conn=connections[i];
                        if(conn==null)continue;
                        Observe(conn._CurrentRequest_k__BackingField, "connection");
                        var http=conn.TryCast<HTTPConnection>();
                        var h2=http?.requestHandler?.TryCast<HTTP2Handler>();
                        var streams=h2?.clientInitiatedStreams;
                        if(streams!=null)
                            for(int j=0;j<Math.Min(streams.Count,100)&&budget>0;j++)
                                Observe(streams[j]?._AssignedRequest_k__BackingField, "HTTP/2 stream");
                    }
                }
            }
        }
        catch (Exception ex) { lastError = "BestHTTP snapshot unavailable: " + ex.GetType().Name; }
        foreach(var entry in entries.Values.ToArray())
        {
            if (entry.Request == null) continue;
            try { Update(entry); }
            catch { entry.Request=null; }
            if(DateTime.UtcNow-entry.FirstSeen>TimeSpan.FromSeconds(30)) entry.Request=null;
        }
        while(entries.Count>200)entries.Remove(entries.Values.OrderBy(x=>x.Id).First().Pointer);
    }
    private void Observe(HTTPRequest? request,string source)
    {
        if(request==null || --budget<0)return;
        var pointer=request.Pointer;
        if(entries.TryGetValue(pointer,out var known))
        {
            if((int)request._state < 3 || known.Request != null)
            {
                known.Request=request;
                Update(known);
                if(entries.Values.Count(x=>x.Request!=null)>64)known.Request=null;
            }
            return;
        }
        // Retain at most 64 native request wrappers briefly; store only redacted metadata afterward.
        var e=new Entry { Id=++sequence, Pointer=pointer, Request=request, Source=source };
        Update(e);
        entries[pointer]=e;
        if(entries.Values.Count(x=>x.Request!=null)>64)e.Request=null;
    }
    private void Update(Entry e)
    {
        var r=e.Request!;
        // These generated accessors read fields directly; they do not send or alter requests.
        var uri=r._IsRedirected_k__BackingField?r._RedirectUri_k__BackingField:r._Uri_k__BackingField;
        e.Url=UrlRedactor.Clean(uri?.OriginalString);
        e.Method=r._MethodType_k__BackingField.ToString();
        var state=r._state;
        e.State=state.ToString();
        var response=r._Response_k__BackingField;
        e.Status=response?._StatusCode_k__BackingField;
        ReadMetadata(e,r,response);
        e.LastSeen=DateTime.UtcNow;
        if((int)state>=3)
        {
            // Allow two seconds for the game's completion callback to populate PingResponse.
            if((e.Service=="PlayerRpc"&&e.Operation=="Ping"&&e.Ping==null)
                ||(e.Service=="MatchMakingRpc"&&e.Operation=="FindPlayer"&&e.FindPlayer==null)
                ||(e.Service=="GuildRpc"&&e.Operation=="GetExchangeDonationRequests"&&e.GuildDonations==null)
                ||(e.Service=="GuildRpc"&&e.Operation=="GetGuild"&&e.GuildData==null)
                ||(e.Service=="GuildRpc"&&e.Operation=="GetLeaderboard"&&e.GuildLeaderboard==null)
                ||(e.Service=="TerritoryRpc"&&e.Operation is "GetTerritoryMapStatuses" or "GetMapStats"&&e.Territory==null)
                ||(ShipmentOperation(e)&&e.Shipments==null)
                ||(e.Service=="PlayerRpc"&&e.Operation=="UpdateInbox"&&e.InboxUpdate==null)
                ||(e.Service=="ChannelRpc"&&e.Operation=="GetEvents"&&e.ChannelEvents==null)
                ||(e.Service=="PlayerRpc"&&e.Operation=="GetInitialData"&&e.InboxList==null)
                ||(e.Service=="PlayerRpc"&&e.Operation is "ClaimAllEnergyRewards" or "ClaimEnergyReward"&&e.Energy==null)
                ||(e.Service=="BattleRpc"&&e.Operation is "BattleStart" or "BattleFinish"&&e.Battle==null))
            {
                if(e.CompletedAt==null)e.CompletedAt=DateTime.UtcNow;
                if(DateTime.UtcNow-e.CompletedAt.Value>TimeSpan.FromSeconds(2))e.Request=null;
            }
            else e.Request=null;
        }
    }
    private void ReadMetadata(Entry e, HTTPRequest request, HTTPResponse? response)
    {
        try
        {
            Rpc.RPCBase? rpc=request._Callback_k__BackingField?.Target?.TryCast<Rpc.RPCBase>();
            string source="callback target";
            if(rpc==null){rpc=request._Tag_k__BackingField?.TryCast<Rpc.RPCBase>();source="request tag";}
            if(rpc!=null)
            {
                e.Service=MessageMetadata.Identifier(rpc._ServiceName_k__BackingField);
                e.Operation=MessageMetadata.Identifier(rpc._MethodName_k__BackingField);
                if(e.Service!=null||e.Operation!=null)e.OperationSource=source;
                if((int)request._state>=3&&rpc._IsDone_k__BackingField)e.RpcCode=MessageMetadata.Identifier(rpc._ErrorCode_k__BackingField.ToString());
                ReadBattle(e,rpc);
                SessionCapture.Observe(rpc,response,e.Service,e.Operation);
                if(rpc._IsDone_k__BackingField&&((e.Service=="StoreRpc"&&(e.Operation=="BuyShipmentItem"||e.Operation=="BuyItem"))||(e.Service=="BattleRpc"&&e.Operation=="BattleFinish")||(e.Service=="PlayerRpc"&&(e.Operation=="UpdateInbox"||e.Operation=="ClaimAllEnergyRewards"||e.Operation=="BulkClaimDailyReward"))))InventoryState.Invalidate();
                ReadPing(e,rpc);
                ReadFindPlayer(e,rpc);
                ReadGuildDonations(e,rpc);
                ReadGuild(e,rpc);
                ReadTerritory(e,rpc);
                ReadShipments(e,rpc);
                ReadInboxUpdate(e,rpc);
                ReadChannelEvents(e,rpc);
                if (rpc._IsDone_k__BackingField && e.Service == "StatModRpc"
                    && e.Operation is "UpdateMods" or "SellMod")
                    ModLayoutState.Invalidate();
                ReadInboxList(e,rpc);
                ReadEnergy(e,rpc);
            }
        }
        catch { /* Some callbacks are not RPC objects. No guessing or full object serialization. */ }
        if(e.Operation==null)
        try
        {
            // Only the game's two dedicated RPC-name headers; never enumerate or export headers.
            var headers=request._Headers_k__BackingField;
            e.Service=ReadRpcName(headers,Rpc.RpcRequestFactory.X_RPC_SERVICE_NAME_HEADER)??e.Service;
            e.Operation=ReadRpcName(headers,Rpc.RpcRequestFactory.X_RPC_METHOD_NAME_HEADER);
            if(e.Operation!=null)e.OperationSource="RPC name header (allowlist)";
        }
        catch { }
        try
        {
            var data=request._RawData_k__BackingField;
            e.RequestBytes=data?.Length;
            e.RequestContentType=ReadContentType(request._Headers_k__BackingField);
            e.RequestFormat=MessageMetadata.Format(Prefix(data),e.RequestBytes,e.RequestContentType);
        }
        catch { e.RequestFormat="unavailable"; }
        try
        {
            var data=response?._Data_k__BackingField;
            e.ResponseBytes=data?.Length;
            e.ResponseContentType=ReadContentType(response?._Headers_k__BackingField);
            e.ResponseFormat=MessageMetadata.Format(Prefix(data),e.ResponseBytes,e.ResponseContentType);
        }
        catch { e.ResponseFormat="unavailable"; }
    }
    private static void ReadPing(Entry e,Rpc.RPCBase rpc)
    {
        if(e.Service!="PlayerRpc"||e.Operation!="Ping"||e.Ping!=null||!rpc._IsDone_k__BackingField)return;
        try
        {
            var ping=rpc.TryCast<Rpc.RPC<Protos.PingResponse>>();
            var result=ping?.result;
            if(result==null)return;
            // Read only the already-decoded response's allowlisted scalar field.
            // No deserialization, reflection dump, request envelope, credentials, or body export.
            long systemTime=result.SystemTime;
            e.Ping=new PingView { RequestType="Protos.PingRequest",ResponseType="Protos.PingResponse",SystemTime=systemTime.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        }
        catch { /* The callback may not expose the typed result yet. Leave values unavailable. */ }
    }
    private static void ReadEnergy(Entry e,Rpc.RPCBase rpc)
    {
        if(e.Service!="PlayerRpc"||e.Energy!=null||!rpc._IsDone_k__BackingField)return;
        try
        {
            if(e.Operation=="ClaimAllEnergyRewards")
            {var response=rpc.TryCast<Rpc.RPC<Protos.ClaimAllEnergyRewardsResponse>>()?.result;if(response!=null)e.Energy=EnergyReader.Read(response.Player);}
            else if(e.Operation=="ClaimEnergyReward")
            {var response=rpc.TryCast<Rpc.RPC<Protos.ClaimEnergyRewardResponse>>()?.result;if(response!=null)e.Energy=EnergyReader.Read(response.Player);}
        }
        catch { /* Only selected energy fields may be projected. */ }
    }
    private static void ReadBattle(Entry e,Rpc.RPCBase rpc)
    {
        if(e.Service!="BattleRpc"||e.Battle!=null||!rpc._IsDone_k__BackingField)return;
        try
        {
            if(e.Operation=="BattleStart")
            {
                var call=rpc.TryCast<Rpc.RPC<Protos.BattleStartResponse>>();
                var request=ReadRpcRequest<Protos.BattleStartRequest>(call?._serializedPayload);
                e.Battle=BattleReader.Start(request,call?.result);
            }
            else if(e.Operation=="BattleFinish")
            {
                var call=rpc.TryCast<Rpc.RPC<Protos.BattleFinishResponse>>();
                var request=ReadRpcRequest<Protos.BattleFinishRequest>(call?._serializedPayload);
                e.Battle=BattleReader.Finish(request,call?.result);
            }
        }
        catch(Exception error){e.Battle=new {kind="battle",error=error.GetType().Name};}
    }
    private static T? ReadRpcRequest<T>(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>? payload, int maxBytes=4*1024*1024)
        where T : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase
    {
        if(payload==null||payload.Length==0||payload.Length>maxBytes)return null;
        var stream=new Il2CppSystem.IO.MemoryStream(payload);
        try
        {
            return ProtoBuf.Meta.RuntimeTypeModel.Default.Deserialize(stream,null,Il2CppType.Of<T>())?.TryCast<T>();
        }
        finally { stream.Close(); }
    }
    private static void ReadFindPlayer(Entry e,Rpc.RPCBase rpc)
    {
        if(e.Service!="MatchMakingRpc"||e.Operation!="FindPlayer"||e.FindPlayer!=null||!rpc._IsDone_k__BackingField)return;
        try
        {
            var call=rpc.TryCast<Rpc.RPC<Protos.MatchMakingResponse>>();
            var result=call?.result;
            if(result==null)return;
            e.FindPlayer=FindPlayerReader.Read(result);
        }
        catch { /* Keep unavailable rather than serialize arbitrary native objects. */ }
    }
    private static void ReadGuildDonations(Entry e,Rpc.RPCBase rpc)
    {
        if(e.Service!="GuildRpc"||e.Operation!="GetExchangeDonationRequests"||e.GuildDonations!=null||!rpc._IsDone_k__BackingField)return;
        try
        {
            var call=rpc.TryCast<Rpc.RPC<Protos.GetExchangeDonationRequestsResponse>>();
            var result=call?.result;
            if(result!=null)e.GuildDonations=GuildDonationsReader.Read(result);
        }
        catch { /* Only the explicit donation projection may be exported. */ }
    }
    private static void ReadGuild(Entry e,Rpc.RPCBase rpc)
    {
        if(e.Service!="GuildRpc"||!rpc._IsDone_k__BackingField)return;
        try
        {
            if(e.Operation=="GetGuild"&&e.GuildData==null)
            {
                var call=rpc.TryCast<Rpc.RPC<Protos.GetGuildResponse>>();var result=call?.result;
                if(result!=null){e.GuildData=GuildReaders.Guild(result);TerritoryCapture.Guild(result,e.GuildData);}
            }
            else if(e.Operation=="GetLeaderboard"&&e.GuildLeaderboard==null)
            {
                var call=rpc.TryCast<Rpc.RPC<Protos.GuildLeaderboardResponse>>();var result=call?.result;
                if(result!=null)e.GuildLeaderboard=GuildReaders.Leaderboard(result);
            }
        }
        catch { /* Only explicit, bounded profile and leaderboard projections are exported. */ }
    }
    private static void ReadTerritory(Entry e,Rpc.RPCBase rpc)
    {
        if(e.Service!="TerritoryRpc"||e.Territory!=null)return;
        try
        {
            if(e.Operation=="GetTerritoryMapStatuses")
            {
                if(!rpc._IsDone_k__BackingField)return;
                var statuses=rpc.TryCast<Rpc.RPC<Protos.GetTerritoryMapStatusesResponse>>()?.result;
                if(statuses==null)return;
                e.Territory=TerritoryReader.Statuses(statuses);
                TerritoryCapture.Statuses(e.Territory);
            }
            else if(e.Operation=="GetMapStats")
            {
                var call=rpc.TryCast<Rpc.RPC<Protos.GetMapStatsResponse>>();
                if(call==null)return;
                if(e.MapStatsRequest==null)
                {
                    Protos.GetMapStatsRequest? request=null;
                    try { request=ReadRpcRequest<Protos.GetMapStatsRequest>(call._serializedPayload,16384); }
                    catch { /* The typed callback remains available on some builds. */ }
                    if(string.IsNullOrEmpty(request?.TerritoryMapId))
                    {
                        try { request=call._succeededCallback?.Target?.TryCast<TerritoryService.__c__DisplayClass27_0>()?.request??request; }
                        catch { /* An unavailable request must not hide a decoded response. */ }
                    }
                    if(request!=null)
                    {
                        string battleKey=TerritoryCapture.Key(request.TerritoryMapId);
                        e.MapStatsRequest=TerritoryReader.MapStatsParameters(request,battleKey);
                        e.TerritoryBattleKey=battleKey;
                    }
                }
                if(rpc._IsDone_k__BackingField&&call.result is {} result)
                {
                    e.Territory=TerritoryReader.MapStats(result);
                    TerritoryCapture.Stats(e.TerritoryBattleKey,e.Territory);
                }
            }
        }
        catch(Exception error){e.Territory=new {kind="territory",available=false,error=error.GetType().Name};}
    }
    private static bool ShipmentOperation(Entry e)=>(e.Service=="PlayerRpc"&&e.Operation=="GetInitialData")||
        (e.Service=="StoreRpc"&&(e.Operation=="RefreshShipments"||e.Operation=="BuyShipmentItem"));
    private void ReadShipments(Entry e,Rpc.RPCBase rpc)
    {
        if(!ShipmentOperation(e)||e.Shipments!=null||!rpc._IsDone_k__BackingField)return;
        try
        {
            if(e.Operation=="GetInitialData")
            {
                var result=rpc.TryCast<Rpc.RPC<Protos.InitialDataResponse>>()?.result;
                if(result?.Store!=null)e.Shipments=ShipmentReader.Read(result.Store._shipment);
            }
            else if(e.Operation=="RefreshShipments")
            {
                var result=rpc.TryCast<Rpc.RPC<Protos.RefreshShipmentsResponse>>()?.result;
                if(result!=null)e.Shipments=ShipmentReader.Read(result._shipment);
            }
            else if(e.Operation=="BuyShipmentItem")
            {
                var result=rpc.TryCast<Rpc.RPC<Protos.ShipmentTransactionResponse>>()?.result;
                if(result!=null)e.Shipments=ShipmentReader.Transaction(result.PurchasedResult);
            }
        }
        catch { /* Unsupported or incomplete native result remains unavailable. */ }
        if(e.Shipments!=null)shipmentCatalog.Observe(e.Shipments,DateTime.UtcNow);
    }
    private void ReadInboxUpdate(Entry e,Rpc.RPCBase rpc)
    {
        if(e.Service!="PlayerRpc"||e.Operation!="UpdateInbox"||e.InboxUpdate!=null||!rpc._IsDone_k__BackingField)return;
        try
        {
            var call=rpc.TryCast<Rpc.RPC<Protos.UpdateInboxResponse>>();var response=call?.result;if(response==null)return;
            object? message=null;
            try
            {
                // This game's service callback keeps only messageDO, not the request Action.
                var native=call?._succeededCallback?.Target?.TryCast<PlayerService.__c__DisplayClass164_0>()?.messageDO;
                if(native!=null)message=new {type=native.MessageType.ToString(),attachmentCount=native.Attachment?.Count??0};
            }
            catch { /* Callback layout can change with game updates. Response remains readable. */ }
            e.InboxUpdate=InboxUpdateReader.Read(response,message);
            InboxState.NoteUpdate();
        }
        catch { /* Do not decode envelopes or serialize arbitrary native fields. */ }
    }
    private static void ReadChannelEvents(Entry e,Rpc.RPCBase rpc)
    {
        if(e.Service!="ChannelRpc"||e.Operation!="GetEvents"||e.ChannelEvents!=null||!rpc._IsDone_k__BackingField)return;
        try
        {
            var result=rpc.TryCast<Rpc.RPC<Protos.GetChannelEventsResponse>>()?.result;
            if(result!=null)e.ChannelEvents=ChannelEventsReader.Read(result);
        }
        catch { /* Publish explicit metadata only; never inspect message text or payload bytes. */ }
    }
    private void ReadInboxList(Entry e,Rpc.RPCBase rpc)
    {
        if(e.Service!="PlayerRpc"||e.Operation!="GetInitialData"||e.InboxList!=null||!rpc._IsDone_k__BackingField)return;
        try
        {
            var response=rpc.TryCast<Rpc.RPC<Protos.InitialDataResponse>>()?.result;
            if(response==null)return;
            e.InboxList=InboxState.Capture(response.Inbox,DateTime.UtcNow);
            ModLayoutState.Capture(response.Inventory);
            InventoryState.Capture(response.Inventory);
        }
        catch { /* Never serialize InitialDataResponse itself: it contains identity data. */ }
    }
    internal sealed class PingView
    {
        public string RequestType {get;set;}="";
        public string ResponseType {get;set;}="";
        public string SystemTime {get;set;}="";
        public string ValueSource {get;set;}="game-decoded PingResponse";
    }
    private static byte[] Prefix(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>? data)
    {
        if(data==null)return Array.Empty<byte>();
        var prefix=new byte[Math.Min(data.Length,16)];
        for(int i=0;i<prefix.Length;i++)prefix[i]=data[i];
        return prefix;
    }
    private static string? ReadRpcName(Il2CppSystem.Collections.Generic.Dictionary<string,Il2CppSystem.Collections.Generic.List<string>>? headers,string? name)
    {
        if(headers==null||string.IsNullOrEmpty(name))return null;
        if(headers.TryGetValue(name,out var values)&&values!=null&&values.Count>0)
            return MessageMetadata.Identifier(values[0]);
        if(headers.TryGetValue(name.ToLowerInvariant(),out values)&&values!=null&&values.Count>0)
            return MessageMetadata.Identifier(values[0]);
        return null;
    }
    private static string? ReadContentType(Il2CppSystem.Collections.Generic.Dictionary<string,Il2CppSystem.Collections.Generic.List<string>>? headers)
    {
        if(headers==null)return null;
        foreach(string key in new[]{"Content-Type","content-type","Content-type"})
            if(headers.TryGetValue(key,out var values)&&values!=null&&values.Count>0)
                return MessageMetadata.MediaType(values[0]);
        return null;
    }
    private sealed class Entry
    {
        internal int Id;
        internal IntPtr Pointer;
        internal HTTPRequest? Request;
        internal string Method="",Url="",State="",Source="";
        internal int? Status;
        internal string? Service,Operation,OperationSource,RequestContentType,ResponseContentType;
        internal int? RequestBytes,ResponseBytes;
        internal string RequestFormat="unavailable",ResponseFormat="unavailable";
        internal PingView? Ping;
        internal object? FindPlayer;
        internal object? GuildDonations;
        internal object? GuildData,GuildLeaderboard,Shipments,InboxUpdate,ChannelEvents,InboxList,Battle,Energy,Territory;
        internal object? MapStatsRequest;
        internal string? TerritoryBattleKey;
        internal string? RpcCode;
        internal DateTime? CompletedAt;
        internal DateTime FirstSeen=DateTime.UtcNow,LastSeen=DateTime.UtcNow;
    }
}
