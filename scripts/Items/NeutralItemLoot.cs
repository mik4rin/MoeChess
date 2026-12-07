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
	private const float DropChance = 0.40f;
	private const float PickupRadius = 1.25f;
	private const string OrbScene = "res://assets/effects/projectile/chaos_orb_3d.tscn";

	private readonly Dictionary<int, (ItemDropData Data, Node3D Visual)> _drops = new();
	private readonly HashSet<ulong> _rolledDeaths = new();
	private readonly List<int> _collected = new();
	private int _nextId;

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
		var players = PlayerManager.Instance;
		var localAvatar = players?.LocalPlayerAvatar;
		if (GodotObject.IsInstanceValid(localAvatar))
			CollectAt(players.LocalPlayerId, localAvatar.GlobalPosition);
	}

	public void OnNeutralDefeated(UnitBase unit)
	{
		var simulation = CombatSimulationController.Instance;
		if (!IsAuthority() || simulation?.StagePhase is not (MatchRoundPhase.Combat or MatchRoundPhase.Overtime)
			|| !unit.IsEnemyUnit || unit.OwningPlayerNumber != PlayerManager.GetStageNeutralOwnerId(unit.BoardId)
			|| !_rolledDeaths.Add(unit.GetInstanceId()) || Random.Shared.NextDouble() >= DropChance) return;

		var itemPool = ItemCatalog.BasicItemIds;
		int itemId = itemPool[Random.Shared.Next(itemPool.Count)];
		var position = unit.GlobalPosition;
		var drop = new ItemDropData(++_nextId, unit.BoardId, itemId, position.X, position.Y, position.Z);
		if (Add(drop)) NetworkManager.Instance?.BroadcastItemDrop(drop, removed: false);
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
			player.ItemInventory.Add(drop.Item);
			Remove(id);
			NetworkManager.Instance?.BroadcastItemDrop(drop, removed: true);
		}
		_collected.Clear();
		ItemInventory.NotifyChanged(player);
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

		visual.AddChild(new Sprite3D
		{
			Texture = ItemCatalog.GetIcon(drop.Item),
			Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			Position = new Vector3(0f, 1.5f, 0f),
			PixelSize = 0.012f
		});
		_drops.Add(drop.Id, (drop, visual));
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
		if (_drops.Count == 0) SetPhysicsProcess(false);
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
		_rolledDeaths.Clear();
		_nextId = 0;
		SetPhysicsProcess(false);
	}

	private static bool IsAuthority() => NetworkManager.Instance is not { IsConnectedToGame: true, IsHost: false };
}
