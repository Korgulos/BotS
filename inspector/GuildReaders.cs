using Protos;
using System.Globalization;
namespace SwgohInspector;
internal static class GuildReaders
{
    internal static object Guild(GetGuildResponse response)
    {
        TerritoryReader.RememberGuild(response);
        var guild=response.Guild;
        if(guild==null)return new {available=false};
        var members=new List<object>();var source=guild._member;int count=source?.Count??0;
        for(int i=0;i<Math.Min(count,100);i++)
        {
            var m=source![i];if(m==null)continue;
            var contributions=new List<object>();var c=m._memberContribution;
            for(int j=0;j<Math.Min(c?.Count??0,30);j++)
            {var v=c![j];if(v!=null)contributions.Add(new {type=v.Type.ToString(),current=Number(v.CurrentValue),lifetime=Number(v.LifetimeValue)});}
            members.Add(new {memberKey=TerritoryCapture.Key(m.PlayerId),name=Text(m.PlayerName),level=m.PlayerLevel,role=m.MemberLevel.ToString(),
                galacticPower=Number(m.GalacticPower),characterPower=Number(m.CharacterGalacticPower),shipPower=Number(m.ShipGalacticPower),
                guildXp=m.GuildXp,lastActivity=Number(m.LastActivityTime),joined=Number(m.GuildJoinTime),
                lifetimeSeasonScore=Number(m.LifetimeSeasonScore),contributions,contributionsTruncated=(c?.Count??0)>30});
        }
        var stats=new List<object>();var rawStats=guild._stat;
        for(int i=0;i<Math.Min(rawStats?.Count??0,100);i++)
        {var stat=rawStats![i];if(stat!=null)stats.Add(new {code=Code(stat.Id),value=Number(stat.Value)});}
        return new {available=true,source="game-decoded Protos.GetGuildResponse",profile=Profile(guild.Profile),
            memberCount=count,members,membersTruncated=count>100,stats,statsTruncated=(rawStats?.Count??0)>100,
            sections=new {raidStatus=guild._raidStatus?.Count??0,raidResults=guild._raidResult?.Count??0,
                territoryBattleStatus=guild._territoryBattleStatus?.Count??0,territoryWarStatus=guild._territoryWarStatus?.Count??0},
            territoryBattles=TerritoryReader.GuildBattles(response),
            nextChallengesRefresh=Number(guild.NextChallengesRefresh)};
    }
    internal static object Leaderboard(GuildLeaderboardResponse response)
    {
        var source=response._leaderboard;int count=source?.Count??0,budget=200;
        var boards=new List<object>();bool anyTruncated=count>10;
        for(int i=0;i<Math.Min(count,10);i++)
        {
            var board=source![i];if(board==null)continue;
            var id=board.LeaderboardId;
            var native=board._guild;int total=native?.Count??0;
            var guilds=new List<object>();
            for(int j=0;j<Math.Min(total,100)&&budget>0;j++)
            {var p=native![j];if(p!=null){guilds.Add(new {order=j+1,profile=Profile(p)});budget--;}}
            bool truncated=guilds.Count<total;anyTruncated|=truncated;
            boards.Add(new {type=id?.LeaderboardType.ToString(),definition=Code(id?.DefId),monthOffset=id?.MonthOffset,
                resetTimestamp=Number(board.ResetTimestamp),guildCount=total,guilds,truncated});
        }
        return new {available=true,source="game-decoded Protos.GuildLeaderboardResponse",leaderboardCount=count,leaderboards=boards,truncated=anyTruncated};
    }
    private static object? Profile(GuildProfile? p)=>p==null?null:new {
        name=Text(p.Name),level=p.Level,rank=p.Rank,memberCount=p.MemberCount,memberMax=p.MemberMax,
        galacticPower=Number(p.GuildGalacticPower),leaderboardScore=Number(p.LeaderboardScore),trophies=p.Trophy,
        levelRequirement=p.LevelRequirement,raidWins=p.RaidWin,enrollment=p.EnrollmentStatus.ToString(),guildType=Code(p.GuildType)
    };
    private static string Number(long value)=>value.ToString(CultureInfo.InvariantCulture);
    private static string Text(string? value){string clean=new((value??"").Where(c=>!char.IsControl(c)).ToArray());return clean.Length>120?clean[..120]+"…":clean;}
    private static string Code(string? value)=>string.IsNullOrEmpty(value)?"":System.Text.RegularExpressions.Regex.IsMatch(value,@"^[A-Za-z0-9_:.-]{1,120}$")?value:"[unavailable]";
}
