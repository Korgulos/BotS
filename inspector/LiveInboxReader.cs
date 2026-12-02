using Il2CppInterop.Runtime;
using System.Text.Json.Nodes;
using System.Globalization;
namespace SwgohInspector;
internal static class LiveInboxReader
{
 internal static void Sync(InboxSnapshot snapshot)
 {
  try
  {
   var controller=GameControllerResolver.Inspect(true).Inbox;var list=controller?._InboxMessages_k__BackingField;if(list==null||list.Count>100)return;
   var old=snapshot.CopyById();var rows=new List<(string,JsonObject)>();int budget=512;var ids=new HashSet<string>(StringComparer.Ordinal);
   for(int i=0;i<list.Count;i++)
   {
    var m=list[i];if(m==null||string.IsNullOrEmpty(m.Id)||!ids.Add(m.Id))return;
    bool existed=old.TryGetValue(m.Id,out var row);row??=new JsonObject();var details=m._messageDetailsDO;
    string? type=details?.TryCast<Il2CppSystem.Object>()?.GetIl2CppType().Name;
    bool known=type is "RewardsInboxMessageDetailDO" or "RankRewardsInboxMessageDetailDO" or "ParameterizedRewardInboxMessageDetailDO" or "GuildRankRewardInboxMessageDetailDO" or "TerritoryWarCompleteRewardInboxMessageDetailDO";
    var attachments=new JsonArray();int mods=0;var source=m.Attachment;int count=source?.Count??0;
    for(int j=0;j<Math.Min(count,32)&&budget>0;j++,budget--)
    {var item=source![j];if(item==null)return;if(item.StatMod!=null)mods++;attachments.Add(new JsonObject{["type"]=item.ItemType.ToString().Replace("_",""),["definition"]=Code(item.ID),["minQuantity"]=item.MinQuantity>0?item.MinQuantity:item.Quantity,["maxQuantity"]=item.MaxQuantity>0?item.MaxQuantity:item.Quantity,["rarity"]=""});}
    row["type"]=InboxClaimCoordinator.NormalizeMessageType(m.MessageType.ToString());row["subjectKey"]=Code(m.SubjectKey);row["messageKey"]=Code(m.MessageKey);row["starts"]=m.StartTime.ToString(CultureInfo.InvariantCulture);row["expires"]=m.ExpireTime.ToString(CultureInfo.InvariantCulture);
    row["fromSupport"]=m.FromSupport;row["attachmentCount"]=count;row["attachments"]=attachments;row["attachmentsTruncated"]=attachments.Count<count;row["modCount"]=Math.Max(row["modCount"]?.GetValue<int>()??0,mods);
    row["hasEntitlement"]=(row["hasEntitlement"]?.GetValue<bool>()??false)||m.ClaimableEntitlement!=null;
    row["hasCoupon"]=(row["hasCoupon"]?.GetValue<bool>()??false)||(type?.Contains("Coupon",StringComparison.Ordinal)??false);
    row["hasActionLink"]=(row["hasActionLink"]?.GetValue<bool>()??false)||m.CustomButtonActionLink!=null||details?.TryCast<RewardsInboxMessageDetailDO>()?.ActionLink!=null;
    row["customButtonKey"]=Code(m.CustomButtonLocKey);row["hasUnverifiedLiveDetails"]=(row["hasUnverifiedLiveDetails"]?.GetValue<bool>()??false)||(!existed&&!known);
    if(!existed){row["hasDynamicSubject"]=!string.IsNullOrEmpty(m.SubjectValue);row["hasDynamicText"]=!string.IsNullOrEmpty(m.MessageValue);}
    rows.Add((m.Id,row));
   }
   snapshot.CaptureLive(rows,DateTime.UtcNow);
  }
  catch { /* Keep the previous complete snapshot if live inspection is unavailable. */ }
 }
 private static string Code(string? value)=>string.IsNullOrEmpty(value)?"":System.Text.RegularExpressions.Regex.IsMatch(value,@"^[A-Za-z0-9_:./-]{1,160}$")?value:"[unavailable]";
}
