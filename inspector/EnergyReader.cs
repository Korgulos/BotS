using Protos;
using System.Globalization;
namespace SwgohInspector;
internal static class EnergyReader
{
 internal static object Read(Player? player)
 {
  var energies=new List<object>();var claims=new List<object>();int energyCount=player?._energy?.Count??0,claimCount=player?._lastEnergyBonusTime?.Count??0;
  for(int i=0;i<Math.Min(energyCount,16);i++){var x=player!._energy![i];if(x!=null)energies.Add(new {type=x.Type.ToString(),timestamp=x.Timestamp.ToString(CultureInfo.InvariantCulture),maxEnergy=x.MaxEnergy,regenRate=x.RegenRate,regenCost=x.RegenCost,overflow=x.Overflow});}
  for(int i=0;i<Math.Min(claimCount,16);i++){var x=player!._lastEnergyBonusTime![i];if(x!=null)claims.Add(new {type=x.EnergyType.ToString(),lastBonusTime=x.LastBonusEnergyTime.ToString(CultureInfo.InvariantCulture)});}
  return new {kind="energyResult",available=player!=null,source="game-decoded Player energy fields",energyCount,energies,lastClaimCount=claimCount,lastClaims=claims,truncated=energyCount>16||claimCount>16};
 }
}
