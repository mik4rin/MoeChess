using System;
using Godot;

public partial class ItemAnvilUnit : UnitBase
{
	protected override void InitializeUnit()
	{
		UnitName = ItemAnvilDefinition.DefinitionName;
		Cost = 0;
		Stats.star_lv = 1;
		Stats.health_max = 1000;
		Stats.health_current = 1000;
		Stats.mana_max = 0;
		Stats.mana_current = 0;
		Stats.mana_starting = 0;
		Stats.atk_dmg = 0;
		Stats.atk_spd = 0f;
		Stats.ms = 0f;
		Stats.armor = 0;
		Stats.magicres = 0;
		Stats.range = 0;
		Stats.unit_role = "Anvil";
		Stats.unit_origins = Array.Empty<string>();
		Stats.unit_traits = Array.Empty<string>();
	}

	public override void PlayStand(bool loop)
	{
		if (AnimPlayer != null && AnimPlayer.HasAnimation("totem_life") && !AnimPlayer.IsPlaying())
			AnimPlayer.Play("totem_life");
	}

	public override void PlayWalk(bool loop) { }
	public override void PlayWalkStop() { }
	public override void PlayAttack(int variantIndex, bool loop, float speedScale) { }
	public override void PlayCast(bool loop) { }
	public override void PlayDeath(bool loop) { }
	public override void PlayWin(bool loop) { }
}
