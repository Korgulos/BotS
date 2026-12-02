using Protos;
using System.Globalization;
namespace SwgohInspector;
internal static class InboxListReader
{
 internal static object Read(Inbox? inbox,Func<InboxMessage,string?>? reference=null)
 {
  var source=inbox?._message;int count=source?.Count??0,budget=512;var messages=new List<object>();
  for(int i=0;i<Math.Min(count,100);i++)
  {
   var message=source![i];if(message==null)continue;
   var attachments=new List<object>();var native=message._attachment;int attachmentCount=native?.Count??0;
   for(int j=0;j<Math.Min(attachmentCount,32)&&budget>0;j++,budget--)
   {
    var item=native![j];if(item==null)continue;
    attachments.Add(new {type=item.Type.ToString(),definition=Code(item.Id),minQuantity=item.MinQuantity,maxQuantity=item.MaxQuantity,rarity=item.Rarity.ToString()});
   }
   messages.Add(new {claimReference=reference?.Invoke(message),number=i+1,type=message.Type.ToString(),subjectKey=Code(message.SubjectKey),messageKey=Code(message.MessageKey),
    hasDynamicSubject=!string.IsNullOrEmpty(message.SubjectValue),hasDynamicText=!string.IsNullOrEmpty(message.MessageValue),
    starts=Number(message.StartTime),expires=Number(message.ExpireTime),fromSupport=message.FromSupport,
    attachmentCount,attachments,attachmentsTruncated=attachments.Count<attachmentCount,modCount=message._statMod?.Count??0,
    hasEntitlement=message.ClaimableEntitlement!=null,hasCoupon=message.StoreCoupon!=null,
    hasActionLink=message.ActionLink!=null,customButtonKey=Code(message.CustomButtonKey)});
  }
  return new {kind="inboxList",available=inbox!=null,messageCount=count,messages,truncated=count>100||budget==0};
 }
 private static string Number(long value)=>value.ToString(CultureInfo.InvariantCulture);
 private static string Code(string? value)=>string.IsNullOrEmpty(value)?"":System.Text.RegularExpressions.Regex.IsMatch(value,@"^[A-Za-z0-9_:./-]{1,160}$")?value:"[unavailable]";
}
internal sealed class InboxSnapshot
{
 private object? inbox;private DateTime? observed;private int updates;
 private readonly Dictionary<string,string> references=new(StringComparer.Ordinal);
 internal object Capture(Inbox? source,DateTime now)
 {
  references.Clear();
  string? Register(InboxMessage message){if(string.IsNullOrEmpty(message.Id))return null;var token=Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));references[token]=message.Id;return token;}
  var projection=InboxListReader.Read(source,Register);Observe(projection,now);return projection;
 }
 internal Dictionary<string,System.Text.Json.Nodes.JsonObject> CopyById()
 {
  var result=new Dictionary<string,System.Text.Json.Nodes.JsonObject>(StringComparer.Ordinal);if(inbox==null)return result;
  var json=System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(inbox));
  foreach(var m in json?["messages"]?.AsArray()??new System.Text.Json.Nodes.JsonArray())
  {var reference=m?["claimReference"]?.GetValue<string>();if(reference!=null&&references.TryGetValue(reference,out var id)&&m is System.Text.Json.Nodes.JsonObject row)result[id]=System.Text.Json.Nodes.JsonNode.Parse(row.ToJsonString())!.AsObject();}
  return result;
 }
 internal void CaptureLive(List<(string Id,System.Text.Json.Nodes.JsonObject Row)> rows,DateTime now)
 {
  var old=references.ToDictionary(x=>x.Value,x=>x.Key,StringComparer.Ordinal);var next=new Dictionary<string,string>(StringComparer.Ordinal);var messages=new System.Text.Json.Nodes.JsonArray();int number=0;
  foreach(var (id,row) in rows){var reference=old.GetValueOrDefault(id)??Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));next[reference]=id;row["claimReference"]=reference;row["number"]=++number;messages.Add(row);}
  var projection=new System.Text.Json.Nodes.JsonObject{["kind"]="inboxList",["available"]=true,["messageCount"]=messages.Count,["messages"]=messages,["truncated"]=false};
  if(inbox!=null&&System.Text.Json.JsonSerializer.Serialize(inbox)==projection.ToJsonString())return;
  references.Clear();foreach(var pair in next)references[pair.Key]=pair.Value;
  Observe(System.Text.Json.JsonSerializer.SerializeToElement(projection),now);
 }
 internal string Resolve(string reference)=>references.TryGetValue(reference,out var id)?id:throw new InvalidOperationException("Poruka više nije u ovom snimku. Ponovo učitaj inbox.");
 internal void ValidateClaimPreview(string reference,InboxClaimQuote quote)
 {
  if(inbox==null)throw new InvalidOperationException("Inbox snimak nije dostupan.");
  var data=System.Text.Json.JsonSerializer.SerializeToElement(inbox);
  foreach(var message in data.GetProperty("messages").EnumerateArray())
  {
   if(message.GetProperty("claimReference").GetString()!=reference)continue;
   if((message.TryGetProperty("hasUnverifiedLiveDetails",out var unverified)&&unverified.GetBoolean())||message.GetProperty("hasEntitlement").GetBoolean()||message.GetProperty("hasCoupon").GetBoolean()||message.GetProperty("hasActionLink").GetBoolean()||message.GetProperty("modCount").GetInt32()>0||message.GetProperty("attachmentsTruncated").GetBoolean()||!string.IsNullOrEmpty(message.GetProperty("customButtonKey").GetString()))throw new InvalidOperationException("Poruka zahteva poseban tok; običan Claim je blokiran.");
   var expected=new List<string>();
   foreach(var reward in message.GetProperty("attachments").EnumerateArray())
   {
    int quantity=reward.GetProperty("minQuantity").GetInt32();if(quantity!=reward.GetProperty("maxQuantity").GetInt32())throw new InvalidOperationException("Količina priloga nije fiksna.");
    expected.Add(reward.GetProperty("type").GetString()+"|"+reward.GetProperty("definition").GetString()+"|"+quantity.ToString(System.Globalization.CultureInfo.InvariantCulture));
   }
   var actual=quote.Rewards.Select(x=>x.Type+"|"+x.Definition+"|"+x.Quantity.ToString(System.Globalization.CultureInfo.InvariantCulture)).OrderBy(x=>x,StringComparer.Ordinal);
   var differences=new List<string>();
   void Compare(string label,string? before,string? current){if(before!=current)differences.Add(label+": snimak="+before+", igra="+current);}
   Compare("Tip",message.GetProperty("type").GetString(),quote.Type);
   // Only static keys, resource definitions and numeric values belong in diagnostics.
   Compare("SubjectKey",message.GetProperty("subjectKey").GetString(),SafeCode(quote.SubjectKey));
   Compare("Početak",message.GetProperty("starts").GetString(),quote.Starts.ToString(CultureInfo.InvariantCulture));
   Compare("Ističe",message.GetProperty("expires").GetString(),quote.Expires.ToString(CultureInfo.InvariantCulture));
   Compare("Broj priloga",message.GetProperty("attachmentCount").GetInt32().ToString(CultureInfo.InvariantCulture),quote.Rewards.Count.ToString(CultureInfo.InvariantCulture));
   if(!expected.OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(actual))
   {
    differences.Add("Prilozi snimka: "+string.Join("; ",expected));
    differences.Add("Prilozi igre: "+string.Join("; ",quote.Rewards.Select(x=>SafeCode(x.Type)+"|"+SafeCode(x.Definition)+"|"+x.Quantity.ToString(CultureInfo.InvariantCulture))));
   }
   if(differences.Count>0)throw new InvalidOperationException("Poruka ili prilozi se razlikuju od snimka. Claim nije poslat. "+string.Join(" / ",differences));
   return;
  }
  throw new InvalidOperationException("Poruka nije pronađena u snimku.");
 }
 private static string SafeCode(string? value)=>value!=null&&System.Text.RegularExpressions.Regex.IsMatch(value,@"^[A-Za-z0-9_:./-]{1,160}$")?value:"[unavailable]";
 internal void RemoveClaimed(string id)
 {
  var removed=references.Where(x=>x.Value==id).Select(x=>x.Key).ToHashSet();foreach(var key in removed)references.Remove(key);
  if(inbox==null||removed.Count==0)return;
  var json=System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(inbox))!;
  var messages=json["messages"]!.AsArray();int count=0;
  for(int i=messages.Count-1;i>=0;i--)if(removed.Contains(messages[i]?["claimReference"]?.GetValue<string>()??"")){messages.RemoveAt(i);count++;}
  json["messageCount"]=Math.Max(0,json["messageCount"]!.GetValue<int>()-count);inbox=System.Text.Json.JsonSerializer.SerializeToElement(json);
 }
 internal void Observe(object projection,DateTime now){inbox=projection;observed=now;updates=0;}
 internal void NoteUpdate(){if(inbox!=null&&updates<int.MaxValue)updates++;}
 internal object View()=>new {captured=inbox!=null,observedAt=observed?.ToString("O"),observedUpdates=updates,source="PlayerRpc.GetInitialData.Inbox.Message",inbox};
}
