using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MoeChess.Network;
using MoeChess.Players;
using MoeChess.UI;

public sealed class ItemAnvilDefinition : UnitDefinition
{
	public const int DefinitionId = 900001;
	public const string DefinitionName = "Item Anvil";
	public ItemAnvilDefinition()
	{
		Id = DefinitionId;
		Name = DefinitionName;
		Cost = 0;
		ScenePath = "res://scenes/units/unit_item_anvil.tscn";
		ModelScale = 0.72f;
		SetStar(1, 0, 0, 0f, hp: 1000, ad: 0, armor: 0, mr: 0);
	}
	public static bool IsAnvil(UnitBase unit) => unit != null && (unit is ItemAnvilUnit || unit.UnitName == DefinitionName);
	public static bool IsAnvil(UnitPlacementData unit) => unit != null && (unit.UnitId == DefinitionId || unit.UnitName == DefinitionName);
	public static bool CanInteract(UnitBase unit, int playerId)
	{
		if (!IsAnvil(unit)) return true;
		if (playerId <= 0 || unit.OwningPlayerNumber != playerId) return false;
		var players = PlayerManager.Instance;
		if (players?.IsSpectatingOnly(playerId) == true) return false;
		return !unit.IsEnemyUnit || players?.IsPlayerVisitorInMatch(playerId) == true;
	}
	public static void Seed(PlayerData player, int count = 2)
	{
		if (player == null || count <= 0) return;
		var occupied = new HashSet<int>();
		foreach (var entry in player.BenchUnits)
			if (entry != null && entry.BenchSlot >= 0) occupied.Add(entry.BenchSlot);
		int added = 0;
		for (int slot = 0; slot < 10 && added < count; slot++)
		{
			if (!occupied.Add(slot)) continue;
			player.BenchUnits.Add(new UnitPlacementData { UnitId = DefinitionId, UnitName = DefinitionName, BenchSlot = slot });
			added++;
		}
		if (added > 0) player.CreateBoardSnapshot();
	}
}

public sealed class ItemAnvilOffer
{
	public int Owner { get; set; }
	public string Token { get; set; } = "";
	public int[] Choices { get; set; } = Array.Empty<int>();
	public double RemainingSeconds { get; set; }
	internal ulong Deadline { get; set; }
}

public partial class ItemAnvilService : Node
{
	public static ItemAnvilService Instance { get; private set; }
	public const double TimeoutSeconds = 20;
	public const int ChoiceCount = 4;
	private readonly Dictionary<int, ItemAnvilOffer> _offers = new();
	private readonly List<int> _expired = new();
	public override void _Ready() { Instance = this; SetProcess(false); }
	public override void _ExitTree() { Clear(); if (Instance == this) Instance = null; }
	private static bool IsAuthority => NetworkManager.Instance is not { IsConnectedToGame: true, IsHost: false };
	public bool CanOpen(int owner) => IsAuthority && !_offers.ContainsKey(owner)
		&& PlayerManager.Instance?.GetPlayer(owner)?.IsAlive == true && !PlayerManager.Instance.IsSpectatingOnly(owner);

	internal static int[] RollChoices(Random rng = null, int count = ChoiceCount)
	{
		var pool = ItemCatalog.BasicItemIds.ToArray();
		(rng ?? Random.Shared).Shuffle(pool);
		return pool.Take(Math.Min(Math.Max(0, count), pool.Length)).ToArray();
	}

	public bool Open(int owner)
	{
		if (!CanOpen(owner)) return false;
		var choices = RollChoices();
		if (choices.Length == 0) return false;
		var offer = new ItemAnvilOffer
		{
			Owner = owner,
			Token = Guid.NewGuid().ToString("N"),
			Choices = choices,
			Deadline = Time.GetTicksMsec() + (ulong)(TimeoutSeconds * 1000)
		};
		_offers.Add(owner, offer);
		Publish(owner);
		SetProcess(true);
		return true;
	}

	public override void _Process(double delta)
	{
		if (!IsAuthority) return;
		_expired.Clear();
		ulong now = Time.GetTicksMsec();
		foreach (var entry in _offers)
		{
			var player = PlayerManager.Instance?.GetPlayer(entry.Key);
			if (now >= entry.Value.Deadline || player?.IsAlive != true) _expired.Add(entry.Key);
		}
		foreach (int owner in _expired) Award(owner, null, 0, timeout: true);
		if (_offers.Count == 0) SetProcess(false);
	}

	public bool Choose(int owner, string token, int item) => Award(owner, token, item, timeout: false);

	private bool Award(int owner, string token, int item, bool timeout)
	{
		if (!IsAuthority || !_offers.TryGetValue(owner, out var offer)) return false;
		var player = PlayerManager.Instance?.GetPlayer(owner);
		if (player?.IsAlive != true)
		{
			_offers.Remove(owner);
			Publish(owner);
			if (_offers.Count == 0) SetProcess(false);
			return false;
		}
		bool expired = Time.GetTicksMsec() >= offer.Deadline;
		if (!timeout && (offer.Token != token || !offer.Choices.Contains(item))) return false;
		if (timeout || expired) item = offer.Choices[Random.Shared.Next(offer.Choices.Length)];
		Vector2 timeoutFlightSource = default;
		bool animateTimeoutFlight = timeout && PlayerManager.Instance?.LocalPlayerId == owner
			&& ShopUI.Instance?.TryGetAnvilChoiceCenter(item, out timeoutFlightSource) == true;
		_offers.Remove(owner);
		player.ItemInventory.Add(item);
		ItemInventory.NotifyChanged(player);
		if (animateTimeoutFlight) ItemInventoryUI.Instance?.AnimateReturnFromScreen(owner, item, timeoutFlightSource);
		Publish(owner);
		if (_offers.Count == 0) SetProcess(false);
		return true;
	}
	public ItemAnvilOffer Capture(int owner)
	{
		if (!_offers.TryGetValue(owner, out var offer)) return null;
		return new ItemAnvilOffer { Owner = owner, Token = offer.Token, Choices = offer.Choices.ToArray(), RemainingSeconds = Math.Max(0, ((double)offer.Deadline - Time.GetTicksMsec()) / 1000) };
	}
	private void Publish(int owner)
	{
		var offer = Capture(owner);
		if (PlayerManager.Instance?.LocalPlayerId == owner) ShopUI.Instance?.ShowAnvilOffer(offer);
		NetworkManager.Instance?.BroadcastAnvilOffer(owner, offer);
	}
	public void Clear()
	{
		var owners = _offers.Keys.ToArray();
		_offers.Clear();
		foreach (int owner in owners) Publish(owner);
		ShopUI.Instance?.ShowAnvilOffer(null);
		SetProcess(false);
	}
}
