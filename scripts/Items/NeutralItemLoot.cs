using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using Godot;
using MoeChess.Combat;
using MoeChess.Common;
using MoeChess.Network;

public readonly record struct ItemDropData(int Id, int Owner, int Item, float X, float Y, float Z)
{
	[JsonIgnore] public Vector3 Position => new(X, Y, Z);
}

public partial class NeutralItemLoot : Node
{
	private const double DropChance = 0.40;
	private const float PickupRadius = 1.25f;
	private const string OrbScene = "res://assets/effects/projectile/chaos_orb_3d.tscn";

	private readonly Dictionary<int, (ItemDropData Data, Node3D Visual, int Order)> _drops = new();
	private readonly List<ReturnVisual> _returns = new();
	private readonly HashSet<ulong> _rolledDeaths = new();
	private readonly Dictionary<int, int> _consecutiveMisses = new();
	private readonly Dictionary<int, Queue<int>> _componentBags = new();
	private readonly List<int> _collected = new();
	private int _nextId;
	private int _dropOrderCounter;
	private sealed class ReturnVisual
	{
		public int Owner, Item;
		public float Delay, Elapsed;
	}

	public static NeutralItemLoot Instance { get; private set; }

	public override void _Ready()
	{
		Instance = this;
		SetPhysicsProcess(false);
	}

	public override void _ExitTree()
	{
		Clear();
		if (Instance == this) Instance = null;
	}

	public override void _PhysicsProcess(double delta)
	{
		for (int index = _returns.Count - 1; index >= 0; index--)
		{
			var entry = _returns[index];
			entry.Elapsed += (float)delta;
			if (entry.Elapsed < entry.Delay + ItemInventory.ReturnVisualDuration) continue;
			ItemInventory.CompleteReturn(entry.Owner, entry.Item);
			_returns.RemoveAt(index);
		}
		if (_drops.Count == 0 && _returns.Count == 0) SetPhysicsProcess(false);
		var players = PlayerManager.Instance;
		var localAvatar = players?.LocalPlayerAvatar;
		if (GodotObject.IsInstanceValid(localAvatar))
			CollectAt(players.LocalPlayerId, localAvatar.GlobalPosition);
	}

	internal bool AddReturnVisual(int owner, int item, Vector3 position, float delay)
	{
		if (!position.IsFinite()) return false;
		ItemInventoryUI.Instance?.AnimateReturn(owner, item, position, delay);
		_returns.Add(new ReturnVisual { Owner = owner, Item = item, Delay = Mathf.Max(0f, delay) });
		SetPhysicsProcess(true);
		return true;
	}

	public void OnNeutralDefeated(UnitBase unit)
	{
		var simulation = CombatSimulationController.Instance;
		if (!IsAuthority() || simulation?.StagePhase is not (MatchRoundPhase.Combat or MatchRoundPhase.Overtime)
			|| !unit.IsEnemyUnit || unit.OwningPlayerNumber != PlayerManager.GetStageNeutralOwnerId(unit.BoardId)
			|| !_rolledDeaths.Add(unit.GetInstanceId())) return;
		int owner = unit.BoardId;
		var roll = ResolveDropRoll(_consecutiveMisses.GetValueOrDefault(owner), Random.Shared.NextDouble());
		_consecutiveMisses[owner] = roll.Misses;
		if (!roll.Award) return;

		int itemId = DrawFromComponentBag(owner);
		var position = unit.GlobalPosition;
		var drop = new ItemDropData(++_nextId, unit.BoardId, itemId, position.X, position.Y, position.Z);
		if (Add(drop)) NetworkManager.Instance?.BroadcastItemDrop(drop, removed: false);
	}

	internal int DrawFromComponentBag(int owner)
	{
		if (!_componentBags.TryGetValue(owner, out var bag))
		{
			bag = new Queue<int>();
			_componentBags[owner] = bag;
		}
		if (bag.Count == 0)
		{
			var pool = ItemCatalog.BasicItemIds.ToArray();
			Random.Shared.Shuffle(pool);
			for (int i = 0; i < pool.Length; i++) bag.Enqueue(pool[i]);
		}
		return bag.Dequeue();
	}

	internal static (bool Award, int Misses) ResolveDropRoll(int misses, double roll)
	{
		misses = Math.Max(0, misses);
		bool award = misses >= 4 || roll < DropChance + 0.15 * misses;
		return (award, award ? 0 : misses + 1);
	}

	public void CollectAt(int playerId, Vector3 avatarPosition)
	{
		if (_drops.Count == 0 || !IsAuthority() || !avatarPosition.IsFinite()) return;
		var player = PlayerManager.Instance?.GetPlayer(playerId);
		if (player?.IsAlive != true || !player.IsHuman) return;

		foreach (var entry in _drops.Values)
		{
			if (entry.Data.Owner != playerId) continue;
			Vector3 offset = entry.Data.Position - avatarPosition;
			if (Mathf.Abs(offset.Y) <= 2f && offset.X * offset.X + offset.Z * offset.Z <= PickupRadius * PickupRadius)
				_collected.Add(entry.Data.Id);
		}

		if (_collected.Count == 0) return;
		foreach (int id in _collected)
		{
			var drop = _drops[id].Data;
			Remove(id);
			NetworkManager.Instance?.BroadcastItemDrop(drop, removed: true);
			ItemInventory.ReturnItems(player, new[] { drop.Item }, drop.Position + Vector3.Up * 1.2f);
		}
		_collected.Clear();
	}

	internal bool Add(ItemDropData drop)
	{
		var board = PlayerManager.Instance?.GetBoard(drop.Owner);
		if (board == null || _drops.ContainsKey(drop.Id) || GameDatabase.GetItem(drop.Item) == null) return false;

		var visual = new Node3D { Name = $"ItemDrop{drop.Id}" };
		board.AddChild(visual);
		visual.GlobalPosition = drop.Position;
		var orb = ResourceCache.GetScene(OrbScene)?.Instantiate<Node3D>();
		if (orb != null)
		{
			orb.Position = new Vector3(0f, 0.65f, 0f);
			orb.Scale = Vector3.One * 0.48f;
			visual.AddChild(orb);
			void UpdateOrbProcessing() => orb.ProcessMode = visual.IsVisibleInTree() ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
			visual.VisibilityChanged += UpdateOrbProcessing;
			UpdateOrbProcessing();
			foreach (var child in orb.FindChildren("*", "GeometryInstance3D", true, false))
				((GeometryInstance3D)child).CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
		}

		_drops.Add(drop.Id, (drop, visual, ++_dropOrderCounter));
		RefreshDropSorting();
		if (IsAuthority()) SetPhysicsProcess(true);
		return true;
	}

	internal void Remove(int id)
	{
		if (_drops.Remove(id, out var entry) && GodotObject.IsInstanceValid(entry.Visual))
		{
			entry.Visual.Hide();
			entry.Visual.QueueFree();
		}
		RefreshDropSorting();
		if (_drops.Count == 0 && _returns.Count == 0) SetPhysicsProcess(false);
	}

	private void RefreshDropSorting()
	{
		int index = 0;
		foreach (var drop in _drops.Values.OrderBy(entry => entry.Order))
		{
			if (!GodotObject.IsInstanceValid(drop.Visual)) continue;
			ApplyDropSorting(drop.Visual, index++);
		}
	}

	private static void ApplyDropSorting(Node node, int index)
	{
		if (node is Sprite3D sprite)
		{
			sprite.RenderPriority = Math.Clamp(10 + index * 2, 0, 126);
			sprite.SortingOffset = (index + 1) * 0.5f + 0.25f;
		}
		else if (node is GeometryInstance3D geometry)
			geometry.SortingOffset = (index + 1) * 0.5f;
		foreach (Node child in node.GetChildren()) ApplyDropSorting(child, index);
	}

	internal List<ItemDropData> Capture() => _drops.Values.Select(entry => entry.Data).ToList();

	internal void Restore(IEnumerable<ItemDropData> drops)
	{
		Clear();
		if (drops == null) return;
		foreach (var drop in drops)
		{
			Add(drop);
			_nextId = Math.Max(_nextId, drop.Id);
		}
	}

	internal void Clear()
	{
		foreach (var entry in _drops.Values)
		{
			if (!GodotObject.IsInstanceValid(entry.Visual)) continue;
			entry.Visual.Hide();
			entry.Visual.QueueFree();
		}
		_drops.Clear();
		foreach (var entry in _returns)
		{
			ItemInventory.CompleteReturn(entry.Owner, entry.Item);
		}
		_returns.Clear();
		_rolledDeaths.Clear();
		_consecutiveMisses.Clear();
		_componentBags.Clear();
		_nextId = 0;
		ItemInventory.ClearPendingReturns();
		SetPhysicsProcess(false);
	}

	private static bool IsAuthority() => NetworkManager.Instance is not { IsConnectedToGame: true, IsHost: false };
}
