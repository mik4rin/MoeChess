using System;
using System.Collections.Generic;
using Godot;

public partial class TakamiyamioUnit : ChampionUnit
{
	public override int AbilityId => TakamiyamioAbility.AbilityId;

	protected override void InitializeUnit()
	{
		UnitName = "Takamiya Mio";
		IconPath = "res://assets/icons/takamiyamio.png";
		if (!ExcludedOutlineMeshes.Contains("Mesh_Mat_2")) ExcludedOutlineMeshes.Add("Mesh_Mat_2");
		base.InitializeUnit();
	}

	private const string PrimordialHpKey = "primordial_bonus_ap";
	private const string PrimordialDisabledKey = "primordial_disabled";
	private const int ApBonus = 3;
	public override bool RequiresStrongestUnit => true;

	// Apply bonus to strongest unit helper
	private void SyncBonus()
	{
		int playerId = OwningPlayerNumber;
		var player = PlayerManager.Instance?.GetPlayer(playerId);
		bool disabled = player?.GetProperty(PrimordialDisabledKey, persistent: false) > 0f;
		float totalHp = UnitStackManager.GetStack(this, PrimordialHpKey);
		float activeHp = disabled ? 0f : totalHp;

		UnitStackManager.SyncStackEffects(
			this,
			PrimordialHpKey,
			activeHp,
			statBonus: "abilitypower",
			target: StackTarget.StrongestOnBoard,
			onSync: _ => UpdatePrimordialSynergyDescription(totalHp)
		);
	}

	private void UpdatePrimordialSynergyDescription(float totalHp)
	{
		SynergyTable.UpdateDescriptionAndVariables(
			playerNumber: OwningPlayerNumber,
			idOrName: "primordial",
			description: "The strongest Takamiya Mio on board [color=#FF462E]sacrifices[/color] a random allied unit every 8 seconds to permanently stack her [color=#77c4ff]Ability Power[/color] by 3. For each sacrificed ally, she reduces her max mana by 5 until the end of combat.\n\nIf the strongest Takamiya Mio dies, this effect will be halted.\n\nTotal Ability Power gained: {bonusAP}",
			variables: new Dictionary<string, string>
			{
				{ "bonusAP", Mathf.RoundToInt(totalHp).ToString() }
			});
	}

	// Kill ally helper
	private void KillAlly(UnitBase unit)
	{
		unit.TakeDamage(unit.Stats.health_current, DamageType.TrueDamage, unitSource: null, isCrit: false, damageSource: DamageSource.Custom);
		SFX.PlayAtPoint(unit.GetPosition(), "arcane_burst", new SfxOptions
		{
			Source = unit,
			SourceUnit = this,
			Parent = unit.GetParent(),
			Duration = 2f,
			Scale = Vector3.One * 1.25f,
			AnimationSpeed = 0.25f
		});
	}

	public override void OnAbilityCast(TriggerContext ctx)
	{
		base.OnAbilityCast(ctx);

		var caster = ctx.SourceUnit ?? this;
		var target = ctx.TargetUnit;

		if (target == null || !GodotObject.IsInstanceValid(target) || target.IsQueuedForDeletion() || target.Stats == null || target.Stats.IsDead)
			return;

		var temporary = SpawnUnit(
			unitName: "",
			lifeDuration: 3f,
			removeAfterCombat: true,
			untargetable: true,
			interactable: false,
			options: new UnitSpawnOptions
			{
				Position = target.GetPosition(),
				AllowOccupiedHex = true,
				HeightOffset = 30f
			});

		if (temporary == null || !GodotObject.IsInstanceValid(temporary))
			return;

		AddDelayedAction(0.35f, () =>
		{
			if (!GodotObject.IsInstanceValid(target) ||
				target.IsQueuedForDeletion() ||
				target.Stats == null ||
				target.Stats.IsDead ||
				!GodotObject.IsInstanceValid(temporary) ||
				temporary.IsQueuedForDeletion())
			{
				return;
			}

			var skillBeam = SFX.FireBeam(
				source: temporary,
				target: target,
				sfx: "laser_blue_beam",
				options: new SfxOptions
				{
					SourceUnit = caster,
					Duration = 1f,
					SourceAttachment = "origin",
					TargetAttachment = "origin",
					ProjectileSpeed = 250f,
					ConfigureScene = node =>
					{
						node.Set("max_length", 50.0f);
						node.Set("width_scale", 3f);      // Beam thickness (default 1.0)
						node.Set("intensity_scale", 3f); // Glow brightness (default 1.0)
					}
				}
			);

			if (skillBeam == null) return;

			skillBeam.HitUnit += (hitUnit, attacker) =>
			{
				hitUnit.TakeDamage(
					rawDamage: GetAbilityDamage(),
					damageType: DamageType.TrueDamage,
					unitSource: attacker,
					damageSource: DamageSource.Ability
				);

				hitUnit.AddTempBuff("reave", 5.0f, hitUnit, attacker);
			};
		});
	}


	public override void _EnterTree()
	{
		base._EnterTree();
		GameplayEvents.OnBoardStateChanged -= HandleBoardStateChanged;
		GameplayEvents.OnBoardStateChanged += HandleBoardStateChanged;
	}

	public override void _Ready()
	{
		base._Ready();

		RegisterCombatTimer(8.0f, () =>
		{
			if (GetSynergyTier("Primordial") <= 0 || !IsStrongestOnField()) return;
			var player = PlayerManager.Instance?.GetPlayer(OwningPlayerNumber);
			if (player?.GetProperty(PrimordialDisabledKey, persistent: false) > 0f) return;

			var ally = FindRandomAlly();
			if (ally == null) return;

			KillAlly(ally);

			UnitStackManager.AddStack(
				this,
				PrimordialHpKey,
				ApBonus,
				statBonus: "abilitypower",
				target: StackTarget.StrongestOnBoard,
				onSync: totalHp => UpdatePrimordialSynergyDescription(totalHp)
			);

			AddTempStat("mana_max", -5, 0f);
		});
	}

	public override void _ExitTree()
	{
		GameplayEvents.OnBoardStateChanged -= HandleBoardStateChanged;
		base._ExitTree();
	}

	public override void OnCombatStart(TriggerContext ctx)
	{
		base.OnCombatStart(ctx);

		if (CurrentState == UnitState.OnField && IsStrongestOnField())
		{
			PlayerManager.Instance?.GetPlayer(OwningPlayerNumber)
				?.SetProperty(PrimordialDisabledKey, 0f, persistent: false);
		}

		SyncBonus();

		if (CurrentState == UnitState.OnField && IsStrongestOnField() && Stats != null && !Stats.IsDead)
		{
			Stats.health_current = Stats.health_total;
			HealthBar3D?.UpdateBars();
		}
	}

	// On board update
	private void HandleBoardStateChanged(int playerId)
	{
		if (playerId == OwningPlayerNumber &&
			CurrentState == UnitState.OnField &&
			IsStrongestOnField())
		{
			SyncBonus();
		}
	}

	public override void OnUnitDied()
	{
		bool wasStrongestMio = IsStrongestUnit;
		base.OnUnitDied();

		if (!wasStrongestMio) return;

		var player = PlayerManager.Instance?.GetPlayer(OwningPlayerNumber);
		if (player == null) return;

		player.SetProperty(PrimordialDisabledKey, 1f, persistent: false);
		SyncBonus();
	}

	public float GetAbilityDamage()
	{
		float apModifier = Level == 3
			? (float)MoeChess.Combat.Determinism.CombatRng.RandRange(
				(ulong)(NetworkInstanceId > 0 ? NetworkInstanceId : BoardId),
				0x4D494F33UL,
				(ulong)CombatSimulationController.CurrentTick,
				33,
				99)
			: ByStar(1.75f, 3.75f, 0f);
		return MathF.Round(AP * apModifier, MidpointRounding.AwayFromZero);
	}
}

public class TakamiyamioDefinition : UnitDefinition
{
	public TakamiyamioDefinition()
	{
		Id = 8;
		Name = "Takamiya Mio";
		ScenePath = "res://scenes/units/unit_takamiyamio.tscn";
		IconPath = "res://assets/icons/takamiyamio.png";
		Role = "Caster";
		Origins = new[] { "Primordial", "Spirit" };
		Traits = new[] { "" };
		Cost = 5;
		attack_type = "range";
		range = 8;
		AbilityId = TakamiyamioAbility.AbilityId;
		damage_point_ratio = 0.35f;
		projectile_speed = 18.0f;
		ModelScale = 0.015f;

		Animations = new UnitAnimations
		{
			Stand = "Stand",
			Walk = "walk",
			Attacks = new[] { "attack 1", "attack 2", "attack 3" },
			Cast = "attack 4",
			Death = "death",
			Win = "Stand"
		};

		SetStar(1, manaMax: 50, manaStart: 0, aspeed: 0.6f);
		SetStar(2, manaMax: 50, manaStart: 0, aspeed: 0.6f);
		SetStar(3, manaMax: 50, manaStart: 0, aspeed: 0.6f);

		Ability = new TakamiyamioAbility();
	}
}

public class TakamiyamioAbility : UnitAbilityDefinition
{
	public const int AbilityId = 108;

	public override string FormatDescription(string template = null, UnitBase unit = null)
	{
		string formatted = base.FormatDescription(template, unit);

		float damage = (unit as TakamiyamioUnit)?.GetAbilityDamage() ?? 0f;		

		// Replace
		return formatted
			.Replace("{abi_dmg}", $"[color=#FFFFFF]{(int)damage}[/color]")
			.Replace("{abi_dmgType}", $"[color=#FFFFFF]true damage[/color]")
			;
	}

	public TakamiyamioAbility()
	{
		Id = AbilityId;
		Name = "Retribution";
		Description = "Mio strikes down her target dealing {abi_dmg} {abi_dmgType}. She also [color=#97b9d2]reaves[/color] her target for [color=#97b9d2]5[/color] seconds.\n\nDamage: 175/375/???% of Ability Power\n\n[color=#707580]Reave: Increases max mana by 40%[/color]";
		TargetType = "targeted";
		CanCrit = false;
		Range = 10.0f;
		CastTime = 1.25f;
		IsDamagingAbility = false;
		DamageType = DamageType.None;
		TargetLimit = 1;
	}
}
