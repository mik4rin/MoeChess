class_name HexField
extends Node3D

# Configuration
@export var is_enemy_field: bool = false
@export var show_enemy_visuals: bool = false # Enemy hex field hidden from players
@export var rows: int = 4
@export var cols: int = 9

@export var clamp_to_right: bool = false
@export var right_edge_x: float = 14.7 # Rightmost arena boundary limit

# Hex dimensions (R=1.4355m, gap=0.18m matches 25.15m bench width)
@export var hex_radius: float = 1.4355
@export var hex_gap: float = 0.18
@export var rim_thickness: float = 0.044
@export var drag_rim_thickness: float = 0.048
@export var hover_rim_thickness: float = 0.062
@export var show_resting_grid: bool = false

# Translucent pad and anti-aliased rim colors
@export var hex_floor_color: Color = Color(0.08, 0.11, 0.16, 0.12)
@export var hex_floor_drag_color: Color = Color(0.07, 0.15, 0.26, 0.14)
@export var hex_floor_hover_color: Color = Color(1.0, 0.84, 0.24, 0.20)
@export var hex_border_normal_color: Color = Color(0.82, 0.88, 0.96, 0.44)
@export var glow_color: Color = Color(0.28, 0.82, 1.0, 0.56)
@export var hover_glow_color: Color = Color(1.0, 0.88, 0.28, 0.70)

const GRID_OUTLINE_SHADER_PATH := "res://shaders/grid_outline_aa.gdshader"
const RIM_AA_PAD := 0.036

# State
var is_highlighted: bool = false
var hovered_hex: Vector2i = Vector2i(-1, -1) # (row, col) or (-1, -1)
var placed_units: Array = [] # 2D array [row * cols + col] -> Node3D

# Visual mesh instances & cached local positions
var _hex_floor_meshes: Array[MeshInstance3D] = []
var _hex_rim_meshes: Array[MeshInstance3D] = []
var _hex_local_positions: Array[Vector3] = []

# Shared materials
var _mat_hex_floor_normal: StandardMaterial3D
var _mat_hex_floor_drag: StandardMaterial3D
var _mat_hex_floor_hover: StandardMaterial3D
var _mat_hex_border_normal: ShaderMaterial
var _mat_hex_border_glow: ShaderMaterial
var _mat_hex_border_hover: ShaderMaterial

# Shared mesh resources
var _hex_floor_mesh: ArrayMesh
var _hex_rim_mesh_normal: ArrayMesh
var _hex_rim_mesh_drag: ArrayMesh
var _hex_rim_mesh_hover: ArrayMesh


func _ready() -> void:
	placed_units.resize(rows * cols)
	placed_units.fill(null)

	# Enemy hex field hidden from players as requested
	if is_enemy_field and not show_enemy_visuals:
		visible = false

	if is_enemy_field:
		hex_floor_color = Color(0.20, 0.12, 0.14, 0.18)
		hex_border_normal_color = Color(0.88, 0.42, 0.42, 0.42)
		glow_color = Color(1.0, 0.35, 0.3, 0.56)

	if clamp_to_right:
		var col_pitch := get_col_spacing()
		var hex_half_width := hex_radius * (sqrt(3.0) / 2.0)
		var base_row_span := (cols - 1) * col_pitch
		# The staggered row offset adds 0.5 * col_pitch on staggered rows
		var current_right := position.x + base_row_span * 0.5 + (col_pitch * 0.25) + hex_half_width
		position.x += (right_edge_x - current_right)

	_cache_hex_positions()
	_setup_materials()
	_generate_hex_meshes()
	_create_field_visuals()
	_refresh_materials()


func _cache_hex_positions() -> void:
	_hex_local_positions.clear()
	_hex_local_positions.resize(rows * cols)
	for r in range(rows):
		for c in range(cols):
			_hex_local_positions[r * cols + c] = get_hex_local_position(r, c)


func _make_aa_rim_material(shader: Shader, color: Color, visible_width: float, priority: int) -> ShaderMaterial:
	var mat := ShaderMaterial.new()
	mat.shader = shader
	mat.render_priority = priority
	var total_width := visible_width + RIM_AA_PAD * 2.0
	mat.set_shader_parameter("outline_color", color)
	mat.set_shader_parameter("fill_ratio", clampf(visible_width / maxf(total_width, 0.001), 0.15, 0.92))
	mat.set_shader_parameter("softness_px", 1.15)
	return mat


func _setup_materials() -> void:
	# Negative render priorities keep floor pads behind units
	_mat_hex_floor_normal = StandardMaterial3D.new()
	_mat_hex_floor_normal.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	_mat_hex_floor_normal.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	_mat_hex_floor_normal.depth_draw_mode = BaseMaterial3D.DEPTH_DRAW_DISABLED
	_mat_hex_floor_normal.albedo_color = hex_floor_color
	_mat_hex_floor_normal.render_priority = -10

	_mat_hex_floor_drag = StandardMaterial3D.new()
	_mat_hex_floor_drag.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	_mat_hex_floor_drag.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	_mat_hex_floor_drag.depth_draw_mode = BaseMaterial3D.DEPTH_DRAW_DISABLED
	_mat_hex_floor_drag.albedo_color = hex_floor_drag_color
	_mat_hex_floor_drag.render_priority = -10

	_mat_hex_floor_hover = StandardMaterial3D.new()
	_mat_hex_floor_hover.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	_mat_hex_floor_hover.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	_mat_hex_floor_hover.depth_draw_mode = BaseMaterial3D.DEPTH_DRAW_DISABLED
	_mat_hex_floor_hover.albedo_color = hex_floor_hover_color
	_mat_hex_floor_hover.render_priority = -9

	# Anti-aliased translucent hex rim outlines
	var rim_shader := load(GRID_OUTLINE_SHADER_PATH) as Shader
	_mat_hex_border_normal = _make_aa_rim_material(rim_shader, hex_border_normal_color, rim_thickness, -8)
	_mat_hex_border_glow = _make_aa_rim_material(rim_shader, glow_color, drag_rim_thickness, -7)
	_mat_hex_border_hover = _make_aa_rim_material(rim_shader, hover_glow_color, hover_rim_thickness, -6)


func _build_hex_rim_mesh(angles: Array[float], outer_r: float, inner_r: float, y_height: float) -> ArrayMesh:
	# Pad quad edges so fwidth() AA feathers cleanly without clipping
	var pad_outer := outer_r + RIM_AA_PAD
	var pad_inner := maxf(inner_r - RIM_AA_PAD, 0.05)
	var surf := SurfaceTool.new()
	surf.begin(Mesh.PRIMITIVE_TRIANGLES)
	surf.set_normal(Vector3.UP)
	for k in range(6):
		var a1 := angles[k]
		var a2 := angles[(k + 1) % 6]
		var o1 := Vector3(pad_outer * cos(a1), y_height, pad_outer * sin(a1))
		var o2 := Vector3(pad_outer * cos(a2), y_height, pad_outer * sin(a2))
		var i1 := Vector3(pad_inner * cos(a1), y_height, pad_inner * sin(a1))
		var i2 := Vector3(pad_inner * cos(a2), y_height, pad_inner * sin(a2))
		surf.set_uv(Vector2(0.0, 1.0))
		surf.add_vertex(o1)
		surf.set_uv(Vector2(1.0, 1.0))
		surf.add_vertex(o2)
		surf.set_uv(Vector2(1.0, 0.0))
		surf.add_vertex(i2)
		surf.set_uv(Vector2(0.0, 1.0))
		surf.add_vertex(o1)
		surf.set_uv(Vector2(1.0, 0.0))
		surf.add_vertex(i2)
		surf.set_uv(Vector2(0.0, 0.0))
		surf.add_vertex(i1)
	return surf.commit()


# Generates shared 3D geometry for pointy-topped regular hexagons
func _generate_hex_meshes() -> void:
	# Pointy-topped hexagon angles: 30°, 90°, 150°, 210°, 270°, 330°
	var angles: Array[float] = []
	for k in range(6):
		angles.append(deg_to_rad(30.0 + k * 60.0))

	# 1. Floor Pad Mesh (flat 6-gon fan)
	var floor_surf := SurfaceTool.new()
	floor_surf.begin(Mesh.PRIMITIVE_TRIANGLES)
	floor_surf.set_normal(Vector3.UP)

	var inner_r := hex_radius - drag_rim_thickness * 0.5
	for k in range(6):
		var a1 := angles[k]
		var a2 := angles[(k + 1) % 6]

		var p0 := Vector3(0.0, 0.008, 0.0)
		var p1 := Vector3(inner_r * cos(a1), 0.008, inner_r * sin(a1))
		var p2 := Vector3(inner_r * cos(a2), 0.008, inner_r * sin(a2))

		floor_surf.set_uv(Vector2(0.5, 0.5))
		floor_surf.add_vertex(p0)
		floor_surf.set_uv(Vector2(0.5 + 0.5 * cos(a1), 0.5 + 0.5 * sin(a1)))
		floor_surf.add_vertex(p1)
		floor_surf.set_uv(Vector2(0.5 + 0.5 * cos(a2), 0.5 + 0.5 * sin(a2)))
		floor_surf.add_vertex(p2)

	_hex_floor_mesh = floor_surf.commit()

	# 2. Sleek thin Resting, Dragging, and Hover Border Rims
	_hex_rim_mesh_normal = _build_hex_rim_mesh(angles, hex_radius, hex_radius - rim_thickness, 0.018)
	_hex_rim_mesh_drag = _build_hex_rim_mesh(angles, hex_radius, hex_radius - drag_rim_thickness, 0.022)
	_hex_rim_mesh_hover = _build_hex_rim_mesh(angles, hex_radius + 0.008, hex_radius + 0.008 - hover_rim_thickness, 0.028)


# Instantiates 4x9 hex nodes aligned with bench span
func _create_field_visuals() -> void:
	for child in get_children():
		child.queue_free()
	_hex_floor_meshes.clear()
	_hex_rim_meshes.clear()

	var hex_container := Node3D.new()
	hex_container.name = "Hexes"
	add_child(hex_container)

	for r in range(rows):
		for c in range(cols):
			var local_pos := get_hex_local_position(r, c)
			var cell_node := Node3D.new()
			cell_node.name = "Hex_%d_%d" % [r, c]
			cell_node.position = local_pos
			hex_container.add_child(cell_node)

			# Floor pad instance (hidden by default)
			var floor_inst := MeshInstance3D.new()
			floor_inst.name = "Floor"
			floor_inst.mesh = _hex_floor_mesh
			floor_inst.material_override = _mat_hex_floor_normal
			floor_inst.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
			floor_inst.visible = false
			cell_node.add_child(floor_inst)
			_hex_floor_meshes.append(floor_inst)

			# Border rim instance
			var rim_inst := MeshInstance3D.new()
			rim_inst.name = "Rim"
			rim_inst.mesh = _hex_rim_mesh_normal
			rim_inst.material_override = _mat_hex_border_normal
			rim_inst.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
			rim_inst.visible = false
			cell_node.add_child(rim_inst)
			_hex_rim_meshes.append(rim_inst)


# Pitch calculations
func get_col_spacing() -> float:
	return sqrt(3.0) * hex_radius + hex_gap


func get_row_spacing() -> float:
	return get_col_spacing() * (sqrt(3.0) / 2.0)


# Calculates local 3D position of hex at (r, c)
func get_hex_local_position(r: int, c: int) -> Vector3:
	var col_pitch := get_col_spacing()
	var row_pitch := get_row_spacing()

	# Alternate half-column row stagger across the center divide
	var stagger_step := (r + (1 if is_enemy_field else 0)) % 2
	var row_offset_x := stagger_step * (col_pitch * 0.5)

	# Start X centers the 9 columns so row span matches bench width exactly
	var base_row_span := (cols - 1) * col_pitch
	var start_x := -base_row_span * 0.5 - (col_pitch * 0.25)
	var x := start_x + c * col_pitch + row_offset_x

	# Row 0 is always closest to board center, Row 3 is always closest to bench
	var total_row_span := (rows - 1) * row_pitch
	var z: float
	if is_enemy_field:
		var start_z := total_row_span * 0.5
		z = start_z - r * row_pitch
	else:
		var start_z := -total_row_span * 0.5
		z = start_z + r * row_pitch

	return Vector3(x, 0.01, z)


# Returns global 3D position of hex (r, c)
func get_hex_global_position(r: int, c: int) -> Vector3:
	var local_p := get_hex_local_position(r, c)
	if is_inside_tree():
		return to_global(local_p)
	return position + local_p


# Finds which hex (row, col) contains world_pos, or (-1, -1) if none
func get_hex_at_world_pos(world_pos: Vector3) -> Vector2i:
	var local_pos := to_local(world_pos) if is_inside_tree() else (world_pos - position)
	var hit_r_sq := (hex_radius * 0.95) * (hex_radius * 0.95)
	var use_cache := _hex_local_positions.size() == rows * cols
	for r in range(rows):
		for c in range(cols):
			var hex_center := _hex_local_positions[r * cols + c] if use_cache else get_hex_local_position(r, c)
			var dx := local_pos.x - hex_center.x
			var dz := local_pos.z - hex_center.z
			if (dx * dx + dz * dz) <= hit_r_sq:
				return Vector2i(r, c)
	return Vector2i(-1, -1)


# Finds the closest hex (row, col) to world_pos
func get_closest_hex(world_pos: Vector3) -> Vector2i:
	var local_pos := to_local(world_pos) if is_inside_tree() else (world_pos - position)
	var closest_coord := Vector2i(-1, -1)
	var closest_dist_sq: float = 999999999.0
	var use_cache := _hex_local_positions.size() == rows * cols
	for r in range(rows):
		for c in range(cols):
			var hex_center := _hex_local_positions[r * cols + c] if use_cache else get_hex_local_position(r, c)
			var dx := local_pos.x - hex_center.x
			var dz := local_pos.z - hex_center.z
			var d_sq := dx * dx + dz * dz
			if d_sq < closest_dist_sq:
				closest_dist_sq = d_sq
				closest_coord = Vector2i(r, c)
	return closest_coord


# Called by UnitDragController when dragging starts / ends
func set_unit_drag_active(active: bool) -> void:
	is_highlighted = active
	if not active:
		hovered_hex = Vector2i(-1, -1)
	_refresh_materials()


func set_highlight(active: bool) -> void:
	if is_highlighted == active:
		return
	is_highlighted = active
	_refresh_materials()


func set_hovered_hex(r: int, c: int) -> void:
	var new_coord := Vector2i(r, c)
	if hovered_hex == new_coord:
		return
	var prev_coord := hovered_hex
	hovered_hex = new_coord
	if prev_coord.x >= 0:
		_update_single_hex_visual(prev_coord.x, prev_coord.y)
	if new_coord.x >= 0:
		_update_single_hex_visual(new_coord.x, new_coord.y)


func _update_single_hex_visual(r: int, c: int) -> void:
	var idx := r * cols + c
	if idx < 0 or idx >= _hex_rim_meshes.size():
		return

	var show_rest := show_resting_grid and not is_enemy_field
	var floor_inst := _hex_floor_meshes[idx] if idx < _hex_floor_meshes.size() else null
	var rim_inst := _hex_rim_meshes[idx]

	if not is_highlighted:
		if floor_inst:
			floor_inst.visible = show_rest
			if show_rest:
				floor_inst.material_override = _mat_hex_floor_normal
		rim_inst.visible = show_rest
		if show_rest:
			rim_inst.mesh = _hex_rim_mesh_normal
			rim_inst.material_override = _mat_hex_border_normal
		return

	var is_hov := (hovered_hex == Vector2i(r, c))
	if floor_inst:
		floor_inst.visible = true
		floor_inst.material_override = _mat_hex_floor_hover if is_hov else _mat_hex_floor_drag
	rim_inst.visible = true
	if is_hov:
		rim_inst.mesh = _hex_rim_mesh_hover
		rim_inst.material_override = _mat_hex_border_hover
	else:
		rim_inst.mesh = _hex_rim_mesh_drag
		rim_inst.material_override = _mat_hex_border_glow


func _refresh_materials() -> void:
	for r in range(rows):
		for c in range(cols):
			_update_single_hex_visual(r, c)


func _ensure_placed_units() -> void:
	if placed_units.size() < rows * cols:
		placed_units.resize(rows * cols)
		placed_units.fill(null)


# Place unit on hex (r, c)
func place_unit(r: int, c: int, unit: Node3D) -> bool:
	_ensure_placed_units()
	if r < 0 or r >= rows or c < 0 or c >= cols or not is_instance_valid(unit) or unit.is_queued_for_deletion():
		return false
	var idx := r * cols + c
	if placed_units[idx] != null:
		if is_instance_valid(placed_units[idx]) and not placed_units[idx].is_queued_for_deletion() and placed_units[idx] != unit:
			return false # occupied by another valid unit
		else:
			placed_units[idx] = null

	placed_units[idx] = unit
	unit.global_position = get_hex_global_position(r, c)
	if "velocity" in unit:
		unit.velocity = Vector3.ZERO
	if "is_moving" in unit:
		unit.is_moving = false
	return true


# Unplace unit from hex (r, c)
func unplace_unit(r: int, c: int) -> Node3D:
	_ensure_placed_units()
	if r < 0 or r >= rows or c < 0 or c >= cols:
		return null
	var idx := r * cols + c
	var unit = placed_units[idx]
	placed_units[idx] = null
	if is_instance_valid(unit) and not unit.is_queued_for_deletion():
		return unit
	return null


func get_unit_at_hex(r: int, c: int) -> Node3D:
	_ensure_placed_units()
	if r >= 0 and r < rows and c >= 0 and c < cols:
		var u = placed_units[r * cols + c]
		if is_instance_valid(u) and not u.is_queued_for_deletion():
			return u
		placed_units[r * cols + c] = null
	return null


func clear_all_units() -> void:
	_ensure_placed_units()
	placed_units.fill(null)
