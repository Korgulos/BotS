using Protos;
using System.Globalization;
namespace SwgohInspector;
// Explicit projections only. Never serialize native request/response graphs or envelopes.
internal sealed class BattleReader
{
 private int unitsLeft=128,statsLeft=512;
 private bool limited;
 private readonly Dictionary<string,string> aliases=new(StringComparer.Ordinal);
 private string? Alias(string? id)
 {
  if(string.IsNullOrEmpty(id))return null;
  if(aliases.TryGetValue(id,out var name))return name;
  if(aliases.Count>=512){limited=true;return "Jedinica van limita";}
  return aliases[id]="Jedinica "+(aliases.Count+1);
 }
 internal static object Start(BattleStartRequest? request,BattleStartResponse? response)
 {
  var r=new BattleReader();
  var req=request==null?null:new {type=request.Type.ToString(),mission=Mission(request.CampaignMissionIdentifier),
   hasEvent=!string.IsNullOrEmpty(request.EventId),hasInstance=!string.IsNullOrEmpty(request.InstanceId),hasOpponent=!string.IsNullOrEmpty(request.OpponentId),
   hasZone=!string.IsNullOrEmpty(request.ZoneId),hasTournamentMatch=!string.IsNullOrEmpty(request.TournamentMatchId),hasSupport=!string.IsNullOrEmpty(request.BattleSupportChosen),
   knownCommandState=request.KnownCommandState.ToString(),raidModifierIndex=request.RaidModifierIndex,
   playerDatacronTelemetryCount=request._playerDatacronTelemetry?.Count??0,opponentDatacronTelemetryCount=request._opponentDatacronTelemetry?.Count??0,
   squad=r.Squad(request.PlayerSquad)};
  var res=response==null?null:new {battleData=r.Data(response.BattleData),deltas=Deltas(response._inventoryDelta),
   sections=new {player=response.Player!=null,territoryWar=response.TerritoryWarStatus!=null,tournament=response.TournamentMatchStatus!=null}};
  return new {kind="battle",phase="start",requestAvailable=request!=null,responseAvailable=response!=null,request=req,response=res,truncated=r.limited};
 }
 internal static object Finish(BattleFinishRequest? request,BattleFinishResponse? response)
 {
  var r=new BattleReader();
  var req=request==null?null:new {type=request.Type.ToString(),outcome=request.BattleOutcome.ToString(),timedOut=request.BattleTimedOut,
   crashRecovery=request.AppCrashRecovery,submitResults=request.SubmitResults,isEditor=request.IsEditor,
   state=r.State(request.BattleState),stats=Criteria(request.BattleStats),roundCount=request._battleRound?.Count??0,
   recordCount=request._battleRecord?.Count??0,records=r.Records(request),recordsTruncated=(request._battleRecord?.Count??0)>200,
   raidScoreCount=request._raidScore?.Count??0,raidScores=Scores(request),raidScoresTruncated=(request._raidScore?.Count??0)>32,progress=request.Progress.ToString()};
  var res=response==null?null:new {pvp=Rank(response.PvpStatus),deltas=Deltas(response._inventoryDelta),
   raid=response.RaidResult==null?null:new {outcome=response.RaidResult.Outcome.ToString(),duration=N(response.RaidResult.Duration),progress=response.RaidResult.Progress,guildRewardScore=N(response.RaidResult.GuildRewardScore)},
   updatedRosterUnits=response.UpdatedRoster?._unit?.Count??0,staminaCount=response._unitStamina?.Count??0,stamina=r.Stamina(response),staminaTruncated=(response._unitStamina?.Count??0)>64,
   sections=new {player=response.PlayerUpdate!=null,roster=response.UpdatedRoster!=null,raidStatus=response.RaidStatus!=null,
    guildInventory=response.GuildInventory!=null,guildProgress=response.GuildProgress!=null,war=response.WarStatus!=null,
    territoryBattle=response.TerritoryBattleStatus!=null,territoryWar=response.TerritoryWarStatus!=null,tournament=response.TournamentMatchStatus!=null,
    conquestNode=response.ConquestNodeStatus!=null,coliseumBoss=response.ColiseumBossStatus!=null}};
  return new {kind="battle",phase="finish",requestAvailable=request!=null,responseAvailable=response!=null,request=req,response=res,truncated=r.limited};
 }
 private static object? Mission(CampaignElementIdentifier? m)=>m==null?null:new {campaign=Code(m.CampaignId),map=Code(m.CampaignMapId),node=Code(m.CampaignNodeId),mission=Code(m.CampaignMissionId),difficulty=m.CampaignNodeDifficulty.ToString()};
 private object? Data(BattleData? data)
 {
  if(data==null)return null;
  var encounters=new List<object>();int count=data._battleEncounter?.Count??0;
  for(int i=0;i<Math.Min(count,16);i++)
  {
   var e=data._battleEncounter![i];if(e==null)continue;
   encounters.Add(new {number=i+1,score=N(e.CurrentEncounterScore),squad=Squad(e.Squad),state=States(e._unitState)});
  }
  var rewards=new List<object>();int rewardCount=data._completionReward?.Count??0;
  for(int i=0;i<Math.Min(rewardCount,64);i++){var x=data._completionReward![i];if(x!=null)rewards.Add(new {type=x.Type.ToString(),definition=Code(x.Id),min=x.MinQuantity,max=x.MaxQuantity,rarity=x.Rarity.ToString()});}
  if(count>16||rewardCount>64)limited=true;
  return new {battleSeed=data.BattleSeed,targetingSeed=data.TargetingSeed,encounterIndex=data.EncounterIndex,encounterCount=count,encounters,
   completionRewardCount=rewardCount,completionRewards=rewards,unitDefinitionCount=data._units?.Count??0,grantedAbilityCount=data._grantedAbility?.Count??0};
 }
 private object? Squad(Protos.Squad? squad)
 {
  if(squad==null)return null;
  var rows=new List<object>();int count=squad._cell?.Count??0;
  for(int i=0;i<Math.Min(count,12)&&unitsLeft>0;i++,unitsLeft--)
  {
   var c=squad._cell![i];if(c==null)continue;var b=c.UnitBattleStat;var stats=new List<object>();int statCount=b?.BattleStat?._stat?.Count??0;
   for(int j=0;j<Math.Min(statCount,64)&&statsLeft>0;j++,statsLeft--)
   {
    var x=b!.BattleStat!._stat![j];
    stats.Add(new {type=x.UnitStatId.ToString(),value=N(x.StatValueDecimal),unscaled=N(x.UnscaledDecimalValue),scalar=N(x.Scalar),uiOverride=N(x.UiDisplayOverrideValue)});
   }
   if(stats.Count<statCount)limited=true;
   rows.Add(new {slot=c.CellIndex,unit=Alias(c.UnitId??b?.UnitId),definition=Code(c.UnitDefId??b?.UnitDefId),role=c.SquadUnitType.ToString(),
    level=b?.Level,tier=b?.Tier.ToString(),relic=b?.UnitRelicTier.ToString(),eraLevel=b?.EraLevel,
    skillCount=b?._skill?.Count??0,modCount=b?._statMod?.Count??0,crewCount=c._crewBattleStat?.Count??0,
    stats,statCount,statsTruncated=stats.Count<statCount,state=UnitState(c.UnitState)});
  }
  if(rows.Count<count)limited=true;
  return new {type=squad.SquadType.ToString(),targeting=squad.TargetingTactic.ToString(),datacronPresent=squad.Datacron!=null,unitCount=count,units=rows,truncated=rows.Count<count};
 }
 private object? State(BattleState? s)=>s==null?null:new {encounterSequence=s.EncounterSequenceNumber,data=Data(s.BattleData),player=States(s._playerState),opponent=States(s._opponentState),playerSquad=States(s._playerSquadState)};
 private object States(Il2CppSystem.Collections.Generic.List<BattleUnitState>? source)
 {
  var rows=new List<object>();int count=source?.Count??0;
  for(int i=0;i<Math.Min(count,32)&&unitsLeft>0;i++,unitsLeft--){var x=source![i];if(x!=null)rows.Add(UnitState(x)!);}
  if(rows.Count<count)limited=true;
  return new {count,units=rows,truncated=rows.Count<count};
 }
 private object? UnitState(BattleUnitState? x)=>x==null?null:new {unit=Alias(x.UnitId),health=N(x.CurrentHealth),maxHealth=N(x.MaxHealth),shield=N(x.CurrentShield),maxShield=N(x.MaxShield),
  healthPercent=Numeric(x.HealthPercent),shieldPercent=Numeric(x.ShieldPercent),turnPercent=Numeric(x.TurnPercent),fled=x.HasFled,commander=x.IsCommander,deployed=x.IsDeployed,unscathed=x.IsUnscathed,
  overkill=x.OverkillItem,overkillDamage=N(x.OverkillDamage),abilityStateCount=x._abilityState?.Count??0};
 private object Records(BattleFinishRequest request)
 {
  var rows=new List<object>();var source=request._battleRecord;
  for(int i=0;i<Math.Min(source?.Count??0,200);i++)
  {
   var x=source![i];if(x==null)continue;var targets=new List<string?>();int count=x._targetUnitIds?.Count??0;
   for(int j=0;j<Math.Min(count,12);j++)targets.Add(Alias(x._targetUnitIds![j]));
   rows.Add(new {index=x.RecordIndex,type=x.RecordType.ToString(),timestamp=N(x.Timestamp),encounter=x.EncounterIndex,source=Alias(x.SourceUnitId),targets,targetCount=count,targetsTruncated=count>12,
    ability=Code(x.AbilityId),effect=Code(x.EffectId),damage=Numeric(x.DamageAmount),recovery=Numeric(x.RecoveryAmount),recoveryType=Code(x.RecoveryType),
    excessDamage=Numeric(x.ExcessDamageAmount),excessRecovery=Numeric(x.ExcessRecoveryAmount),crit=x.IsCrit,auto=x.AutoBattleOn});
  }
  return rows;
 }
 private static object Scores(BattleFinishRequest request)
 {
  var rows=new List<object>();for(int i=0;i<Math.Min(request._raidScore?.Count??0,32);i++){var x=request._raidScore![i];if(x!=null)rows.Add(new {encounter=i+1,score=x.RawEarnedScore});}return rows;
 }
 private object Stamina(BattleFinishResponse response)
 {
  var rows=new List<object>();for(int i=0;i<Math.Min(response._unitStamina?.Count??0,64);i++){var x=response._unitStamina![i];if(x!=null)rows.Add(new {unit=Alias(x.UnitId),remaining=x.RemainingStamina,lastRefresh=N(x.LastRefreshTime)});}return rows;
 }
 private static object? Criteria(BattleCriteriaStats? s)=>s==null?null:new {durationSeconds=s.BattleDurationInSeconds,turns=s.BattleTurnCount,squadSize=s.SquadSize,maxSquadSize=s.MaxSquadSize,
  reinforcements=s.PlayerReinforcementsDeployed,specialAbilities=s.PlayerSpecialAbilityCount,evasions=s.PlayerSuccessfulEvasions,critStreak=s.PlayerCritStreak,
  outOfTurnMoves=s.PlayerOutOfTurnMoves,turnMeterRemoved=N(s.PlayerTurnMeterRemoval),mostDefeatedPerTurn=s.PlayerMostEnemiesDefeatedPerTurn,mostDamagePerHit=s.PlayerMostDamagePerHit,
  damageToGroups=s._damageToStat?.Count??0,damageFromGroups=s._damageFromStat?.Count??0,healingGroups=s._healingFromStat?.Count??0,effectGroups=s._effectStat?.Count??0,abilityGroups=s._abilityStat?.Count??0,
  kills=KillStats(s),deaths=DeathStats(s),damage=DamageStats(s),healing=HealingStats(s)};
 private static object KillStats(BattleCriteriaStats s){var rows=new List<object>();for(int i=0;i<Math.Min(s._killStat?.Count??0,32);i++){var x=s._killStat![i];if(x!=null)rows.Add(new {category=Code(x.UnitCategory),value=N(x.KillCount)});}return new {count=s._killStat?.Count??0,items=rows};}
 private static object DeathStats(BattleCriteriaStats s){var rows=new List<object>();for(int i=0;i<Math.Min(s._deathStat?.Count??0,32);i++){var x=s._deathStat![i];if(x!=null)rows.Add(new {category=Code(x.UnitCategory),value=N(x.DeathCount)});}return new {count=s._deathStat?.Count??0,items=rows};}
 private static object DamageStats(BattleCriteriaStats s)
 {
  var rows=new List<object>();for(int side=0;side<2;side++){var source=side==0?s._damageToStat:s._damageFromStat;for(int i=0;i<Math.Min(source?.Count??0,32);i++){var x=source![i];if(x!=null)rows.Add(new {direction=side==0?"DamageToStat":"DamageFromStat",category=Code(x.UnitCategory),value=N(x.CumulativeDamageAmount)});}}return new {count=(s._damageToStat?.Count??0)+(s._damageFromStat?.Count??0),items=rows};
 }
 private static object HealingStats(BattleCriteriaStats s){var rows=new List<object>();for(int i=0;i<Math.Min(s._healingFromStat?.Count??0,32);i++){var x=s._healingFromStat![i];if(x!=null)rows.Add(new {category=Code(x.UnitCategory),value=N(x.CumulativeHealingAmount)});}return new {count=s._healingFromStat?.Count??0,items=rows};}
 private static object? Rank(LeaderboardStatus? s)=>s==null?null:new {rank=s.Rank,rankDelta=s.RankDelta,score=s.Score,scoreDelta=s.ScoreDelta,tier=s.Tier};
 private static object Deltas(Il2CppSystem.Collections.Generic.List<InventoryDelta>? source)
 {
  var rows=new List<object>();int count=source?.Count??0,budget=256;
  for(int i=0;i<Math.Min(count,32);i++){var x=source![i];if(x!=null)rows.Add(new {reason=x.ReasonCode.ToString(),credit=InboxUpdateReader.Segment(x.Credit,ref budget),debit=InboxUpdateReader.Segment(x.Debit,ref budget)});}
  return new {count,items=rows,truncated=count>32||budget==0};
 }
 private static string N(long value)=>value.ToString(CultureInfo.InvariantCulture);
 private static string Code(string? value)=>string.IsNullOrEmpty(value)?"":value.Length<=160&&System.Text.RegularExpressions.Regex.IsMatch(value,@"^[A-Za-z0-9_:./-]+$")?value:"[unavailable]";
 private static string? Numeric(string? value)=>string.IsNullOrEmpty(value)?null:value.Length<=64&&System.Text.RegularExpressions.Regex.IsMatch(value,@"^-?[0-9]+(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?$")?value:"[unavailable]";
}
