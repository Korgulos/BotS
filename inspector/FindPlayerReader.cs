using Protos;
namespace SwgohInspector;
internal static class FindPlayerReader
{
    internal static object Read(MatchMakingResponse response)
    {
        var players=new List<object>();
        var source=response._opponent;
        int total=source?.Count??0;
        for(int i=0;i<Math.Min(total,30);i++)
        {
            var player=source![i];
            if(player==null)continue;
            var units=new List<object>();
            var cells=player.Squad?._cell;
            int unitCount=cells?.Count??0;
            for(int j=0;j<Math.Min(unitCount,12);j++)
            {
                var cell=cells![j];
                if(cell==null)continue;
                var stats=cell.UnitBattleStat;
                units.Add(new { slot=cell.CellIndex,definition=GameCode(cell.UnitDefId??stats?.UnitDefId),
                    level=stats?.Level,tier=stats?.Tier.ToString(),relicTier=stats?.UnitRelicTier.ToString() });
            }
            players.Add(new { name=Display(player.PlayerName),level=player.Level,power=player.Power,
                guild=Display(player.GuildName),status=Status(player.OpponentStatus),units,
                unitsTruncated=unitCount>12 });
        }
        return new { source="game-decoded Protos.MatchMakingResponse",usingTutorialArenaOpponents=response.UsingTutorialArenaOpponents,
            playerStatus=Status(response.PlayerStatus),opponentCount=total,opponents=players,truncated=total>30 };
    }
    private static object? Status(LeaderboardStatus? status)
        => status==null?null:new {rank=status.Rank,rankDelta=status.RankDelta,score=status.Score,scoreDelta=status.ScoreDelta,tier=status.Tier};
    private static string Display(string? text)
    {
        if(text==null)return "";
        var clean=new string(text.Where(c=>!char.IsControl(c)).ToArray());
        return clean.Length>100?clean[..100]+"…":clean;
    }
    private static string GameCode(string? text)
        => text!=null&&System.Text.RegularExpressions.Regex.IsMatch(text,@"^[A-Za-z0-9_:.-]{1,120}$")?text:"[unavailable]";
}
