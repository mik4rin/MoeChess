using System;
using Godot;

public partial class DummyUnit : UnitBase
{
	public override void _Ready()
	{
		EnsureDummyComponents();
		base._Ready();
		ConfigureDummyStats(100000);
	}

	protected override void InitializeUnit()
	{
		ConfigureDummyStats(100000);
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

	public void EnsureDummyComponents()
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

		if (GetNodeOrNull<Node3D>("VisualModel") == null)
		{
			var vm = new Node3D { Name = "VisualModel" };
			AddChild(vm);
			VisualModel = vm;

			var woodMat = new StandardMaterial3D
			{
				AlbedoColor = new Color(0.72f, 0.52f, 0.32f),
				Roughness = 0.8f
			};
			var darkWoodMat = new StandardMaterial3D
			{
				AlbedoColor = new Color(0.52f, 0.32f, 0.16f),
				Roughness = 0.8f
			};
			var clothMat = new StandardMaterial3D
			{
				AlbedoColor = new Color(0.85f, 0.75f, 0.55f),
				Roughness = 0.9f
			};
			var targetMat = new StandardMaterial3D
			{
				AlbedoColor = new Color(0.85f, 0.20f, 0.20f),
				Roughness = 0.5f
			};
			var ringMat = new StandardMaterial3D
			{
				AlbedoColor = new Color(0.9f, 0.25f, 0.25f, 0.85f),
				Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
				ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
			};

			// 1. Torso
			var body = new MeshInstance3D
			{
				Name = "DummyBody",
				Mesh = new CylinderMesh
				{
					TopRadius = 0.35f,
					BottomRadius = 0.42f,
					Height = 1.1f,
					RadialSegments = 16,
					Rings = 2
				},
				Position = new Vector3(0, 0.65f, 0),
				MaterialOverride = woodMat
			};
			vm.AddChild(body);

			// 2. Arms (Crossbar)
			var arms = new MeshInstance3D
			{
				Name = "DummyArms",
				Mesh = new CylinderMesh
				{
					TopRadius = 0.07f,
					BottomRadius = 0.07f,
					Height = 1.3f,
					RadialSegments = 12,
					Rings = 2
				},
				Position = new Vector3(0, 0.95f, 0),
				RotationDegrees = new Vector3(0, 0, 90),
				MaterialOverride = darkWoodMat
			};
			vm.AddChild(arms);

			// 3. Head
			var head = new MeshInstance3D
			{
				Name = "DummyHead",
				Mesh = new SphereMesh
				{
					Radius = 0.28f,
					Height = 0.56f,
					RadialSegments = 14,
					Rings = 7
				},
				Position = new Vector3(0, 1.4f, 0),
				MaterialOverride = clothMat
			};
			vm.AddChild(head);

			// 4. Target Mark on chest
			var target = new MeshInstance3D
			{
				Name = "DummyTarget",
				Mesh = new CylinderMesh
				{
					TopRadius = 0.18f,
					BottomRadius = 0.18f,
					Height = 0.03f,
					RadialSegments = 16,
					Rings = 1
				},
				Position = new Vector3(0, 0.75f, 0.38f),
				RotationDegrees = new Vector3(90, 0, 0),
				MaterialOverride = targetMat
			};
			vm.AddChild(target);

			// 5. Red base ring
			var ring = new MeshInstance3D
			{
				Name = "BaseRing",
				Mesh = new CylinderMesh
				{
					TopRadius = 0.55f,
					BottomRadius = 0.55f,
					Height = 0.02f,
					RadialSegments = 16,
					Rings = 1
				},
				Position = new Vector3(0, 0.015f, 0),
				MaterialOverride = ringMat
			};
			vm.AddChild(ring);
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
		SetStar(1, hp: 100000, manaMax: 0, manaStart: 0, ap: 0, aspeed: 0f);
	}
}
