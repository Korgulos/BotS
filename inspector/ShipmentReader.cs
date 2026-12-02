using Protos;
using System.Globalization;
namespace SwgohInspector;
// Explicit projections only. Never serialize Store or InitialDataResponse (contains identity data).
internal static class ShipmentReader
{
    internal static object Read(Il2CppSystem.Collections.Generic.List<Shipment>? source)
    {
        var boards=new List<object>();int remaining=2000;
        int count=source?.Count??0;
        for(int i=0;i<Math.Min(count,24);i++)
        {
            var board=source![i];if(board==null)continue;
            var items=board._shipmentItem;int n=items?.Count??0;var rows=new List<object>();
            for(int j=0;j<Math.Min(n,500)&&remaining>0;j++,remaining--)
            {
                var item=items![j];if(item==null)continue;
                rows.Add(new {itemId=Code(item.ItemId),reward=Item(item.PreviewItem),cost=Item(item.PurchaseCost),purchased=item.Purchased,
                    starts=Number(item.StartTime),ends=Number(item.EndTime),requirement=Code(item.PurchaseRequirementId)});
            }
            boards.Add(new {type=board.ShipmentType.ToString(),nextRefresh=Number(board.NextRefreshTime),itemCount=n,items=rows,truncated=rows.Count<n});
        }
        return new {kind="shipments",available=source!=null,shipmentCount=count,shipments=boards,truncated=count>24||remaining==0,
            automationEnabled=false,policy="Inspection only. Currency identifiers require verification; no purchase or refresh is sent."};
    }
    internal static object Transaction(InventoryDelta? delta)
    {
        return new {kind="shipmentTransaction",available=delta!=null,debit=Currencies(delta?.Debit),credit=Currencies(delta?.Credit),
            reason=delta?.ReasonCode.ToString(),automationEnabled=false};
    }
    private static object Currencies(InventoryDeltaSegment? segment)
    {
        var rows=new List<object>();var items=segment?._currencyItem;int count=items?.Count??0;
        for(int i=0;i<Math.Min(count,64);i++)
        {
            var item=items![i];if(item!=null)rows.Add(new {currency=item.Currency.ToString(),currencyCode=(int)item.Currency,quantity=Number(item.Quantity),bonus=item.BonusQuantity});
        }
        return new {items=rows,truncated=count>64};
    }
    private static object? Item(BucketItem? item)=>item==null?null:new {definition=Code(item.Id),type=item.Type.ToString(),minQuantity=item.MinQuantity,maxQuantity=item.MaxQuantity};
    private static string Number(long value)=>value.ToString(CultureInfo.InvariantCulture);
    private static string Code(string? value)=>string.IsNullOrEmpty(value)?"":System.Text.RegularExpressions.Regex.IsMatch(value,@"^[A-Za-z0-9_:./-]{1,160}$")?value:"[unavailable]";
}
