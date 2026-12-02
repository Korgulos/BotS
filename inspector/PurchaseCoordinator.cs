using System.Security.Cryptography;
namespace SwgohInspector;
internal sealed class PurchaseQuote
{
 public string Shop {get;set;}="";public string ItemId {get;set;}="";public string Reward {get;set;}="";public int Quantity {get;set;}
 public string Currency {get;set;}="";public int Price {get;set;}public int Balance {get;set;}public long Refresh {get;set;}
 public long Starts {get;set;}public long Ends {get;set;}public bool Purchased {get;set;}public bool Locked {get;set;}
 internal string Fingerprint()=>System.Text.Json.JsonSerializer.Serialize(new {Shop,ItemId,Reward,Quantity,Currency,Price,Refresh,Starts,Ends});
}
internal interface IShipmentGateway
{
 PurchaseQuote Read(string shop,string itemId);
 void Send(PurchaseQuote quote,Action success,Action<string> failure,Action retry);
}
internal sealed class PurchaseCoordinator
{
 internal event Action<PurchaseQuote>? Succeeded;
 private readonly IShipmentGateway gateway;private readonly Func<DateTimeOffset> clock;
 private PurchaseQuote? prepared;private string? token;private DateTimeOffset expires;
 private readonly Dictionary<string,Attempt> attempts=new();private Attempt? active;
 internal PurchaseCoordinator(IShipmentGateway gateway,Func<DateTimeOffset>? clock=null){this.gateway=gateway;this.clock=clock??(()=>DateTimeOffset.UtcNow);}
 internal static readonly HashSet<string> AllowedCurrencies=new(StringComparer.Ordinal){"CONQUEST_CURRENCY","DARK_SIDE_CURRENCY","DATACRON_CURRENCY","EPISODE_CURRENCY","ERA_CURRENCY","ERA_UPGRADE_CURRENCY","FORCE_POINT","FREE","GALACTIC_BUNDLE_CURRENCY","GALACTIC_CHALLENGE_CURRENCY","GL_EVENT_CURRENCY","GRIND","GRIND_TICKET","GUILD_BANK_CURRENCY","GUILD_CURRENCY","GUILD_RAID_CURRENCY_01","GUILD_RAID_CURRENCY_02","GUILD_RAID_CURRENCY_03","GUILD_RAID_CURRENCY_04","GUILD_RAID_CURRENCY_05","GUILD_RAID_CURRENCY_06","GUILD_RAID_CURRENCY_07","GUILD_RAID_CURRENCY_08","GUILD_RAID_CURRENCY_09","GUILD_RAID_CURRENCY_10","GUILD_RAID_CURRENCY_11","GUILD_RAID_CURRENCY_12","IGC_EVENT_KEYCARD","LIGHT_SIDE_CURRENCY","MOD_REROLL_CURRENCY","PVP_CURRENCY","PVP_SHIP_CURRENCY","RAID_REWARD_CURRENCY_01","RAID_REWARD_CURRENCY_02","RAID_REWARD_CURRENCY_03","RAID_REWARD_CURRENCY_04","SEASONS_CURRENCY","SHARD_CURRENCY","SHIP_GRIND","SOCIAL","TERRITORY_BATTLE_CURRENCY","TERRITORY_BATTLE_CURRENCY_02","TERRITORY_BATTLE_CURRENCY_03","WAR_SHIP_CURRENCY","XP_EVENT_KEYCARD"};
 private void Validate(PurchaseQuote q)
 {
  if(!AllowedCurrencies.Contains(q.Currency))throw new InvalidOperationException("Valuta nije dozvoljena. Crystals i pravi novac su zabranjeni.");
  if(q.Purchased||q.Locked)throw new InvalidOperationException("Ponuda je kupljena ili zaključana.");
  if(q.Price<=0||q.Quantity<=0||string.IsNullOrEmpty(q.Reward))throw new InvalidOperationException("Cena ili predmet nisu potvrđeni.");
  if(q.Balance<q.Price)throw new InvalidOperationException("Nema dovoljno valute.");
  long now=clock().ToUnixTimeSeconds();
  if(q.Refresh<=now||q.Ends>0&&q.Ends<=now||q.Starts>now)throw new InvalidOperationException("Ponuda je istekla, još nije počela ili zahteva osvežavanje.");
 }
 private bool Busy=>active!=null&&(active.State=="sending"||active.State=="uncertain");
 internal object Prepare(string shop,string id,string expectedReward,int expectedQuantity,string expectedCurrency,int expectedPrice)
 {
  if(Busy)throw new InvalidOperationException("Prethodna kupovina još nema konačan rezultat. Ne ponavljaj zahtev.");
  var quote=gateway.Read(shop,id);Validate(quote);
  if(quote.Shop!=shop||quote.ItemId!=id||quote.Reward!=expectedReward||quote.Quantity!=expectedQuantity||quote.Currency!=expectedCurrency||quote.Price!=expectedPrice)
   throw new InvalidOperationException("Ponuda se promenila. Proveri novu listu i cenu.");
  prepared=quote;token=Convert.ToHexString(RandomNumberGenerator.GetBytes(24));expires=clock().AddSeconds(30);
  return new {token,expiresAt=expires.ToString("O"),quote=new {shop=quote.Shop,itemId=quote.ItemId,reward=quote.Reward,quantity=quote.Quantity,currency=quote.Currency,price=quote.Price,balance=quote.Balance,balanceAfter=(long)quote.Balance-quote.Price},requiresConfirmation=true};
 }
 internal object Commit(string supplied,bool confirmed)
 {
  if(!confirmed)throw new InvalidOperationException("Je potrebno potvrditi tačno jednu kupovinu.");
  if(attempts.TryGetValue(supplied,out var previous))return View(previous);
  if(token==null||prepared==null||supplied!=token||clock()>expires)throw new InvalidOperationException("Potvrda je istekla ili nije važeća. Ponovo proveri ponudu.");
  var quote=prepared;token=null;prepared=null; // Consume before any call that can send or throw.
  if(Busy)throw new InvalidOperationException("Druga kupovina je u toku.");
  var current=gateway.Read(quote.Shop,quote.ItemId);Validate(current);
  if(quote.Fingerprint()!=current.Fingerprint())throw new InvalidOperationException("Cena ili ponuda su promenjeni; kupovina nije poslata.");
  var attempt=new Attempt {Token=supplied,Quote=current,Created=clock(),State="sending"};active=attempt;
  if(attempts.Count>=32){var old=attempts.FirstOrDefault(x=>x.Value!=active&&x.Value.State is "succeeded" or "failed");if(old.Key!=null)attempts.Remove(old.Key);}
  attempts[supplied]=attempt;
  try{gateway.Send(current,()=>{bool first=attempt.State!="succeeded";attempt.State="succeeded";attempt.Code="OK";if(first)try{Succeeded?.Invoke(current);}catch{/* Receipt remains successful if a display subscriber fails. */}},code=>{attempt.State="failed";attempt.Code=code;},()=>{attempt.State="uncertain";attempt.Code="GAME_RETRY_REQUESTED";});}
  catch{attempt.State="uncertain";attempt.Code="SEND_EXCEPTION";}
  return View(attempt);
 }
 internal object Status(string supplied)
 {
  if(!attempts.TryGetValue(supplied,out var attempt))return new {state="notSent",code="NO_RECORDED_SEND"};
  if(attempt.State=="sending"&&clock()-attempt.Created>TimeSpan.FromSeconds(45)){attempt.State="uncertain";attempt.Code="RESULT_TIMEOUT";}
  return View(attempt);
 }
 private static object View(Attempt a)=>new {state=a.State,code=a.Code,shop=a.Quote.Shop,itemId=a.Quote.ItemId,reward=a.Quote.Reward,quantity=a.Quote.Quantity,currency=a.Quote.Currency,price=a.Quote.Price};
 private sealed class Attempt{internal string Token="",State="",Code="";internal PurchaseQuote Quote=new();internal DateTimeOffset Created;}
}
