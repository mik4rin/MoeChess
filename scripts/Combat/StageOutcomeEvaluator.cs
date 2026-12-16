namespace MoeChess.Combat;

public readonly record struct BoardSideTally(int HomeAlive, int VisitorAlive)
{
    public bool IsOngoing => HomeAlive > 0 && VisitorAlive > 0;
    public bool IsStandby => HomeAlive == 0 || VisitorAlive == 0;
    public bool HomeWon => HomeAlive > 0 && VisitorAlive == 0;
    public bool VisitorWon => VisitorAlive > 0 && HomeAlive == 0;
}

public readonly record struct StageMatchOutcome(
    int WinnerPlayerId,
    int HomeDamage,
    int VisitorDamage,
    bool HomeWon,
    bool VisitorWon);

public static class StageOutcomeEvaluator
{
    public static StageMatchOutcome EvaluateMatch(
        BoardSideTally tally,
        int hostPlayerId,
        int visitorPlayerId,
        bool isGhostMatch,
        int stageNumber,
        bool includesPvp)
    {
        bool homeWon = tally.HomeWon;
        bool visitorWon = tally.VisitorWon;
        int winnerId = homeWon ? hostPlayerId : visitorWon ? visitorPlayerId : 0;
        bool realVisitor = visitorPlayerId > 0 && !isGhostMatch;
        int baseDamage = stageNumber * 2;
        int homeDamage = visitorWon && includesPvp ? baseDamage + tally.VisitorAlive * 2 : 0;
        int visitorDamage = homeWon && realVisitor && includesPvp ? baseDamage + tally.HomeAlive * 2 : 0;
        return new StageMatchOutcome(winnerId, homeDamage, visitorDamage, homeWon, visitorWon);
    }
}
