using System;
using System.Collections.Generic;
using Godot;

// Draws all floating damage numbers in a single MultiMesh draw call.
public partial class DamageTextRenderer : Node3D
{
	public static DamageTextRenderer Instance { get; private set; }

	private const int MaxGlyphs = 2048;
	private const int MaxNumbers = 256;

	private MultiMesh _mm;
	private MultiMeshInstance3D _mmi;
	private ShaderMaterial _mat;
	private Camera3D _cam;
	private float _outlinePx = -1f;
	private readonly List<FloatingCombatText> _active = new();

	private struct GlyphQuad
	{
		public Rect2 Uv;
		public float Cx;
		public float Cy;
		public float Sx;
		public float Sy;
	}

	private readonly Dictionary<string, GlyphQuad[]> _layoutCache = new();
	public int ActiveCount => _active.Count;

	private struct TargetHitState
	{
		public double LastTime;
		public int Slot;
	}

	private static readonly Dictionary<ulong, TargetHitState> _targetHitStates = new();

	public static void Ensure()
	{
		if (Instance != null && GodotObject.IsInstanceValid(Instance)) return;
		var tree = Engine.GetMainLoop() as SceneTree;
		Node parent = tree?.CurrentScene ?? tree?.Root;
		if (parent == null) return;
		var renderer = new DamageTextRenderer { Name = "DamageTextRenderer" };
		Instance = renderer;
		if (parent.IsInsideTree())
		{
			// Initialize() runs while a node is still setting up its children; defer.
			parent.CallDeferred(Node.MethodName.AddChild, renderer);
		}
		else
		{
			parent.AddChild(renderer);
		}
	}

	public static void RemoveInstance()
	{
		if (Instance != null && GodotObject.IsInstanceValid(Instance))
		{
			Instance.QueueFree();
		}
		Instance = null;
	}

	public override void _Ready()
	{
		Instance = this;

		Shader shader = ResourceLoader.Load<Shader>("res://shaders/damage_text.gdshader");
		_mat = new ShaderMaterial { Shader = shader };
		_mat.SetShaderParameter("atlas", DamageTextAtlas.Texture);
		_mat.SetShaderParameter("atlas_size", new Vector2(DamageTextAtlas.AtlasWidth, DamageTextAtlas.AtlasHeight));
		_outlinePx = FloatingCombatText.TextOutlineSize;
		_mat.SetShaderParameter("outline_px", _outlinePx);
		_mat.SetShaderParameter("outline_color", FloatingCombatText.TextOutlineColor);
		_mat.RenderPriority = 5;

		_mm = new MultiMesh
		{
			TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
			UseColors = true,
			UseCustomData = true,
			Mesh = new QuadMesh { Size = Vector2.One },
			InstanceCount = MaxGlyphs
		};

		_mmi = new MultiMeshInstance3D
		{
			Name = "DamageTextMultiMesh",
			Multimesh = _mm,
			MaterialOverride = _mat,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};
		AddChild(_mmi);

		_mm.VisibleInstanceCount = 0;
		SetProcess(false);
	}

	public override void _ExitTree()
	{
		_layoutCache.Clear();
		_active.Clear();
		_targetHitStates.Clear();
		if (Instance == this) Instance = null;
		base._ExitTree();
	}

	public void Add(FloatingCombatText number)
	{
		if (number == null) return;
		if (_active.Count >= MaxNumbers) _active.RemoveAt(0);

		_active.Add(number);
		if (!IsProcessing()) SetProcess(true);
	}

	public override void _Process(double delta)
	{
		if (_mm == null) return;

		_cam = GetViewport()?.GetCamera3D();
		if (_cam == null || !GodotObject.IsInstanceValid(_cam))
		{
			_mm.VisibleInstanceCount = 0;
			return;
		}

		Basis camBasis = _cam.GlobalTransform.Basis;
		Vector3 right = camBasis.X;
		Vector3 up = camBasis.Y;
		Vector3 back = camBasis.Z;

		// Keep the outline width in sync with the graphics setting at runtime.
		float wantOutline = (float)FloatingCombatText.TextOutlineSize;
		if (Mathf.Abs(wantOutline - _outlinePx) > 0.01f)
		{
			_outlinePx = wantOutline;
			_mat.SetShaderParameter("outline_px", wantOutline);
		}

		float dt = (float)delta;
		float sBase = FloatingCombatText.WorldPixelSize;
		float atlasFont = Mathf.Max(1, DamageTextAtlas.FontSize);

		int gi = 0;
		for (int i = _active.Count - 1; i >= 0; i--)
		{
			var n = _active[i];
			if (n == null) { _active.RemoveAt(i); continue; }

			if (!n.PathReady) SetupPath(n, right, up);

			n.Elapsed += dt;

			if (n.Elapsed >= n.Total || n.Done)
			{
				_active.RemoveAt(i);
				continue;
			}

			GetFrame(n, out Vector3 pos, out float alpha);
			if (alpha <= 0.001f) continue;

			float camDist = (pos - _cam.GlobalPosition).Length();
			float distScale = Mathf.Clamp(camDist / 28.5f, 0.70f, 1.25f);
			float s = sBase * n.UnitScale * (n.FontSize / atlasFont) * distScale;
			if (n.IsCrit) s *= CombatUiStyle.DamageCritScale;

			// Cached glyph layout (font-pixel space); only the scale changes per number.
			GlyphQuad[] quads = GetLayout(n.Text);
			Color tint = new Color(n.Color.R, n.Color.G, n.Color.B, alpha * n.Color.A);
			float aw = Mathf.Max(1, DamageTextAtlas.AtlasWidth);
			float ah = Mathf.Max(1, DamageTextAtlas.AtlasHeight);

			for (int k = 0; k < quads.Length && gi < MaxGlyphs; k++)
			{
				GlyphQuad q = quads[k];
				Vector3 gp = pos + right * (q.Cx * s) + up * (q.Cy * s);
				float gw = q.Sx * s;
				float gh = q.Sy * s;

				Basis basis = new Basis(right * gw, up * gh, back);
				_mm.SetInstanceTransform(gi, new Transform3D(basis, gp));
				_mm.SetInstanceColor(gi, tint);
				_mm.SetInstanceCustomData(gi, new Color(
					q.Uv.Position.X / aw,
					q.Uv.Position.Y / ah,
					q.Uv.Size.X / aw,
					q.Uv.Size.Y / ah));

				gi++;
			}
		}

		_mm.VisibleInstanceCount = gi;
		if (_active.Count == 0)
		{
			_targetHitStates.Clear();
			SetProcess(false);
		}
	}

	private GlyphQuad[] GetLayout(string text)
	{
		if (_layoutCache.TryGetValue(text, out var cached)) return cached;

		float totalW = 0f;
		for (int i = 0; i < text.Length; i++)
		{
			if (DamageTextAtlas.Glyphs.TryGetValue(text[i], out var g)) totalW += g.Advance.X;
		}

		float penX = -totalW * 0.5f;
		float centerY = DamageTextAtlas.LineHeight * 0.5f - DamageTextAtlas.Ascent;
		var list = new List<GlyphQuad>(text.Length);

		for (int i = 0; i < text.Length; i++)
		{
			if (!DamageTextAtlas.Glyphs.TryGetValue(text[i], out var g)) continue;
			list.Add(new GlyphQuad
			{
				Uv = g.Uv,
				Cx = penX + g.Offset.X + g.Size.X * 0.5f,
				Cy = centerY - (g.Offset.Y + g.Size.Y * 0.5f),
				Sx = g.Size.X,
				Sy = g.Size.Y
			});
			penX += g.Advance.X;
		}

		var arr = list.ToArray();
		_layoutCache[text] = arr;
		return arr;
	}

	private static void SetupPath(FloatingCombatText n, Vector3 camRight, Vector3 camUp)
	{
		// Consistent flick direction towards screen top-right for all damage types
		Vector3 dir = camRight * CombatUiStyle.FlickRight + camUp * CombatUiStyle.FlickUp;
		float dist = dir.Length();
		dir = dist > 0.0001f ? dir / dist : camRight;

		int slot = 0;
		if (n.TargetId != 0)
		{
			double now = Time.GetTicksMsec() / 1000.0;
			if (_targetHitStates.TryGetValue(n.TargetId, out var state) && (now - state.LastTime) < 0.45)
			{
				slot = (state.Slot + 1) % CombatUiStyle.DamageSlotOffsets.Length;
			}
			_targetHitStates[n.TargetId] = new TargetHitState { LastTime = now, Slot = slot };
		}
		n.SlotIndex = slot;

		Vector2 slotOffset = (slot >= 0 && slot < CombatUiStyle.DamageSlotOffsets.Length)
			? CombatUiStyle.DamageSlotOffsets[slot]
			: Vector2.Zero;

		// Small jitter inside the slot so repeated hits don't overlap
		float startZ = (float)(Random.Shared.NextDouble() * 0.40 - 0.20);
		float endZ = (float)(Random.Shared.NextDouble() * 0.40 - 0.20);
		float jitterRight = (float)(Random.Shared.NextDouble() * 0.16 - 0.08);
		float jitterUp = (float)(Random.Shared.NextDouble() * 0.12 - 0.06);

		Vector3 localOffset = camRight * (slotOffset.X + jitterRight) + camUp * (slotOffset.Y + jitterUp);
		n.StartPos = n.AnchorPos + new Vector3(0f, 0f, startZ) + localOffset;

		Vector3 flickVec = dir * (dist * n.UnitScale);
		n.EndPos = n.StartPos + flickVec + new Vector3(0f, 0f, endZ - startZ);
		n.Total = Mathf.Max(0.05f, CombatUiStyle.FlickDuration);
		n.PathReady = true;
	}

	private static void GetFrame(FloatingCombatText n, out Vector3 pos, out float alpha)
	{
		float t = Mathf.Clamp(n.Elapsed / n.Total, 0f, 1f);

		// Linear flick with snappy ease-out start
		float e = 1f - Mathf.Pow(1f - t, CombatUiStyle.FlickEasePower);
		pos = n.StartPos.Lerp(n.EndPos, e);

		// Fade animation: 2x faster once fade threshold is reached
		float f0 = Mathf.Clamp(CombatUiStyle.FlickFadeStart, 0f, 0.99f);
		float f = Mathf.Clamp((t - f0) / Mathf.Max(0.01f, 1f - f0) * 2.0f, 0f, 1f);
		alpha = 1f - (f * f * (3f - 2f * f));
	}
}
