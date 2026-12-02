using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
namespace SwgohInspector;
internal sealed class InboxReward
{
 public string Type {get;set;}="";public string Definition {get;set;}="";public int Quantity {get;set;}
}
internal sealed class InboxClaimQuote
{
 [JsonIgnore] public string InternalId {get;set;}="";
 public string Reference {get;set;}="";public string Type {get;set;}="";public string SubjectKey {get;set;}="";
 public long Starts {get;set;}public long Expires {get;set;}public bool Special {get;set;}
 public string SpecialReason {get;set;}="";
 public List<InboxReward> Rewards {get;set;}=new();
 internal string Fingerprint()=>JsonSerializer.Serialize(new {InternalId,Type,SubjectKey,Starts,Expires,Special,rewards=Rewards.OrderBy(x=>x.Type,StringComparer.Ordinal).ThenBy(x=>x.Definition,StringComparer.Ordinal).ThenBy(x=>x.Quantity).ToArray()});
}
internal sealed class InboxClaimSendException:Exception
{
 internal string Stage {get;} internal string CauseType {get;}
 internal InboxClaimSendException(string stage,Exception cause):base("Inbox send failed",cause){Stage=stage;CauseType=cause.GetType().Name;}
}
internal interface IInboxClaimGateway
{
 InboxClaimQuote Read(string reference);
 void Send(InboxClaimQuote quote,Action success,Action<string> failure);
}
internal sealed class InboxClaimCoordinator
{
 private readonly IInboxClaimGateway gateway;private readonly Func<DateTimeOffset> clock;
 private string? token;private InboxClaimQuote? prepared;private DateTimeOffset expires;
 private readonly Dictionary<string,Receipt> receipts=new();private Receipt? active;
 internal event Action<InboxClaimQuote>? Succeeded;
 internal InboxClaimCoordinator(IInboxClaimGateway gateway,Func<DateTimeOffset>? clock=null){this.gateway=gateway;this.clock=clock??(()=>DateTimeOffset.UtcNow);}
 internal static string NormalizeMessageType(string type)=>type.Replace("_", "") switch {"RANKREWARDS"=>"RANKREWARD",var value=>value};
 internal static void Validate(InboxClaimQuote q,long now)
 {
  bool supported=q.Type is "RANKREWARD" or "TERRITORYTOURNAMENTDAILYRANKREWARD"
   ||q.Type=="TERRITORYTOURNAMENTMATCHREWARD"&&q.SubjectKey=="TERRITORYTOURNAMENT_REWARD_NO_CHANGE_FIRST_SUBJECT_KEY"
   ||q.Type=="PARAMETERIZED"&&q.SubjectKey=="RAID_REWARD_SUBJECT_KEY"
   ||q.Type=="GUILDRANKEDREWARD"&&q.SubjectKey=="GUILD_CHALLENGE_REWARD_SUBJECT_KEY"
   ||q.Type=="TERRITORYWARCOMPLETEREWARD"&&q.SubjectKey=="TERRITORY_WAR_SECOND_PLACE_SUBJECT_KEY";
  if(!supported)throw new InvalidOperationException("Claim nije podržan za ovaj tip i naslov nagrade.");
  if(q.Special)throw new InvalidOperationException("Poruka zahteva poseban tok. Oznake igre: "+q.SpecialReason+". Claim nije poslat.");
  if(string.IsNullOrEmpty(q.InternalId))throw new InvalidOperationException("Poruka nema potvrđen interni identifikator. Claim nije poslat.");
  if(q.Rewards.Count==0||q.Rewards.Count>32)throw new InvalidOperationException("Broj potvrđenih priloga nije podržan: "+q.Rewards.Count+". Claim nije poslat.");
  if(q.Starts>now||q.Expires<=now)throw new InvalidOperationException("Poruka nije aktivna ili je istekla.");
  foreach(var reward in q.Rewards)if(reward.Quantity<=0||reward.Type is not ("CURRENCY" or "MATERIAL" or "EQUIPMENT")||string.IsNullOrEmpty(reward.Definition))throw new InvalidOperationException("Prilog nije podržan ili količina nije potvrđena.");
 }
 private bool Busy=>active!=null&&(active.State=="sending"||active.State=="uncertain");
 internal object Prepare(string reference)
 {
  if(Busy)throw new InvalidOperationException("Prethodni Claim još nema konačan rezultat. Ne ponavljaj zahtev.");
  var quote=gateway.Read(reference);Validate(quote,clock().ToUnixTimeSeconds());
  if(receipts.Values.Any(x=>x.Quote.InternalId==quote.InternalId&&x.State=="succeeded"))throw new InvalidOperationException("Ova poruka je već preuzeta u ovoj sesiji.");
  prepared=quote;token=Convert.ToHexString(RandomNumberGenerator.GetBytes(24));expires=clock().AddSeconds(30);
  return new {token,expiresAt=expires.ToString("O"),quote=PublicQuote(quote),requiresConfirmation=true};
 }
 internal object Commit(string supplied,bool confirmed)
 {
  if(!confirmed)throw new InvalidOperationException("Potvrdi preuzimanje jedne poruke.");
  if(receipts.TryGetValue(supplied,out var previous))return View(previous);
  if(prepared==null||token!=supplied||clock()>expires)throw new InvalidOperationException("Potvrda je istekla ili nije važeća.");
  var quote=prepared;prepared=null;token=null;
  if(Busy)throw new InvalidOperationException("Claim je već u toku.");
  var current=gateway.Read(quote.Reference);Validate(current,clock().ToUnixTimeSeconds());
  if(current.Fingerprint()!=quote.Fingerprint())throw new InvalidOperationException("Poruka ili njeni prilozi su promenjeni; Claim nije poslat.");
  var receipt=new Receipt {Quote=current,Created=clock(),State="sending"};active=receipt;
  if(receipts.Count>=32){var old=receipts.FirstOrDefault(x=>x.Value!=active&&x.Value.State is "succeeded" or "failed");if(old.Key!=null)receipts.Remove(old.Key);}
  receipts[supplied]=receipt;
  try{gateway.Send(current,()=>{bool first=receipt.State!="succeeded";receipt.State="succeeded";receipt.Code="OK";if(first)try{Succeeded?.Invoke(current);}catch{}},code=>{receipt.State="failed";receipt.Code=code;});}
  catch(Exception error){receipt.State="uncertain";receipt.Code=error is InboxClaimSendException sendError?"SEND_EXCEPTION_"+sendError.Stage+"_"+sendError.CauseType:"SEND_EXCEPTION_"+error.GetType().Name;}
  return View(receipt);
 }
 internal object Status(string supplied)
 {
  if(!receipts.TryGetValue(supplied,out var r))return new {state="notSent",code="NO_RECORDED_CLAIM"};
  if(r.State=="sending"&&clock()-r.Created>TimeSpan.FromSeconds(45)){r.State="uncertain";r.Code="RESULT_TIMEOUT";}
  return View(r);
 }
 private static object PublicQuote(InboxClaimQuote q)=>new {reference=q.Reference,type=q.Type,subjectKey=q.SubjectKey,starts=q.Starts.ToString(),expires=q.Expires.ToString(),rewards=q.Rewards.Select(x=>new {type=x.Type,definition=x.Definition,quantity=x.Quantity}).ToArray()};
 private static object View(Receipt r)=>new {state=r.State,code=r.Code,quote=PublicQuote(r.Quote)};
 private sealed class Receipt{internal InboxClaimQuote Quote=new();internal DateTimeOffset Created;internal string State="",Code="";}
}
