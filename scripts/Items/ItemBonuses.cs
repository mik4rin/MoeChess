internal struct ItemBonuses
{
	public int Attack, Ability, Armor, MagicResist, Health, Mana;
	public float AttackSpeed, CritChance, Damage;
	public bool AbilityCrit;

	public void Include(ItemData item)
	{
		Attack += item.atk_dmg;
		Ability += item.ap;
		Armor += item.armor;
		MagicResist += item.magicres;
		Health += item.health;
		Mana += item.mana_starting;
		AttackSpeed += item.atk_spd;
		CritChance += item.crit_ch;
		Damage += item.dmg_multiplier;
		AbilityCrit |= item.can_ability_crit;
	}
}
