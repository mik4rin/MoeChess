using System;
using Godot;

// Central event broker decoupling gameplay, economy, board, and UI.
[GlobalClass]
public partial class GameplayEvents : GodotObject
{
    // UNIT EVENTS

    public static event Action<int, UnitBase, int> OnUnitBought;
    public static void EmitUnitBought(int playerId, UnitBase unit, int cost)
    {
        OnUnitBought?.Invoke(playerId, unit, cost);
    }

    public static event Action<int, UnitBase, int> OnUnitSold;
    public static void EmitUnitSold(int playerId, UnitBase unit, int refund)
    {
        OnUnitSold?.Invoke(playerId, unit, refund);
    }

    public static event Action<UnitBase, int, Vector2I> OnUnitPlaced;
    public static void EmitUnitPlaced(UnitBase unit, int fromSlot, Vector2I toHex)
    {
        OnUnitPlaced?.Invoke(unit, fromSlot, toHex);
    }

    public static event Action<UnitBase, int> OnUnitCombined;
    public static void EmitUnitCombined(UnitBase unit, int starLevel)
    {
        OnUnitCombined?.Invoke(unit, starLevel);
    }

    // PLAYER & ECONOMY EVENTS

    public static event Action<int, int, int> OnPlayerGoldChanged;
    public static void EmitPlayerGoldChanged(int playerId, int newGold, int delta)
    {
        OnPlayerGoldChanged?.Invoke(playerId, newGold, delta);
    }

    public static event Action<int, int> OnPlayerLevelChanged;
    public static void EmitPlayerLevelChanged(int playerId, int newLevel)
    {
        OnPlayerLevelChanged?.Invoke(playerId, newLevel);
    }

    public static event Action<int, int, int> OnPlayerHealthChanged;
    public static void EmitPlayerHealthChanged(int playerId, int newHealth, int delta)
    {
        OnPlayerHealthChanged?.Invoke(playerId, newHealth, delta);
    }

    public static event Action<int> OnShopRerolled;
    public static void EmitShopRerolled(int playerId)
    {
        OnShopRerolled?.Invoke(playerId);
    }

    // BOARD SYNCHRONIZATION EVENT

    public static event Action<int> OnBoardStateChanged;
    public static void EmitBoardStateChanged(int playerId)
    {
        OnBoardStateChanged?.Invoke(playerId);
    }
}
