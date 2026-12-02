using Il2CppInterop.Runtime;
namespace SwgohInspector;
internal sealed class GameEnergyClaimGateway:IEnergyClaimGateway
{
 private readonly List<object> roots=new();private EnergyRewardsController? validated;
 public List<EnergyRewardQuote> Read()
 {
  validated=null;
  var result=GameControllerResolver.Inspect(requireEnergy:true);
  var controller=result.Energy??throw new InvalidOperationException(result.Problem);
  var rewards=new List<EnergyRewardQuote>();Exception? readError=null;
  var iterator=DelegateSupport.ConvertDelegate<Il2CppSystem.Action<EnergyRewardsController.CurrentEnergyRewardData>>(new Action<EnergyRewardsController.CurrentEnergyRewardData>(data=>
  {
   try
   {
   if(data==null)return;if(rewards.Count>=65)return;
   rewards.Add(new(){Type=data.EnergyType.ToString().Replace("_",""),Amount=data.EnergyAmount,StartTicks=data.Start.Ticks,EndTicks=data.End.Ticks,
    Start=data.Start.ToString("yyyy-MM-dd HH:mm:ss"),End=data.End.ToString("yyyy-MM-dd HH:mm:ss"),TimeKind=data.Start.Kind.ToString(),Claimable=data.Claimable});
   }
   catch(Exception error){readError=error;}
  }));
  if(iterator==null)throw new InvalidOperationException("Energy iterator callback nije dostupan.");
  controller.IterateCurrentRewards(iterator);GC.KeepAlive(iterator);
  if(readError!=null)throw new InvalidOperationException("Čitanje energy nagrada nije potpuno: "+readError.GetType().Name);
  if(controller.GetNumClaimableEnergyRewards()!=rewards.Count(x=>x.Claimable))throw new InvalidOperationException("Broj dostupnih energy nagrada se promenio; ponovo osveži pregled.");
  if(rewards.Count>64)throw new InvalidOperationException("Previše energy nagrada u prikazu.");
  validated=controller;return rewards;
 }
 public void Send(Action success,Action<string> failure)
 {
  var controller=validated??throw new InvalidOperationException("Energy kontroler nije proveren.");validated=null;
  // Use the controller's existing PlayerService for explicit success/failure callbacks.
  // The UI controller exposes only a completion callback, which is not proof of success.
  var service=controller._playerService??throw new InvalidOperationException("PlayerService nije dostupan.");
  if(service._energyRewardsController?.Pointer!=controller.Pointer)throw new InvalidOperationException("Energy kontroler i servis nisu iz istog konteksta.");
  var ok=DelegateSupport.ConvertDelegate<Il2CppSystem.Action>(success);
  var fail=DelegateSupport.ConvertDelegate<Il2CppSystem.Func<ServiceError,bool>>(new Func<ServiceError,bool>(error=>{failure(error?.ResponseCode.ToString()??"UNKNOWN");return true;}));
  if(ok==null||fail==null)throw new InvalidOperationException("Energy callbacks nisu dostupni.");roots.Add(ok);roots.Add(fail);
  service.ClaimAllEnergyRewards(ok,fail,null);
 }
}
