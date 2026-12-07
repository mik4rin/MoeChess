using System;
using System.Collections.Generic;
using Godot;

public class FloatingCombatText
{
	public enum FloatingTextAnchor { Target, Source }

	public static bool Enabled { get; set; } = true;

	public static float MinDisplayDamage { get; set; } = CombatUiStyle.DamageMinDisplay;
	public static int MinFontSize { get; set; } = CombatUiStyle.DamageMinFontSize;
	public static int MaxFontSize { get; set; } = CombatUiStyle.DamageMaxFontSize;
	public static float DamageForMaxFont { get; set; } = CombatUiStyle.DamageForMaxFont;

	public static int BaseFontSize { get; set; } = 46;
	public static int CritFontSize { get; set; } = 66;
	public static float WorldPixelSize { get; set; } = CombatUiStyle.DamageWorldPixelSize;
	public static float TextOutlineSize { get; set; } = CombatUiStyle.DamageOutlineSize;
	public static Color TextOutlineColor { get; set; } = CombatUiStyle.DamageOutlineColor;

	public static Color PhysicalColor { get; set; } = CombatUiStyle.DamagePhysical;
	public static Color MagicalColor { get; set; } = CombatUiStyle.DamageMagical;
	public static Color TrueDamageColor { get; set; } = CombatUiStyle.DamageTrue;
	public static Color CritPhysicalColor { get; set; } = CombatUiStyle.DamageCritPhysical;
	public static Color CritMagicalColor { get; set; } = CombatUiStyle.DamageCritMagical;
	public static Color CritTrueDamageColor { get; set; } = CombatUiStyle.DamageCritTrue;

	public static FloatingTextAnchor Anchor { get; set; } = FloatingTextAnchor.Target;
	public static bool OnlyShowForOwnedUnits { get; set; } = true;
	public static bool ShowForOwnedAttacker { get; set; } = true;
	public static bool ShowForOwnedTarget { get; set; } = false;

	public static int PoolCount => DamageTextRenderer.Instance?.ActiveCount ?? 0;

	// Per-number state (driven by DamageTextRenderer)
	public string Text = "";
	public Color Color = Colors.White;
	public bool IsCrit;
	public float UnitScale = 1f;
	public int FontSize = 46;
	public Vector3 AnchorPos;
	public UnitBase Source;
	public UnitBase Target;
	public ulong TargetId;
	public DamageType DamageType;
	public int SlotIndex;

	public float Elapsed;
	public bool PathReady;
	public bool Done;

	public Vector3 StartPos;
	public Vector3 EndPos;
	public float Total;

	public void CompleteImmediately() => Elapsed = Total + 1f;

	public static bool IsPlayerOwned(UnitBase unit)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit)) return false;
		int localPlayerId = PlayerManager.Instance != null ? PlayerManager.Instance.LocalPlayerId : 1;
		bool isVisitor = PlayerManager.Instance != null && PlayerManager.Instance.IsPlayerVisitorInMatch(localPlayerId);
		int ownerId = unit.OwningPlayerNumber > 0 ? unit.OwningPlayerNumber : (PlayerManager.Instance?.LocalPlayerId ?? 1);
		return ownerId == localPlayerId && (!unit.IsEnemyUnit || isVisitor);
	}

	private static bool _initialized;

	public static void Initialize()
	{
		if (_initialized) return;
		_initialized = true;
		if (!DamageTextAtlas.EnsureBuilt(MaxFontSize))
		{
			return;
		}
		DamageTextRenderer.Ensure();
		CombatEvents.OnDamageDealt += OnDamageDealtHandler;
	}

	public static void Reset()
	{
		CombatEvents.OnDamageDealt -= OnDamageDealtHandler;
		_initialized = false;
		DamageTextRenderer.RemoveInstance();
	}

	private static void OnDamageDealtHandler(UnitBase source, UnitBase target, DamageType type, float amount, bool isCrit, DamageSource sourceKind)
	{
		if (amount < 1f || type == DamageType.None) return;
		if (type != DamageType.TrueDamage && amount <= MinDisplayDamage) return;

		if (OnlyShowForOwnedUnits)
		{
			bool allowed = ShowForOwnedAttacker && IsPlayerOwned(source);
			if (ShowForOwnedTarget && IsPlayerOwned(target)) allowed = true;
			if (!allowed) return;
		}

		UnitBase anchorUnit = (Anchor == FloatingTextAnchor.Target ? target : source) ?? target ?? source;
		if (anchorUnit == null || !GodotObject.IsInstanceValid(anchorUnit) || !anchorUnit.IsInsideTree())
		{
			anchorUnit = (anchorUnit == target ? source : target);
		}
		if (anchorUnit == null || !GodotObject.IsInstanceValid(anchorUnit) || !anchorUnit.IsInsideTree()) return;
		if (!PovRenderOptimizer.IsBoardViewed(anchorUnit.BoardId)) return;

		// Damage numbers flick out from the target unit's chest.
		Vector3 spawnPos = anchorUnit.GetAttachmentWorldPosition("chest");
		if (spawnPos.LengthSquared() < 0.001f)
		{
			spawnPos = anchorUnit.GlobalPosition + Vector3.Up * 1.0f;
		}

		Spawn(spawnPos, amount, type, isCrit, anchorUnit.GetParent(), anchorUnit, 1f, source);
	}

	public static FloatingCombatText Spawn(Vector3 worldPos, float amount, DamageType type, bool isCrit, Node parent = null, UnitBase unit = null, float scaleMultiplier = 1.0f, UnitBase source = null)
	{
		if (!Enabled) return null;
		if (amount < 1f) return null;
		if (unit != null && GodotObject.IsInstanceValid(unit) && !PovRenderOptimizer.IsBoardViewed(unit.BoardId)) return null;
		if (source != null && GodotObject.IsInstanceValid(source) && !PovRenderOptimizer.IsBoardViewed(source.BoardId)) return null;
		if (type != DamageType.TrueDamage && amount <= MinDisplayDamage) return null;
		var renderer = DamageTextRenderer.Instance;
		if (renderer == null || !GodotObject.IsInstanceValid(renderer))
		{
			DamageTextRenderer.Ensure();
			renderer = DamageTextRenderer.Instance;
			if (renderer == null) return null;
		}

		float unitScale = (unit != null && GodotObject.IsInstanceValid(unit)) ? unit.GetUnitScale() * scaleMultiplier : scaleMultiplier;
		if (unitScale <= 0.05f) unitScale = 1.0f;

		float minDmg = (type == DamageType.TrueDamage) ? 1f : MinDisplayDamage;
		float dmgT = Mathf.Clamp((amount - minDmg) / Mathf.Max(1f, DamageForMaxFont - minDmg), 0f, 1f);
		int fontSize = Mathf.RoundToInt(Mathf.Lerp(MinFontSize, MaxFontSize, dmgT));

		Color col = type switch
		{
			DamageType.Physical => isCrit ? CritPhysicalColor : PhysicalColor,
			DamageType.Magical => isCrit ? CritMagicalColor : MagicalColor,
			DamageType.TrueDamage => isCrit ? CritTrueDamageColor : TrueDamageColor,
			_ => Colors.White
		};

		var number = new FloatingCombatText
		{
			Text = Mathf.RoundToInt(amount).ToString() + (isCrit ? "!" : ""),
			Color = col,
			IsCrit = isCrit,
			UnitScale = unitScale,
			FontSize = fontSize,
			AnchorPos = worldPos,
			Source = source,
			Target = unit,
			TargetId = (unit != null && GodotObject.IsInstanceValid(unit)) ? unit.GetInstanceId() : 0,
			DamageType = type
		};
		renderer.Add(number);
		return number;
	}
}
