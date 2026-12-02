using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
namespace SwgohInspector;
internal sealed class GameShipmentGateway:IShipmentGateway
{
 // Keep delegates rooted while the game's RPC may invoke them.
 private readonly List<object> callbackRoots=new();
 private ShipmentDomainController? validatedController;
 internal static object Controllers()=>GameControllerResolver.Inspect().View();
 private static ShipmentType Type(string shop)=>Enum.GetValues<ShipmentType>().FirstOrDefault(x=>x.ToString().Replace("_","")==shop);
 internal static bool SyncPurchased(ShipmentCatalog catalog)
 {
  try
  {
   var controller=GameControllerResolver.Inspect().Shipments;
   var boards=controller?._shipments;if(boards==null)return false;
   var purchased=new List<(string Shop,string ItemId,long Refresh)>();int budget=2000;
   foreach(var type in Enum.GetValues<ShipmentType>())
   {
    if(type==ShipmentType.UNDEFINED||!boards.TryGetValue(type,out var board)||board==null)continue;
    var items=board._shipmentItems;
    for(int i=0;i<Math.Min(items?.Count??0,500)&&budget-->0;i++)
    {
     var item=items![i];if(item!=null&&item.Purchased)purchased.Add((type.ToString().Replace("_",""),item.Id,board.NextRefreshTime));
    }
    if(budget<=0)break;
   }
   catalog.MarkPurchased(purchased);return true;
  }
  catch{return false;}
 }
 public PurchaseQuote Read(string shop,string id)
 {
  var type=Type(shop);if(type==ShipmentType.UNDEFINED)throw new InvalidOperationException("Nepoznata prodavnica.");
  validatedController=null;
  var resolved=GameControllerResolver.Inspect();
  var controller=resolved.Shipments;var inventory=resolved.Inventory;
  if(controller==null||inventory==null)throw new InvalidOperationException(resolved.Problem);
  validatedController=controller;
  var boards=controller._shipments;
  if(boards==null||!boards.TryGetValue(type,out var board)||board==null)throw new InvalidOperationException("Otvori shipments u igri da bi se učitale ponude.");
  var list=board._shipmentItems;ShipmentItemDO? found=null;
  for(int i=0;i<Math.Min(list?.Count??0,2000);i++)if(list![i]?.Id==id){if(found!=null)throw new InvalidOperationException("Dupliran ID ponude.");found=list[i];}
  if(found==null)throw new InvalidOperationException("Ponuda više nije dostupna.");
  var cost=found.Cost;var reward=found.ItemPreview;
  if(cost==null||reward==null||cost.ItemType.ToString()!="CURRENCY"||!Enum.TryParse<CurrencyTypeEnum>(cost.ID,out var currency)||!Enum.IsDefined(typeof(CurrencyTypeEnum),currency)||currency.ToString()!=cost.ID)
   throw new InvalidOperationException("Valuta ili predmet nisu potvrđeni.");
  if((type.ToString().Replace("_","")=="SHIPMENTMOD"||reward.StatMod!=null)&&!GameModReader.Qualifies(reward.StatMod))
   throw new InvalidOperationException("Dozvoljeni su samo potvrđeni modovi sa 5 zvezdica i Speed sekundarnim statom.");
  int price=cost.Quantity,quantity=reward.Quantity;
  if(price<=0||quantity<=0||(cost.MinQuantity>0&&cost.MinQuantity!=price)||(cost.MaxQuantity>0&&cost.MaxQuantity!=price)||(reward.MinQuantity>0&&reward.MinQuantity!=quantity)||(reward.MaxQuantity>0&&reward.MaxQuantity!=quantity))
   throw new InvalidOperationException("Cena ili količina u igri nisu fiksne i potvrđene.");
  return new PurchaseQuote {Shop=shop,ItemId=id,Reward=reward.ID,Quantity=quantity,Currency=cost.ID,Price=price,Balance=inventory.GetCurrencyQuantity(currency),Refresh=board.NextRefreshTime,Starts=found.StartTime,Ends=found.EndTime,Purchased=found.Purchased,Locked=found.InvalidShipment||found.InvalidPurchaseRequirement||!string.IsNullOrEmpty(found.PurchaseRequirementId)};
 }
 public void Send(PurchaseQuote quote,Action success,Action<string> failure,Action retry)
 {
  var ok=DelegateSupport.ConvertDelegate<Il2CppSystem.Action<string,ShipmentType,string,Il2CppSystem.Collections.Generic.List<BucketItemDO>>>(new Action<string,ShipmentType,string,Il2CppSystem.Collections.Generic.List<BucketItemDO>>((_,_,_,_)=>success()));
  var fail=DelegateSupport.ConvertDelegate<Il2CppSystem.Func<Protos.ResponseCode,string,bool>>(new Func<Protos.ResponseCode,string,bool>((code,_)=>{failure(code.ToString());return true;}));
  var retryCall=DelegateSupport.ConvertDelegate<Il2CppSystem.Action>(retry);
  if(ok==null||fail==null||retryCall==null)throw new InvalidOperationException("Callback conversion failed.");
  callbackRoots.Add(ok);callbackRoots.Add(fail);callbackRoots.Add(retryCall);
  var controller=validatedController??throw new InvalidOperationException("Nema kontrolera iz poslednje provere ponude.");
  validatedController=null;
  controller.BuyShipmentItem(Type(quote.Shop),quote.ItemId,EconomyEventSubLocationEnum.NO_LOCATION,ok,fail,retryCall);
 }
}
