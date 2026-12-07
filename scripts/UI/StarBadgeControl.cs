using Godot;

// Star level chevron plate (1-3 nested chevrons; gold pulse at 3-star).
public partial class StarBadgeControl : Control
{
	private static readonly Color[] MetalColors =
	{
		new Color(0.80f, 0.50f, 0.20f), // bronze (star 1)
		new Color(0.85f, 0.88f, 0.92f), // silver (star 2)
		new Color(1.00f, 0.84f, 0.25f), // gold   (star 3)
	};

	private static readonly Color PlateBgColor = new Color(0.08f, 0.10f, 0.12f, 0.90f);
	private static readonly Color OutlineColor = new Color(0.0f, 0.0f, 0.0f, 1.0f);

	private const float BaseWidth = 15.0f;    // innermost chevron horizontal depth (tip to bar corners)
	private const float StepX = 8.5f;         // shift per extra star tier to the left
	private const float ArmThickness = 9.0f;  // horizontal thickness of each chevron stripe
	private const float OutlineWidth = 2.5f;

	private readonly Vector2[] _quad = new Vector2[4];
	private readonly Vector2[] _bgPoly = new Vector2[5];

	private int _star = 1;
	private float _pulse = 0f;

	public void SetStar(int star)
	{
		_star = Mathf.Clamp(star, 1, 3);
		QueueRedraw();
	}

	public void SetPulse(float pulse)
	{
		_pulse = Mathf.Clamp(pulse, 0f, 1f);
		QueueRedraw();
	}

	public override void _Draw()
	{
		float rightX = Size.X;
		float midY = Size.Y * 0.5f;
		float height = Size.Y;

		// Outermost chevron tip
		float outerTipX = rightX - BaseWidth - (_star - 1) * StepX;
		float outerTopX = Mathf.Min(rightX, outerTipX + BaseWidth);

		Color metal = MetalColors[_star - 1];

		// Star 3 outer gold aura
		if (_star == 3)
		{
			float glowMargin = 2.0f;
			Color glow = new Color(metal.R, metal.G, metal.B, 0.25f + 0.45f * _pulse);
			Vector2[] glowPoly = new Vector2[5]
			{
				new Vector2(outerTipX - glowMargin, midY),
				new Vector2(outerTopX - glowMargin, -glowMargin),
				new Vector2(rightX, -glowMargin),
				new Vector2(rightX, height + glowMargin),
				new Vector2(outerTopX - glowMargin, height + glowMargin)
			};
			DrawColoredPolygon(glowPoly, glow);
			metal = metal.Lerp(Colors.White, 0.35f * _pulse);
		}

		// Dark plate background matching health bar
		_bgPoly[0] = new Vector2(outerTipX, midY);
		_bgPoly[1] = new Vector2(outerTopX, 0f);
		_bgPoly[2] = new Vector2(rightX, 0f);
		_bgPoly[3] = new Vector2(rightX, height);
		_bgPoly[4] = new Vector2(outerTopX, height);
		DrawColoredPolygon(_bgPoly, PlateBgColor);

		// Draw chevron bands from outermost to innermost
		for (int i = _star - 1; i >= 0; i--)
		{
			float tipX = rightX - BaseWidth - i * StepX;
			float innerTipX = tipX + ArmThickness;

			float oTopX = Mathf.Min(rightX, tipX + BaseWidth);
			float iTopX = Mathf.Min(rightX, innerTipX + BaseWidth);

			float oTopY = (tipX + BaseWidth <= rightX) ? 0f : (midY - (rightX - tipX) * midY / BaseWidth);
			float iTopY = (innerTipX + BaseWidth <= rightX) ? 0f : (midY - (rightX - innerTipX) * midY / BaseWidth);

			float oBotX = oTopX;
			float iBotX = iTopX;
			float oBotY = (tipX + BaseWidth <= rightX) ? height : (midY + (rightX - tipX) * midY / BaseWidth);
			float iBotY = (innerTipX + BaseWidth <= rightX) ? height : (midY + (rightX - innerTipX) * midY / BaseWidth);

			// Fill upper arm
			_quad[0] = new Vector2(tipX, midY);
			_quad[1] = new Vector2(oTopX, oTopY);
			_quad[2] = new Vector2(iTopX, iTopY);
			_quad[3] = new Vector2(innerTipX, midY);
			DrawColoredPolygon(_quad, metal);

			// Fill lower arm
			_quad[0] = new Vector2(tipX, midY);
			_quad[1] = new Vector2(innerTipX, midY);
			_quad[2] = new Vector2(iBotX, iBotY);
			_quad[3] = new Vector2(oBotX, oBotY);
			DrawColoredPolygon(_quad, metal);

			// Outline each arm
			DrawLine(new Vector2(tipX, midY), new Vector2(oTopX, oTopY), OutlineColor, OutlineWidth, true);
			DrawLine(new Vector2(innerTipX, midY), new Vector2(iTopX, iTopY), OutlineColor, OutlineWidth, true);
			DrawLine(new Vector2(oTopX, oTopY), new Vector2(iTopX, iTopY), OutlineColor, OutlineWidth, true);

			DrawLine(new Vector2(tipX, midY), new Vector2(oBotX, oBotY), OutlineColor, OutlineWidth, true);
			DrawLine(new Vector2(innerTipX, midY), new Vector2(iBotX, iBotY), OutlineColor, OutlineWidth, true);
			DrawLine(new Vector2(oBotX, oBotY), new Vector2(iBotX, iBotY), OutlineColor, OutlineWidth, true);
		}

		// Top, bottom, and right plate rail outlines
		if (outerTopX < rightX)
		{
			DrawLine(new Vector2(outerTopX, 0f), new Vector2(rightX, 0f), OutlineColor, OutlineWidth, true);
			DrawLine(new Vector2(outerTopX, height), new Vector2(rightX, height), OutlineColor, OutlineWidth, true);
		}
		DrawLine(new Vector2(rightX, 0f), new Vector2(rightX, height), OutlineColor, OutlineWidth, true);
	}
}
