using System;
using Godot;

public partial class OrbitalEffect : SpecialEffect
{
	[Export] public float Radius { get; set; } = 1.1f;
	[Export] public float Height { get; set; } = 0.8f;
	[Export] public float AngularSpeed { get; set; } = 4.5f;
	[Export] public int ElementCount { get; set; } = 3;

	private Color _elementColor = new Color(0.4f, 0.7f, 1.0f);
	[Export]
	public Color ElementColor
	{
		get => _elementColor;
		set
		{
			_elementColor = value;
			ApplyElementColor();
		}
	}

	private float _angle = 0f;
	private MeshInstance3D[] _elements;

	public override string GetPoolKey() => ElementCount.ToString();

	public override void ResetForReuse()
	{
		base.ResetForReuse();
		_angle = 0f;
		Radius = 1.1f;
		Height = 0.8f;
		AngularSpeed = 4.5f;
		ElementColor = new Color(0.4f, 0.7f, 1.0f);
	}

	public override void ApplyColor(Color color) => ElementColor = color;

	public override void _Ready()
	{
		base._Ready();
		ElementCount = Mathf.Max(1, ElementCount);

		if (_elements != null && _elements.Length == ElementCount)
		{
			ApplyElementColor();
			UpdateElementPositions();
			ApplyTransition(CalculateTransitionFactor());
			return;
		}

		_elements = new MeshInstance3D[ElementCount];

		for (int i = 0; i < ElementCount; i++)
		{
			var orb = new MeshInstance3D
			{
				Mesh = new SphereMesh { Radius = 0.12f, Height = 0.24f, RadialSegments = 12, Rings = 6 },
				CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
			};
			var mat = new StandardMaterial3D
			{
				ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
				AlbedoColor = _elementColor
			};
			orb.MaterialOverride = mat;
			AddChild(orb);
			_elements[i] = orb;
		}

		UpdateElementPositions();
		ApplyTransition(CalculateTransitionFactor());
	}

	private void ApplyElementColor()
	{
		if (_elements == null) return;
		foreach (var orb in _elements)
		{
			if (orb?.MaterialOverride is BaseMaterial3D mat)
			{
				mat.AlbedoColor = _elementColor;
			}
		}
	}

	protected override void UpdateEffect(float dt)
	{
		base.UpdateEffect(dt);
		float animRate = AnimationSpeed <= 0.001f ? 1.0f : AnimationSpeed;
		_angle += AngularSpeed * dt * animRate;
		UpdateElementPositions();
	}

	private void UpdateElementPositions()
	{
		if (_elements == null) return;
		float step = Mathf.Tau / _elements.Length;

		for (int i = 0; i < _elements.Length; i++)
		{
			float a = _angle + i * step;
			_elements[i].Position = new Vector3(Mathf.Cos(a) * Radius, Height, Mathf.Sin(a) * Radius);
		}
	}
}
