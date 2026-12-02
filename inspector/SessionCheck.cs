using Il2CppInterop.Runtime;
namespace SwgohInspector;
internal static class SessionCheck
{
 private static int generation;
 private static string state="idle",code="";private static bool? active;private static DateTimeOffset started;
 private static readonly List<object> roots=new();
 internal static object Status()
 {
  if(state=="pending"&&DateTimeOffset.UtcNow-started>TimeSpan.FromSeconds(45)){state="uncertain";code="CALLBACK_TIMEOUT";}
  return new {state,code,active,startedAt=state=="idle"?null:started.ToString("O"),operation="AuthRpc.IsSessionActive",containsCredentialValues=false};
 }
 internal static object Run(bool confirmed)
 {
  if(!confirmed)throw new InvalidOperationException("Confirm the read-only session check");
  if(state is "pending" or "uncertain")throw new InvalidOperationException("Previous session check is pending or unconfirmed");
  var binder=Injector._instance?.TryCast<Injector>()?._binder?.TryCast<Binder>();
  var map=binder?._typeMap;AuthSessionService? service=null;
  if(map!=null&&map.TryGetValue(Il2CppType.Of<AuthSessionService>(),out var raw))service=raw?.TryCast<Binding>()?._instance?.TryCast<AuthSessionService>();
  if(service==null&&map!=null&&map.TryGetValue(Il2CppType.Of<AuthenticationDomainController>(),out var auth))service=auth?.TryCast<Binding>()?._instance?.TryCast<AuthenticationDomainController>()?._authSessionService;
  if(service==null)throw new InvalidOperationException("Existing authentication service is not available");
  int current=++generation;roots.Clear();state="pending";code="";active=null;started=DateTimeOffset.UtcNow;
  var done=DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(value=>{if(current!=generation||state!="pending")return;active=value;state="succeeded";code="CALLBACK_OK";}));
  var fail=DelegateSupport.ConvertDelegate<Il2CppSystem.Func<ServiceError,bool>>(new Func<ServiceError,bool>(error=>{if(current==generation&&state=="pending"){state="failed";code=error?.ResponseCode.ToString()??"SERVICE_ERROR";}return true;}));
  if(done==null||fail==null){state="failed";code="CALLBACK_UNAVAILABLE";return Status();}roots.Add(done);roots.Add(fail);
  try{service.IsSessionActive(null,fail,done,null);}catch{state="uncertain";code="NATIVE_CALL_UNCONFIRMED";}
  return Status();
 }
}
