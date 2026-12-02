using System.Globalization;
using Protos;
namespace SwgohInspector;
internal sealed class InventoryReader
{
 private static readonly Dictionary<int,string> CurrencyNames=new(){{1,"GRIND"},{2,"PREMIUM"},{3,"REAL_MONEY"},{4,"SOCIAL"},{8,"IGC_EVENT_KEYCARD"},{9,"XP_EVENT_KEYCARD"},{10,"PVP_CURRENCY"},{11,"FORCE_POINT"},{12,"PVP_SHIP_CURRENCY"},{13,"FREE"},{14,"WAR_SHIP_CURRENCY"},{15,"GRIND_TICKET"},{16,"SHARD_CURRENCY"},{17,"GUILD_CURRENCY"},{18,"GUILD_BANK_CURRENCY"},{19,"SHIP_GRIND"},{20,"GUILD_RAID_CURRENCY_01"},{21,"GUILD_RAID_CURRENCY_02"},{22,"GUILD_RAID_CURRENCY_03"},{23,"GUILD_RAID_CURRENCY_04"},{24,"GUILD_RAID_CURRENCY_05"},{25,"GUILD_RAID_CURRENCY_06"},{26,"GUILD_RAID_CURRENCY_07"},{27,"GUILD_RAID_CURRENCY_08"},{28,"GUILD_RAID_CURRENCY_09"},{29,"GUILD_RAID_CURRENCY_10"},{30,"GUILD_RAID_CURRENCY_11"},{31,"GUILD_RAID_CURRENCY_12"},{32,"TERRITORY_BATTLE_CURRENCY"},{33,"SEASONS_CURRENCY"},{34,"TERRITORY_BATTLE_CURRENCY_02"},{35,"GALACTIC_BUNDLE_CURRENCY"},{36,"LIGHT_SIDE_CURRENCY"},{37,"DARK_SIDE_CURRENCY"},{38,"GALACTIC_CHALLENGE_CURRENCY"},{39,"CONQUEST_CURRENCY"},{40,"DATACRON_CURRENCY"},{41,"MOD_REROLL_CURRENCY"},{42,"TERRITORY_BATTLE_CURRENCY_03"},{43,"RAID_REWARD_CURRENCY_01"},{44,"RAID_REWARD_CURRENCY_02"},{45,"RAID_REWARD_CURRENCY_03"},{46,"RAID_REWARD_CURRENCY_04"},{47,"GL_EVENT_CURRENCY"},{48,"EPISODE_CURRENCY"},{49,"ERA_CURRENCY"},{50,"ERA_UPGRADE_CURRENCY"}};
 private object? document;private bool dirty;
 internal object Snapshot()=>document==null?new {available=false}:new {available=true,inventory=document,needsRefresh=dirty};
 internal void Invalidate()=>dirty=true;
 internal void Capture(Inventory? inventory)
 {
  if(inventory==null)return;
  var rows=new Dictionary<(string,string),(long Quantity,long Bonus)>();
  void Add(string kind,string definition,long quantity,long bonus=0,bool aggregate=false)
  {
   if(string.IsNullOrEmpty(definition)||definition.Length>160||quantity<0||bonus<0)throw new InvalidOperationException("Invalid resource");
   if(kind=="UNIT")definition=definition.Split(':')[0];
   if(kind=="STATMOD")definition=definition.Split(':')[0];
   var key=(kind,definition);if(rows.TryGetValue(key,out var old)){if(!aggregate)throw new InvalidOperationException("Duplicate resource");quantity=checked(quantity+old.Quantity);bonus=checked(bonus+old.Bonus);}
   rows[key]=(quantity,bonus);if(rows.Count>5000)throw new InvalidOperationException("Inventory limit");
  }
  var currencies=inventory._currencyItem;for(int i=0;i<(currencies?.Count??0);i++){var x=currencies![i];if(x!=null)Add("CURRENCY",CurrencyNames.GetValueOrDefault((int)x.Currency,"CURRENCY_"+(int)x.Currency),x.Quantity,x.BonusQuantity);}
  var materials=inventory._material;for(int i=0;i<(materials?.Count??0);i++){var x=materials![i];if(x!=null)Add("MATERIAL",x.Id,x.Quantity,x.BonusQuantity);}
  var equipment=inventory._equipment;for(int i=0;i<(equipment?.Count??0);i++){var x=equipment![i];if(x!=null)Add("EQUIPMENT",x.Id,x.Quantity,x.BonusQuantity);}
  var mods=inventory._unequippedMod;for(int i=0;i<(mods?.Count??0);i++){var x=mods![i];if(x!=null)Add("STATMOD",x.DefinitionId,1,aggregate:true);}
  var units=inventory._unit;for(int i=0;i<(units?.Count??0);i++){var x=units![i];if(x==null)continue;Add("UNIT",x.DefinitionId,1,aggregate:true);var equipped=x._equippedStatMod;for(int j=0;j<(equipped?.Count??0);j++){var m=equipped![j];if(m!=null)Add("STATMOD",m.DefinitionId,1,aggregate:true);}}
  var items=rows.OrderBy(x=>x.Key.Item1).ThenBy(x=>x.Key.Item2).Select(x=>new {type=x.Key.Item1,definition=x.Key.Item2,quantity=x.Value.Quantity.ToString(CultureInfo.InvariantCulture),bonus=x.Value.Bonus.ToString(CultureInfo.InvariantCulture)}).ToList();
  document=new {available=true,observedAt=DateTimeOffset.UtcNow.ToString("O"),items,completeTypes=new[]{"CURRENCY","MATERIAL","EQUIPMENT","UNIT","STATMOD"},needsRefresh=false,modScope="equipped-and-unequipped",transport="game"};dirty=false;
 }
}
