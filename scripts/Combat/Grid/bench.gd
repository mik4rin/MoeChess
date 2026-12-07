class_name Bench
extends Node3D

# Configuration
@export var slot_count: int = 10
@export var slot_size: float = 2.2 # 1:1 aspect ratio (width == depth)
@export var slot_gap: float = 0.35 # Equal gap between consecutive slots
@export var is_player_bench: bool = true
@export var clamp_to_right: bool = false
@export var right_edge_x: float = 14.7 # Rightmost arena boundary limit
@export var show_enemy_visuals: bool = false # Enemy bench visual squares hidden by default
@export var show_resting_slots: bool = false

# Translucent pad and anti-aliased square rim colors
@export var slot_floor_color: Color = Color(0.08, 0.11, 0.16, 0.14)
@export var slot_floor_drag_color: Color = Color(0.07, 0.15, 0.26, 0.16)
@export var slot_floor_hover_color: Color = Color(1.0, 0.84, 0.24, 0.22)
@export var slot_border_normal_color: Color = Color(0.82, 0.88, 0.96, 0.44)
@export var glow_color: Color = Color(0.28, 0.82, 1.0, 0.56)
@export var hover_glow_color: Color = Color(1.0, 0.88, 0.28, 0.70)

@export var rim_thickness_normal: float = 0.044
@export var rim_thickness_drag: float = 0.048
@export var rim_thickness_hover: float = 0.062

const GRID_OUTLINE_SHADER_PATH := "res://shaders/grid_outline_aa.gdshader"
const RIM_AA_PAD := 0.036

# State
var is_highlighted: bool = false
var hovered_slot: int = -1
var benched_units: Array[Node3D] = []

# Cached materials and mesh references
var _slot_rim_meshes: Array[MeshInstance3D] = []
var _slot_floor_meshes: Array[MeshInstance3D] = []
var _mat_slot_border_normal: ShaderMaterial
var _mat_slot_border_glow: ShaderMaterial
var _mat_slot_border_hover: ShaderMaterial
var _mat_slot_floor_normal: StandardMaterial3D
var _mat_slot_floor_drag: StandardMaterial3D
var _mat_slot_floor_hover: StandardMaterial3D

var _slot_floor_mesh: ArrayMesh
var _rim_mesh_normal: ArrayMesh
var _rim_mesh_drag: ArrayMesh
var _rim_mesh_hover: ArrayMesh


func _ready() -> void:
	benched_units.resize(slot_count)
	benched_units.fill(null)

	# Enemy bench visual squares and border hidden as requested
	if not is_player_bench and not show_enemy_visuals:
		visible = false

	# Clamp bench to the rightmost of arena floor
	if clamp_to_right:
		var total_span: float = slot_count * slot_size + (slot_count - 1) * slot_gap
		global_position.x = right_edge_x - total_span * 0.5

	_setup_materials()
	_create_bench_visuals()
	_refresh_slot_materials()


func _make_aa_rim_material(shader: Shader, color: Color, visible_width: float, priority: int) -> ShaderMaterial:
	var mat := ShaderMaterial.new()
	mat.shader = shader
	mat.render_priority = priority
	var total_width := visible_width + RIM_AA_PAD * 2.0
	mat.set_shader_parameter("outline_color", color)
	mat.set_shader_parameter("fill_ratio", clampf(visible_width / maxf(total_width, 0.001), 0.15, 0.92))
	mat.set_shader_parameter("softness_px", 1.15)
	return mat


func _build_square_floor_mesh(half_size: float, y_height: float) -> ArrayMesh:
	var surf := SurfaceTool.new()
	surf.begin(Mesh.PRIMITIVE_TRIANGLES)
	surf.set_normal(Vector3.UP)
	var nw := Vector3(-half_size, y_height, -half_size)
	var ne := Vector3(half_size, y_height, -half_size)
	var se := Vector3(half_size, y_height, half_size)
	var sw := Vector3(-half_size, y_height, half_size)
	# Clockwise viewed from +Y -> front-facing in Godot
	surf.set_uv(Vector2(0.0, 0.0)); surf.add_vertex(nw)
	surf.set_uv(Vector2(1.0, 0.0)); surf.add_vertex(ne)
	surf.set_uv(Vector2(1.0, 1.0)); surf.add_vertex(se)
	surf.set_uv(Vector2(0.0, 0.0)); surf.add_vertex(nw)
	surf.set_uv(Vector2(1.0, 1.0)); surf.add_vertex(se)
	surf.set_uv(Vector2(0.0, 1.0)); surf.add_vertex(sw)
	return surf.commit()


func _build_square_rim_mesh(outer_half: float, inner_half: float, y_height: float) -> ArrayMesh:
	# Mitered 4-sided flat frame with AA padding for clean edges
	var o := outer_half + RIM_AA_PAD
	var inn := maxf(inner_half - RIM_AA_PAD, 0.05)
	var outer_pts: Array[Vector3] = [
		Vector3(-o, y_height, -o),
		Vector3(o, y_height, -o),
		Vector3(o, y_height, o),
		Vector3(-o, y_height, o),
	]
	var inner_pts: Array[Vector3] = [
		Vector3(-inn, y_height, -inn),
		Vector3(inn, y_height, -inn),
		Vector3(inn, y_height, inn),
		Vector3(-inn, y_height, inn),
	]
	var surf := SurfaceTool.new()
	surf.begin(Mesh.PRIMITIVE_TRIANGLES)
	surf.set_normal(Vector3.UP)
	for k in range(4):
		var o1 := outer_pts[k]
		var o2 := outer_pts[(k + 1) % 4]
		var i1 := inner_pts[k]
		var i2 := inner_pts[(k + 1) % 4]
		surf.set_uv(Vector2(0.0, 1.0)); surf.add_vertex(o1)
		surf.set_uv(Vector2(1.0, 1.0)); surf.add_vertex(o2)
		surf.set_uv(Vector2(1.0, 0.0)); surf.add_vertex(i2)
		surf.set_uv(Vector2(0.0, 1.0)); surf.add_vertex(o1)
		surf.set_uv(Vector2(1.0, 0.0)); surf.add_vertex(i2)
		surf.set_uv(Vector2(0.0, 0.0)); surf.add_vertex(i1)
	return surf.commit()


func _setup_materials() -> void:
	# 0. Slot floor pads (negative priority keeps pads behind units)
	_mat_slot_floor_normal = StandardMaterial3D.new()
	_mat_slot_floor_normal.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	_mat_slot_floor_normal.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	_mat_slot_floor_normal.depth_draw_mode = BaseMaterial3D.DEPTH_DRAW_DISABLED
	_mat_slot_floor_normal.albedo_color = slot_floor_color
	_mat_slot_floor_normal.render_priority = -10

	_mat_slot_floor_drag = StandardMaterial3D.new()
	_mat_slot_floor_drag.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	_mat_slot_floor_drag.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	_mat_slot_floor_drag.depth_draw_mode = BaseMaterial3D.DEPTH_DRAW_DISABLED
	_mat_slot_floor_drag.albedo_color = slot_floor_drag_color
	_mat_slot_floor_drag.render_priority = -10

	_mat_slot_floor_hover = StandardMaterial3D.new()
	_mat_slot_floor_hover.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	_mat_slot_floor_hover.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	_mat_slot_floor_hover.depth_draw_mode = BaseMaterial3D.DEPTH_DRAW_DISABLED
	_mat_slot_floor_hover.albedo_color = slot_floor_hover_color
	_mat_slot_floor_hover.render_priority = -9

	# 1. Analytically anti-aliased & translucent square border rims
	var rim_shader := load(GRID_OUTLINE_SHADER_PATH) as Shader
	_mat_slot_border_normal = _make_aa_rim_material(rim_shader, slot_border_normal_color, rim_thickness_normal, -8)
	_mat_slot_border_glow = _make_aa_rim_material(rim_shader, glow_color, rim_thickness_drag, -7)
	_mat_slot_border_hover = _make_aa_rim_material(rim_shader, hover_glow_color, rim_thickness_hover, -6)

	# 2. Shared flat meshes for slot pad and resting/drag/hover square rims
	var half_s := slot_size * 0.5
	_slot_floor_mesh = _build_square_floor_mesh(half_s - rim_thickness_drag * 0.5, 0.008)
	_rim_mesh_normal = _build_square_rim_mesh(half_s, half_s - rim_thickness_normal, 0.018)
	_rim_mesh_drag = _build_square_rim_mesh(half_s, half_s - rim_thickness_drag, 0.022)
	_rim_mesh_hover = _build_square_rim_mesh(half_s + 0.008, half_s + 0.008 - rim_thickness_hover, 0.028)


func _create_bench_visuals() -> void:
	for child in get_children():
		child.queue_free()
	_slot_rim_meshes.clear()
	_slot_floor_meshes.clear()

	var total_slot_span: float = slot_count * slot_size + (slot_count - 1) * slot_gap
	var slot_pitch: float = slot_size + slot_gap
	var start_x: float = -total_slot_span * 0.5 + slot_size * 0.5

	var slots_container := Node3D.new()
	slots_container.name = "Slots"
	add_child(slots_container)

	for i in range(slot_count):
		var slot_pos_x := start_x + i * slot_pitch
		var slot_node := Node3D.new()
		slot_node.name = "Slot_%d" % i
		slot_node.position = Vector3(slot_pos_x, 0.01, 0.0)
		slots_container.add_child(slot_node)

		var floor_inst := MeshInstance3D.new()
		floor_inst.name = "Floor"
		floor_inst.mesh = _slot_floor_mesh
		floor_inst.material_override = _mat_slot_floor_normal
		floor_inst.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		slot_node.add_child(floor_inst)
		_slot_floor_meshes.append(floor_inst)

		var rim_inst := MeshInstance3D.new()
		rim_inst.name = "Rim"
		rim_inst.mesh = _rim_mesh_normal
		rim_inst.material_override = _mat_slot_border_normal
		rim_inst.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		slot_node.add_child(rim_inst)
		_slot_rim_meshes.append(rim_inst)


# Called by UnitDragController when dragging starts or ends
func set_unit_drag_active(active: bool) -> void:
	is_highlighted = active
	if not active:
		hovered_slot = -1
	_refresh_slot_materials()


# Set highlight state for all 10 slots
func set_highlight(active: bool) -> void:
	if is_highlighted == active:
		return
	is_highlighted = active
	_refresh_slot_materials()


# Set hovered slot index (-1 for none)
func set_hovered_slot(slot_idx: int) -> void:
	if hovered_slot == slot_idx:
		return
	var prev_slot := hovered_slot
	hovered_slot = slot_idx
	if prev_slot >= 0:
		_update_single_slot_visual(prev_slot)
	if slot_idx >= 0:
		_update_single_slot_visual(slot_idx)


func _update_single_slot_visual(i: int) -> void:
	if i < 0 or i >= _slot_rim_meshes.size():
		return

	var show_rest := show_resting_slots and is_player_bench
	var floor_inst := _slot_floor_meshes[i] if i < _slot_floor_meshes.size() else null
	var rim_inst := _slot_rim_meshes[i]

	if not is_highlighted:
		if floor_inst:
			floor_inst.visible = show_rest
			if show_rest:
				floor_inst.material_override = _mat_slot_floor_normal
		rim_inst.visible = show_rest
		if show_rest:
			rim_inst.mesh = _rim_mesh_normal
			rim_inst.material_override = _mat_slot_border_normal
		return

	var is_hovered := (i == hovered_slot)
	if floor_inst:
		floor_inst.visible = true
		floor_inst.material_override = _mat_slot_floor_hover if is_hovered else _mat_slot_floor_drag

	rim_inst.visible = true
	if is_hovered:
		rim_inst.mesh = _rim_mesh_hover
		rim_inst.material_override = _mat_slot_border_hover
	else:
		rim_inst.mesh = _rim_mesh_drag
		rim_inst.material_override = _mat_slot_border_glow


func _refresh_slot_materials() -> void:
	for i in range(_slot_rim_meshes.size()):
		_update_single_slot_visual(i)


# Returns global 3D position of slot center
func get_slot_global_position(slot_idx: int) -> Vector3:
	var local_p := get_slot_local_position(slot_idx)
	if is_inside_tree():
		return to_global(local_p)
	return position + local_p


# Returns local 3D position of slot center
func get_slot_local_position(slot_idx: int) -> Vector3:
	var total_slot_span: float = slot_count * slot_size + (slot_count - 1) * slot_gap
	var slot_pitch: float = slot_size + slot_gap
	var start_x: float = -total_slot_span * 0.5 + slot_size * 0.5
	return Vector3(start_x + slot_idx * slot_pitch, 0.02, 0.0)


# Returns slot index (0..9) containing world_pos, or -1
func get_slot_at_world_pos(world_pos: Vector3) -> int:
	var local_pos := to_local(world_pos)
	if abs(local_pos.z) > slot_size * 0.6:
		return -1
	for i in range(slot_count):
		var slot_center := get_slot_local_position(i)
		if abs(local_pos.x - slot_center.x) <= slot_size * 0.5:
			return i
	return -1


# Returns closest slot index to world_pos for snap release
func get_closest_slot(world_pos: Vector3) -> int:
	var local_pos := to_local(world_pos)
	var closest_idx: int = -1
	var closest_dist: float = 999999.0
	for i in range(slot_count):
		var slot_center := get_slot_local_position(i)
		var dist: float = local_pos.distance_to(slot_center)
		if dist < closest_dist:
			closest_dist = dist
			closest_idx = i
	return closest_idx


# Bench unit at slot_idx
func bench_unit(slot_idx: int, unit: Node3D) -> bool:
	if benched_units.size() < slot_count:
		benched_units.resize(slot_count)
		benched_units.fill(null)
	if slot_idx < 0 or slot_idx >= slot_count or not is_instance_valid(unit):
		return false
	if benched_units[slot_idx] != null:
		if is_instance_valid(benched_units[slot_idx]) and not benched_units[slot_idx].is_queued_for_deletion() and benched_units[slot_idx] != unit:
			return false # Slot occupied by another valid unit
		else:
			benched_units[slot_idx] = null

	benched_units[slot_idx] = unit
	var target_pos := get_slot_global_position(slot_idx)
	if unit.is_inside_tree() and is_inside_tree():
		unit.global_position = target_pos
	else:
		unit.position = to_local(target_pos) if is_inside_tree() else target_pos
	if "velocity" in unit:
		unit.velocity = Vector3.ZERO
	if "is_moving" in unit:
		unit.is_moving = false
	return true


# Unbench and return unit from slot_idx
func unbench_unit(slot_idx: int) -> Node3D:
	if benched_units.size() < slot_count:
		benched_units.resize(slot_count)
		benched_units.fill(null)
	if slot_idx < 0 or slot_idx >= slot_count:
		return null
	var unit = benched_units[slot_idx]
	benched_units[slot_idx] = null
	if is_instance_valid(unit) and not unit.is_queued_for_deletion():
		return unit
	return null


# Get unit at slot
func get_unit_at_slot(slot_idx: int) -> Node3D:
	if benched_units.size() < slot_count:
		benched_units.resize(slot_count)
		benched_units.fill(null)
	if slot_idx >= 0 and slot_idx < slot_count:
		var u = benched_units[slot_idx]
		if is_instance_valid(u) and not u.is_queued_for_deletion():
			return u
		benched_units[slot_idx] = null
	return null


# Find first empty slot index, or -1 if full
func find_empty_slot() -> int:
	if benched_units.size() < slot_count:
		benched_units.resize(slot_count)
		benched_units.fill(null)
	for i in range(slot_count):
		var u = benched_units[i]
		if u == null or not is_instance_valid(u) or u.is_queued_for_deletion():
			benched_units[i] = null
			return i
	return -1


func get_first_empty_slot() -> int:
	return find_empty_slot()
