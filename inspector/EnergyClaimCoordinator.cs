using System.Security.Cryptography;
using System.Text.Json;
namespace SwgohInspector;
internal sealed class EnergyRewardQuote
{
 public string Type {get;set;}="";public int Amount {get;set;}
 public long StartTicks {get;set;}public long EndTicks {get;set;}
 public string Start {get;set;}="";public string End {get;set;}="";public string TimeKind {get;set;}="";
 public bool Claimable {get;set;}
 internal string Key=>Type+":"+StartTicks+":"+EndTicks;
}
internal interface IEnergyClaimGateway
{
 List<EnergyRewardQuote> Read();
 void Send(Action success,Action<string> failure);
}
internal sealed class EnergyClaimCoordinator
{
 private readonly IEnergyClaimGateway gateway;private readonly Func<DateTimeOffset> clock;
 private List<EnergyRewardQuote>? prepared;private string? token;private DateTimeOffset expires;
 private readonly Dictionary<string,Receipt> receipts=new();private Receipt? active;
 internal EnergyClaimCoordinator(IEnergyClaimGateway gateway,Func<DateTimeOffset>? clock=null){this.gateway=gateway;this.clock=clock??(()=>DateTimeOffset.UtcNow);}
 private bool Busy {get{UpdateTimeout();return active!=null&&active.State is "sending" or "uncertain";}}
 internal object Snapshot()=>new {rewards=gateway.Read(),busy=Busy,readAt=clock().ToString("O"),source="EnergyRewardsController.IterateCurrentRewards"};
 internal object Prepare()
 {
  if(Busy)throw new InvalidOperationException("Prethodni Energy Claim nema konačan ishod. Ne ponavljaj zahtev.");
  var rewards=Eligible(gateway.Read());
  if(receipts.Values.Any(x=>x.State=="succeeded"&&x.Rewards.Any(r=>rewards.Any(n=>n.Key==r.Key))))throw new InvalidOperationException("Nagrada iz ovog prozora je već preuzeta. Osveži pregled.");
  prepared=rewards;token=Convert.ToHexString(RandomNumberGenerator.GetBytes(24));expires=clock().AddSeconds(30);
  return new {token,expiresAt=expires.ToString("O"),rewards,requiresConfirmation=true,operation="PlayerRpc.ClaimAllEnergyRewards"};
 }
 private static List<EnergyRewardQuote> Eligible(List<EnergyRewardQuote> all)
 {
  if(all.Count>64)throw new InvalidOperationException("Lista energy nagrada prelazi podržani limit.");
  var ready=all.Where(x=>x.Claimable).OrderBy(x=>x.Type,StringComparer.Ordinal).ThenBy(x=>x.StartTicks).ToList();
  if(ready.Count==0)throw new InvalidOperationException("Trenutno nema dostupne besplatne energy nagrade.");
  if(ready.Any(x=>x.Type is not ("PVE" or "SHIPPVE" or "CANTINAPVE" or "MOD")||x.Amount<=0||x.EndTicks<=x.StartTicks)||ready.Select(x=>x.Key).Distinct().Count()!=ready.Count)
   throw new InvalidOperationException("Sve dostupne energy nagrade moraju imati potvrđen tip, količinu i vremenski prozor. Claim All nije poslat.");
  return ready;
 }
 private static string Fingerprint(List<EnergyRewardQuote> list)=>JsonSerializer.Serialize(list.Select(x=>new{x.Type,x.Amount,x.StartTicks,x.EndTicks}));
 internal object Commit(string supplied,bool confirmed)
 {
  if(!confirmed)throw new InvalidOperationException("Potvrdi preuzimanje prikazanih besplatnih energy nagrada.");
  if(receipts.TryGetValue(supplied,out var prior)){UpdateTimeout();return View(prior);}
  if(prepared==null||token!=supplied||clock()>expires)throw new InvalidOperationException("Potvrda je istekla ili nije važeća.");
  var expected=prepared;prepared=null;token=null;
  if(Busy)throw new InvalidOperationException("Energy Claim je već u toku.");
  var current=Eligible(gateway.Read());
  if(Fingerprint(expected)!=Fingerprint(current))throw new InvalidOperationException("Dostupne nagrade su promenjene. Ponovo proveri Claim; zahtev nije poslat.");
  if(receipts.Count>=32){var old=receipts.FirstOrDefault(x=>x.Value.State is "succeeded" or "failed");if(old.Key!=null)receipts.Remove(old.Key);}
  var receipt=new Receipt{Rewards=current,Created=clock(),State="sending"};receipts[supplied]=receipt;active=receipt;
  try{gateway.Send(()=>{receipt.State="succeeded";receipt.Code="OK";},code=>{if(receipt.State!="succeeded"){receipt.State="failed";receipt.Code=code;}});}
  catch(Exception error){if(receipt.State!="succeeded"){receipt.State="uncertain";receipt.Code="SEND_EXCEPTION_"+error.GetType().Name;}}
  return View(receipt);
 }
 internal object Status(string supplied){UpdateTimeout();return receipts.TryGetValue(supplied,out var receipt)?View(receipt):new {state="notSent",code="NO_RECORDED_CLAIM"};}
 private void UpdateTimeout(){if(active?.State=="sending"&&clock()-active.Created>TimeSpan.FromSeconds(45)){active.State="uncertain";active.Code="RESULT_TIMEOUT";}}
 private static object View(Receipt receipt)=>new {state=receipt.State,code=receipt.Code,rewards=receipt.Rewards};
 private sealed class Receipt{internal List<EnergyRewardQuote> Rewards=new();internal DateTimeOffset Created;internal string State="",Code="";}
}
