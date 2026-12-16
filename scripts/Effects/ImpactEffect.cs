using Godot;

public partial class ImpactEffect : SpecialEffect
{
	[Export] public string ImpactType { get; set; } = "slash";

	private static PackedScene _slashScene;
	private Node3D _visualChild;
	internal bool? BoneAttachmentOverride { get; set; }

	public override string GetPoolKey() => ImpactType ?? "";

	public override void ResetForReuse()
	{
		base.ResetForReuse();
		BoneAttachmentOverride = null;
		Duration = 0.45f;
		EndOnTargetDeath = false;
		if (_visualChild != null && GodotObject.IsInstanceValid(_visualChild) && !_visualChild.IsQueuedForDeletion())
		{
			ReplaySceneChild(_visualChild);
		}
	}

	public override void _Ready()
	{
		if (ImpactType.Contains("slash") && TargetNode is UnitBase && BoneAttachmentOverride != false)
		{
			AttachToBone = true;
			FollowTarget = true;
			if (string.IsNullOrEmpty(AttachmentName) || AttachmentName == "origin")
				AttachmentName = "weapon";
		}
		base._Ready();
		EndOnTargetDeath = false;
		Duration = Duration > 0.05f ? Duration : 0.45f;

		if (_visualChild != null && GodotObject.IsInstanceValid(_visualChild) && !_visualChild.IsQueuedForDeletion())
		{
			ReplaySceneChild(_visualChild);
			ApplyTransition(CalculateTransitionFactor());
			if (VfxCollision.DebugDrawHitboxes) UpdateDebugHitboxVisual();
			if (!AttachToBone) OptimizeStationaryProcess();
			return;
		}

		if (ImpactType.Contains("slash"))
		{
			CreateSlashImpact();
		}
		ApplyTransition(CalculateTransitionFactor());
		if (!CustomHitbox.HasValue && !ResolvedBaseHitbox.IsValid && VfxHitbox.TryMeasureRuntimeNode(this, out VfxHitbox measured))
		{
			ResolvedBaseHitbox = measured;
		}
		if (VfxCollision.DebugDrawHitboxes) UpdateDebugHitboxVisual();
		if (!AttachToBone) OptimizeStationaryProcess();
	}

	private void CreateSlashImpact()
	{
		if (_slashScene == null && ResourceLoader.Exists("res://assets/effects/slash/slash_steel.tscn"))
		{
			_slashScene = GD.Load<PackedScene>("res://assets/effects/slash/slash_steel.tscn");
		}

		if (_slashScene != null)
		{
			_visualChild = _slashScene.Instantiate<Node3D>();
			AddChild(_visualChild);
		}
	}
}
