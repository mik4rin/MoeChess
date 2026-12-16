extends Node3D
# Drives binary gold interest digits and cyclic outer debris phase VFX.

const DEBRIS_MESH_PATHS: Array[String] = [
	"res://scenes/boards/matrix_void/meshes/matrix_shard_tri.obj",
	"res://scenes/boards/matrix_void/meshes/matrix_shard_poly.obj",
	"res://scenes/boards/matrix_void/meshes/matrix_debris_hex_plate.obj",
	"res://scenes/boards/matrix_void/meshes/matrix_debris_obelisk_frag.obj",
	"res://scenes/boards/matrix_void/meshes/matrix_debris_octa_crystal.obj",
	"res://scenes/boards/matrix_void/meshes/matrix_debris_cube_cluster.obj",
]
const PHASE_MAT_PATH := "res://scenes/boards/matrix_void/materials/mat_matrix_debris_phase.tres"
const TRAIL_FX_MESH_PATH := "res://scenes/boards/matrix_void/meshes/matrix_phase_trail_cyl.obj"
const TRAIL_FX_MAT_PATH := "res://scenes/boards/matrix_void/materials/mat_phase_trail_fx.tres"

const DEBRIS_CYCLE_MIN_SEC := 5.0
const DEBRIS_CYCLE_MAX_SEC := 10.0
const DEBRIS_PHASE_DURATION := 1.40

@export_range(0, 5) var host_interest_level: int = 3:
	set(val):
		host_interest_level = clampi(val, 0, 5)
		_refresh_interest_slots()

@export_range(0, 5) var enemy_interest_level: int = 2:
	set(val):
		enemy_interest_level = clampi(val, 0, 5)
		_refresh_interest_slots()

var _rng := RandomNumberGenerator.new()
var _debris_variants: Array[Mesh] = []
var _phase_mat: Material = null
var _trail_fx_mesh: Mesh = null
var _trail_fx_mat: Material = null
var _debris_slots: Array[Dictionary] = []
var _next_cycle_timer: float = 0.0
var _active_transitions: int = 0


func _ready() -> void:
	_rng.randomize()
	_refresh_interest_slots()
	_init_dynamic_debris_pool()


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
		var digit := root_node.get_node_or_null("Slot_%d/MatrixInterestDigit" % i)
		if digit != null and digit.has_method("set_interest_active"):
			digit.call("set_interest_active", i < active_count)


func _init_dynamic_debris_pool() -> void:
	_debris_variants.clear()
	for p in DEBRIS_MESH_PATHS:
		var m := load(p) as Mesh
		if m != null:
			_debris_variants.append(m)
	_phase_mat = load(PHASE_MAT_PATH) as Material
	_trail_fx_mesh = load(TRAIL_FX_MESH_PATH) as Mesh
	_trail_fx_mat = load(TRAIL_FX_MAT_PATH) as Material

	var outer_ext := get_node_or_null("OuterExtension")
	if outer_ext == null or _debris_variants.is_empty():
		return

	_debris_slots.clear()
	var shard_groups: Array[String] = ["OuterWestShards", "OuterEastShards", "OuterNorthShards", "OuterSouthShards"]
	for g_name: String in shard_groups:
		var group_node := outer_ext.get_node_or_null(g_name)
		if group_node == null:
			continue
		for child in group_node.get_children():
			if not (child is MeshInstance3D):
				continue
			if child.name.begins_with("VoidSentinel"):
				continue
			var mesh_inst := child as MeshInstance3D
			var is_low_apron: bool = (g_name == "OuterNorthShards" or g_name == "OuterSouthShards")
			_register_debris_slot(mesh_inst, is_low_apron)

	if _debris_slots.size() < 2:
		return

	# Start with ~65% debris visible and ~35% hidden for cycling
	var indices: Array[int] = []
	for i in range(_debris_slots.size()):
		indices.append(i)
	for i in range(indices.size() - 1, 0, -1):
		var j := _rng.randi_range(0, i)
		var tmp := indices[i]
		indices[i] = indices[j]
		indices[j] = tmp

	var visible_target := maxi(1, int(round(_debris_slots.size() * 0.65)))
	for k in range(indices.size()):
		var slot_idx := indices[k]
		var slot := _debris_slots[slot_idx]
		var make_visible := k < visible_target
		_randomize_slot_variant(slot, slot_idx % _debris_variants.size())
		_set_slot_immediate_state(slot, make_visible)

	_next_cycle_timer = _rng.randf_range(DEBRIS_CYCLE_MIN_SEC, DEBRIS_CYCLE_MAX_SEC)


func _register_debris_slot(mesh_inst: MeshInstance3D, is_low_apron: bool) -> void:
	if _phase_mat != null:
		mesh_inst.set_surface_override_material(0, _phase_mat)
	var seed_val := _rng.randf_range(1.0, 99.0)
	mesh_inst.set_instance_shader_parameter("phase_seed", seed_val)

	# Companion Matrix symbol-trail burst cylinder (hidden when idle -> 0 GPU cost)
	var fx_inst: MeshInstance3D = null
	if _trail_fx_mesh != null and _trail_fx_mat != null:
		fx_inst = MeshInstance3D.new()
		fx_inst.name = "PhaseTrailFX"
		fx_inst.layers = 1
		fx_inst.scale = Vector3(1.18, 1.35, 1.18)
		fx_inst.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		fx_inst.mesh = _trail_fx_mesh
		fx_inst.set_surface_override_material(0, _trail_fx_mat)
		fx_inst.set_instance_shader_parameter("fx_strength", 0.0)
		fx_inst.set_instance_shader_parameter("fx_seed", seed_val + 17.3)
		fx_inst.visible = false
		mesh_inst.add_child(fx_inst)
		_notify_board_visual(fx_inst)

	_debris_slots.append({
		"mesh": mesh_inst,
		"fx": fx_inst,
		"base_pos": mesh_inst.position,
		"is_low_apron": is_low_apron,
		"variant_idx": -1,
		"present": true,
		"transitioning": false,
		"appearing": false,
		"elapsed": 0.0,
		"duration": DEBRIS_PHASE_DURATION,
	})


func _randomize_slot_variant(slot: Dictionary, preferred_idx: int = -1) -> void:
	var mesh_inst := slot["mesh"] as MeshInstance3D
	if mesh_inst == null or _debris_variants.is_empty():
		return

	var prev_idx: int = int(slot["variant_idx"])
	var next_idx: int = preferred_idx
	if next_idx < 0 or next_idx >= _debris_variants.size():
		# Keep North/South aprons low-profile to protect camera sightlines
		var max_pool := 4 if bool(slot["is_low_apron"]) else _debris_variants.size()
		var candidates: Array[int] = []
		for i in range(_debris_variants.size()):
			if bool(slot["is_low_apron"]) and i == 3:
				continue # Skip tall obelisk fragment on North/South camera apron
			if i != prev_idx:
				candidates.append(i)
		if candidates.is_empty():
			next_idx = _rng.randi_range(0, maxi(0, max_pool - 1))
		else:
			next_idx = candidates[_rng.randi_range(0, candidates.size() - 1)]
	elif bool(slot["is_low_apron"]) and next_idx == 3:
		next_idx = 2

	slot["variant_idx"] = next_idx
	mesh_inst.mesh = _debris_variants[next_idx]
	_notify_board_visual(mesh_inst)
	if _phase_mat != null:
		mesh_inst.set_surface_override_material(0, _phase_mat)

	# Varied non-uniform sizes & organic digital tilt/rotation
	var sx := _rng.randf_range(0.62, 1.38)
	var sy := _rng.randf_range(0.68, 1.24)
	var sz := _rng.randf_range(0.62, 1.38)
	if bool(slot["is_low_apron"]):
		sy = minf(sy, 0.92)
	mesh_inst.scale = Vector3(sx, sy, sz)
	mesh_inst.rotation = Vector3(
		_rng.randf_range(-0.11, 0.11),
		_rng.randf_range(0.0, TAU),
		_rng.randf_range(-0.11, 0.11)
	)
	var base_pos: Vector3 = slot["base_pos"]
	mesh_inst.position = base_pos + Vector3(0.0, _rng.randf_range(-0.35, 0.35), 0.0)


func _set_slot_immediate_state(slot: Dictionary, is_present: bool) -> void:
	var mesh_inst := slot["mesh"] as MeshInstance3D
	var fx_inst := slot["fx"] as MeshInstance3D
	slot["present"] = is_present
	slot["transitioning"] = false
	slot["elapsed"] = 0.0
	if mesh_inst != null:
		mesh_inst.visible = is_present
		mesh_inst.set_instance_shader_parameter("phase_progress", 1.0 if is_present else 0.0)
	if fx_inst != null:
		fx_inst.visible = false
		fx_inst.set_instance_shader_parameter("fx_strength", 0.0)


func _process(delta: float) -> void:
	if _debris_slots.size() < 2 or not is_visible_in_tree():
		return

	# Advance active appear/disappear symbol-trail transitions
	if _active_transitions > 0:
		for slot in _debris_slots:
			if not bool(slot["transitioning"]):
				continue
			slot["elapsed"] = float(slot["elapsed"]) + delta
			var dur: float = maxf(float(slot["duration"]), 0.1)
			var t := clampf(float(slot["elapsed"]) / dur, 0.0, 1.0)
			var appearing: bool = bool(slot["appearing"])
			var smooth_t := t * t * (3.0 - 2.0 * t)
			var progress := smooth_t if appearing else (1.0 - smooth_t)
			# Symbol trail envelope peaks brightly during mid-dissolve / mid-materialize
			var fx_env := sin(t * PI)

			var mesh_inst := slot["mesh"] as MeshInstance3D
			var fx_inst := slot["fx"] as MeshInstance3D
			if mesh_inst != null:
				mesh_inst.set_instance_shader_parameter("phase_progress", progress)
			if fx_inst != null:
				fx_inst.set_instance_shader_parameter("fx_strength", fx_env)

			if t >= 1.0:
				_set_slot_immediate_state(slot, appearing)
				_active_transitions = maxi(0, _active_transitions - 1)

	# Countdown random 5–10 second cycle timer
	_next_cycle_timer -= delta
	if _next_cycle_timer <= 0.0:
		trigger_debris_cycle_now()


func trigger_debris_cycle_now() -> Dictionary:
	_next_cycle_timer = _rng.randf_range(DEBRIS_CYCLE_MIN_SEC, DEBRIS_CYCLE_MAX_SEC)
	var visible_candidates: Array[int] = []
	var hidden_candidates: Array[int] = []
	for i in range(_debris_slots.size()):
		var slot := _debris_slots[i]
		if bool(slot["transitioning"]):
			continue
		if bool(slot["present"]):
			visible_candidates.append(i)
		else:
			hidden_candidates.append(i)

	var vanished_idx := -1
	var appeared_idx := -1

	if not visible_candidates.is_empty():
		vanished_idx = visible_candidates[_rng.randi_range(0, visible_candidates.size() - 1)]
		_start_slot_transition(_debris_slots[vanished_idx], false)

	if not hidden_candidates.is_empty():
		appeared_idx = hidden_candidates[_rng.randi_range(0, hidden_candidates.size() - 1)]
		var appear_slot := _debris_slots[appeared_idx]
		_randomize_slot_variant(appear_slot)
		_start_slot_transition(appear_slot, true)

	return {"vanished": vanished_idx, "appeared": appeared_idx}


func _start_slot_transition(slot: Dictionary, appearing: bool) -> void:
	var mesh_inst := slot["mesh"] as MeshInstance3D
	var fx_inst := slot["fx"] as MeshInstance3D
	slot["transitioning"] = true
	slot["appearing"] = appearing
	slot["elapsed"] = 0.0
	slot["duration"] = _rng.randf_range(1.25, 1.55)
	_active_transitions += 1

	var fresh_seed := _rng.randf_range(1.0, 99.0)
	if mesh_inst != null:
		mesh_inst.visible = true
		mesh_inst.set_instance_shader_parameter("phase_seed", fresh_seed)
		mesh_inst.set_instance_shader_parameter("phase_progress", 0.02 if appearing else 1.0)
	if fx_inst != null:
		fx_inst.visible = true
		fx_inst.set_instance_shader_parameter("fx_dir", 1.0 if appearing else -1.0)
		fx_inst.set_instance_shader_parameter("fx_seed", fresh_seed + 13.7)
		fx_inst.set_instance_shader_parameter("fx_strength", 0.05)


func get_debris_debug_stats() -> Dictionary:
	var vis_count := 0
	var hid_count := 0
	var trans_count := 0
	var unique_shapes := {}
	for slot in _debris_slots:
		if bool(slot["transitioning"]):
			trans_count += 1
		if bool(slot["present"]):
			vis_count += 1
		else:
			hid_count += 1
		unique_shapes[int(slot["variant_idx"])] = true
	return {
		"total_slots": _debris_slots.size(),
		"visible_slots": vis_count,
		"hidden_slots": hid_count,
		"transitioning": trans_count,
		"unique_shapes_active": unique_shapes.size(),
		"variant_pool_size": _debris_variants.size(),
		"next_cycle_timer": _next_cycle_timer,
	}


func _notify_board_visual(mesh: MeshInstance3D) -> void:
	var board := get_parent()
	if board != null and board.has_method("RegisterBoardVisual"):
		board.call("RegisterBoardVisual", mesh)
