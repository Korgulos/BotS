using Protos;
using System.Globalization;
namespace SwgohInspector;
internal static class InboxUpdateReader
{
 internal static object Read(UpdateInboxResponse response,object? message=null)
 {
  var source=response._delta;int count=source?.Count??0,budget=256;var deltas=new List<object>();
  for(int i=0;i<Math.Min(count,32);i++)
  {
   var delta=source![i];if(delta==null)continue;
   deltas.Add(new {reason=delta.ReasonCode.ToString(),credit=Segment(delta.Credit,ref budget),debit=Segment(delta.Debit,ref budget)});
  }
  return new {kind="inboxUpdate",source="game-decoded UpdateInboxResponse",message,requestActionAvailable=false,deltaCount=count,deltas,truncated=count>32||budget==0};
 }
 internal static object Segment(InventoryDeltaSegment? segment,ref int budget)
 {
  var rows=new List<object>();
  if(segment==null)return new {present=false,items=rows,otherEntries=0L,otherFlags=false,truncated=false};
  int count=(segment._currencyItem?.Count??0)+(segment._material?.Count??0)+(segment._equipment?.Count??0);
  var currency=segment._currencyItem;
  for(int i=0;i<(currency?.Count??0)&&budget>0;i++,budget--){var x=currency![i];if(x!=null)rows.Add(new {type="CURRENCY",definition=x.Currency.ToString(),quantity=Number(x.Quantity),bonus=x.BonusQuantity});}
  var material=segment._material;
  for(int i=0;i<(material?.Count??0)&&budget>0;i++,budget--){var x=material![i];if(x!=null)rows.Add(new {type="MATERIAL",definition=Code(x.Id),quantity=Number(x.Quantity),bonus=x.BonusQuantity});}
  var equipment=segment._equipment;
  for(int i=0;i<(equipment?.Count??0)&&budget>0;i++,budget--){var x=equipment![i];if(x!=null)rows.Add(new {type="EQUIPMENT",definition=Code(x.Id),quantity=Number(x.Quantity),bonus=x.BonusQuantity});}
  long other=(long)(segment._unit?.Count??0)+(segment._itemConversion?.Count??0)+(segment._energyBonus?.Count??0)+(segment._statMod?.Count??0)+(segment._statModOverflow?.Count??0)+(segment._unlockedPlayerTitle?.Count??0)+(segment._unlockedPlayerPortrait?.Count??0)+(segment._seasonPoint?.Count??0)+(segment._conquestPoint?.Count??0)+(segment._conquestConsumable?.Count??0)+(segment._conquestArtifact?.Count??0)+(segment._dailyLogin?.Count??0)+(segment._datacron?.Count??0)+(segment._datacronOverflow?.Count??0)+(segment._episodeXp?.Count??0)+(segment._lightspeedToken?.Count??0)+(segment._loanedUnitEraLevelIncrease?.Count??0);
  bool flags=segment.BattlePassActivated||segment.ConquestFreeArtifactSwapActivated||segment.EpisodePass||segment.EpisodePassPlus||segment.ConquestStaminaRegenTimeReductionIncrement!=0||segment.ConquestEnergyRegenTimeReductionIncrement!=0||segment.LightspeedTokenOverflowCount!=0;
  return new {present=true,items=rows,otherEntries=other,otherFlags=flags,truncated=count>rows.Count};
 }
 private static string Number(long x)=>x.ToString(CultureInfo.InvariantCulture);
 private static string Code(string? x)=>x!=null&&System.Text.RegularExpressions.Regex.IsMatch(x,@"^[A-Za-z0-9_:./-]{1,160}$")?x:"[unavailable]";
}
