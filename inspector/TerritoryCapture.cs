using System.Text.Json;using System.Text.Json.Nodes;using System.Security.Cryptography;using System.Text;using Protos;
namespace SwgohInspector;
internal static class TerritoryCapture
{
 private static JsonNode? roster;private static string? rosterAt;
 private static readonly Dictionary<string,JsonObject> Runs=new(StringComparer.Ordinal);
 internal static string Key(string? id)=>string.IsNullOrEmpty(id)?"":Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("swgoh-territory:"+id))).ToLowerInvariant()[..32];
 private static JsonNode? Node(object value)=>JsonSerializer.SerializeToNode(value);
 private static JsonNode? Copy(JsonNode? n)=>n==null?null:JsonNode.Parse(n.ToJsonString());
 internal static void Guild(GetGuildResponse response,object projection)
 {
  var g=Node(projection);if(response.Guild==null)return;roster=Copy(g?["members"]);rosterAt=DateTime.UtcNow.ToString("O");
  foreach(var b in (g?["territoryBattles"]?["items"] as JsonArray)??new JsonArray())if(b is JsonObject o)Status(o);
 }
 private static void Status(JsonObject b,bool ended=false)
 {
  var key=b["battleKey"]?.GetValue<string>();if(string.IsNullOrEmpty(key))return;
  if(!Runs.TryGetValue(key,out var run)){run=new JsonObject{["battleKey"]=key};Runs[key]=run;}
  run["definition"]=Copy(b["definition"]);run["currentRound"]=ended?6:Copy(b["round"]);run["roundEnd"]=Copy(b["roundEnd"]);run["statusObservedAt"]=DateTime.UtcNow.ToString("O");run["ended"]=ended;
  var zones=new JsonArray();foreach(var kind in new[]{"conflict","strikes","covert","recon"})foreach(var z in (b[kind]?["items"] as JsonArray)??new JsonArray())if(z is JsonObject entry)zones.Add(new JsonObject{["kind"]=kind,["status"]=Copy(entry["status"]),["participants"]=Copy(entry["participants"]),["successes"]=Copy(entry["successes"])});run["zones"]=zones;
  if(ended&&b["stats"]!=null){run["stats"]=Copy(b["stats"]);run["statsObservedAt"]=DateTime.UtcNow.ToString("O");run["statsRound"]=6;run["statsFinal"]=true;}
  while(Runs.Count>8)Runs.Remove(Runs.FirstOrDefault(x=>x.Value["ended"]?.GetValue<bool>()==true).Key??Runs.Keys.First());
 }
 internal static void Statuses(object projection)
 {
  var p=Node(projection);foreach(var b in (p?["battles"]?["items"] as JsonArray)??new JsonArray())if(b is JsonObject o)Status(o);
  foreach(var b in (p?["results"]?["items"] as JsonArray)??new JsonArray())if(b is JsonObject o)Status(o,true);
 }
 internal static void Stats(GetMapStatsRequest? request,object projection)
 {
  string key=Key(request?.TerritoryMapId);if(key.Length==0||!Runs.TryGetValue(key,out var run))return;
  var p=Node(projection);run["stats"]=Copy(p?["stats"]);run["phases"]=Copy(p?["phases"]);run["statsObservedAt"]=DateTime.UtcNow.ToString("O");run["statsRound"]=Copy(run["currentRound"]);run["statsFinal"]=run["ended"]?.GetValue<bool>()??false;
 }
 internal static object View()=>new {available=roster!=null,observedAt=LatestTime(),rosterObservedAt=rosterAt,members=Copy(roster),runs=Runs.Values.Select(r=>Copy(r)).ToArray()};
 private static string? LatestTime()=>Runs.Values.SelectMany(r=>new[]{r["statusObservedAt"]?.GetValue<string>(),r["statsObservedAt"]?.GetValue<string>(),rosterAt}).Where(x=>x!=null).OrderByDescending(x=>x,StringComparer.Ordinal).FirstOrDefault()??rosterAt;
}
