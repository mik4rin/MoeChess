using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public class SynergyStatus
{
	public SynergyDefinition Definition { get; set; }
	public int PlayerNumber { get; set; } = -1;
	public int CurrentOnHexCount { get; set; }
	public int ActiveTier { get; set; }
	public bool IsActive => ActiveTier > 0;
	public List<string> ActiveUnits { get; set; } = new();
	public List<string> InactiveUnits { get; set; } = new();
	public int InactiveCount => InactiveUnits.Count;
	public int TotalUnitsCount => Definition.Units.Length;
	public int NextBreakpoint { get; set; }

	public SynergyStatus Clone() => new()
	{
		Definition = Definition,
		PlayerNumber = PlayerNumber,
		CurrentOnHexCount = CurrentOnHexCount,
		ActiveTier = ActiveTier,
		ActiveUnits = new List<string>(ActiveUnits),
		InactiveUnits = new List<string>(InactiveUnits),
		NextBreakpoint = NextBreakpoint
	};
}

public static class SynergyManager
{
	private static readonly HashSet<string> _scratchUniqueNames = new(StringComparer.OrdinalIgnoreCase);
	private static readonly Dictionary<string, int> _scratchEmblemCounts = new(StringComparer.OrdinalIgnoreCase);
	private static readonly HashSet<string> _scratchUnitGranted = new(StringComparer.OrdinalIgnoreCase);
	public static bool IsCombatLocked { get; private set; } = false;
	private static readonly Dictionary<int, List<SynergyStatus>> _combatLockedStatuses = new();

	private class PlayerSynergyCache
	{
		public bool IsDirty = true;
		public List<SynergyStatus> Statuses = new();
		public int UnitSignatureHash = 0;
	}

	private static readonly Dictionary<int, PlayerSynergyCache> _playerCaches = new();

	// Updates synergy cache on unit field change; skips traitless units.
	public static void OnUnitFieldStateChanged(UnitBase unit)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit)) return;

		int playerId = unit.OwningPlayerNumber;
		int boardId = unit.BoardId > 0 ? unit.BoardId : playerId;
		UnitBase.UpdateStrongestUnitsForPlayer(boardId, playerId, unit.UnitName);

		MarkDirty(playerId);

		int activeScoutedId = PlayerManager.Instance?.CurrentScoutedPlayerId ?? 1;
		if (playerId == activeScoutedId || playerId <= 0)
		{
			SynergyUI.Instance?.UpdateSynergies();
		}
	}

	public static void OnUnitEquipmentChanged(UnitBase unit)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.CurrentState != UnitState.OnField) return;
		int playerId = unit.OwningPlayerNumber;
		int boardId = unit.BoardId > 0 ? unit.BoardId : playerId;
		UnitBase.UpdateStrongestUnitsForPlayer(boardId, playerId, unit.UnitName);
		MarkDirty(playerId);
		int activeScoutedId = PlayerManager.Instance?.CurrentScoutedPlayerId ?? 1;
		if (playerId == activeScoutedId || playerId <= 0)
			SynergyUI.Instance?.UpdateSynergies();
	}

	public static void LockCombatSynergies(bool applyEffects = true)
	{
		if (IsCombatLocked)
		{
			if (applyEffects)
			{
				SynergyEffects.OnCombatStart(_combatLockedStatuses);
				MoeChess.Shards.ShardService.Instance?.OnCombatStart();
			}
			return;
		}
		IsCombatLocked = true;
		_combatLockedStatuses.Clear();

		var allUnits = UnitBase.AllUnits;
		var playerIds = PlayerManager.Instance != null && PlayerManager.Instance.GetAllPlayers().Count > 0
			? PlayerManager.Instance.GetAllPlayers().Select(p => p.Id)
			: Enumerable.Range(1, 8);

		foreach (int p in playerIds)
		{
			var rawList = CalculateRaw(allUnits, p);
			var cloned = new List<SynergyStatus>(rawList.Count);
			for (int i = 0; i < rawList.Count; i++)
			{
				cloned.Add(rawList[i].Clone());
			}
			_combatLockedStatuses[p] = cloned;
		}

		if (applyEffects)
		{
			SynergyEffects.OnCombatStart(_combatLockedStatuses);
			MoeChess.Shards.ShardService.Instance?.OnCombatStart();
		}
	}

	public static void UnlockCombatSynergies()
	{
		IsCombatLocked = false;
		_combatLockedStatuses.Clear();
		SynergyEffects.OnCombatEnd();
		MoeChess.Shards.ShardService.Instance?.OnCombatEnd();
		MarkDirty();
	}

	public static void MarkDirty(int targetPlayerNumber = 0)
	{
		if (targetPlayerNumber <= 0)
		{
			foreach (var c in _playerCaches.Values)
				c.IsDirty = true;
		}
		else if (_playerCaches.TryGetValue(targetPlayerNumber, out var cache))
		{
			cache.IsDirty = true;
		}
	}

	public static List<SynergyStatus> Calculate(IEnumerable<UnitBase> units) => Calculate(units, -1);

	public static List<SynergyStatus> Calculate(IEnumerable<UnitBase> units, int targetPlayerNumber = -1)
	{
		int activePlayer = targetPlayerNumber;
		if (activePlayer <= 0)
		{
			if (PlayerManager.Instance != null)
				activePlayer = PlayerManager.Instance.CurrentScoutedPlayerId;
			else
				activePlayer = 1;
		}

		if (IsCombatLocked && _combatLockedStatuses.TryGetValue(activePlayer, out var lockedList))
		{
			return lockedList;
		}

		return CalculateRaw(units, activePlayer);
	}

	private static bool NaturalUnitHasSynergy(UnitBase unit, string synergyId)
	{
		foreach (string origin in unit.Stats.unit_origins ?? Array.Empty<string>())
			if (SynergyTable.NormalizeId(origin) == synergyId) return true;
		foreach (string trait in unit.Stats.unit_traits ?? Array.Empty<string>())
			if (SynergyTable.NormalizeId(trait) == synergyId) return true;
		var def = SynergyTable.Get(synergyId);
		string canonical = UnitRegistry.Get(unit.UnitName)?.Name;
		foreach (string name in def?.Units ?? Array.Empty<string>())
			if (string.Equals(name, unit.UnitName, StringComparison.OrdinalIgnoreCase) ||
				(!string.IsNullOrEmpty(canonical) && string.Equals(name, canonical, StringComparison.OrdinalIgnoreCase))) return true;
		return false;
	}

	private static List<SynergyStatus> CalculateRaw(IEnumerable<UnitBase> units, int activePlayer)
	{
		if (!_playerCaches.TryGetValue(activePlayer, out var pCache))
		{
			pCache = new PlayerSynergyCache();
			_playerCaches[activePlayer] = pCache;
		}

		// Count only UNIQUE champion units on hexes
		_scratchUniqueNames.Clear();
		_scratchEmblemCounts.Clear();
		int sig = 17;

		if (units != null)
		{
			foreach (var u in units)
			{
				if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion() && !u.Stats.IsDead)
				{
					bool matches = (u.OwningPlayerNumber > 0 && u.OwningPlayerNumber == activePlayer) || 
						(u.OwningPlayerNumber <= 0 && activePlayer == 1 && PlayerManager.Instance == null && !u.IsEnemyUnit);

					if (matches && u.CurrentState == UnitState.OnField)
					{
						bool clearedGranted = false;
						for (int i = 0; i < u.Stats.items.Length; i++)
						{
							string synergy = GameDatabase.GetItem(u.Stats.items[i])?.GrantsSynergy;
							if (string.IsNullOrWhiteSpace(synergy)) continue;
							if (!clearedGranted)
							{
								_scratchUnitGranted.Clear();
								clearedGranted = true;
							}
							string synId = SynergyTable.NormalizeId(synergy);
							sig = unchecked(sig + StringComparer.OrdinalIgnoreCase.GetHashCode(synId));
							if (_scratchUnitGranted.Add(synId) && !NaturalUnitHasSynergy(u, synId))
								_scratchEmblemCounts[synId] = _scratchEmblemCounts.GetValueOrDefault(synId) + 1;
						}
						// Ignore units with no traits or origins (e.g. Target Dummy)
						if (u.HasAnySynergies)
						{
							string canonical = UnitRegistry.Get(u.UnitName)?.Name;
							if (!string.IsNullOrEmpty(canonical))
							{
								_scratchUniqueNames.Add(canonical);
							}
							_scratchUniqueNames.Add(u.UnitName);
						}
					}
				}
			}
		}

		// Include natural membership and emblem counts in the signature.
		foreach (var entry in _scratchEmblemCounts)
			sig = unchecked(sig + StringComparer.OrdinalIgnoreCase.GetHashCode(entry.Key) * entry.Value);
		foreach (var name in _scratchUniqueNames)
		{
			sig ^= StringComparer.OrdinalIgnoreCase.GetHashCode(name) + 0x517cc1b7;
		}

		if (!pCache.IsDirty && sig == pCache.UnitSignatureHash && pCache.Statuses.Count > 0)
		{
			return pCache.Statuses;
		}

		var statuses = new List<SynergyStatus>();

		// Match registered synergy definitions against fielded unit names.
		foreach (var def in SynergyTable.All)
		{
			var active = new List<string>();
			var inactive = new List<string>();

			foreach (var unitName in def.Units)
			{
				if (_scratchUniqueNames.Contains(unitName))
				{
					active.Add(unitName);
				}
				else
				{
					inactive.Add(unitName);
				}
			}

			int count = active.Count + _scratchEmblemCounts.GetValueOrDefault(def.Id);
			int tier = def.GetActiveTier(count);
			int nextBp = def.GetNextBreakpoint(count);

			statuses.Add(new SynergyStatus
			{
				Definition = def,
				PlayerNumber = activePlayer,
				CurrentOnHexCount = count,
				ActiveTier = tier,
				ActiveUnits = active,
				InactiveUnits = inactive,
				NextBreakpoint = nextBp
			});
		}

		// Sort by active, tier, count, origin-first, then name.
		statuses.Sort((a, b) =>
		{
			int comparison = b.IsActive.CompareTo(a.IsActive);
			if (comparison != 0) return comparison;
			comparison = b.ActiveTier.CompareTo(a.ActiveTier);
			if (comparison != 0) return comparison;
			comparison = b.CurrentOnHexCount.CompareTo(a.CurrentOnHexCount);
			if (comparison != 0) return comparison;
			comparison = (a.Definition.Type == SynergyType.Origin ? 0 : 1).CompareTo(b.Definition.Type == SynergyType.Origin ? 0 : 1);
			return comparison != 0 ? comparison : string.Compare(a.Definition.Name, b.Definition.Name, StringComparison.Ordinal);
		});

		pCache.UnitSignatureHash = sig;
		pCache.IsDirty = false;
		pCache.Statuses = statuses;

		return statuses;
	}

	// Global query functions for game logic, AI, abilities, and combat
	public static IReadOnlyList<SynergyStatus> GetActiveSynergies(int playerNumber)
	{
		if (playerNumber <= 0) return Array.Empty<SynergyStatus>();
		return Calculate(UnitBase.AllUnits, playerNumber).Where(s => s.IsActive).ToList();
	}

	public static IReadOnlyList<string> GetActiveOrigins(int playerNumber)
	{
		if (playerNumber <= 0) return Array.Empty<string>();
		return Calculate(UnitBase.AllUnits, playerNumber)
			.Where(s => s.IsActive && s.Definition.Type == SynergyType.Origin)
			.Select(s => s.Definition.Id)
			.ToList();
	}

	public static IReadOnlyList<string> GetActiveTraits(int playerNumber)
	{
		if (playerNumber <= 0) return Array.Empty<string>();
		return Calculate(UnitBase.AllUnits, playerNumber)
			.Where(s => s.IsActive && s.Definition.Type == SynergyType.Trait)
			.Select(s => s.Definition.Id)
			.ToList();
	}

	public static SynergyStatus GetStatus(int playerNumber, string idOrName)
	{
		if (playerNumber <= 0 || string.IsNullOrWhiteSpace(idOrName)) return null;
		string normId = SynergyTable.NormalizeId(idOrName);
		return Calculate(UnitBase.AllUnits, playerNumber)
			.FirstOrDefault(s => s.Definition.Id.Equals(normId, StringComparison.OrdinalIgnoreCase) ||
			                     s.Definition.Name.Equals(idOrName, StringComparison.OrdinalIgnoreCase));
	}

	public static int GetTier(int playerNumber, string idOrName) => GetStatus(playerNumber, idOrName)?.ActiveTier ?? 0;
	public static bool HasSynergy(int playerNumber, string idOrName) => GetTier(playerNumber, idOrName) > 0;
	public static bool HasActiveSynergy(int playerNumber, string idOrName) => HasSynergy(playerNumber, idOrName);
}
