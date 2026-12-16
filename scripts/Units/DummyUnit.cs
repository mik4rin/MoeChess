using System;
using Godot;

public partial class DummyUnit : UnitBase
{
	public DummyUnit()
	{
		StandAnimName = "Idle_Combat";
	}

	public override void _Ready()
	{
		EnsureDummyCollider();
		base._Ready();
		ConfigureDummyStats(100000);
		PlayStand();
	}

	protected override void InitializeUnit()
	{
		StandAnimName = "Idle_Combat";
		ConfigureDummyStats(100000);
		PlayStand();
	}

	public void ConfigureDummyStats(int hp = 100000)
	{
		UnitName = "Target Dummy";
		Cost = 0;
		IsEnemyUnit = true;
		OwningPlayerNumber = 0;
		OwningPlayerName = "Enemy";

		Stats.star_lv = 1;
		Stats.health_max = hp;
		Stats.health_current = hp;
		Stats.mana_max = 0;
		Stats.mana_current = 0;
		Stats.mana_starting = 0;
		Stats.atk_dmg = 0;
		Stats.atk_spd = 0.0f;
		Stats.ms = 0.0f; // Stationary dummy
		Stats.armor = 0;
		Stats.magicres = 0;
		Stats.range = 0;
		Stats.unit_role = "Tank";
		Stats.unit_origins = Array.Empty<string>();
		Stats.unit_traits = Array.Empty<string>();

		HealthBar3D?.UpdateBars();
	}

	public override void PlayAttack(int variantIndex = -1, bool loop = false, float customSpeed = 1.0f) { }
	public override void PlayCast(bool loop = false) { }

	private void EnsureDummyCollider()
	{
		if (GetNodeOrNull<CollisionShape3D>("CollisionShape3D") == null)
		{
			var col = new CollisionShape3D
			{
				Name = "CollisionShape3D",
				Position = new Vector3(0, 1.0f, 0),
				Shape = new CapsuleShape3D
				{
					Radius = 0.45f,
					Height = 2.0f
				}
			};
			AddChild(col);
			Collider = col;
		}
	}
}

public class DummyDefinition : UnitDefinition
{
	public DummyDefinition()
	{
		Id = 99;
		Name = "Target Dummy";
		Cost = 0;
		Role = "Tank";
		Origins = Array.Empty<string>();
		Traits = Array.Empty<string>();
		ScenePath = "res://scenes/units/unit_dummy.tscn";
		attack_type = "melee";
		range = 0;
		ms = 0f;
		Animations = new UnitAnimations
		{
			Stand = "Idle_Combat"
		};
		SetStar(1, hp: 100000, manaMax: 0, manaStart: 0, ap: 0, aspeed: 0f);
	}
}
