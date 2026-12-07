using System;
using System.Collections.Generic;

// Central game chat and system log with history and short helpers.
public static class GameChatLog
{
    public static event Action<string> MessageAdded;
    private static readonly List<string> _history = new();
    private const int MaxHistory = 60;

    public static IReadOnlyList<string> History => _history;

    public static void Log(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        _history.Add(message);
        if (_history.Count > MaxHistory)
        {
            _history.RemoveAt(0);
        }
        MessageAdded?.Invoke(message);
    }

    // Shortened message helpers
    public static void TeamCap(int cur, int max) => Log($"[CAP] Team full ({cur}/{max})");
    public static void CombatLocked() => Log("[COMBAT] Locked in combat");
    public static void BenchFull() => Log("[BENCH] Bench is full");
    public static void NeedGold(int need, int have) => Log($"[SHOP] Need {need}g (have {have}g)");
    public static void NeedRerollGold() => Log("[SHOP] Need 2g to reroll");
    public static void ShopLock(bool locked) => Log($"[SHOP] {(locked ? "Locked" : "Unlocked")}");
    public static void Purchased(string name, int cost, int rem) => Log($"[SHOP] +{name} ({cost}g). Rem: {rem}g");
    public static void Combined(string name, int stars) => Log($"[UPGRADE] {name} -> {stars}★");
    public static void Sold(string name, int refund, int total) => Log($"[SELL] +{refund}g ({name}). Total: {total}g");
    public static void BoughtXp(int level, int xp, int maxXp) => Log($"[XP] Lv.{level} ({xp}/{maxXp})");
    public static void PvpRound(int round, string p1, string p2, float sec) => Log($"[R{round}] {p1} vs {p2} ({sec:F0}s)");
    public static void BattleStarted() => Log("[COMBAT] Battle start");
    public static void BattleFinished() => Log("[COMBAT] Battle finished (5s)");
    public static void RoundComplete() => Log("[COMBAT] Prep phase active");
    public static void Victory(int dmg, string opp) => Log($"[WIN] -{dmg} HP to {opp}");
    public static void Defeat(int dmg) => Log($"[LOSS] -{dmg} HP");
    public static void Net(string msg) => Log($"[NET] {msg}");
}
