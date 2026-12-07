using System;
using Godot;

public partial class AuraEffect : SpecialEffect
{
	[Export] public float Radius { get; set; } = 1.2f;
	[Export] public float PulseSpeed { get; set; } = 2.5f;
	[Export] public string CustomScenePath { get; set; } = "";
	public Action<Node3D> SceneConfigurator { get; set; }

	private Color _auraColor = new Color(0.2f, 0.6f, 1.0f, 0.8f);
	[Export]
	public Color AuraColor
	{
		get => _auraColor;
		set
		{
			_auraColor = value;
			ApplyAuraColor();
		}
	}

	private MeshInstance3D _ring;
	private Node3D _customVisual;

	public override string GetPoolKey() => string.IsNullOrEmpty(CustomScenePath) ? "procedural" : CustomScenePath;

	public override void ResetForReuse()
	{
		base.ResetForReuse();
		Radius = 1.2f;
		PulseSpeed = 2.5f;
		AuraColor = new Color(0.2f, 0.6f, 1.0f, 0.8f);
		SceneConfigurator = null;
	}

	public override void _EnterTree()
	{
		base._EnterTree();
		// Replay retained visuals on pooled re-entry (no-op on fresh spawn).
		if (_customVisual != null && GodotObject.IsInstanceValid(_customVisual) && !_customVisual.IsQueuedForDeletion())
		{
			ReplaySceneChild(_customVisual);
		}
	}

	public override void ApplyColor(Color color) => AuraColor = color;

	private static void PreventSelfFreeOnPooledChild(Node3D child)
	{
		if (child == null) return;
		if (child.Get("auto_free").VariantType != Variant.Type.Nil)
			child.Set("auto_free", false);
		if (child.Get("one_shot").VariantType != Variant.Type.Nil)
			child.Set("one_shot", false);
		if (child.Get("free_when_finished").VariantType != Variant.Type.Nil)
			child.Set("free_when_finished", false);
	}

	public override void _Ready()
	{
		base._Ready();

		if (!string.IsNullOrEmpty(CustomScenePath) && ResourceLoader.Exists(CustomScenePath))
		{
			if (_customVisual == null || !GodotObject.IsInstanceValid(_customVisual) || _customVisual.IsQueuedForDeletion())
			{
				_customVisual = null;
				foreach (Node child in GetChildren())
				{
					if (child == null || IsDebugHitboxNode(child) || child == _ring) continue;
					if (GodotObject.IsInstanceValid(child) && !child.IsQueuedForDeletion() && child is Node3D n)
					{
						_customVisual = n;
						break;
					}
				}
			}

			if (_customVisual != null)
			{
				_customVisual.Visible = true;
				PreventSelfFreeOnPooledChild(_customVisual);
				SceneConfigurator?.Invoke(_customVisual);
				ReplaySceneChild(_customVisual);
				ApplyTransition(CalculateTransitionFactor());
				if (SfxCollision.DebugDrawHitboxes) UpdateDebugHitboxVisual();
				return;
			}

			var scene = SFX.LoadCachedScene(CustomScenePath) ?? GD.Load<PackedScene>(CustomScenePath);
			if (scene != null)
			{
				var child = scene.Instantiate<Node3D>();
				PreventSelfFreeOnPooledChild(child);
				child.Visible = false;
				SceneConfigurator?.Invoke(child);
				_customVisual = child;
				AddChild(child);
				ApplyAnimationDurationAndLoop(child);
				ApplyTransition(CalculateTransitionFactor());
				child.Visible = true;
				if (!CustomHitbox.HasValue && !ResolvedBaseHitbox.IsValid && SfxHitbox.TryMeasureRuntimeNode(this, out SfxHitbox measured))
				{
					ResolvedBaseHitbox = measured;
				}
				if (SfxCollision.DebugDrawHitboxes) UpdateDebugHitboxVisual();
				return;
			}
		}

		if (_ring != null && GodotObject.IsInstanceValid(_ring))
		{
			ApplyAuraColor();
			if (SfxCollision.DebugDrawHitboxes) UpdateDebugHitboxVisual();
			return;
		}

		_ring = new MeshInstance3D
		{
			Mesh = new TorusMesh
			{
				InnerRadius = Radius * 0.85f,
				OuterRadius = Radius,
				Rings = 24,
				RingSegments = 12
			},
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};

		var mat = new StandardMaterial3D
		{
			ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
			Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
			BlendMode = BaseMaterial3D.BlendModeEnum.Add,
			AlbedoColor = _auraColor
		};
		_ring.MaterialOverride = mat;
		AddChild(_ring);
		ApplyTransition(CalculateTransitionFactor());
	}

	private void ApplyAuraColor()
	{
		if (_ring?.MaterialOverride is BaseMaterial3D mat)
		{
			mat.AlbedoColor = _auraColor;
		}
	}

	protected override void UpdateEffect(float dt)
	{
		base.UpdateEffect(dt);

		if (_ring != null)
		{
			float animRate = AnimationSpeed <= 0.001f ? 1.0f : AnimationSpeed;
			float pulse = 1.0f + 0.08f * Mathf.Sin(_elapsed * PulseSpeed * animRate);
			_ring.Scale = new Vector3(pulse, 1.0f, pulse);
			_ring.Position = new Vector3(0, 0.04f, 0);
		}
	}
}
