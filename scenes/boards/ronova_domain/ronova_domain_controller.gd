extends Node3D
# Drives Blood Moon gold interest slots (Slot_0..Slot_4) on both sides.

@export_range(0, 5) var host_interest_level: int = 5:
	set(val):
		host_interest_level = clampi(val, 0, 5)
		_refresh_interest_slots()

@export_range(0, 5) var enemy_interest_level: int = 5:
	set(val):
		enemy_interest_level = clampi(val, 0, 5)
		_refresh_interest_slots()


func _ready() -> void:
	_refresh_interest_slots()


func set_gold_interest(host_tier: int, enemy_tier: int) -> void:
	host_interest_level = clampi(host_tier, 0, 5)
	enemy_interest_level = clampi(enemy_tier, 0, 5)


func _refresh_interest_slots() -> void:
	if not is_inside_tree():
		return
	_apply_side("ReservedZones/PlayerInterestSlots", host_interest_level)
	_apply_side("ReservedZones/EnemyInterestSlots", enemy_interest_level)


func _apply_side(path: String, active_count: int) -> void:
	var root_node := get_node_or_null(path)
	if root_node == null:
		return
	for i in range(5):
		var slot := root_node.get_node_or_null("Slot_%d/BloodMoonOrb" % i)
		if slot != null and slot.has_method("set_interest_active"):
			slot.call("set_interest_active", i < active_count)
