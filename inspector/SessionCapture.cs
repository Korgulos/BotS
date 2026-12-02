using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
namespace SwgohInspector;
internal static class SessionCapture
{
 private static object? authResearch;private static DateTimeOffset authResearchAt;
 private static object? session;private static DateTimeOffset captured;private static IntPtr last;
 private static bool? eaMatchesNucleus;private static bool authObserved;private static string authCode="";
 private static long? eaIssueTime,eaExpirationTime;private static bool? refreshTokenPresent;
 private static string Text(Il2CppStructArray<byte>? data,int wanted)
 {
  if(data==null||data.Length>2097152)return "";int p=0;
  ulong V(){ulong n=0;for(int i=0;i<10;i++){if(p>=data.Length)throw new InvalidOperationException();byte b=data[p++];if(i==9&&b>1)throw new InvalidOperationException();n|=(ulong)(b&127)<<(i*7);if(b<128)return n;}throw new InvalidOperationException();}
  while(p<data.Length){ulong key=V();int tag=(int)(key>>3),wire=(int)(key&7);if(tag==0)throw new InvalidOperationException();if(wire==0){V();continue;}int n=wire switch{1=>8,5=>4,2=>checked((int)V()),_=>throw new InvalidOperationException()};if(n<0||n>data.Length-p)throw new InvalidOperationException();if(tag==wanted&&wire==2){if(n>32768)throw new InvalidOperationException();var bytes=new byte[n];for(int i=0;i<n;i++)bytes[i]=data[p+i];return new System.Text.UTF8Encoding(false,true).GetString(bytes);}p+=n;}
  return "";
 }
 internal static void Observe(Rpc.RPCBase rpc,BestHTTP.HTTPResponse? response,string? service,string? method)
 {
  try
  {
   if(service=="AuthRpc"&&method=="DoAuthNucleus")
   {
    var call=rpc.TryCast<Rpc.RPC<Protos.AuthNucleusResponse>>();if(call==null)return;
    string nucleus=Text(call._serializedPayload,1),ea=call._eadpSDKController?.AccessToken??"";
    try{var info=call._eadpSDKController?.Hub?.getIdentityService()?.getTokenInfo(0);if(info!=null){eaIssueTime=info.issueTime;eaExpirationTime=info.expirationTime;}}catch{}
    if(nucleus.Length>0&&ea.Length>0){eaMatchesNucleus=System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(nucleus),System.Text.Encoding.UTF8.GetBytes(ea));authObserved=true;}
    if(rpc._IsDone_k__BackingField)authCode=rpc._ErrorCode_k__BackingField.ToString();
    if(rpc._IsDone_k__BackingField&&authCode=="OK"&&call._serializedPayload!=null&&call._serializedPayload.Length<=65536&&call._requestEnvelope!=null)
    {
     var bytes=new byte[call._serializedPayload.Length];for(int i=0;i<bytes.Length;i++)bytes[i]=call._serializedPayload[i];
     var env=call._requestEnvelope;authResearchAt=DateTimeOffset.UtcNow;
     authResearch=new {capturedAt=authResearchAt.ToString("O"),source="successful-game-DoAuthNucleus",requestBase64=Convert.ToBase64String(bytes),
      clientVersion=env.ClientVersion,clientExternalVersion=env.ClientExternalVersion,clientInternalVersion=env.ClientInternalVersion,
      platform=env.Platform,region=env.Region,application=env.Application,contentNamespace=env.ContentNamespace,
      clientStartupTimestamp=env.ClientStartupTimestamp,clientTime=env.CurrentClientTime,timezone=env.Timezone,timezoneOffsetSec=env.TimezoneOffsetSec};
    }
   }
   if(service!="PlayerRpc"||method!="Ping"||!rpc._IsDone_k__BackingField||rpc.Pointer==last||rpc._ErrorCode_k__BackingField.ToString()!="OK")return;
   var ping=rpc.TryCast<Rpc.RPC<Protos.PingResponse>>();var e=ping?._requestEnvelope;var a=ping?._authDO;
   if(e==null||a==null||string.IsNullOrEmpty(a.AuthId)||string.IsNullOrEmpty(a.AuthToken))return;
   refreshTokenPresent=!string.IsNullOrEmpty(e.RefreshToken);
   try{var info=ping?._eadpSDKController?.Hub?.getIdentityService()?.getTokenInfo(0);if(info!=null){eaIssueTime=info.issueTime;eaExpirationTime=info.expirationTime;}}catch{}
   string next=Text(response?._Data_k__BackingField,13);
   captured=DateTimeOffset.UtcNow;last=rpc.Pointer;
   session=new {capturedAt=captured.ToString("O"),source="completed-game-Ping",authId=a.AuthId,authToken=a.AuthToken,
    requestToken=string.IsNullOrEmpty(next)?e.RequestToken:next,hasNextRequestToken=!string.IsNullOrEmpty(next),requestTokenMode=!string.IsNullOrEmpty(next)?"next":string.IsNullOrEmpty(e.RequestToken)?"absent":"stale",
    clientVersion=e.ClientVersion,clientExternalVersion=e.ClientExternalVersion,clientInternalVersion=e.ClientInternalVersion,
    platform=e.Platform,region=e.Region,application=e.Application,contentNamespace=e.ContentNamespace,
    clientStartupTimestamp=e.ClientStartupTimestamp,clientTime=e.CurrentClientTime,timezone=e.Timezone,timezoneOffsetSec=e.TimezoneOffsetSec};
  }
  catch { /* Do not log native values, messages or credential-bearing exceptions. */ }
 }
 internal static object Diagnostics()=>new {authObserved,eaMatchesNucleus,authCode,eaIssueTime,eaExpirationTime,refreshTokenPresent,observedAt=DateTimeOffset.UtcNow.ToString("O"),sessionAvailable=session!=null,capturedAt=session==null?null:captured.ToString("O"),containsCredentialValues=false};
 internal static object ExportAuthResearch(bool confirmed)
 {
  if(!confirmed)throw new InvalidOperationException("Explicit local auth research export confirmation required");
  if(authResearch==null||DateTimeOffset.UtcNow-authResearchAt>TimeSpan.FromMinutes(10))throw new InvalidOperationException("A recent successful game login is required");
  return authResearch;
 }
 internal static object Export(bool confirmed)
 {
  if(!confirmed)throw new InvalidOperationException("Explicit local session export confirmation required");
  if(session==null||DateTimeOffset.UtcNow-captured>TimeSpan.FromSeconds(30))throw new InvalidOperationException("A successful recent game Ping is required");
  return session;
 }
}
