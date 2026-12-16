using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MoeChess.Players;

// Static facade for unit, player, and board gameplay actions.
[GlobalClass]
public partial class GameActions : GodotObject
{
    // 1. GLOBAL STATE & COMBAT INVARIANTS

    // True while combat simulation is active and board edits are locked.
    public static bool IsCombatOngoing(int playerId = 0)
    {
        if (CombatSimulationController.Instance is { IsStageLoopActive: true } stage)
            return stage.AreStageFieldsLocked;

        if (playerId > 0 && PlayerManager.Instance != null)
        {
            var pData = PlayerManager.Instance.GetPlayer(playerId);
            if (pData != null && (pData.State == PlayerLifecycleState.Combat || pData.State == PlayerLifecycleState.PostCombat))
                return true;

            var match = PlayerManager.Instance.GetMatchForPlayer(playerId);
            if (match != null && !match.IsFinished && (PlayerManager.Instance.IsInCombatRound || PlayerManager.Instance.IsCombatActive))
                return true;
        }

        bool simLocked = CombatSimulationController.Instance != null && CombatSimulationController.Instance.IsCombatLocked;
        bool pmActive = PlayerManager.Instance != null
            && (PlayerManager.Instance.IsInCombatRound || PlayerManager.Instance.IsCombatActive);
        bool simPhase = CombatSimulationController.Instance != null
            && (CombatSimulationController.Instance.IsCombatPhase || CombatSimulationController.Instance.IsPostCombatPhase);
        return simLocked || pmActive || simPhase;
    }

    // Normalizes player ID fallback to the local player or player 1.
    public static int ResolvePlayerId(int playerId = 0)
    {
        if (playerId <= 0 && PlayerManager.Instance != null)
            return PlayerManager.Instance.LocalPlayerId;
        return playerId > 0 ? playerId : 1;
    }

    // 2. BOARD SYNCHRONIZATION CASCADE (DRY 7-line repetition)

    // Syncs traits, snapshots, network, and shop after a board change.
    public static void NotifyBoardStateChanged(int playerId)
    {
        playerId = ResolvePlayerId(playerId);

        // 1. Recompute active traits and origins
        SynergyManager.MarkDirty(playerId);
        SynergyUI.Instance?.UpdateSynergies();

        // 2. Apply board-dependent effects before synchronizing and snapshotting units
        GameplayEvents.EmitBoardStateChanged(playerId);

        // 3. Synchronize PlayerData and snapshot
        PlayerManager.Instance?.SyncPlayerDataFromBoard(playerId);
        PlayerManager.Instance?.TakeBoardSnapshot(playerId);

        // 4. Network broadcast
        MoeChess.Network.NetworkManager.Instance?.BroadcastPlayerBoard(playerId);
        MoeChess.Network.NetworkManager.Instance?.BroadcastPlayerStats(playerId);

        // 5. Shop card upgrade glow & cache invalidation
        MoeChess.UI.ShopUI.Instance?.InvalidateBoardCache();
        MoeChess.UI.ShopUI.Instance?.UpdateAllCardsUpgradeGlows();
        MoeChess.UI.ShopUI.Instance?.RefreshEconomyState();
    }

    // 3. PLAYER & ECONOMY ACTIONS

    // Gets a player's current gold balance.
    public static int GetPlayerGold(int playerId)
    {
        if (playerId <= 0 && PlayerManager.Instance != null)
            playerId = PlayerManager.Instance.LocalPlayerId;
        return PlayerManager.Instance?.GetPlayer(playerId)?.Gold ?? 0;
    }

    // Gets a player's current health.
    public static int GetPlayerHealth(int playerId)
    {
        if (playerId <= 0 && PlayerManager.Instance != null)
            playerId = PlayerManager.Instance.LocalPlayerId;
        return PlayerManager.Instance?.GetPlayer(playerId)?.Health ?? 0;
    }

    // Gets a player's current level.
    public static int GetPlayerLevel(int playerId)
    {
        if (playerId <= 0 && PlayerManager.Instance != null)
            playerId = PlayerManager.Instance.LocalPlayerId;
        return PlayerManager.Instance?.GetPlayer(playerId)?.Level ?? 1;
    }

    // Gets a player's current XP.
    public static int GetPlayerXp(int playerId)
    {
        if (playerId <= 0 && PlayerManager.Instance != null)
            playerId = PlayerManager.Instance.LocalPlayerId;
        return PlayerManager.Instance?.GetPlayer(playerId)?.CurrentXp ?? 0;
    }

    public static int GetPlayerCounter(int playerId, string key, bool persistent = true)
    {
        if (playerId <= 0 && PlayerManager.Instance != null)
            playerId = PlayerManager.Instance.LocalPlayerId;
        return PlayerManager.Instance?.GetPlayer(playerId)?.GetCounter(key, persistent) ?? 0;
    }

    public static void SetPlayerCounter(int playerId, string key, int val, bool persistent = true)
    {
        if (playerId <= 0 && PlayerManager.Instance != null)
            playerId = PlayerManager.Instance.LocalPlayerId;
        PlayerManager.Instance?.GetPlayer(playerId)?.SetCounter(key, val, persistent);
    }

    public static int AddPlayerCounter(int playerId, string key, int delta = 1, bool persistent = true)
    {
        if (playerId <= 0 && PlayerManager.Instance != null)
            playerId = PlayerManager.Instance.LocalPlayerId;
        return PlayerManager.Instance?.GetPlayer(playerId)?.AddCounter(key, delta, persistent) ?? 0;
    }

    public static bool RemovePlayerCounter(int playerId, string key, int delta = 1, bool persistent = true)
    {
        if (playerId <= 0 && PlayerManager.Instance != null)
            playerId = PlayerManager.Instance.LocalPlayerId;
        return PlayerManager.Instance?.GetPlayer(playerId)?.RemoveCounter(key, delta, persistent) ?? false;
    }

    // Buys a shop unit, places it on bench, combines, and syncs board.
    public static bool BuyShopSlot(int playerId, int slotIndex)
    {
        playerId = ResolvePlayerId(playerId);
        if (MoeChess.UI.ShopUI.Instance != null)
        {
            return MoeChess.UI.ShopUI.Instance.BuySlotForPlayer(playerId, slotIndex);
        }
        return false;
    }

    // Buys 4 XP for 4 Gold if level cap (9) not reached.
    public static bool BuyXp(int playerId)
    {
        if (playerId <= 0 && PlayerManager.Instance != null)
            playerId = PlayerManager.Instance.LocalPlayerId;

        var player = PlayerManager.Instance?.GetPlayer(playerId);
        if (player == null || PlayerManager.Instance.IsSpectatingOnly(playerId) || player.Level >= 9 || player.Gold < 4) return false;

        int oldLevel = player.Level;
        if (player.BuyXp())
        {
            GameChatLog.BoughtXp(player.Level, player.CurrentXp, player.MaxXp);
            GameplayEvents.EmitPlayerGoldChanged(playerId, player.Gold, -4);
            if (player.Level != oldLevel)
            {
                GameplayEvents.EmitPlayerLevelChanged(playerId, player.Level);
            }
            PlayerManager.Instance?.EmitPlayersUpdated();
            MoeChess.Network.NetworkManager.Instance?.BroadcastPlayerStats(playerId);
            MoeChess.UI.ShopUI.Instance?.RefreshEconomyState();
            return true;
        }
        return false;
    }

    // Adds gold to a player's balance with event dispatch.
    public static bool AddGold(int playerId, int amount, string reason = "")
    {
        if (amount <= 0) return false;
        if (playerId <= 0 && PlayerManager.Instance != null)
            playerId = PlayerManager.Instance.LocalPlayerId;

        var player = PlayerManager.Instance?.GetPlayer(playerId);
        if (player == null) return false;

        player.Gold += amount;
        GameplayEvents.EmitPlayerGoldChanged(playerId, player.Gold, amount);
        PlayerManager.Instance?.EmitPlayersUpdated();
        MoeChess.UI.ShopUI.Instance?.RefreshEconomyState();
        return true;
    }

    // Deducts gold from a player's balance if sufficient funds exist.
    public static bool SpendGold(int playerId, int amount, string reason = "")
    {
        if (amount <= 0) return false;
        if (playerId <= 0 && PlayerManager.Instance != null)
            playerId = PlayerManager.Instance.LocalPlayerId;

        var player = PlayerManager.Instance?.GetPlayer(playerId);
        if (player == null || PlayerManager.Instance.IsSpectatingOnly(playerId) || player.Gold < amount) return false;

        player.Gold -= amount;
        GameplayEvents.EmitPlayerGoldChanged(playerId, player.Gold, -amount);
        PlayerManager.Instance?.EmitPlayersUpdated();
        MoeChess.UI.ShopUI.Instance?.RefreshEconomyState();
        return true;
    }

    // Applies combat damage to a player with elimination check and event dispatch.
    public static void DamagePlayer(int playerId, int damage)
    {
        if (damage <= 0) return;
        var player = PlayerManager.Instance?.GetPlayer(playerId);
        if (player == null) return;

        player.TakeDamage(damage);
        GameplayEvents.EmitPlayerHealthChanged(playerId, player.Health, -damage);
        PlayerManager.Instance?.EmitPlayersUpdated();
    }

    // 4. UNIT LIFECYCLE ACTIONS

    // Sells a unit, refunds gold, removes references, and syncs board.
    public static bool SellUnit(UnitBase unit)
    {
        if (!GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion()) return false;

        Vector3 itemReturnPosition = unit.GlobalPosition;

        int localId = ResolvePlayerId(unit.OwningPlayerNumber);

        // Block selling field units during active combat
        bool wasOnField = unit.CurrentState == UnitState.OnField ||
            (unit.CurrentState == UnitState.Dragging && UnitDragController.Instance?.DraggedUnit == unit && UnitDragController.Instance.PreDragHex.X >= 0);
        if (wasOnField && IsCombatOngoing(localId))
            return false;

        var net = MoeChess.Network.NetworkManager.Instance;
        bool isAnvil = ItemAnvilDefinition.IsAnvil(unit);
        if (isAnvil)
        {
            var owner = PlayerManager.Instance?.GetPlayer(localId);
            int slot = unit.BenchSlotIndex >= 0 ? unit.BenchSlotIndex : UnitDragController.Instance?.PreDragSlot ?? -1;
            if (owner == null || unit.OwningPlayerNumber != localId || PlayerManager.Instance.IsSpectatingOnly(localId) || slot < 0
                || !owner.BenchUnits.Any(entry => entry.BenchSlot == slot && ItemAnvilDefinition.IsAnvil(entry))) return false;
            if (localId == PlayerManager.Instance.LocalPlayerId && MoeChess.UI.ShopUI.Instance?.HasActiveAnvilOffer == true) return false;
            if (net is not { IsConnectedToGame: true, IsHost: false } && ItemAnvilService.Instance?.CanOpen(localId) != true) return false;
        }
        if (net != null && net.IsConnectedToGame && !net.IsHost)
        {
            int slot = unit.BenchSlotIndex;
            Vector2I hx = unit.HexCoord;
            if (UnitDragController.Instance != null && UnitDragController.Instance.DraggedUnit == unit)
            {
                if (slot < 0 && UnitDragController.Instance.PreDragSlot >= 0)
                    slot = UnitDragController.Instance.PreDragSlot;
                if (hx.X < 0 && UnitDragController.Instance.PreDragHex.X >= 0)
                    hx = UnitDragController.Instance.PreDragHex;
                UnitDragController.Instance.ClearDragState(unit);
            }
            MoeChess.UI.ShopUI.Instance?.HideSellOverlay();
            net.RequestSellUnit(localId, hx, slot);
            return true;
        }

        int benchSlotToRemove = unit.BenchSlotIndex;
        Vector2I hexToRemove = unit.HexCoord;

        // Reset active drag visuals while keeping pre-drag coordinates
        if (UnitDragController.Instance != null && UnitDragController.Instance.DraggedUnit == unit)
        {
            if (benchSlotToRemove < 0 && UnitDragController.Instance.PreDragSlot >= 0)
                benchSlotToRemove = UnitDragController.Instance.PreDragSlot;
            if (hexToRemove.X < 0 && UnitDragController.Instance.PreDragHex.X >= 0)
                hexToRemove = UnitDragController.Instance.PreDragHex;

            UnitDragController.Instance.ClearDragState(unit);
        }

        MoeChess.UI.ShopUI.Instance?.HideSellOverlay();

        var pLocal = PlayerManager.Instance?.GetPlayer(localId);
        var homeBoard = PlayerManager.Instance?.GetBoard(localId);
        var activeBench = UnitDragController.Instance != null
            ? UnitDragController.Instance.GetActiveBenchForUnit(unit)
            : homeBoard?.PlayerBench;
        var activeHexField = UnitDragController.Instance != null
            ? UnitDragController.Instance.EffectivePlayerHexField
            : homeBoard?.PlayerHexField;

        // 1. Calculate refund and credit player
        int refund = isAnvil ? 0 : unit.GetSellPrice();
        if (pLocal != null)
        {
            pLocal.Gold += refund;
            GameChatLog.Sold(unit.UnitName, refund, pLocal.Gold);
            GameplayEvents.EmitPlayerGoldChanged(localId, pLocal.Gold, refund);
        }

        // 2. Remove from bench and hex field nodes
        if (benchSlotToRemove >= 0)
        {
            activeBench?.Call("unbench_unit", benchSlotToRemove);
            homeBoard?.PlayerBench?.Call("unbench_unit", benchSlotToRemove);
        }
        if (hexToRemove.X >= 0)
        {
            activeHexField?.Call("unplace_unit", hexToRemove.X, hexToRemove.Y);
            homeBoard?.PlayerHexField?.Call("unplace_unit", hexToRemove.X, hexToRemove.Y);
        }

        // Handle visitor enemy bench duplicate cleanup
        if (homeBoard != null && homeBoard.PlayerBench != null && activeBench != homeBoard.PlayerBench)
        {
            for (int s = 0; s < 10; s++)
            {
                var hu = homeBoard.PlayerBench.Call("get_unit_at_slot", s).AsGodotObject() as UnitBase;
                if (hu != null && GodotObject.IsInstanceValid(hu) && hu.UnitName == unit.UnitName && hu.Stats.star_lv == unit.Stats.star_lv)
                {
                    homeBoard.PlayerBench.Call("unbench_unit", s);
                    hu.GetParent()?.RemoveChild(hu);
                    hu.QueueFree();
                    break;
                }
            }
        }

        // 3. Remove from PlayerData lists and snapshots
        if (pLocal != null)
        {
            if (benchSlotToRemove >= 0)
            {
                pLocal.BenchUnits.RemoveAll(b => b.BenchSlot == benchSlotToRemove);
                pLocal.SnapshotBenchUnits?.RemoveAll(b => b.BenchSlot == benchSlotToRemove);
            }
            else if (hexToRemove.X < 0)
            {
                var firstBench = pLocal.BenchUnits.Find(b => b.UnitName == unit.UnitName && b.StarLevel == unit.Stats.star_lv);
                if (firstBench != null) pLocal.BenchUnits.Remove(firstBench);
                var firstSnap = pLocal.SnapshotBenchUnits?.Find(b => b.UnitName == unit.UnitName && b.StarLevel == unit.Stats.star_lv);
                if (firstSnap != null) pLocal.SnapshotBenchUnits.Remove(firstSnap);
            }

            if (hexToRemove.X >= 0)
            {
                pLocal.DeployedUnits.RemoveAll(d => d.HexRow == hexToRemove.X && d.HexCol == hexToRemove.Y);
                pLocal.SnapshotDeployedUnits?.RemoveAll(d => d.HexRow == hexToRemove.X && d.HexCol == hexToRemove.Y);
            }
            else if (benchSlotToRemove < 0)
            {
                var firstDep = pLocal.DeployedUnits.Find(d => d.UnitName == unit.UnitName && d.StarLevel == unit.Stats.star_lv);
                if (firstDep != null) pLocal.DeployedUnits.Remove(firstDep);
                var firstSnap = pLocal.SnapshotDeployedUnits?.Find(d => d.UnitName == unit.UnitName && d.StarLevel == unit.Stats.star_lv);
                if (firstSnap != null) pLocal.SnapshotDeployedUnits.Remove(firstSnap);
            }

            if (!IsCombatOngoing(localId)) pLocal.CreateBoardSnapshot();
        }

        HexBattleGrid.Instance?.RemoveUnit(unit, localId);

        // 4. Detach from tree before synchronizing board data
        unit.GetParent()?.RemoveChild(unit);

        ItemInventory.ReturnItems(pLocal, unit.Stats.items.Select(item => (item, itemReturnPosition)));

        // 5. Emit event
        GameplayEvents.EmitUnitSold(localId, unit, refund);

        // 6. Centralized board cascade
        NotifyBoardStateChanged(localId);

        // 7. Return unit to shared pool & free node
        if (!isAnvil) MoeChess.Network.NetworkManager.Instance?.ReturnUnitToPool(unit.UnitName, unit.Stats.star_lv);
        unit.QueueFree();
		if (isAnvil) ItemAnvilService.Instance?.Open(localId);

        return true;
    }

    // 5. QUERIES & BOARD POSITION HELPERS

    // Counts units placed on the player's combat hex field.
    public static int GetFieldedUnitCount(int playerId = 0)
    {
        if (playerId <= 0 && PlayerManager.Instance != null)
            playerId = PlayerManager.Instance.LocalPlayerId;

        var board = PlayerManager.Instance?.GetBoard(playerId);
        var hexField = board?.PlayerHexField;
        if (hexField == null && UnitDragController.Instance != null)
            hexField = UnitDragController.Instance.EffectivePlayerHexField;

        if (hexField == null) return 0;

        int count = 0;
        for (int r = 0; r < 4; r++)
        {
            for (int c = 0; c < 9; c++)
            {
                var u = hexField.Call("get_unit_at_hex", r, c).AsGodotObject() as UnitBase;
                if (u != null && GodotObject.IsInstanceValid(u) && !u.Stats.IsDead && !u.IsQueuedForDeletion() && u.OwningPlayerNumber == playerId)
                {
                    count++;
                }
            }
        }
        return count;
    }

    // Finds the first empty hex on the player's field (back-to-front).
    public static Vector2I FindFirstFreePlayerHex(int playerId = 0)
    {
        if (playerId <= 0 && PlayerManager.Instance != null)
            playerId = PlayerManager.Instance.LocalPlayerId;

        var board = PlayerManager.Instance?.GetBoard(playerId);
        var hexField = board?.PlayerHexField;
        if (hexField == null && UnitDragController.Instance != null)
            hexField = UnitDragController.Instance.EffectivePlayerHexField;

        if (hexField == null) return new Vector2I(-1, -1);

        for (int r = 3; r >= 0; r--)
        {
            for (int c = 0; c < 9; c++)
            {
                var occ = hexField.Call("get_unit_at_hex", r, c).AsGodotObject() as UnitBase;
                if (occ == null || !GodotObject.IsInstanceValid(occ) || occ.Stats.IsDead)
                {
                    return new Vector2I(r, c);
                }
            }
        }
        return new Vector2I(-1, -1);
    }

    // Finds the first empty slot on the player's bench.
    public static int FindFirstEmptyBenchSlot(int playerId = 0)
    {
        if (playerId <= 0 && PlayerManager.Instance != null)
            playerId = PlayerManager.Instance.LocalPlayerId;

        var board = PlayerManager.Instance?.GetBoard(playerId);
        var bench = board?.PlayerBench;
        if (bench == null && UnitDragController.Instance != null)
            bench = UnitDragController.Instance.EffectivePlayerBench;

        if (bench == null) return -1;

        try
        {
            return (int)bench.Call("find_empty_slot");
        }
        catch
        {
            return -1;
        }
    }

    // 6. BOARD MANIPULATION ACTIONS

    // Deploys or moves a unit to a target hex and syncs board state.
    public static bool DeployUnitToHex(UnitBase unit, Vector2I targetHex, bool enforceCap = true)
    {
        if (ItemAnvilDefinition.IsAnvil(unit)) return false;
        if (unit == null || !GodotObject.IsInstanceValid(unit) || targetHex.X < 0 || targetHex.Y < 0) return false;

        int playerId = unit.OwningPlayerNumber;
        if (playerId <= 0 && PlayerManager.Instance != null) playerId = PlayerManager.Instance.LocalPlayerId;

        // Block deploying or moving field units during active combat
        if (IsCombatOngoing(playerId))
            return false;

        // If deploying a benched unit, enforce player's field unit cap
        if (enforceCap && unit.CurrentState == UnitState.Benched)
        {
            var pData = PlayerManager.Instance?.GetPlayer(playerId);
            if (pData != null && GetFieldedUnitCount(playerId) >= pData.MaxFieldUnits)
            {
                return false;
            }
        }

        var board = PlayerManager.Instance?.GetBoard(playerId);
        var hexField = board?.PlayerHexField ?? UnitDragController.Instance?.EffectivePlayerHexField;
        var bench = board?.PlayerBench ?? UnitDragController.Instance?.EffectivePlayerBench;

        if (hexField == null) return false;

        // Check if destination is occupied
        var occupant = hexField.Call("get_unit_at_hex", targetHex.X, targetHex.Y).AsGodotObject() as UnitBase;
        if (occupant != null && occupant != unit && GodotObject.IsInstanceValid(occupant) && !occupant.Stats.IsDead)
        {
            return false;
        }

        // Unseat from old bench or hex
        if (unit.BenchSlotIndex >= 0 && bench != null)
        {
            bench.Call("unbench_unit", unit.BenchSlotIndex);
        }
        else if (unit.HexCoord.X >= 0 && hexField != null)
        {
            hexField.Call("unplace_unit", unit.HexCoord.X, unit.HexCoord.Y);
        }

        // Place on target hex
        hexField.Call("place_unit", targetHex.X, targetHex.Y, unit);
        Vector3 targetPos = (Vector3)hexField.Call("get_hex_global_position", targetHex.X, targetHex.Y);

        unit.BenchSlotIndex = -1;
        unit.HexCoord = targetHex;
        unit.CurrentState = UnitState.OnField;
        unit.OnDropped(targetPos, false, -1);
        unit.MarkFieldDeployed();

        HexBattleGrid.Instance?.SetUnitAt(targetHex, unit, playerId);
        NotifyBoardStateChanged(playerId);
        return true;
    }

    public static void EnforceTeamSizeCap(int playerId)
    {
        var player = PlayerManager.Instance?.GetPlayer(playerId);
        if (player == null || !player.IsAlive) return;
        int cap = player.MaxFieldUnits;
        int fielded = GetFieldedUnitCount(playerId);
        if (fielded <= cap) return;
        if (IsCombatOngoing(playerId))
        {
            if (playerId == (PlayerManager.Instance?.LocalPlayerId ?? 1))
                MoeChess.UI.ShopUI.Instance?.ShowWarning($"Team limit exceeded ({fielded}/{cap}) — extra unit will be benched (or sold if bench is full) after this round.", 6f);
            return;
        }

        var actions = new List<string>();
        while (GetFieldedUnitCount(playerId) > player.MaxFieldUnits)
        {
            var victim = UnitBase.GetUnitsForOwner(playerId)
                .Where(u => GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion()
                    && u.CurrentState == UnitState.OnField && !u.IsSummonedUnit && !ItemAnvilDefinition.IsAnvil(u))
                .OrderByDescending(u => u.LastDeployedOrder)
                .ThenByDescending(u => u.HexCoord.X).ThenByDescending(u => u.HexCoord.Y)
                .FirstOrDefault();
            if (victim == null) break;
            string name = victim.UnitName;
            if (RecallUnitToBench(victim)) actions.Add($"{name} moved to bench");
            else
            {
                if (!SellUnit(victim)) break;
                actions.Add($"{name} sold (bench full)");
            }
        }
        if (playerId == (PlayerManager.Instance?.LocalPlayerId ?? 1) && actions.Count > 0)
            MoeChess.UI.ShopUI.Instance?.ShowWarning($"Team limit exceeded ({player.MaxFieldUnits} max): {string.Join(", ", actions)}.", 6f);
    }

    // Recalls a field unit to bench (first empty slot if targetSlot < 0).
    public static bool RecallUnitToBench(UnitBase unit, int targetSlot = -1)
    {
        if (unit == null || !GodotObject.IsInstanceValid(unit)) return false;

        int playerId = ResolvePlayerId(unit.OwningPlayerNumber);

        // Guard against recalling units while combat is actively ongoing
        if (unit.CurrentState == UnitState.OnField && IsCombatOngoing(playerId))
            return false;

        var board = PlayerManager.Instance?.GetBoard(playerId);
        var hexField = board?.PlayerHexField ?? UnitDragController.Instance?.EffectivePlayerHexField;
        var bench = board?.PlayerBench ?? UnitDragController.Instance?.EffectivePlayerBench;

        if (bench == null) return false;

        if (targetSlot < 0)
        {
            targetSlot = FindFirstEmptyBenchSlot(playerId);
            if (targetSlot < 0) return false;
        }

        var occupant = bench.Call("get_unit_at_slot", targetSlot).AsGodotObject() as UnitBase;
        if (occupant != null && occupant != unit && GodotObject.IsInstanceValid(occupant))
        {
            return false;
        }

        if (unit.HexCoord.X >= 0 && hexField != null)
        {
            hexField.Call("unplace_unit", unit.HexCoord.X, unit.HexCoord.Y);
        }
        else if (unit.BenchSlotIndex >= 0 && bench != null)
        {
            bench.Call("unbench_unit", unit.BenchSlotIndex);
        }

        bench.Call("bench_unit", targetSlot, unit);
        Vector3 targetPos = (Vector3)bench.Call("get_slot_global_position", targetSlot);

        unit.HexCoord = new Vector2I(-1, -1);
        unit.BenchSlotIndex = targetSlot;
        unit.CurrentState = UnitState.Benched;
        unit.OnDropped(targetPos, true, targetSlot);

        HexBattleGrid.Instance?.RemoveUnit(unit, playerId);
        NotifyBoardStateChanged(playerId);
        return true;
    }

    // Swaps the positions of two units across hex and bench.
    public static bool SwapUnits(UnitBase unitA, UnitBase unitB)
    {
        if (unitA == null || unitB == null || !GodotObject.IsInstanceValid(unitA) || !GodotObject.IsInstanceValid(unitB)) return false;
        if (unitA == unitB) return true;
        if ((ItemAnvilDefinition.IsAnvil(unitA) || ItemAnvilDefinition.IsAnvil(unitB))
            && (unitA.HexCoord.X >= 0 || unitB.HexCoord.X >= 0)) return false;

        int pA = ResolvePlayerId(unitA.OwningPlayerNumber);
        int pB = ResolvePlayerId(unitB.OwningPlayerNumber);
        if (pA != pB) return false;

        var stateA = unitA.CurrentState;
        var hexA = unitA.HexCoord;
        int slotA = unitA.BenchSlotIndex;

        var stateB = unitB.CurrentState;
        var hexB = unitB.HexCoord;
        int slotB = unitB.BenchSlotIndex;

        if ((stateA != UnitState.OnField && stateA != UnitState.Benched) ||
            (stateB != UnitState.OnField && stateB != UnitState.Benched))
        {
            return false;
        }

        // Guard against swapping units on field while combat is ongoing
        if ((stateA == UnitState.OnField || stateB == UnitState.OnField) && IsCombatOngoing(pA))
            return false;

        // Case 1: Both on field
        if (stateA == UnitState.OnField && stateB == UnitState.OnField)
        {
            var hexField = PlayerManager.Instance?.GetBoard(pA)?.PlayerHexField ?? UnitDragController.Instance?.EffectivePlayerHexField;
            if (hexField == null) return false;

            hexField.Call("unplace_unit", hexA.X, hexA.Y);
            hexField.Call("unplace_unit", hexB.X, hexB.Y);

            hexField.Call("place_unit", hexB.X, hexB.Y, unitA);
            hexField.Call("place_unit", hexA.X, hexA.Y, unitB);

            Vector3 posB = (Vector3)hexField.Call("get_hex_global_position", hexB.X, hexB.Y);
            Vector3 posA = (Vector3)hexField.Call("get_hex_global_position", hexA.X, hexA.Y);

            unitA.HexCoord = hexB;
            unitA.OnDropped(posB, false, -1);
            unitB.HexCoord = hexA;
            unitB.OnDropped(posA, false, -1);

            HexBattleGrid.Instance?.SetUnitAt(hexB, unitA, pA);
            HexBattleGrid.Instance?.SetUnitAt(hexA, unitB, pA);

            NotifyBoardStateChanged(pA);
            return true;
        }

        // Case 2: Both on bench
        if (stateA == UnitState.Benched && stateB == UnitState.Benched)
        {
            var bench = PlayerManager.Instance?.GetBoard(pA)?.PlayerBench ?? UnitDragController.Instance?.EffectivePlayerBench;
            if (bench == null) return false;

            bench.Call("unbench_unit", slotA);
            bench.Call("unbench_unit", slotB);

            bench.Call("bench_unit", slotB, unitA);
            bench.Call("bench_unit", slotA, unitB);

            Vector3 posB = (Vector3)bench.Call("get_slot_global_position", slotB);
            Vector3 posA = (Vector3)bench.Call("get_slot_global_position", slotA);

            unitA.BenchSlotIndex = slotB;
            unitA.OnDropped(posB, true, slotB);
            unitB.BenchSlotIndex = slotA;
            unitB.OnDropped(posA, true, slotA);

            NotifyBoardStateChanged(pA);
            return true;
        }

        // Case 3: One on field, one on bench
        var fieldUnit = stateA == UnitState.OnField ? unitA : unitB;
        var benchUnit = stateA == UnitState.Benched ? unitA : unitB;
        var fHex = fieldUnit.HexCoord;
        int bSlot = benchUnit.BenchSlotIndex;
        int pId = pA;

        var bBoard = PlayerManager.Instance?.GetBoard(pId);
        var hf = bBoard?.PlayerHexField ?? UnitDragController.Instance?.EffectivePlayerHexField;
        var bn = bBoard?.PlayerBench ?? UnitDragController.Instance?.EffectivePlayerBench;
        if (hf == null || bn == null) return false;

        hf.Call("unplace_unit", fHex.X, fHex.Y);
        bn.Call("unbench_unit", bSlot);

        hf.Call("place_unit", fHex.X, fHex.Y, benchUnit);
        bn.Call("bench_unit", bSlot, fieldUnit);

        Vector3 hPos = (Vector3)hf.Call("get_hex_global_position", fHex.X, fHex.Y);
        Vector3 bPos = (Vector3)bn.Call("get_slot_global_position", bSlot);

        benchUnit.HexCoord = fHex;
        benchUnit.BenchSlotIndex = -1;
        benchUnit.CurrentState = UnitState.OnField;
        benchUnit.OnDropped(hPos, false, -1);

        fieldUnit.HexCoord = new Vector2I(-1, -1);
        fieldUnit.BenchSlotIndex = bSlot;
        fieldUnit.CurrentState = UnitState.Benched;
        fieldUnit.OnDropped(bPos, true, bSlot);

        HexBattleGrid.Instance?.SetUnitAt(fHex, benchUnit, pId);
        HexBattleGrid.Instance?.RemoveUnit(fieldUnit, pId);

        NotifyBoardStateChanged(pId);
        return true;
    }

    // Returns owned star copy counts ("star1", "star2", "star3", "total").
    public static Godot.Collections.Dictionary<string, int> GetUnitStarCounts(int playerId, string unitName)
    {
        var result = new Godot.Collections.Dictionary<string, int>
        {
            ["star1"] = 0,
            ["star2"] = 0,
            ["star3"] = 0,
            ["total"] = 0
        };

        if (string.IsNullOrEmpty(unitName)) return result;
        if (playerId <= 0 && PlayerManager.Instance != null) playerId = PlayerManager.Instance.LocalPlayerId;

        // 1. Authoritative check on live scene units
        int liveCount = 0;
        foreach (var u in UnitBase.AllUnits)
        {
            if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion() && (u.Stats == null || !u.Stats.IsDead)
                && u.OwningPlayerNumber == playerId && string.Equals(u.UnitName, unitName, StringComparison.OrdinalIgnoreCase))
            {
                int star = u.Stats?.star_lv ?? 1;
                if (star == 1) result["star1"]++;
                else if (star == 2) result["star2"]++;
                else if (star >= 3) result["star3"]++;
                result["total"]++;
                liveCount++;
            }
        }

        if (liveCount > 0) return result;

        // 2. Fallback to player data if no live scene units active
        var player = PlayerManager.Instance?.GetPlayer(playerId);
        if (player == null) return result;

        void CountPlacements(IEnumerable<UnitPlacementData> list)
        {
            if (list == null) return;
            foreach (var u in list)
            {
                if (string.Equals(u.UnitName, unitName, StringComparison.OrdinalIgnoreCase))
                {
                    if (u.StarLevel == 1) result["star1"]++;
                    else if (u.StarLevel == 2) result["star2"]++;
                    else if (u.StarLevel >= 3) result["star3"]++;
                    result["total"]++;
                }
            }
        }

        CountPlacements(player.DeployedUnits);
        CountPlacements(player.BenchUnits);
        return result;
    }

    // 7. CROWD CONTROL & STATUS ACTIONS

    // Applies a crowd control status to a unit for duration seconds.
    public static bool ApplyCrowdControl(UnitBase unit, string ccType, float duration)
    {
        if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.Stats == null || string.IsNullOrEmpty(ccType))
            return false;

        unit.AddTempBuff(ccType, duration);
        unit.HealthBar3D?.UpdateBars();
        return true;
    }

    // Removes a crowd control status from a unit.
    public static bool RemoveCrowdControl(UnitBase unit, string ccType)
    {
        if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.Stats == null || string.IsNullOrEmpty(ccType))
            return false;

        unit.RemoveTempBuff(ccType);
        unit.HealthBar3D?.UpdateBars();
        return true;
    }

    // 8. UNIT STACKS ACTIONS (Persistent across rounds vs Round-scoped)

    public static float GetUnitStack(UnitBase unit, string key, bool persistAcrossRounds = false)
    {
        if (unit == null || !GodotObject.IsInstanceValid(unit)) return 0f;
        return unit.GetStack(key, persistAcrossRounds);
    }

    public static void AddUnitStack(UnitBase unit, string key, float amount = 1f, bool persistAcrossRounds = false)
    {
        if (unit == null || !GodotObject.IsInstanceValid(unit)) return;
        unit.AddStack(key, amount, persistAcrossRounds);
    }

    public static void SetUnitStack(UnitBase unit, string key, float amount, bool persistAcrossRounds = false)
    {
        if (unit == null || !GodotObject.IsInstanceValid(unit)) return;
        unit.SetStack(key, amount, persistAcrossRounds);
    }

    public static bool RemoveUnitStack(UnitBase unit, string key, float amount = 1f, bool persistAcrossRounds = false)
    {
        if (unit == null || !GodotObject.IsInstanceValid(unit)) return false;
        return unit.RemoveStack(key, amount, persistAcrossRounds);
    }

    public static void ClearUnitStacks(UnitBase unit, bool persistAcrossRounds = false)
    {
        if (unit == null || !GodotObject.IsInstanceValid(unit)) return;
        unit.ClearStacks(persistAcrossRounds);
    }

    // 9. UNIT FILTERING & TARGET SELECTION

    public enum UnitPickCriterion
    {
        Weakest,          // Lowest current HP
        Strongest,        // Highest current HP
        LowestHp,         // Lowest current HP
        HighestHp,        // Highest current HP
        LowestHpPercent,  // Lowest HP ratio (health_current / health_total)
        HighestHpPercent, // Highest HP ratio
        HighestAd,        // Highest physical attack damage
        HighestAp,        // Highest ability power
        HighestAtkSpd,    // Highest effective attack speed
        LowestArmor,      // Lowest armor
        LowestMagicRes,   // Lowest magic resistance
        ClosestTo,        // Closest Euclidean distance to reference position
        FurthestFrom,     // Furthest Euclidean distance to reference position
        Random            // Random valid unit
    }

    public static UnitBase PickUnitFromGroup(
        IEnumerable<UnitBase> units,
        UnitPickCriterion criterion,
        Predicate<UnitBase> filter = null,
        Vector3? referencePosition = null)
    {
        if (units == null) return null;
        if (criterion == UnitPickCriterion.Random)
        {
            var picked = PickUnitsFromGroup(units, criterion, 1, filter, referencePosition);
            return picked.Count > 0 ? picked[0] : null;
        }

        Comparison<UnitBase> comparison = GetUnitComparison(criterion, referencePosition);
        UnitBase best = null;
        foreach (var u in units)
        {
            if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion() && u.Stats != null && !u.Stats.IsDead)
            {
                if (filter == null || filter(u))
                {
                    if (best == null || comparison(u, best) < 0)
                    {
                        best = u;
                    }
                }
            }
        }
        return best;
    }

    public static List<UnitBase> PickUnitsFromGroup(
        IEnumerable<UnitBase> units,
        UnitPickCriterion criterion,
        int count = 1,
        Predicate<UnitBase> filter = null,
        Vector3? referencePosition = null)
    {
        var result = new List<UnitBase>();
        if (units == null || count <= 0) return result;

        if (count == 1 && criterion != UnitPickCriterion.Random)
        {
            var single = PickUnitFromGroup(units, criterion, filter, referencePosition);
            if (single != null) result.Add(single);
            return result;
        }

        var pool = new List<UnitBase>();
        foreach (var u in units)
        {
            if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion() && u.Stats != null && !u.Stats.IsDead)
            {
                if (filter == null || filter(u))
                {
                    pool.Add(u);
                }
            }
        }

        if (pool.Count == 0) return result;

        if (criterion == UnitPickCriterion.Random)
        {
            for (int i = pool.Count - 1; i > 0; i--)
            {
                int j = (int)(GD.Randi() % (uint)(i + 1));
                (pool[i], pool[j]) = (pool[j], pool[i]);
            }
        }
        else
        {
            pool.Sort(GetUnitComparison(criterion, referencePosition));
        }

        int pickCount = Math.Min(count, pool.Count);
        for (int i = 0; i < pickCount; i++)
        {
            result.Add(pool[i]);
        }
        return result;
    }

    private static Comparison<UnitBase> GetUnitComparison(UnitPickCriterion criterion, Vector3? referencePosition)
    {
        return criterion switch
        {
            UnitPickCriterion.Weakest or UnitPickCriterion.LowestHp =>
                (a, b) => a.Stats.health_current.CompareTo(b.Stats.health_current),

            UnitPickCriterion.Strongest or UnitPickCriterion.HighestHp =>
                (a, b) => b.Stats.health_current.CompareTo(a.Stats.health_current),

            UnitPickCriterion.LowestHpPercent =>
                (a, b) => ((float)a.Stats.health_current / Math.Max(1, a.Stats.health_total))
                    .CompareTo((float)b.Stats.health_current / Math.Max(1, b.Stats.health_total)),

            UnitPickCriterion.HighestHpPercent =>
                (a, b) => ((float)b.Stats.health_current / Math.Max(1, b.Stats.health_total))
                    .CompareTo((float)a.Stats.health_current / Math.Max(1, a.Stats.health_total)),

            UnitPickCriterion.HighestAd =>
                (a, b) => b.Stats.atk_dmg.CompareTo(a.Stats.atk_dmg),

            UnitPickCriterion.HighestAp =>
                (a, b) => b.Stats.ap.CompareTo(a.Stats.ap),

            UnitPickCriterion.HighestAtkSpd =>
                (a, b) => b.Stats.GetEffectiveAttackSpeed().CompareTo(a.Stats.GetEffectiveAttackSpeed()),

            UnitPickCriterion.LowestArmor =>
                (a, b) => a.Stats.armor.CompareTo(b.Stats.armor),

            UnitPickCriterion.LowestMagicRes =>
                (a, b) => a.Stats.magicres.CompareTo(b.Stats.magicres),

            UnitPickCriterion.ClosestTo when referencePosition.HasValue =>
                (a, b) => a.GlobalPosition.DistanceSquaredTo(referencePosition.Value)
                    .CompareTo(b.GlobalPosition.DistanceSquaredTo(referencePosition.Value)),

            UnitPickCriterion.FurthestFrom when referencePosition.HasValue =>
                (a, b) => b.GlobalPosition.DistanceSquaredTo(referencePosition.Value)
                    .CompareTo(a.GlobalPosition.DistanceSquaredTo(referencePosition.Value)),

            _ => (a, b) => 0
        };
    }

    // Helper to pick units with string criterion name (convenient for GDScript).
    public static UnitBase PickUnit(IEnumerable<UnitBase> units, string criterionName, Predicate<UnitBase> filter = null)
    {
        if (Enum.TryParse<UnitPickCriterion>(criterionName, true, out var parsed))
            return PickUnitFromGroup(units, parsed, filter);
        return PickUnitFromGroup(units, UnitPickCriterion.Weakest, filter);
    }

    // GDScript-friendly overload taking Godot.Collections.Array.
    public static UnitBase PickUnit(Godot.Collections.Array units, string criterionName)
    {
        var list = new List<UnitBase>();
        if (units != null)
        {
            foreach (var item in units)
            {
                if (item.AsGodotObject() is UnitBase u) list.Add(u);
            }
        }
        if (Enum.TryParse<UnitPickCriterion>(criterionName, true, out var parsed))
            return PickUnitFromGroup(list, parsed);
        return PickUnitFromGroup(list, UnitPickCriterion.Weakest);
    }

    public static int GetEsperBonusTargetLimit(int takedowns) => MisakaUnit.GetBonusTargetLimit(takedowns);
    public static float GetEsperBonusTrueDmgRate(int takedowns) => MisakaUnit.GetBonusTrueDmgRate(takedowns);
    public static string FormatSynergyDescriptionForPlayer(int playerId, string synergyId, int activeTier = 0) =>
        SynergyTable.FormatDescriptionForPlayer(playerId, synergyId, activeTier);

    public static float ParseSynergyTierValue(string raw, int tier) =>
        SynergyTable.ParseTierValue(raw, tier);

    public static bool SpawnFloatingCombatText(Vector3 pos, float amount, int damageType, bool isCrit) =>
        FloatingCombatText.Spawn(pos, amount, (DamageType)damageType, isCrit) != null;

    // Helper to get all alive units owned by a player on their board.
    public static List<UnitBase> GetPlayerUnits(int playerId, bool onFieldOnly = true)
    {
        if (playerId <= 0 && PlayerManager.Instance != null) playerId = PlayerManager.Instance.LocalPlayerId;
        var list = new List<UnitBase>();
        foreach (var u in UnitBase.AllUnits)
        {
            if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion() && !u.Stats.IsDead
                && u.OwningPlayerNumber == playerId && (!onFieldOnly || u.CurrentState == UnitState.OnField))
            {
                list.Add(u);
            }
        }
        return list;
    }

    // Helper to get all alive enemy units relative to a player.
    public static List<UnitBase> GetEnemyUnits(int playerId, int boardId = 0)
    {
        if (playerId <= 0 && PlayerManager.Instance != null) playerId = PlayerManager.Instance.LocalPlayerId;
        var list = new List<UnitBase>();
        foreach (var u in UnitBase.AllUnits)
        {
            if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion() && !u.Stats.IsDead
                && u.OwningPlayerNumber != playerId && u.CurrentState == UnitState.OnField
                && (boardId <= 0 || u.BoardId == boardId))
            {
                list.Add(u);
            }
        }
        return list;
    }

    // Extracts a UnitPlacementData record from a live UnitBase instance.
    public static MoeChess.Players.UnitPlacementData ExtractPlacementDataFromUnit(UnitBase unit)
    {
        if (unit == null || !GodotObject.IsInstanceValid(unit)) return null;

        var data = GameDatabase.GetUnit(unit.UnitName) ?? UnitRegistry.Get(unit.UnitName);
        var itemList = new List<int>();
        if (unit.Stats?.items != null)
        {
            foreach (var itm in unit.Stats.items)
            {
                if (itm > 0) itemList.Add(itm);
            }
        }
        var placement = new MoeChess.Players.UnitPlacementData
        {
            UnitId = data?.Id ?? 0,
            UnitName = unit.UnitName,
            StarLevel = unit.Stats != null ? unit.Stats.star_lv : 1,
            BenchSlot = unit.BenchSlotIndex,
            HexRow = unit.HexCoord.X,
            HexCol = unit.HexCoord.Y,
            Items = itemList
        };
        foreach (var bonus in unit.PermanentStatBonuses) placement.PermanentBonuses[bonus.Key] = bonus.Value;
        foreach (var source in unit.KeyedPermanentStatBonuses)
            placement.KeyedPermanentBonuses[source.Key] = new Dictionary<string, float>(source.Value, StringComparer.OrdinalIgnoreCase);
        placement.PermanentStatuses.AddRange(unit.PermanentStatuses);
        foreach (var stack in unit.PersistentStacks) placement.PersistentStacks[stack.Key] = stack.Value;
        return placement;
    }

    // Applies star, bench slot, and hex metadata to a unit.
    public static void ApplyPlacementDataToUnit(UnitBase unit, MoeChess.Players.UnitPlacementData data)
    {
        if (unit == null || !GodotObject.IsInstanceValid(unit) || data == null) return;

        unit.Stats?.SetEquippedItems(data.Items);

        if (data.PermanentBonuses != null)
        {
            unit.PermanentStatBonuses.Clear();
            foreach (var kvp in data.PermanentBonuses)
                unit.PermanentStatBonuses[kvp.Key] = kvp.Value;
        }
        if (data.KeyedPermanentBonuses != null)
        {
            unit.KeyedPermanentStatBonuses.Clear();
            foreach (var kvp in data.KeyedPermanentBonuses)
                unit.KeyedPermanentStatBonuses[kvp.Key] = new Dictionary<string, float>(kvp.Value, StringComparer.OrdinalIgnoreCase);
        }
        if (data.PermanentStatuses != null)
        {
            unit.PermanentStatuses.Clear();
            foreach (var st in data.PermanentStatuses)
                unit.PermanentStatuses.Add(st);
        }
        if (data.PersistentStacks != null)
        {
            unit.PersistentStacks.Clear();
            foreach (var kvp in data.PersistentStacks)
                unit.PersistentStacks[kvp.Key] = kvp.Value;
        }
        if (unit.Stats != null) unit.SetStarLevel(data.StarLevel > 0 ? data.StarLevel : unit.Stats.star_lv);

        unit.BenchSlotIndex = data.BenchSlot;
        unit.HexCoord = new Vector2I(data.HexRow, data.HexCol);
        if (data.BenchSlot >= 0)
        {
            unit.CurrentState = UnitState.Benched;
        }
        else if (data.HexRow >= 0)
        {
            unit.CurrentState = UnitState.OnField;
        }
    }

    // Safely halts combat AI and deregisters a unit from the battle grid.
    public static void StopAndDeregisterUnit(UnitBase unit)
    {
        if (unit == null || !GodotObject.IsInstanceValid(unit)) return;

        unit.CombatAI?.StopCombat();
        int boardId = unit.BoardId > 0 ? unit.BoardId : unit.OwningPlayerNumber;
        HexBattleGrid.Instance?.RemoveUnit(unit, boardId);
    }

    // Applies basic attack damage with crit handling and event emission.
    public static float ExecuteAttackDamage(UnitBase attacker, UnitBase target, bool? forceCrit = null)
    {
        if (attacker == null || target == null || !GodotObject.IsInstanceValid(attacker) || !GodotObject.IsInstanceValid(target)) return 0f;
        if (target.IsDead || !target.Stats.CanTakeDamage) return 0f;

        bool isCrit = forceCrit ?? (attacker.Stats != null && attacker.NetworkInstanceId > 0
            ? MoeChess.Combat.Determinism.CombatRng.Randf((ulong)attacker.NetworkInstanceId, 2, (ulong)CombatSimulationController.CurrentTick) < attacker.Stats.crit_ch
            : (GD.Randf() < (attacker.Stats != null ? attacker.Stats.crit_ch : 0f)));
        float rawDmg = attacker.Stats != null ? attacker.Stats.CalculateAttackDamage(isCrit) : 0f;
        return target.TakeDamage(rawDmg, DamageType.Physical, attacker, isCrit, DamageSource.Attack);
    }

    // True if candidate is a living, targetable enemy on the same board.
    public static bool IsValidCombatTarget(UnitBase attacker, UnitBase candidate)
    {
        if (attacker == null || candidate == null || attacker == candidate) return false;
        if (!GodotObject.IsInstanceValid(attacker) || !GodotObject.IsInstanceValid(candidate)) return false;
        if (candidate.IsQueuedForDeletion() || candidate.Stats == null || candidate.Stats.IsDead || candidate.Stats.health_current <= 0) return false;
        if (candidate.CurrentState != UnitState.OnField) return false;
        if (!candidate.IsInteractable || !candidate.Stats.CanBeTargeted || candidate.Stats.HasStatus("untargetable") || candidate.Stats.HasStatus("invisible") || candidate.Stats.HasStatus("reviving")) return false;

        // Board isolation check
        if (candidate.BoardId != attacker.BoardId && candidate.BoardId != 0 && attacker.BoardId != 0) return false;

        bool baseEnemy = (candidate.IsEnemyUnit != attacker.IsEnemyUnit)
            || (candidate.OwningPlayerNumber != attacker.OwningPlayerNumber && candidate.OwningPlayerNumber > 0 && attacker.OwningPlayerNumber > 0);

        bool meCharmed = attacker.Stats != null && (attacker.Stats.HasStatus("charmed") || attacker.Stats.HasStatus("charm"));
        bool otherCharmed = candidate.Stats != null && (candidate.Stats.HasStatus("charmed") || candidate.Stats.HasStatus("charm"));

        return baseEnemy ^ meCharmed ^ otherCharmed;
    }

    // Spatial unit group queries

    public static List<UnitBase> GetUnitsInHexRange(Vector2I centerHex, int hexRange, int boardId = 0, Predicate<UnitBase> filter = null)
    {
        var result = new List<UnitBase>();
        if (centerHex.X < 0) return result;
        var allUnits = UnitBase.GetUnitsForBoard(boardId);
        for (int i = 0; i < allUnits.Count; i++)
        {
            var u = allUnits[i];
            if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion()) continue;
            if (u.Stats == null || u.Stats.IsDead || u.CurrentState != UnitState.OnField) continue;
            if (u.HexCoord.X < 0) continue;

            if (HexMath.HexDistance(centerHex, u.HexCoord) <= hexRange)
            {
                if (filter == null || filter(u))
                {
                    result.Add(u);
                }
            }
        }
        return result;
    }

    public static List<UnitBase> GetUnitsInRadius(Vector3 centerPos, float radius, int boardId = 0, Predicate<UnitBase> filter = null)
    {
        var result = new List<UnitBase>();
        var allUnits = UnitBase.GetUnitsForBoard(boardId);
        float rSq = radius * radius;
        for (int i = 0; i < allUnits.Count; i++)
        {
            var u = allUnits[i];
            if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion()) continue;
            if (u.Stats == null || u.Stats.IsDead || u.CurrentState != UnitState.OnField) continue;

            if (centerPos.DistanceSquaredTo(u.GlobalPosition) <= rSq)
            {
                if (filter == null || filter(u))
                {
                    result.Add(u);
                }
            }
        }
        return result;
    }

    public static List<UnitBase> GetUnitsInCone(Vector3 origin, Vector3 forwardDir, float range, float angleDegrees, int boardId = 0, Predicate<UnitBase> filter = null)
    {
        var result = new List<UnitBase>();
        Vector3 forward = forwardDir;
        forward.Y = 0f;
        if (forward.LengthSquared() < 0.001f) forward = Vector3.Forward;
        forward = forward.Normalized();

        float halfAngleRad = Mathf.DegToRad(angleDegrees * 0.5f);
        float cosThreshold = Mathf.Cos(halfAngleRad);
        float rSq = range * range;

        var allUnits = UnitBase.GetUnitsForBoard(boardId);
        for (int i = 0; i < allUnits.Count; i++)
        {
            var u = allUnits[i];
            if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion()) continue;
            if (u.Stats == null || u.Stats.IsDead || u.CurrentState != UnitState.OnField) continue;

            Vector3 toTarget = u.GlobalPosition - origin;
            toTarget.Y = 0f;
            if (toTarget.LengthSquared() > rSq) continue;

            if (toTarget.LengthSquared() > 0.001f)
            {
                float dot = forward.Dot(toTarget.Normalized());
                if (dot < cosThreshold) continue;
            }

            if (filter == null || filter(u))
            {
                result.Add(u);
            }
        }
        return result;
    }

    public static List<UnitBase> GetUnitsInLine(Vector3 start, Vector3 end, float width, int boardId = 0, Predicate<UnitBase> filter = null)
    {
        var result = new List<UnitBase>();
        start.Y = 0f;
        end.Y = 0f;
        Vector3 line = end - start;
        float lineLenSq = line.LengthSquared();
        if (lineLenSq < 0.001f) return result;

        float halfWidth = width * 0.5f;
        var allUnits = UnitBase.GetUnitsForBoard(boardId);
        for (int i = 0; i < allUnits.Count; i++)
        {
            var u = allUnits[i];
            if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion()) continue;
            if (u.Stats == null || u.Stats.IsDead || u.CurrentState != UnitState.OnField) continue;

            Vector3 pt = u.GlobalPosition;
            pt.Y = 0f;
            float t = Mathf.Clamp((pt - start).Dot(line) / lineLenSq, 0f, 1f);
            Vector3 proj = start + line * t;
            if (pt.DistanceTo(proj) <= halfWidth)
            {
                if (filter == null || filter(u))
                {
                    result.Add(u);
                }
            }
        }
        return result;
    }
}

// Composable unit predicates for spatial queries and filters.
public static class UnitFilters
{
    public static Predicate<UnitBase> IsEnemy(UnitBase relativeTo) =>
        u => u != null && relativeTo != null && GameActions.IsValidCombatTarget(relativeTo, u);

    public static Predicate<UnitBase> IsAlly(UnitBase relativeTo) =>
        u => u != null && relativeTo != null && u.IsEnemyUnit == relativeTo.IsEnemyUnit && !u.Stats.IsDead;

    public static Predicate<UnitBase> IsAlive() =>
        u => u != null && u.Stats != null && !u.Stats.IsDead && u.Stats.health_current > 0;

    public static Predicate<UnitBase> HasStatus(string status) =>
        u => u != null && u.Stats != null && u.Stats.HasStatus(status);

    public static Predicate<UnitBase> HasBuff(string buff) =>
        u => u != null && u.HasBuff(buff);

    public static Predicate<UnitBase> HealthPercentBelow(float pct) =>
        u => u != null && u.Stats != null && u.Stats.health_max > 0 && ((float)u.Stats.health_current / u.Stats.health_max) < pct;

    public static Predicate<UnitBase> HealthMaxAtLeast(float minHp) =>
        u => u != null && u.Stats != null && u.Stats.health_max >= minHp;

    public static Predicate<UnitBase> And(Predicate<UnitBase> a, Predicate<UnitBase> b) =>
        u => (a == null || a(u)) && (b == null || b(u));

    public static Predicate<UnitBase> Or(Predicate<UnitBase> a, Predicate<UnitBase> b) =>
        u => (a != null && a(u)) || (b != null && b(u));

    public static Predicate<UnitBase> Not(Predicate<UnitBase> a) =>
        u => a != null && !a(u);
}
