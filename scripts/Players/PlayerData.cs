using System;
using MoeChess.Shards;
using System.Collections.Generic;
using Godot;

namespace MoeChess.Players
{
	public class UnitPlacementData
	{
		public int UnitId { get; set; } = 1;
		public string UnitName { get; set; } = "";
		public int StarLevel { get; set; } = 1;
		public int HexRow { get; set; } = -1; // 0..3 for field hexes
		public int HexCol { get; set; } = -1; // 0..8 for field hexes
		public int BenchSlot { get; set; } = -1; // 0..9 for bench slots
		public List<int> Items { get; set; } = new();
		public Dictionary<string, float> PermanentBonuses { get; set; } = new();
		public List<string> PermanentStatuses { get; set; } = new();
		public Dictionary<string, float> PersistentStacks { get; set; } = new();
		public Dictionary<string, Dictionary<string, float>> KeyedPermanentBonuses { get; set; } = new(StringComparer.OrdinalIgnoreCase);

		public UnitPlacementData Clone()
{
	var clone = new UnitPlacementData
	{
		UnitId = UnitId,
		UnitName = UnitName,
		StarLevel = StarLevel,
		HexRow = HexRow,
		HexCol = HexCol,
		BenchSlot = BenchSlot,
		Items = new List<int>(Items),
		PermanentBonuses = new Dictionary<string, float>(PermanentBonuses),
		PermanentStatuses = new List<string>(PermanentStatuses),
		PersistentStacks = new Dictionary<string, float>(PersistentStacks)
	};

	foreach (var source in KeyedPermanentBonuses)
		clone.KeyedPermanentBonuses[source.Key] =
			new Dictionary<string, float>(source.Value, StringComparer.OrdinalIgnoreCase);

	return clone;
}
	}

	public class CombatMatch
	{
		public int MatchId { get; set; }
		public int HostPlayerId { get; set; }
		public int VisitorPlayerId { get; set; }
		public int WinnerPlayerId { get; set; } = 0; // 0 = in progress / unresolved
		public int DamageDealt { get; set; } = 0;
		public bool IsFinished { get; set; } = false;
		public bool IsGhostMatch { get; set; } = false;

		public int GetOpponent(int playerId)
		{
			return playerId == HostPlayerId ? VisitorPlayerId : HostPlayerId;
		}

		public bool IsVisitor(int playerId)
		{
			return playerId == VisitorPlayerId && !IsGhostMatch;
		}

		public bool HasPlayer(int playerId)
		{
			return playerId == HostPlayerId || (playerId == VisitorPlayerId && !IsGhostMatch);
		}
	}

	public static class BoardScenes
	{
		public const string Default = "";
		public const string MatrixVoid = "res://scenes/boards/matrix_void/matrix_void.tscn";
		public const string RonovaDomain = "res://scenes/boards/ronova_domain/ronova_domain.tscn";
	}

	public enum PlayerLifecycleState
	{
		Planning,
		Visiting,
		Combat,
		PostCombat,
		Eliminated
	}

	public class PlayerData
	{
		// Auto-update notification for dynamic property tracking
		public event Action<PlayerData, string> Changed;

		private void SetField<T>(ref T field, T val, [System.Runtime.CompilerServices.CallerMemberName] string prop = null)
		{
			if (EqualityComparer<T>.Default.Equals(field, val)) return;
			field = val;
			Changed?.Invoke(this, prop);
		}

		public void NotifyChanged(string prop = null) => Changed?.Invoke(this, prop ?? string.Empty);

		public int Id { get; set; } = 1;
		private string _name = "Player";
		public string Name { get => _name; set => SetField(ref _name, value); }

		// Generic Player Counters (Persistent across rounds vs Round-scoped)
		public Dictionary<string, int> PersistentCounters { get; } = new(StringComparer.OrdinalIgnoreCase);
		public Dictionary<string, int> RoundCounters { get; } = new(StringComparer.OrdinalIgnoreCase);
		public Dictionary<string, float> PersistentProperties { get; } = new(StringComparer.OrdinalIgnoreCase);
		public Dictionary<string, float> RoundProperties { get; } = new(StringComparer.OrdinalIgnoreCase);

		public int GetCounter(string key, bool persistent = true)
		{
			if (string.IsNullOrEmpty(key)) return 0;
			var dict = persistent ? PersistentCounters : RoundCounters;
			return dict.TryGetValue(key, out int val) ? val : 0;
		}

		public void SetCounter(string key, int val, bool persistent = true)
		{
			if (string.IsNullOrEmpty(key)) return;
			var dict = persistent ? PersistentCounters : RoundCounters;
			dict[key] = val;
			NotifyChanged("Counter_" + key);
		}

		public int AddCounter(string key, int delta = 1, bool persistent = true)
		{
			if (string.IsNullOrEmpty(key)) return 0;
			int newVal = GetCounter(key, persistent) + delta;
			SetCounter(key, newVal, persistent);
			return newVal;
		}

		public bool RemoveCounter(string key, int delta = 1, bool persistent = true)
		{
			if (string.IsNullOrEmpty(key)) return false;
			var dict = persistent ? PersistentCounters : RoundCounters;
			if (!dict.TryGetValue(key, out int val)) return false;
			int newVal = val - delta;
			if (newVal <= 0) dict.Remove(key);
			else dict[key] = newVal;
			NotifyChanged("Counter_" + key);
			return true;
		}

public float GetProperty(string key, bool persistent = true)
{
	if (string.IsNullOrWhiteSpace(key)) return 0f;
	var properties = persistent ? PersistentProperties : RoundProperties;
	return properties.TryGetValue(key, out float value) ? value : 0f;
}

public void SetProperty(string key, float value, bool persistent = true)
{
	if (string.IsNullOrWhiteSpace(key)) return;
	var properties = persistent ? PersistentProperties : RoundProperties;
	if (Math.Abs(GetProperty(key, persistent) - value) < 0.0001f) return;
	properties[key] = value;
	NotifyChanged("Property_" + key);
}

public float AddProperty(string key, float amount = 1f, bool persistent = true)
{
	if (string.IsNullOrWhiteSpace(key)) return 0f;
	float value = GetProperty(key, persistent) + amount;
	SetProperty(key, value, persistent);
	return value;
}

public bool RemoveProperty(string key, bool persistent = true)
{
	if (string.IsNullOrWhiteSpace(key)) return false;
	var properties = persistent ? PersistentProperties : RoundProperties;
	if (!properties.Remove(key)) return false;
	NotifyChanged("Property_" + key);
	return true;
}

		public void ResetRoundCounters()
		{
			RoundCounters.Clear();
			RoundProperties.Clear();
		}

		public int MisakaTakedowns
		{
			get => GetCounter("esper_takedowns", true);
			set => SetCounter("esper_takedowns", value, true);
		}
		private bool _isHuman = false;
		public bool IsHuman { get => _isHuman; set => SetField(ref _isHuman, value); }
		private int _health = 100;
		public int Health { get => _health; set => SetField(ref _health, value); }
		private int _maxHealth = 100;
		public int MaxHealth { get => _maxHealth; set => SetField(ref _maxHealth, value); }
		private int _gold = 50;
		public int Gold { get => _gold; set => SetField(ref _gold, value); }
		public int GoldInterest => Mathf.Clamp(Gold / 10, 0, 5);

		// Host-owned monotonic board revision to drop stale updates.
		private int _boardRevision = 0;
		public int BoardRevision { get => _boardRevision; set => SetField(ref _boardRevision, value); }
		private int _level = 6;
		public int Level { get => _level; set => SetField(ref _level, value); }
		private int _currentXp = 0;
		public int CurrentXp { get => _currentXp; set => SetField(ref _currentXp, value); }
		public int MaxXp => GetMaxXpForLevel(Level);
		public int MaxFieldUnits => Level + GetTeamSizeBonus();

		public int GetTeamSizeBonus()
		{
			int bonus = 0;
			void AddItems(IEnumerable<int> ids)
			{
				if (ids == null) return;
				foreach (int id in ids)
					if (ItemCatalog.All.TryGetValue(id, out var item) && item.TeamSizeBonus > 0)
						bonus += item.TeamSizeBonus;
			}
			AddItems(ItemInventory);
			foreach (var unit in DeployedUnits) AddItems(unit.Items);
			foreach (var unit in BenchUnits) AddItems(unit.Items);
			return bonus;
		}
		private PlayerLifecycleState _state = PlayerLifecycleState.Planning;
		public PlayerLifecycleState State { get => _state; set => SetField(ref _state, value); }
		private int _streak = 0;
		public int Streak { get => _streak; set => SetField(ref _streak, value); }

		// Host-authoritative shop offers; bought slots stay visible.
		private string[] _shopOffers = new string[0];
		public string[] ShopOffers { get => _shopOffers; set => SetField(ref _shopOffers, value ?? new string[0]); }
		private bool[] _shopBought = new bool[0];
		public bool[] ShopBought { get => _shopBought; set => SetField(ref _shopBought, value ?? new bool[0]); }
		private bool _shopLocked = false;
		public bool ShopLocked { get => _shopLocked; set => SetField(ref _shopLocked, value); }
		private Color _colorTheme = Colors.DodgerBlue;
		public Color ColorTheme { get => _colorTheme; set => SetField(ref _colorTheme, value); }
		private string _strategyBio = "Balanced";
		public string StrategyBio { get => _strategyBio; set => SetField(ref _strategyBio, value); }
		private string _avatarScenePath = "res://scenes/player_paimon.tscn";
		public string AvatarScenePath { get => _avatarScenePath; set => SetField(ref _avatarScenePath, value); }
		private string _boardScenePath = "";
		public string BoardScenePath { get => _boardScenePath; set => SetField(ref _boardScenePath, value); }
		private float _modelScale = 1.0f;
		public float ModelScale { get => _modelScale; set => SetField(ref _modelScale, value); }
		private Vector3 _avatarRotation = Vector3.Zero;
		public Vector3 AvatarRotation { get => _avatarRotation; set => SetField(ref _avatarRotation, value); }
		private bool _isDisconnected = false;
		public bool IsDisconnected { get => _isDisconnected; set => SetField(ref _isDisconnected, value); }
		private bool _isAfk = false;
		public bool IsAfk { get => _isAfk; set => SetField(ref _isAfk, value); }
		public bool IsAlive => Health > 0 && State != PlayerLifecycleState.Eliminated;

		public static int GetMaxXpForLevel(int level) => level switch
		{
			1 => 2,
			2 => 2,
			3 => 6,
			4 => 10,
			5 => 20,
			6 => 36,
			7 => 56,
			8 => 80,
			9 => 100,
			_ => 999
		};

		public bool BuyXp()
		{
			if (Level >= 9 || Gold < 4) return false;
			Gold -= 4;
			AddXp(4);
			return true;
		}

		public void AddXp(int amount)
		{
			if (Level >= 9) return;
			CurrentXp += amount;
			while (Level < 9 && CurrentXp >= MaxXp)
			{
				CurrentXp -= MaxXp;
				Level++;
			}
		}

		public (int baseIncome, int interest, int streakBonus, int winBonus, int total) CalculateRoundIncome(bool wonRound)
		{
			int baseIncome = 5;
			int interest = GoldInterest;
			int streakBonus = Math.Abs(Streak) switch
			{
				>= 5 => 3,
				>= 4 => 2,
				>= 2 => 1,
				_ => 0
			};
			int winBonus = wonRound ? 1 : 0;
			int total = baseIncome + interest + streakBonus + winBonus;
			return (baseIncome, interest, streakBonus, winBonus, total);
		}

		public int ApplyRoundIncome(bool wonRound)
		{
			if (!IsAlive) return 0;
			var income = CalculateRoundIncome(wonRound);
			Gold += income.total;
			return income.total;
		}

		public const int RoundXpGain = 2;

		public void ApplyRoundXp()
		{
			if (!IsAlive) return;
			AddXp(RoundXpGain);
		}

		public void TakeDamage(int damage)
		{
			Health = Mathf.Max(0, Health - damage);
			if (Health <= 0)
			{
				State = PlayerLifecycleState.Eliminated;
			}
		}

		public List<UnitPlacementData> DeployedUnits { get; set; } = new();
		public List<UnitPlacementData> BenchUnits { get; set; } = new();
		public List<int> ItemInventory { get; set; } = new();
        public List<ShardInstance> Shards { get; set; } = new();
        public bool HasShardFamily(string familyId) => !string.IsNullOrEmpty(familyId) && Shards.Exists(s => string.Equals(s.Definition?.FamilyId, familyId, StringComparison.OrdinalIgnoreCase));
        public bool HasShard(string shardId) => !string.IsNullOrEmpty(shardId) && Shards.Exists(s => string.Equals(s.ShardId, shardId, StringComparison.OrdinalIgnoreCase));
        public ShardInstance GetShard(string shardId) => string.IsNullOrEmpty(shardId) ? null : Shards.Find(s => string.Equals(s.ShardId, shardId, StringComparison.OrdinalIgnoreCase));

		public List<UnitPlacementData> SnapshotDeployedUnits { get; set; } = null;
		public List<UnitPlacementData> SnapshotBenchUnits { get; set; } = null;

		public void CreateFieldSnapshot()
		{
			SnapshotDeployedUnits = new List<UnitPlacementData>();
			foreach (var u in DeployedUnits)
			{
				SnapshotDeployedUnits.Add(u.Clone());
			}
		}

		public void CreateBenchSnapshot()
		{
			SnapshotBenchUnits = new List<UnitPlacementData>();
			foreach (var u in BenchUnits)
			{
				SnapshotBenchUnits.Add(u.Clone());
			}
		}

		public void CreateBoardSnapshot()
		{
			CreateFieldSnapshot();
			CreateBenchSnapshot();
		}

		public void RestoreFieldSnapshot()
		{
			if (SnapshotDeployedUnits == null) return;
			DeployedUnits = new List<UnitPlacementData>();
			foreach (var u in SnapshotDeployedUnits)
			{
				DeployedUnits.Add(u.Clone());
			}
		}

		public void RestoreBenchSnapshot()
		{
			if (SnapshotBenchUnits == null) return;
			BenchUnits = new List<UnitPlacementData>();
			foreach (var u in SnapshotBenchUnits)
			{
				BenchUnits.Add(u.Clone());
			}
		}

		public void RestoreBoardSnapshot()
		{
			RestoreFieldSnapshot();
			RestoreBenchSnapshot();
		}

		public string GetStreakFormatted()
		{
			if (Streak > 0) return $"🔥 {Streak}W";
			if (Streak < 0) return $"💧 {-Streak}L";
			return "—";
		}

		// One-liner fluent configuration helpers
		public PlayerData SetAvatar(string scenePath, float modelScale = 1.0f, Vector3? rotation = null) { AvatarScenePath = scenePath; ModelScale = modelScale; if (rotation.HasValue) AvatarRotation = rotation.Value; return this; }
		public PlayerData SetBoard(string scenePath) { BoardScenePath = scenePath ?? ""; return this; }
		public PlayerData SetScale(float scale) { ModelScale = scale; return this; }
		public PlayerData SetRotation(Vector3 rotation) { AvatarRotation = rotation; return this; }
		public PlayerData Deploy(int unitId, string name, int star, int row, int col, params int[] items)
		{
			if (string.IsNullOrWhiteSpace(name)) name = GameDatabase.GetUnitById(unitId)?.Name ?? "";
			DeployedUnits.Add(new UnitPlacementData { UnitId = unitId, UnitName = name, StarLevel = star, HexRow = row, HexCol = col, Items = new List<int>(items) });
			return this;
		}
		public PlayerData DeployRandom(Random rng, int minCount = 6, int maxCount = 9, int minUnitId = 1, int maxUnitId = 9)
		{
			rng ??= Random.Shared;
			int count = rng.Next(minCount, maxCount + 1);
			var occupied = new HashSet<(int row, int col)>();
			foreach (var existing in DeployedUnits)
				occupied.Add((existing.HexRow, existing.HexCol));

			for (int i = 0; i < count; i++)
			{
				int unitId = rng.Next(minUnitId, maxUnitId + 1);
				var unitData = GameDatabase.GetUnitById(unitId);
				string unitName = unitData?.Name ?? "";
				int star = rng.Next(1, 3);

				int minRow = (unitData != null && unitData.range > 1) ? 2 : 0;
				int maxRow = (unitData != null && unitData.range > 1) ? 3 : 1;
				(int row, int col) = PickRandomFreeHex(rng, occupied, minRow, maxRow);
				if (row < 0)
					(row, col) = PickRandomFreeHex(rng, occupied, 0, 3);
				if (row < 0)
					break;

				occupied.Add((row, col));
				Deploy(unitId, unitName, star, row, col);
			}

			if (MaxFieldUnits < DeployedUnits.Count)
				Level = DeployedUnits.Count;

			return this;
		}
		private static (int row, int col) PickRandomFreeHex(Random rng, HashSet<(int row, int col)> occupied, int minRow, int maxRow)
		{
			var free = new List<(int row, int col)>();
			for (int r = minRow; r <= maxRow; r++)
			{
				for (int c = 0; c < 9; c++)
				{
					if (!occupied.Contains((r, c)))
						free.Add((r, c));
				}
			}
			return free.Count > 0 ? free[rng.Next(free.Count)] : (-1, -1);
		}
		public PlayerData Bench(int unitId, string name, int star, int slot, params int[] items)
		{
			if (string.IsNullOrWhiteSpace(name)) name = GameDatabase.GetUnitById(unitId)?.Name ?? "";
			BenchUnits.Add(new UnitPlacementData { UnitId = unitId, UnitName = name, StarLevel = star, BenchSlot = slot, Items = new List<int>(items) });
			return this;
		}

		public static List<PlayerData> CreateDefaultRoster()
		{
			var rng = Random.Shared;
			var roster = new List<PlayerData>
			{
				// Player 1: You (Human Local Player)
				new PlayerData { Id = 1, Name = "You", IsHuman = true, Health = 100, Gold = 150, Level = 9, Streak = 2, ColorTheme = new Color(0.2f, 0.75f, 1.0f), StrategyBio = "Local Commander" }
					.SetBoard(BoardScenes.MatrixVoid)
					.SetAvatar
					(
						"res://assets/characters/player_odette/player_odette.tscn",
						modelScale: 0.016f
					)
					.Deploy(9, "Misaka", 2, 3, 0)
					.Deploy(8, "Takamiya Mio", 2, 3, 1)
					.Deploy(7, "Tohka", 2, 3, 2),

				// Player 2: Gwen
				new PlayerData { Id = 2, Name = "Gwen", Health = 92, Gold = 44, Level = 6, Streak = 3, ColorTheme = new Color(0.6f, 0.5f, 1.0f), StrategyBio = "Knight & Hero Iron Wall" }
					.SetBoard(BoardScenes.RonovaDomain)
					.SetAvatar("res://scenes/player_gwen.tscn", 1.6f)
					.DeployRandom(rng, 6, 9, 1, 9)
					.Bench(5, "Saber", 1, 0)
					.Bench(1, "Ruti", 1, 1),

				// Player 3: Ahri
				new PlayerData { Id = 3, Name = "Ahri", Health = 85, Gold = 52, Level = 6, Streak = -1, ColorTheme = new Color(1.0f, 0.45f, 0.72f), StrategyBio = "Master & Mage Sorcery Burst" }
					.SetBoard(BoardScenes.Default)
					.SetAvatar("res://scenes/player_ahri.tscn", 1.6f)
					.DeployRandom(rng, 6, 9, 1, 9)
					.Bench(4, "Frieren", 1, 0)
					.Bench(3, "Illyasviel", 1, 1),

				// Player 4: Setsuna
				new PlayerData { Id = 4, Name = "Setsuna", Health = 78, Gold = 36, Level = 5, Streak = 4, ColorTheme = new Color(0.2f, 0.85f, 0.45f), StrategyBio = "Wild Frenzy & Hypercarry Beast" }
					.SetBoard(BoardScenes.Default)
					.SetAvatar("res://scenes/player_gwen.tscn", 1.6f)
					.DeployRandom(rng, 6, 9, 1, 9)
					.Bench(2, "Setsuna", 1, 2),

				// Player 5: Artoria
				new PlayerData { Id = 5, Name = "Artoria", Health = 68, Gold = 48, Level = 7, Streak = -2, ColorTheme = new Color(0.3f, 0.55f, 0.95f), StrategyBio = "Holy Grail Dominance & King Frontline" }
					.SetBoard(BoardScenes.Default)
					.SetAvatar("res://scenes/player_paimon.tscn", 0.8f)
					.DeployRandom(rng, 6, 9, 1, 9)
					.Bench(5, "Saber", 1, 0),

				// Player 6: Illya
				new PlayerData { Id = 6, Name = "Illya", Health = 55, Gold = 65, Level = 6, Streak = 1, ColorTheme = new Color(0.72f, 0.4f, 0.95f), StrategyBio = "Homunculus Sorcery & Holy Grail Magic" }
					.SetBoard(BoardScenes.Default)
					.SetAvatar("res://scenes/player_ahri.tscn", 1.6f)
					.DeployRandom(rng, 6, 9, 1, 9)
					.Bench(3, "Illyasviel", 1, 1)
					.Bench(3, "Illyasviel", 1, 2),

				// Player 7: Rin
				new PlayerData { Id = 7, Name = "Rin", Health = 42, Gold = 24, Level = 6, Streak = -3, ColorTheme = new Color(0.95f, 0.25f, 0.35f), StrategyBio = "Hero & Master High Command" }
					.SetBoard(BoardScenes.Default)
					.SetAvatar("res://scenes/player_gwen.tscn", 1.6f)
					.DeployRandom(rng, 6, 9, 1, 9)
					.Bench(1, "Ruti", 1, 0),

				// Player 8: Megumin
				new PlayerData { Id = 8, Name = "Megumin", Health = 24, Gold = 12, Level = 7, Streak = -4, ColorTheme = new Color(1.0f, 0.55f, 0.1f), StrategyBio = "All-In Pure Mage Explosion Carry" }
					.SetBoard(BoardScenes.Default)
					.SetAvatar("res://scenes/player_paimon.tscn", 0.8f)
					.DeployRandom(rng, 6, 9, 1, 9)
					.Bench(4, "Frieren", 1, 0)
					.Bench(4, "Frieren", 1, 1)
			};

			foreach (var p in roster)
			{
				p.CreateBoardSnapshot();
			}

			return roster;
		}
	}
}
