using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Godot;
using MoeChess.Players;

public enum StackTarget
{
    SelfOnly,
    StrongestOnBoard,
    AllOnBoard
}

// Thread-safe unit stack system with board sync and stat bonuses.
public static class UnitStackManager
{
    // Fallback store for headless tests or missing PlayerData
    private static readonly ConcurrentDictionary<string, float> _fallbackStorage = new(StringComparer.OrdinalIgnoreCase);

    public static float GetStack(UnitBase unit, string stackKey, bool persistent = true)
    {
        if (unit == null || string.IsNullOrWhiteSpace(stackKey)) return 0f;
        return GetStackForPlayer(unit.OwningPlayerNumber, stackKey, persistent, unit.BoardId, unit.GetInstanceId());
    }

    public static float GetStackForPlayer(int playerId, string stackKey, bool persistent = true, int boardId = 1, ulong unitInstanceId = 0)
    {
        if (string.IsNullOrWhiteSpace(stackKey)) return 0f;

        var player = playerId > 0 ? PlayerManager.Instance?.GetPlayer(playerId) : null;
        if (player != null)
        {
            float prop = player.GetProperty(stackKey, persistent);
            if (prop != 0f) return prop;
            int counter = player.GetCounter(stackKey, persistent);
            return counter != 0 ? (float)counter : 0f;
        }

        string fallbackKey = (boardId <= 0 && playerId <= 0)
            ? $"unit_{unitInstanceId}_{stackKey}"
            : $"{boardId}_{playerId}_{stackKey}";
        return _fallbackStorage.TryGetValue(fallbackKey, out float val) ? val : 0f;
    }

    public static float SetStack(
        UnitBase unit,
        string stackKey,
        float value,
        string statBonus = null,
        StackTarget target = StackTarget.SelfOnly,
        Action<float> onSync = null,
        bool persistent = true)
    {
        if (unit == null || string.IsNullOrWhiteSpace(stackKey)) return 0f;

        int playerId = unit.OwningPlayerNumber;
        var player = playerId > 0 ? PlayerManager.Instance?.GetPlayer(playerId) : null;
        if (player != null)
        {
            player.SetProperty(stackKey, value, persistent);
            player.SetCounter(stackKey, (int)MathF.Round(value), persistent);
        }
        else
        {
            string fallbackKey = BuildFallbackKey(unit, stackKey);
            _fallbackStorage[fallbackKey] = value;
        }

        SyncStackEffects(unit, stackKey, value, statBonus, target, onSync);
        return value;
    }

    public static float AddStack(
        UnitBase unit,
        string stackKey,
        float delta = 1f,
        string statBonus = null,
        StackTarget target = StackTarget.SelfOnly,
        Action<float> onSync = null,
        bool persistent = true)
    {
        float current = GetStack(unit, stackKey, persistent);
        return SetStack(unit, stackKey, current + delta, statBonus, target, onSync, persistent);
    }

    public static void SyncStackEffects(
        UnitBase unit,
        string stackKey,
        float totalValue,
        string statBonus,
        StackTarget target,
        Action<float> onSync)
    {
        if (unit == null) return;

        // Apply stat bonus if specified
        if (!string.IsNullOrWhiteSpace(statBonus))
        {
            switch (target)
            {
                case StackTarget.SelfOnly:
                    ApplyStatBonusToUnit(unit, stackKey, statBonus, totalValue);
                    break;
                case StackTarget.StrongestOnBoard:
                    var strongest = unit.GetStrongestVersionInPlayerBoard() ?? unit;
                    foreach (var u in UnitBase.GetUnitsForBoard(unit.BoardId))
                    {
                        if (u != null && u.UnitName == unit.UnitName && u.OwningPlayerNumber == unit.OwningPlayerNumber)
                        {
                            float bonus = (u == strongest) ? totalValue : 0f;
                            ApplyStatBonusToUnit(u, stackKey, statBonus, bonus);
                        }
                    }
                    break;
                case StackTarget.AllOnBoard:
                    foreach (var u in UnitBase.GetUnitsForBoard(unit.BoardId))
                    {
                        if (u != null && u.UnitName == unit.UnitName && u.OwningPlayerNumber == unit.OwningPlayerNumber)
                        {
                            ApplyStatBonusToUnit(u, stackKey, statBonus, totalValue);
                        }
                    }
                    break;
            }
        }

        // Custom sync callback (e.g. updating synergy descriptions)
        onSync?.Invoke(totalValue);
    }

    private static void ApplyStatBonusToUnit(UnitBase u, string stackKey, string statBonus, float targetBonus)
    {
        if (u == null || !GodotObject.IsInstanceValid(u) || u.IsDead) return;
        float previous = u.GetKeyedPermanentStatBonus(stackKey, statBonus);
        float delta = targetBonus - previous;

        u.SetKeyedPermanentStatBonus(stackKey, statBonus, targetBonus);

        if (delta > 0f && u.Stats != null && !u.Stats.IsDead)
        {
            if (statBonus.Equals("health_max", StringComparison.OrdinalIgnoreCase) ||
                statBonus.Equals("healthmax", StringComparison.OrdinalIgnoreCase))
            {
                u.Stats.health_current = Mathf.Min(u.Stats.health_total, u.Stats.health_current + (int)delta);
                u.HealthBar3D?.UpdateBars();
            }
        }
    }

    public static void ClearFallbackStorage()
    {
        _fallbackStorage.Clear();
    }

    private static string BuildFallbackKey(UnitBase unit, string stackKey)
    {
        if (unit.BoardId <= 0 && unit.OwningPlayerNumber <= 0)
        {
            return $"unit_{unit.GetInstanceId()}_{stackKey}";
        }
        return $"{unit.BoardId}_{unit.OwningPlayerNumber}_{stackKey}";
    }
}
