using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MoeChess.Combat;
using MoeChess.Network;
using MoeChess.Players;

namespace MoeChess.Shards;

public partial class ShardService : Node
{
    public static ShardService Instance { get; private set; }
    public const int MaxShardSlots = 3;
    public const int OfferChoiceCount = 3;
    public static int GetRerollsForStage(int stage) => stage <= 2 ? 2 : 1;
    public int TelemetryRevision { get; private set; }
    internal void MarkTelemetryChanged() => TelemetryRevision++;
    private static bool IsAuthority => NetworkManager.Instance is not { IsConnectedToGame: true, IsHost: false };
    private readonly Dictionary<int, ShardOffer> _offers = new();
    private readonly List<int> _expired = new();
    private bool _combatActive;
    private readonly Dictionary<int, List<ShardCombatContext>> _combatContexts = new();
    private readonly List<ShardCombatContext> _orderedCombatContexts = new();
    public event Action<ShardOffer> LocalOfferChanged;

    public override void _Ready()
    {
        Instance = this;
        SetProcess(false);
        CombatEvents.OnDamageDealt += HandleDamageDealt;
        CombatEvents.OnAbilityCast += HandleAbilityCast;
        CombatEvents.OnUnitDied += HandleUnitDied;
        CombatEvents.OnTakedown += HandleTakedown;
        ShardCatalog.PrewarmIcons();
    }
    public override void _ExitTree()
    {
        CombatEvents.OnDamageDealt -= HandleDamageDealt;
        CombatEvents.OnAbilityCast -= HandleAbilityCast;
        CombatEvents.OnUnitDied -= HandleUnitDied;
        CombatEvents.OnTakedown -= HandleTakedown;
        Clear();
        if (Instance == this) Instance = null;
    }
    private static ShardTier RollRandomTier() => (ShardTier)Random.Shared.Next(4);
    private static string[] RollOfferChoices(PlayerData player, ShardTier tier, int count)
    {
        if (!ShardCatalog.ByTier.TryGetValue(tier, out var tierDefs)) return Array.Empty<string>();
        var pool = tierDefs.Where(d => !player.HasShard(d.Id) && !player.HasShardFamily(d.FamilyId)).ToArray();
        Random.Shared.Shuffle(pool);
        return pool.Take(count).Select(d => d.Id).ToArray();
    }
    public bool TryTriggerDebugShardSelection(out int selectionNumber, out ShardTier tier)
    {
        selectionNumber = 0;
        tier = default;
        if (!IsAuthority) return false;
        var player = PlayerManager.Instance?.LocalPlayer;
        if (player == null || !player.IsAlive || _offers.ContainsKey(player.Id) || player.Shards.Count >= MaxShardSlots) return false;
        selectionNumber = player.Shards.Count + 1;
        int stage = selectionNumber + 1;
        int round = selectionNumber == 1 ? 1 : 2;
        tier = RollRandomTier();
        var definition = new MatchRoundDefinition(stage, round, (MatchStagePhase)(stage - 1), MatchRoundType.ShardSelection, 0, true, 30);
        OpenShardOffers(definition.Stage, definition.Round, tier, duration: 30.0);
        return true;
    }
    public void BeginShardSelectionRound(MatchRoundDefinition round)
    {
        if (!IsAuthority || !round.IncludesShardSelection) return;
        ForceResolveAllPending();
        OpenShardOffers(round.Stage, round.Round, RollRandomTier(), round.PlanningTimeBonusSeconds > 0 ? round.PlanningTimeBonusSeconds : 30.0);
    }
    private void OpenShardOffers(int stage, int round, ShardTier targetTier, double duration)
    {
        int rerolls = GetRerollsForStage(stage);
        foreach (var player in PlayerManager.Instance.GetAllPlayers())
        {
            if (!player.IsAlive || player.Shards.Count >= MaxShardSlots || _offers.ContainsKey(player.Id)) continue;
            var choices = RollOfferChoices(player, targetTier, OfferChoiceCount);
            if (choices.Length == 0) continue;
            bool isAi = player.Id != PlayerManager.Instance.LocalPlayerId && !player.IsHuman && !player.IsDisconnected;
            if (isAi)
            {
                GrantShard(player, choices[Random.Shared.Next(choices.Length)]);
                continue;
            }
            _offers[player.Id] = new ShardOffer
            {
                Owner = player.Id, Token = Guid.NewGuid().ToString("N"), Stage = stage, Round = round, Tier = targetTier,
                Choices = choices, RerollsRemaining = Enumerable.Repeat(rerolls, choices.Length).ToArray(),
                TotalSeconds = duration, Deadline = Time.GetTicksMsec() + (ulong)(duration * 1000.0)
            };
            PublishOffer(player.Id);
        }
        if (_offers.Count > 0) SetProcess(true);
    }
    public override void _Process(double delta)
    {
        if (!IsAuthority) return;
        _expired.Clear();
        ulong now = Time.GetTicksMsec();
        foreach (var entry in _offers)
            if (now >= entry.Value.Deadline || PlayerManager.Instance?.GetPlayer(entry.Key)?.IsAlive != true)
                _expired.Add(entry.Key);
        foreach (int owner in _expired) ResolveOffer(owner, null, null, timeout: true);
        if (_offers.Count == 0) SetProcess(false);
    }
    public bool RerollSlot(int owner, string token, int slotIndex)
    {
        if (!IsAuthority || !_offers.TryGetValue(owner, out var offer) || offer.Token != token
            || slotIndex < 0 || slotIndex >= offer.Choices.Length || offer.RerollsRemaining[slotIndex] <= 0
            || Time.GetTicksMsec() >= offer.Deadline) return false;
        var player = PlayerManager.Instance?.GetPlayer(owner);
        if (player?.IsAlive != true) return false;
        if (!ShardCatalog.ByTier.TryGetValue(offer.Tier, out var tierDefs)) return false;
        var candidates = tierDefs.Where(d => !player.HasShard(d.Id)
            && !player.HasShardFamily(d.FamilyId) && !offer.Choices.Contains(d.Id, StringComparer.OrdinalIgnoreCase)).ToArray();
        if (candidates.Length == 0) return false;
        offer.Choices[slotIndex] = candidates[Random.Shared.Next(candidates.Length)].Id;
        offer.RerollsRemaining[slotIndex]--;
        PublishOffer(owner);
        return true;
    }
    public bool Choose(int owner, string token, string shardId) => ResolveOffer(owner, token, shardId, timeout: false);
    public void ForceResolveAllPending()
    {
        if (!IsAuthority) return;
        foreach (int owner in _offers.Keys.ToArray()) ResolveOffer(owner, null, null, timeout: true);
    }
    private bool ResolveOffer(int owner, string token, string shardId, bool timeout)
    {
        if (!IsAuthority || !_offers.TryGetValue(owner, out var offer)) return false;
        var player = PlayerManager.Instance?.GetPlayer(owner);
        if (player?.IsAlive != true)
        {
            _offers.Remove(owner);
            PublishOffer(owner);
            if (_offers.Count == 0) SetProcess(false);
            return false;
        }
        if (timeout || Time.GetTicksMsec() >= offer.Deadline) shardId = offer.Choices[Random.Shared.Next(offer.Choices.Length)];
        else if (offer.Token != token || !offer.Choices.Contains(shardId)) return false;
        _offers.Remove(owner);
        GrantShard(player, shardId);
        PublishOffer(owner);
        if (_offers.Count == 0) SetProcess(false);
        return true;
    }
    private void GrantShard(PlayerData player, string shardId)
    {
        if (player == null || player.Shards.Count >= MaxShardSlots || player.HasShard(shardId) || player.HasShardFamily(ShardCatalog.Get(shardId)?.FamilyId)) return;
        var inst = new ShardInstance { ShardId = shardId };
        player.Shards.Add(inst);
        inst.Effect?.OnAcquired(player, inst);
        MarkTelemetryChanged();
        PlayerManager.Instance?.NotifyPlayerShardsUpdated(player.Id);
        NetworkManager.Instance?.BroadcastPlayerShards(player.Id);
    }
    public ShardOffer Capture(int owner)
    {
        if (!_offers.TryGetValue(owner, out var offer)) return null;
        return new ShardOffer
        {
            Owner = offer.Owner, Token = offer.Token, Stage = offer.Stage, Round = offer.Round, Tier = offer.Tier,
            Choices = offer.Choices.ToArray(), RerollsRemaining = offer.RerollsRemaining.ToArray(),
            TotalSeconds = offer.TotalSeconds, Deadline = offer.Deadline,
            RemainingSeconds = Math.Max(0, ((double)offer.Deadline - Time.GetTicksMsec()) / 1000.0)
        };
    }
    private void PublishOffer(int owner)
    {
        var captured = Capture(owner);
        if (PlayerManager.Instance?.LocalPlayerId == owner) LocalOfferChanged?.Invoke(captured);
        NetworkManager.Instance?.BroadcastShardOffer(owner, captured);
    }
    internal void NotifyLocalOfferFromNetwork(ShardOffer offer) => LocalOfferChanged?.Invoke(offer);
    public void Clear()
    {
        var owners = _offers.Keys.ToArray();
        _offers.Clear();
        foreach (int owner in owners) PublishOffer(owner);
        if (PlayerManager.Instance == null || !owners.Contains(PlayerManager.Instance.LocalPlayerId)) LocalOfferChanged?.Invoke(null);
        _combatContexts.Clear();
        _orderedCombatContexts.Clear();
        _combatActive = false;
        SetProcess(false);
        MarkTelemetryChanged();
    }
    public void OnPlanningRoundStarted(MatchRoundDefinition round)
    {
        if (!IsAuthority) return;
        foreach (var player in PlayerManager.Instance.GetAllPlayers())
        {
            if (!player.IsAlive) continue;
            foreach (var shard in player.Shards) shard.Effect?.OnRoundStart(player, shard, round);
            if (player.Shards.Count == 0) continue;
            NetworkManager.Instance?.BroadcastPlayerShards(player.Id);
            NetworkManager.Instance?.BroadcastPlayerStats(player.Id);
        }
    }
    public void OnCombatStart()
    {
        if (_combatActive) return;
        _combatActive = true;
        _combatContexts.Clear();
        _orderedCombatContexts.Clear();
        foreach (var player in PlayerManager.Instance.GetAllPlayers().OrderBy(p => p.Id))
        {
            if (player.Shards.Count == 0) continue;
            var contexts = new List<ShardCombatContext>(player.Shards.Count);
            _combatContexts[player.Id] = contexts;
            foreach (var shard in player.Shards)
            {
                var context = new ShardCombatContext(player, shard);
                contexts.Add(context);
                _orderedCombatContexts.Add(context);
            }
        }
        foreach (var ctx in _orderedCombatContexts) { ctx.ResetForCombat(); ctx.Instance.Effect?.OnCombatStart(ctx); }
    }
    public void OnCombatTick(float dt)
    {
        if (!_combatActive) return;
        foreach (var ctx in _orderedCombatContexts) { ctx.CombatElapsed += dt; ctx.Instance.Effect?.OnCombatTick(ctx, dt); }
    }
    public void OnCombatEnd()
    {
        if (!_combatActive) return;
        _combatActive = false;
        foreach (var ctx in _orderedCombatContexts) ctx.Instance.Effect?.OnCombatEnd(ctx);
        _combatContexts.Clear();
        _orderedCombatContexts.Clear();
        if (IsAuthority && NetworkManager.Instance is { IsConnectedToGame: true } network)
            foreach (var player in PlayerManager.Instance.GetAllPlayers().OrderBy(p => p.Id))
                if (player.Shards.Count > 0) network.BroadcastPlayerShards(player.Id);
    }
    private bool TryGetContexts(UnitBase unit, out List<ShardCombatContext> contexts)
    {
        contexts = null;
        return _combatActive && unit != null && GodotObject.IsInstanceValid(unit)
            && _combatContexts.TryGetValue(unit.OwningPlayerNumber, out contexts);
    }
    private void HandleDamageDealt(UnitBase source, UnitBase target, DamageType type, float amount, bool isCrit, DamageSource sourceKind)
    {
        if (TryGetContexts(source, out var contexts))
            foreach (var ctx in contexts) ctx.Instance.Effect?.OnDamageDealt(ctx, source, target, type, amount, isCrit, sourceKind);
    }
    private void HandleAbilityCast(UnitBase caster, AbilityData ability, UnitBase primaryTarget, List<UnitBase> affected)
    {
        if (TryGetContexts(caster, out var contexts))
            foreach (var ctx in contexts) ctx.Instance.Effect?.OnAbilityCast(ctx, caster, ability, primaryTarget, affected);
    }
    private void HandleUnitDied(UnitBase deadUnit)
    {
        if (!_combatActive || deadUnit == null || !GodotObject.IsInstanceValid(deadUnit)) return;
        foreach (var ctx in _orderedCombatContexts)
        {
            bool sameBoard = ctx.PlayerId == deadUnit.OwningPlayerNumber;
            if (!sameBoard)
                foreach (var unit in UnitBase.GetUnitsForOwner(ctx.PlayerId))
                    if (unit != null && GodotObject.IsInstanceValid(unit) && unit.CurrentState == UnitState.OnField && unit.BoardId == deadUnit.BoardId)
                    { sameBoard = true; break; }
            if (sameBoard)
                ctx.Instance.Effect?.OnUnitDied(ctx, deadUnit);
        }
    }
    private void HandleTakedown(UnitBase killer, UnitBase victim, bool isKiller)
    {
        if (TryGetContexts(killer, out var contexts))
            foreach (var ctx in contexts) ctx.Instance.Effect?.OnTakedown(ctx, killer, victim, isKiller);
    }
}
