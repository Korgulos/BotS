using Protos;
using System.Globalization;
namespace SwgohInspector;
// Read typed, already-decoded results only. All loops and strings are bounded.
internal static class TerritoryReader
{
 private static readonly Dictionary<string,string> Names=new(StringComparer.Ordinal);
 private static DateTime namesUntil;
 internal static void RememberGuild(GetGuildResponse response)
 {
  Names.Clear();namesUntil=DateTime.UtcNow.AddMinutes(30);var members=response.Guild?._member;
  for(int i=0;i<Math.Min(members?.Count??0,100);i++){var m=members![i];if(m!=null&&!string.IsNullOrEmpty(m.PlayerId))Names[m.PlayerId]=Text(m.PlayerName);}
 }
 private sealed class Context
 {
  private readonly Dictionary<string,string> labels=new(StringComparer.Ordinal);
  internal int Remaining=5000;
  internal string Member(string? id)
  {
   if(string.IsNullOrEmpty(id))return "—";
   if(DateTime.UtcNow<=namesUntil&&Names.TryGetValue(id,out var name)&&name.Length>0)return name;
   if(!labels.TryGetValue(id,out var label)){label="Član "+(labels.Count+1);if(labels.Count<500)labels[id]=label;else return "Član (izvan limita)";}return label;
  }
  internal object Rows<T>(int count,Func<int,T?> get,Func<T,object> project,int cap) where T:class
  {var items=new List<object>();for(int i=0;i<Math.Min(count,cap)&&Remaining>0;i++){Remaining--;var item=get(i);if(item!=null)items.Add(project(item));}return new {count,items,truncated=items.Count<count};}
  internal object Stats(int count,Func<int,TerritoryMapStat?> get)=>Rows(count,get,s=>new {statId=Code(s.MapStatId),players=Rows(s._playerStat?.Count??0,i=>s._playerStat![i],p=>new {memberKey=TerritoryCapture.Key(p.MemberId),member=Member(p.MemberId),score=Num(p.Score),covert=Rows(p._covertZoneResult?.Count??0,i=>p._covertZoneResult![i],c=>new {zone=Code(c.CovertZoneId),result=c.Result.ToString()},30)},100)},256);
  private object? Zone(TerritoryZoneStatus? z)=>z==null?null:new {zone=Code(z.ZoneId),state=z.ZoneState.ToString(),score=Num(z.Score),command=z.CommandState.ToString(),hasCommandMessage=!string.IsNullOrEmpty(z.CommandMessage)};
  internal object Battle(TerritoryBattleStatus b)=>new {
   battleKey=TerritoryCapture.Key(b.InstanceId),definition=Code(b.DefinitionId),round=b.CurrentRound,roundEnd=Num(b.CurrentRoundEndTime),selected=b.Selected,completedEarly=b.MapCompletedEarly,
   conflict=Rows(b._conflictZoneStatus?.Count??0,i=>b._conflictZoneStatus![i],z=>new {status=Zone(z.ZoneStatus)},100),
   strikes=Rows(b._strikeZoneStatus?.Count??0,i=>b._strikeZoneStatus![i],z=>new {status=Zone(z.ZoneStatus),participants=z.PlayersParticipated},100),
   covert=Rows(b._covertZoneStatus?.Count??0,i=>b._covertZoneStatus![i],z=>new {status=Zone(z.ZoneStatus),participants=z.PlayersParticipated,successes=z.SuccessfulAttempts},100),
   recon=Rows(b._reconZoneStatus?.Count??0,i=>b._reconZoneStatus![i],z=>new {status=Zone(z.ZoneStatus),platoons=Rows(z._platoon?.Count??0,i=>z._platoon![i],p=>new {definition=Code(p.Id),squads=Rows(p._squad?.Count??0,i=>p._squad![i],s=>new {definition=Code(s.Id),units=Rows(s._unit?.Count??0,i=>s._unit![i],u=>new {definition=Code(u.UnitIdentifier),level=u.Level,tier=u.Tier.ToString(),relic=u.UnitRelicTier.ToString(),filled=!string.IsNullOrEmpty(u.MemberId),member=Member(u.MemberId)},30)},10)},10)},100),
   player=new {zones=Rows(b.PlayerStatus?._zoneStatus?.Count??0,i=>b.PlayerStatus!._zoneStatus![i],z=>new {zone=Code(z.ZoneId),attempts=z.Attempt},100),unitCount=b.PlayerStatus?._unitStatus?.Count??0,datacronCount=b.PlayerStatus?._datacronStatus?.Count??0},
   stats=Stats(b._currentStat?.Count??0,i=>b._currentStat![i])
  };
 }
 internal static object GuildBattles(GetGuildResponse response)
 {var c=new Context();var list=response.Guild?._territoryBattleStatus;return c.Rows(list?.Count??0,i=>list![i],c.Battle,10);}
 internal static object Statuses(GetTerritoryMapStatusesResponse response)
 {
  var c=new Context();return new {kind="territoryStatuses",available=true,
   battles=c.Rows(response._territoryBattleStatus?.Count??0,i=>response._territoryBattleStatus![i],c.Battle,10),
   results=c.Rows(response._territoryBattleResult?.Count??0,i=>response._territoryBattleResult![i],r=>new {battleKey=TerritoryCapture.Key(r.InstanceId),definition=Code(r.DefinitionId),start=Num(r.StartTime),end=Num(r.EndTime),stars=Num(r.TotalStars),stats=c.Stats(r._finalStat?.Count??0,i=>r._finalStat![i])},10),
   otherSections=new {warCount=response._territoryWarStatus?.Count??0,tournamentCount=response._territoryTournamentEventStatus?.Count??0},remainingBudget=c.Remaining};
 }
 internal static object MapStats(GetMapStatsResponse response)
 {
  var c=new Context{Remaining=12000};var phases=response.Context?._territoryBattlePhaseStats;
  return new {kind="territoryStats",available=true,stats=c.Stats(response._currentStat?.Count??0,i=>response._currentStat![i]),
   phases=c.Rows(phases?.Count??0,i=>phases![i],p=>new {missions=p.AvailableMissionCount,waves=p.AvailableCombatWaves,covert=p._covertMissionIds?.Count??0},20),remainingBudget=c.Remaining};
 }
 internal static object MapStatsParameters(GetMapStatsRequest request,string battleKey)
 {
  string statId=Code(request.MapStatId);
  return new {battleKey,eventType=(int)request.EventType,statId=statId=="[unavailable]"?null:statId};
 }
 private static string Num(long value)=>value.ToString(CultureInfo.InvariantCulture);
 private static string Text(string? value){string clean=new((value??"").Where(c=>!char.IsControl(c)).ToArray());return clean.Length>120?clean[..120]:clean;}
 private static string Code(string? value)=>string.IsNullOrEmpty(value)?"":System.Text.RegularExpressions.Regex.IsMatch(value,@"^[A-Za-z0-9_:./-]{1,160}$")?value:"[unavailable]";
}
