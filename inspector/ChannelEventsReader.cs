using Protos;
using System.Globalization;
namespace SwgohInspector;
internal static class ChannelEventsReader
{
 internal static object Read(GetChannelEventsResponse response)
 {
  var source=response._event;int count=source?.Count??0,budget=256;
  var events=new List<object>();var channels=new Dictionary<string,int>(StringComparer.Ordinal);
  var types=new Dictionary<string,int>(StringComparer.Ordinal);
  for(int i=0;i<Math.Min(count,100);i++)
  {
   var item=source![i];if(item==null)continue;
   string type=Enum.IsDefined(typeof(ChannelEventType),item.EventType)?item.EventType.ToString():"UNKNOWN";
   types[type]=types.GetValueOrDefault(type)+1;
   int? channel=null;
   if(!string.IsNullOrEmpty(item.ChannelId))
   {if(!channels.TryGetValue(item.ChannelId,out int ordinal)){ordinal=channels.Count+1;channels[item.ChannelId]=ordinal;}channel=ordinal;}
   var data=new List<object>();var nativeData=item._data;int dataCount=nativeData?.Count??0;
   for(int j=0;j<Math.Min(dataCount,16)&&budget>0;j++,budget--)
   {
    var entry=nativeData![j];if(entry==null)continue;
    data.Add(new {type=KnownCode(entry.Type),payloadBytes=entry.Payload?.Length});
   }
   events.Add(new {order=i+1,channel,type,timestamp=item.Timestamp.ToString(CultureInfo.InvariantCulture),
    subtype=KnownCode(item.EventSubtype),subtypePresent=!string.IsNullOrEmpty(item.EventSubtype),dataCount,data,truncated=data.Count<dataCount});
  }
  return new {kind="channelEvents",updateTimestamp=response.UpdateTimestamp.ToString(CultureInfo.InvariantCulture),updateInterval=response.UpdateInterval,
   eventCount=count,shown=events.Count,channelsShown=channels.Count,typeCounts=types,events,truncated=count>100||budget==0};
 }
 // Unknown strings can contain identifiers; only publish exact known enum symbols.
 private static string? KnownCode(string? value)=>value!=null&&Enum.TryParse<ChannelEventDataType>(value,true,out var code)&&Enum.IsDefined(typeof(ChannelEventDataType),code)&&string.Equals(value,code.ToString(),StringComparison.OrdinalIgnoreCase)?code.ToString():null;
}
