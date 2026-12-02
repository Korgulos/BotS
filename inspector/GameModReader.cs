namespace SwgohInspector;
internal static class GameModReader
{
 internal static bool Qualifies(StatModDO? mod)
 {
  if(mod?.Definition?.Rarity!=RarityEnum.FIVE_STAR)return false;
  var stats=mod.SecondaryStats;if(stats==null||stats.Length>4)return false;
  for(int i=0;i<stats.Length;i++)if(stats[i]?.StatType==UnitStatEnum.SPEED&&float.IsFinite(stats[i].StatValue)&&stats[i].StatValue>0)return true;
  return false;
 }
 private static int Stars(RarityEnum rarity)=>rarity.ToString().Replace("_","") switch {"ONESTAR"=>1,"TWOSTAR"=>2,"THREESTAR"=>3,"FOURSTAR"=>4,"FIVESTAR"=>5,"SIXSTAR"=>6,"SEVENSTAR"=>7,_=>0};
 private static object? Read(StatModDO? mod)
 {
  if(mod?.Definition==null)return null;
  var stats=mod.SecondaryStats;if(stats==null||stats.Length>4)return null;
  var secondaries=new List<object>();float speed=0;
  for(int i=0;i<stats.Length;i++)
  {
   var stat=stats[i];if(stat==null||!float.IsFinite(stat.StatValue))return null;
   secondaries.Add(new {stat=stat.StatType.ToString(),value=stat.StatValue});
   if(stat.StatType==UnitStatEnum.SPEED)speed=stat.StatValue;
  }
  var primary=mod.PrimaryStat;
  return new {verified=true,stars=Stars(mod.Definition.Rarity),hasSpeedSecondary=speed>0,speedSecondary=speed,
   slot=mod.Definition.ModSlot.ToString(),level=mod.Level,tier=mod.Tier.ToString(),
   primary=primary==null?null:new {stat=primary.StatType.ToString(),value=primary.StatValue},secondaries,source="game-controller"};
 }
 internal static void Enrich(ShipmentCatalog catalog)
 {
  try
  {
   var boards=GameControllerResolver.Inspect().Shipments?._shipments;if(boards==null)return;
   var records=new List<ModOfferProjection>();
   foreach(var type in Enum.GetValues<ShipmentType>())
   {
    if(type.ToString().Replace("_","")!="SHIPMENTMOD"||!boards.TryGetValue(type,out var board)||board==null)continue;
    var items=board._shipmentItems;
    for(int i=0;i<Math.Min(items?.Count??0,64);i++)
    {
     var item=items![i];if(item?.ItemPreview==null)continue;
     records.Add(new(type.ToString().Replace("_",""),item.Id,board.NextRefreshTime,item.ItemPreview.ID,Read(item.ItemPreview.StatMod)));
    }
   }
   catalog.EnrichMods(records);
  }
  catch { /* Missing/unreadable properties never qualify a mod for purchase. */ }
 }
}
