using System;
using Godot;

public partial class ImpactEffect : SpecialEffect
{
	[Export] public string ImpactType { get; set; } = "slash";

	private static PackedScene _slashScene;
	private Node3D _visualChild;

	public override string GetPoolKey() => ImpactType ?? "";

	public override void ResetForReuse()
	{
		base.ResetForReuse();
		Duration = 0.45f;
		EndOnTargetDeath = false;
		if (_visualChild != null && GodotObject.IsInstanceValid(_visualChild) && !_visualChild.IsQueuedForDeletion())
		{
			ReplaySceneChild(_visualChild);
		}
	}

	public override void _Ready()
	{
		base._Ready();
		EndOnTargetDeath = false;
		Duration = Duration > 0.05f ? Duration : 0.45f;

		if (_visualChild != null && GodotObject.IsInstanceValid(_visualChild) && !_visualChild.IsQueuedForDeletion())
		{
			ReplaySceneChild(_visualChild);
			ApplyTransition(CalculateTransitionFactor());
			if (SfxCollision.DebugDrawHitboxes) UpdateDebugHitboxVisual();
			OptimizeStationaryProcess();
			return;
		}

		if (ImpactType.Contains("slash"))
		{
			CreateSlashImpact();
		}
		else
		{
			CreateSparkImpact();
		}
		ApplyTransition(CalculateTransitionFactor());
		if (!CustomHitbox.HasValue && !ResolvedBaseHitbox.IsValid && SfxHitbox.TryMeasureRuntimeNode(this, out SfxHitbox measured))
		{
			ResolvedBaseHitbox = measured;
		}
		if (SfxCollision.DebugDrawHitboxes) UpdateDebugHitboxVisual();
		OptimizeStationaryProcess();
	}

	private void CreateSlashImpact()
	{
		if (_slashScene == null && ResourceLoader.Exists("res://assets/effects/slash/slash_steel.tscn"))
		{
			_slashScene = GD.Load<PackedScene>("res://assets/effects/slash/slash_steel.tscn");
		}

		if (_slashScene != null)
		{
			var inst = _slashScene.Instantiate<Node3D>();
			inst.Set("loop", false);
			inst.Set("auto_play", true);
			if (inst.Get("free_when_finished").VariantType != Variant.Type.Nil)
				inst.Set("free_when_finished", false);
			_visualChild = inst;
			AddChild(inst);
		}
		else
		{
			CreateSparkImpact();
		}
	}

	private static readonly ParticleProcessMaterial SharedSparkProcessMat = new()
	{
		Direction = Vector3.Up,
		Spread = 80.0f,
		InitialVelocityMin = 3.0f,
		InitialVelocityMax = 6.0f,
		Gravity = new Vector3(0, -9.8f, 0)
	};
	private static readonly QuadMesh SharedSparkMesh = new() { Size = new Vector2(0.2f, 0.2f) };

	private void CreateSparkImpact()
	{
		var particles = new GpuParticles3D
		{
			Amount = 12,
			Lifetime = 0.3f,
			OneShot = true,
			Explosiveness = 0.9f,
			ProcessMaterial = SharedSparkProcessMat,
			DrawPass1 = SharedSparkMesh,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			Emitting = true
		};

		_visualChild = particles;
		AddChild(particles);
	}
}
