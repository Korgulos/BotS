using Il2CppInterop.Runtime;
using ProtoBuf.Meta;
namespace SwgohInspector;
internal static class WireSchemaReader
{
 private static readonly Dictionary<string,string> Cache=new();
 internal static object Read(string name)
 {
  try
  {
   if(!Cache.TryGetValue(name,out var schema))
   {
    var type=name switch {
     
     "AuthSessionActiveRequest"=>Il2CppType.Of<Protos.AuthSessionActiveRequest>(),
     "AuthSessionActiveResponse"=>Il2CppType.Of<Protos.AuthSessionActiveResponse>(),
     "AuthByRefreshTokenRequest"=>Il2CppType.Of<Protos.AuthByRefreshTokenRequest>(),
     "AuthByRefreshTokenResponse"=>Il2CppType.Of<Protos.AuthByRefreshTokenResponse>(),
     "AuthByAccessCodeRequest"=>Il2CppType.Of<Protos.AuthByAccessCodeRequest>(),
     "AuthByAccessCodeResponse"=>Il2CppType.Of<Protos.AuthByAccessCodeResponse>(),
     "ShipmentTransactionRequest"=>Il2CppType.Of<Protos.ShipmentTransactionRequest>(),
     "ShipmentTransactionResponse"=>Il2CppType.Of<Protos.ShipmentTransactionResponse>(),
     "GetGuildRequest"=>Il2CppType.Of<Protos.GetGuildRequest>(),
     "GetGuildResponse"=>Il2CppType.Of<Protos.GetGuildResponse>(),
     "GetTerritoryMapStatusesRequest"=>Il2CppType.Of<Protos.GetTerritoryMapStatusesRequest>(),
     "GetTerritoryMapStatusesResponse"=>Il2CppType.Of<Protos.GetTerritoryMapStatusesResponse>(),
     "GetMapStatsRequest"=>Il2CppType.Of<Protos.GetMapStatsRequest>(),
     "GetMapStatsResponse"=>Il2CppType.Of<Protos.GetMapStatsResponse>(),
     "UpdateInboxRequest"=>Il2CppType.Of<Protos.UpdateInboxRequest>(),
     "UpdateInboxResponse"=>Il2CppType.Of<Protos.UpdateInboxResponse>(),
     "ClaimAllEnergyRewardsRequest"=>Il2CppType.Of<Protos.ClaimAllEnergyRewardsRequest>(),
     "ClaimAllEnergyRewardsResponse"=>Il2CppType.Of<Protos.ClaimAllEnergyRewardsResponse>(),
     "RequestEnvelope"=>Il2CppType.Of<Protos.RequestEnvelope>(),
     "ResponseEnvelope"=>Il2CppType.Of<Protos.ResponseEnvelope>(),
     "MetadataRequest"=>Il2CppType.Of<Protos.MetadataRequest>(),
     "MetadataResponse"=>Il2CppType.Of<Protos.MetadataResponse>(),
     "InitialDataRequest"=>Il2CppType.Of<Protos.InitialDataRequest>(),
     "InitialDataResponse"=>Il2CppType.Of<Protos.InitialDataResponse>(),
     "PingRequest"=>Il2CppType.Of<Protos.PingRequest>(),
     "PingResponse"=>Il2CppType.Of<Protos.PingResponse>(),
     "AuthNucleusRequest"=>Il2CppType.Of<Protos.AuthNucleusRequest>(),
     "AuthNucleusResponse"=>Il2CppType.Of<Protos.AuthNucleusResponse>(),
     _=>throw new InvalidOperationException("Schema type is not allowlisted")};
    schema=RuntimeTypeModel.Default.GetSchema(type,ProtoSyntax.Proto2);
    if(string.IsNullOrEmpty(schema)||schema.Length>524288)throw new InvalidOperationException("Schema unavailable or too large");
    Cache[name]=schema;
   }
   return new {available=true,type=name,schema,source="runtime-protobuf-model",containsAccountValues=false};
  }
  catch(Exception e){return new {available=false,type=name,errorType=e.GetType().Name,containsAccountValues=false};}
 }
}
