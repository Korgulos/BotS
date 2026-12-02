using Protos;
using System.Globalization;
namespace SwgohInspector;
internal static class GuildDonationsReader
{
    internal static object Read(GetExchangeDonationRequestsResponse response)
    {
        var status=response.Status;
        if(status==null)return new {available=false};
        var rows=new List<object>();
        var source=status._request;
        int count=source?.Count??0;
        for(int i=0;i<Math.Min(count,100);i++)
        {
            var request=source![i];
            if(request==null)continue;
            var rewards=new List<object>();
            var nativeRewards=request._reward;
            for(int j=0;j<Math.Min(nativeRewards?.Count??0,8);j++)
            {
                var item=nativeRewards![j];
                if(item!=null)rewards.Add(Item(item)!);
            }
            rows.Add(new {
                playerName=Text(request.PlayerName),item=Item(request.RequestedItem),
                received=request.RequestorReceivedQuantity,requested=request.RequestorRequestedQuantity,
                playerDonated=request.PlayerDonationQuantity,playerMaxDonation=request.PlayerMaxDonationQuantity,
                playerAvailable=request.PlayerAvailableQuantity.ToString(CultureInfo.InvariantCulture),
                created=request.CreationTimestamp.ToString(CultureInfo.InvariantCulture),
                expires=request.ExpireTimestamp.ToString(CultureInfo.InvariantCulture),rewards,
                rewardsTruncated=(nativeRewards?.Count??0)>8
            });
        }
        return new {available=true,source="game-decoded GetExchangeDonationRequestsResponse.Status",
            nextDonationRequestTimestamp=status.NextDonationRequestTimestamp.ToString(CultureInfo.InvariantCulture),
            currentActive=status.CurrentActiveDonationRequestCount,maxActive=status.MaxActiveDonationRequestCount,
            requestCount=count,requests=rows,truncated=count>100};
    }
    private static object? Item(BucketItem? item)=>item==null?null:new {
        definition=Code(item.Id),type=item.Type.ToString(),rarity=item.Rarity.ToString(),minQuantity=item.MinQuantity,maxQuantity=item.MaxQuantity
    };
    private static string Text(string? value)
    {
        string clean=new((value??"").Where(c=>!char.IsControl(c)).ToArray());
        return clean.Length>100?clean[..100]+"…":clean;
    }
    private static string Code(string? value)=>value!=null&&System.Text.RegularExpressions.Regex.IsMatch(value,@"^[A-Za-z0-9_:.-]{1,120}$")?value:"[unavailable]";
}
