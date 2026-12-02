using System.Text.Json;
using System.Text.Json.Nodes;
namespace SwgohInspector;
// Holds managed, bounded projections only; no native objects or authentication data.
internal record ModOfferProjection(string Shop,string ItemId,long Refresh,string Definition,object? Mod);
internal sealed class ShipmentCatalog
{
    private JsonElement? offers;
    private DateTime? observed;
    private long revision;
    internal bool NeedsPurchaseSync {get;set;}
    internal void Observe(object projection, DateTime now)
    {
        var data=JsonSerializer.SerializeToElement(projection);
        if(!data.TryGetProperty("kind",out var kind))return;
        if(kind.GetString()=="shipments"&&data.GetProperty("available").GetBoolean())
        {
            if(offers==null||offers.Value.GetRawText()!=data.GetRawText())revision++;
            offers=data;observed=now;
        }
        else if(kind.GetString()=="shipmentTransaction"&&data.GetProperty("available").GetBoolean())NeedsPurchaseSync=true;
    }
    internal bool MarkPurchased(string shop,string itemId,long refresh=0)
        =>MarkPurchased(new[]{(Shop:shop,ItemId:itemId,Refresh:refresh)});
    internal bool MarkPurchased(IEnumerable<(string Shop,string ItemId,long Refresh)> purchased)
    {
        if(offers==null)return false;
        var keys=purchased.ToHashSet();
        var data=JsonNode.Parse(offers.Value.GetRawText())!;bool changed=false;
        foreach(var board in data["shipments"]!.AsArray())
        {
            string shop=board!["type"]!.GetValue<string>();long.TryParse(board["nextRefresh"]?.GetValue<string>(),out var sourceRefresh);
            foreach(var item in board["items"]!.AsArray())
            {
                string id=item!["itemId"]!.GetValue<string>();
                if((keys.Contains((shop,id,sourceRefresh))||keys.Contains((shop,id,0)))&&item["purchased"]?.GetValue<bool>()!=true){item["purchased"]=true;changed=true;}
            }
        }
        if(changed){offers=JsonSerializer.SerializeToElement(data);revision++;}
        return changed;
    }
    internal void EnrichMods(IEnumerable<ModOfferProjection> records)
    {
        if(offers==null)return;
        var lookup=records.ToDictionary(r=>(r.Shop,r.ItemId,r.Refresh));
        var data=JsonNode.Parse(offers.Value.GetRawText())!;bool changed=false;
        foreach(var board in data["shipments"]!.AsArray())
        {
            string shop=board!["type"]!.GetValue<string>();long.TryParse(board["nextRefresh"]?.GetValue<string>(),out var refresh);
            foreach(var item in board["items"]!.AsArray())
            {
                string id=item!["itemId"]!.GetValue<string>();
                if(!lookup.TryGetValue((shop,id,refresh),out var record)||item["reward"]?["definition"]?.GetValue<string>()!=record.Definition)continue;
                var value=record.Mod==null?null:JsonSerializer.SerializeToNode(record.Mod);
                if(item["reward"]?["mod"]?.ToJsonString()==value?.ToJsonString())continue;
                item["reward"]!["mod"]=value;changed=true;
            }
        }
        if(changed){offers=JsonSerializer.SerializeToElement(data);revision++;}
    }
    internal object Snapshot()=>new {available=offers!=null,revision,observedAt=observed?.ToString("O"),
        purchaseEnabled=true,approvalRequired=true,offers};
}
