using Godot;

// apperance config for resource bar and floating dmg text

public static class CombatUiStyle
{
	// RESOURCE BAR (HP + Mana + star chevrons) — shader unit_healthbar.gdshader

	public const int BarPlateWidth = 140;
	public const int BarPlateHeight = 24;
	public const float BarPixelSize = 0.0102f;
	public const float BarCenterPx = 70f;

	public static readonly Color BarPlateBg = new(0.06f, 0.07f, 0.09f, 0.95f);
	public static readonly Color BarOutline = new(0.00f, 0.00f, 0.00f, 1.00f);
	public static readonly Color BarHpBg = new(0.08f, 0.10f, 0.12f, 0.95f);
	public static readonly Color BarManaBg = new(0.04f, 0.06f, 0.10f, 0.95f);
	public static readonly Color BarManaFill = new(0.12f, 0.58f, 1.00f, 1.00f);
	public static readonly Color BarManaFillReaved = new(0.45f, 0.82f, 1.00f, 1.00f);
	public static readonly Color BarHpOwn = new(0.06f, 0.65f, 0.14f, 1.00f);
	public static readonly Color BarHpEnemy = new(0.55f, 0.10f, 0.10f, 1.00f);
	public static readonly Color BarHpEnemyOrange = new(0.64f, 0.22f, 0.04f, 1.00f);

	public static readonly Color StarBronze = new(0.82f, 0.45f, 0.15f, 1.00f);
	public static readonly Color StarSilver = new(0.78f, 0.84f, 0.90f, 1.00f);
	public static readonly Color StarGold = new(1.00f, 0.78f, 0.08f, 1.00f);
	public const float Star3PulsePeriod = 2.0f;

	// DAMAGE TEXT — batched glyphs

	public const float DamageMinDisplay = 100f;     // hide damage <= 100.00f unless TrueDamage
	public const int DamageMinFontSize = 30;
	public const int DamageMaxFontSize = 55;       
	public const float DamageForMaxFont = 1000f;  
	public const float DamageWorldPixelSize = 0.010f;
	public const float DamageOutlineSize = 1.5f;
	public const float DamageCritScale = 1.2f;

	public static readonly Color DamageOutlineColor = new(0.00f, 0.00f, 0.00f, 1.00f);
	public static readonly Color DamagePhysical = Color.FromHtml("#ff7777");
	public static readonly Color DamageMagical = Color.FromHtml("#77c4ff");
	public static readonly Color DamageTrue = new(1.00f, 1.00f, 1.00f, 1.00f);
	public static readonly Color DamageCritPhysical = Color.FromHtml("#ff5555");
	public static readonly Color DamageCritMagical = Color.FromHtml("#55e0ff");
	public static readonly Color DamageCritTrue = new(1.00f, 1.00f, 1.00f, 1.00f);

	// Flick motion toward screen top-right for all damage types
	public const float FlickDuration = 1.00f;
	public const float FlickRight = 2.1f;
	public const float FlickUp = 1.7f;
	public const float FlickEasePower = 3.5f;
	public const float FlickFadeStart = 0.75f;

	// Rapid hit spatial slots (anti-overlap offsets along camera right/up)
	public static readonly Vector2[] DamageSlotOffsets = new Vector2[]
	{
		new(0.00f, 0.00f),    // Slot 0: Center baseline
		new(-0.35f, 0.32f),   // Slot 1: Stepped up-left
		new(0.40f, -0.16f),   // Slot 2: Stepped lower-right
		new(0.08f, 0.58f)     // Slot 3: Elevated center
	};
}
