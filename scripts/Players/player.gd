class_name Player
extends CharacterBody3D

# Player Properties (Modifiable at runtime & in Inspector)
@export_group("Model & Scale")
# Multiplier for visual model and collision shape
@export var model_scale: float = 1.0:
	set(val):
		model_scale = val
		_update_dimensions()

@export var model_rotation_degrees: Vector3 = Vector3.ZERO:
	set(value):
		model_rotation_degrees = value
		_apply_model_rotation()

@export_group("Collision Shape")
# Base capsule radius (scaled by model_scale)
@export var collision_radius: float = 0.4:
	set(val):
		collision_radius = val
		_update_dimensions()

# Base capsule height (scaled by model_scale)
@export var collision_height: float = 1.6:
	set(val):
		collision_height = val
		_update_dimensions()

@export_group("Animations")
# Animation name played when character is standing/idle
@export var anim_idle: String = ""
# Animation name played when character is moving/walking
@export var anim_walk: String = ""
# Animation name played when character stops walking
@export var anim_walk_stop: String = ""
# Animation name played when player starts holding a unit
@export var anim_unit_hold: String = ""
# Animation name played when player drops/places a unit
@export var anim_unit_drop: String = ""
# Animation name played when round is won
@export var anim_win: String = ""

@export_group("Movement & Controls")
# Movement speed (meters/sec)
@export var speed: float = 6.0
# Turning speed (radians/sec)
@export var turn_speed: float = 10.0
# Arrival distance threshold
@export var arrival_threshold: float = 0.2
# Gravity acceleration
@export var gravity: float = 9.8
# Controls whether player movement is active
@export var controllable: bool = true:
	set(val):
		controllable = val
		if is_inside_tree():
			set_process_unhandled_input(controllable)
			if not controllable:
				stop_movement()
				velocity = Vector3.ZERO
			else:
				set_physics_process(is_moving)
# Player number index (e.g. 1 for controlling player 1)
@export var player_number: int = 1

enum AvatarState {
	IDLE,
	STOPPED,
	MOVING,
	HOLDING_UNIT,
	DROPPING_UNIT,
	VICTORY,
}

const STALLED_FRAME_LIMIT: int = 6

# Current state of Player Avatar
@export var current_state: AvatarState = AvatarState.IDLE

@onready var visual_model: Node3D = $VisualModel

var target_position: Vector3 = Vector3.ZERO
var is_moving: bool = false
var is_right_mouse_held: bool = false

# Visual click indicator node
var _click_marker: MeshInstance3D = null
var _click_marker_tween: Tween = null
var _anim_player: AnimationPlayer = null
var _is_playing_stop_anim: bool = false
var is_holding_unit: bool = false
var _cached_drag_ctrl: Node = null
var _cached_player_mgr: Node = null
var _visual_rest_pos: Vector3 = Vector3.ZERO
var _visual_rest_rot: Vector3 = Vector3.ZERO
var _prev_phys_pos: Vector3 = Vector3.ZERO
var _curr_phys_pos: Vector3 = Vector3.ZERO
var _prev_phys_yaw: float = 0.0
var _curr_phys_yaw: float = 0.0
var _stalled_frames: int = 0

# Cached StringNames for zero-allocation 100+ FPS animation playback
var _cached_idle: StringName = &""
var _cached_walk: StringName = &""
var _cached_walk_stop: StringName = &""
var _cached_unit_hold: StringName = &""
var _cached_unit_drop: StringName = &""
var _cached_win: StringName = &""


func _ready() -> void:
	target_position = global_position if is_inside_tree() else position

	# Enable avatar layer 8 with base layer 1 for ramp/stair traversal
	collision_mask = collision_mask | 128
	floor_max_angle = deg_to_rad(48.0)
	floor_snap_length = 0.45
	floor_stop_on_slope = true
	floor_constant_speed = true

	_update_dimensions()

	# Hide glowing base ring mesh while keeping physics collision active
	_hide_base_ring()

	if controllable:
		_create_click_marker()
	if visual_model:
		_visual_rest_pos = visual_model.position
		_apply_model_rotation()
	set_process_unhandled_input(controllable)
	set_physics_process(false)
	set_process(false)
	_setup_animation()


func _apply_model_rotation() -> void:
	if visual_model:
		visual_model.rotation_degrees = model_rotation_degrees
		_visual_rest_rot = visual_model.rotation


func _update_dimensions() -> void:
	if not visual_model:
		visual_model = get_node_or_null("VisualModel")
	if visual_model:
		visual_model.scale = Vector3.ONE * model_scale
	var col := get_node_or_null("CollisionShape3D") as CollisionShape3D
	if col and col.shape and col.shape is CapsuleShape3D:
		var cap := col.shape as CapsuleShape3D
		if not cap.resource_local_to_scene:
			cap = cap.duplicate()
			cap.resource_local_to_scene = true
			col.shape = cap
		cap.radius = collision_radius * model_scale
		cap.height = collision_height * model_scale
		col.position.y = (collision_height * model_scale) * 0.5


func _apply_model_scale() -> void:
	_update_dimensions()


func _hide_base_ring() -> void:
	var base_ring = find_child("BaseRing", true, false) as Node3D
	if base_ring:
		base_ring.visible = false


func _is_pointer_over_ui() -> bool:
	var hovered = get_viewport().gui_get_hovered_control()
	return hovered != null and hovered.mouse_filter != Control.MOUSE_FILTER_IGNORE


func _is_interacting_with_unit() -> bool:
	if is_holding_unit:
		return true
	if _cached_drag_ctrl == null or not is_instance_valid(_cached_drag_ctrl):
		_cached_drag_ctrl = get_tree().root.find_child("UnitDragController", true, false)
	if _cached_drag_ctrl != null:
		if bool(_cached_drag_ctrl.get("IsDragging")):
			return true
	return false


func _unhandled_input(event: InputEvent) -> void:
	if not controllable:
		return
	var ls := get_tree().current_scene.get_node_or_null("LoadingScreen") if get_tree() and get_tree().current_scene else null
	if ls != null and is_instance_valid(ls) and ls.visible:
		return

	if event is InputEventMouseButton:
		if event.button_index == MOUSE_BUTTON_RIGHT:
			is_right_mouse_held = event.pressed
			if event.pressed:
				_update_move_target_from_screen(event.position, true)
	elif event is InputEventMouseMotion:
		if is_right_mouse_held:
			_update_move_target_from_screen(event.position, false)


func _reset_visual_interpolation() -> void:
	if visual_model and is_instance_valid(visual_model):
		visual_model.position = _visual_rest_pos
		visual_model.rotation = _visual_rest_rot
	_prev_phys_pos = global_position if is_inside_tree() else position
	_curr_phys_pos = _prev_phys_pos
	_prev_phys_yaw = rotation.y
	_curr_phys_yaw = rotation.y


func _halt_movement_preserve_hold() -> void:
	set_physics_process(false)
	set_process(false)
	_reset_visual_interpolation()
	target_position = global_position if is_inside_tree() else position
	velocity.x = 0.0
	velocity.z = 0.0
	_on_stopped_moving()


func stop_movement() -> void:
	is_right_mouse_held = false
	_halt_movement_preserve_hold()


func _is_walkable_collider(collider: Object) -> bool:
	if collider == null or not (collider is Node):
		return false
	var n := collider as Node
	if n.is_in_group("board_obstacle"):
		return false
	return n.name == "BoardFloor" or n.is_in_group("board") or n.is_in_group("board_walkable")


func _raycast_walkable_surface(ray_origin: Vector3, ray_normal: Vector3) -> Dictionary:
	var space_state := get_world_3d().direct_space_state
	var ray_end := ray_origin + ray_normal * 1000.0
	var exclude_rids: Array[RID] = [get_rid()]
	for _attempt in range(4):
		var ray_params := PhysicsRayQueryParameters3D.create(ray_origin, ray_end)
		ray_params.collision_mask = 1 | 128
		ray_params.exclude = exclude_rids
		var result := space_state.intersect_ray(ray_params)
		if result.is_empty():
			return {}
		var col = result.get("collider", null)
		if _is_walkable_collider(col):
			return result
		if col is CollisionObject3D:
			exclude_rids.append((col as CollisionObject3D).get_rid())
		else:
			return {}
	return {}


func _get_current_board_bounds(board_cx: float, board_cz: float, hint_collider: Object = null) -> Array[Vector2]:
	var min_bounds := Vector2(-15.2, -13.2)
	var max_bounds := Vector2(15.2, 13.2)

	var walker: Node = hint_collider as Node
	while walker != null:
		if walker.has_meta("walk_bounds_min") and walker.has_meta("walk_bounds_max"):
			return [walker.get_meta("walk_bounds_min"), walker.get_meta("walk_bounds_max")]
		walker = walker.get_parent()

	if _cached_player_mgr == null or not is_instance_valid(_cached_player_mgr):
		_cached_player_mgr = get_tree().root.find_child("PlayerManager", true, false)
	if _cached_player_mgr != null:
		var scouted_id: int = int(_cached_player_mgr.get("CurrentScoutedPlayerId"))
		var active_board_id: int = int(_cached_player_mgr.call("GetActiveBoardForScouting", scouted_id))
		var board_node: Variant = _cached_player_mgr.call("GetBoard", active_board_id)
		if board_node != null and is_instance_valid(board_node):
			var bmin: Variant = board_node.get("WalkBoundsMin")
			var bmax: Variant = board_node.get("WalkBoundsMax")
			if bmin is Vector2 and bmax is Vector2:
				return [bmin, bmax]

	# Fallback: probe straight down at board center for board metadata
	var space_state := get_world_3d().direct_space_state
	var q := PhysicsRayQueryParameters3D.create(Vector3(board_cx, 4.0, board_cz), Vector3(board_cx, -2.0, board_cz))
	q.collision_mask = 1 | 128
	q.exclude = [get_rid()]
	var hit := space_state.intersect_ray(q)
	if not hit.is_empty():
		var w: Node = hit.get("collider", null) as Node
		while w != null:
			if w.has_meta("walk_bounds_min") and w.has_meta("walk_bounds_max"):
				return [w.get_meta("walk_bounds_min"), w.get_meta("walk_bounds_max")]
			w = w.get_parent()

	return [min_bounds, max_bounds]


func _probe_walkable_point(world_x: float, world_z: float, ref_y: float, strict_footing: bool = false) -> Variant:
	var space_state := get_world_3d().direct_space_state
	var top_y := (ref_y + 1.0) if strict_footing else maxf(ref_y + 2.5, 4.5)
	var bottom_y := minf(ref_y - 1.5, -1.5) if strict_footing else -2.5
	var exclude_rids: Array[RID] = [get_rid()]
	for _attempt in range(4):
		var q := PhysicsRayQueryParameters3D.create(Vector3(world_x, top_y, world_z), Vector3(world_x, bottom_y, world_z))
		q.collision_mask = 1 | 128
		q.exclude = exclude_rids
		var hit := space_state.intersect_ray(q)
		if hit.is_empty():
			return null
		var col = hit.get("collider", null)
		if _is_walkable_collider(col):
			return hit.position
		if col is CollisionObject3D:
			exclude_rids.append((col as CollisionObject3D).get_rid())
		else:
			return null
	return null


func _resolve_outside_walkable_target(raw_point: Vector3, board_cx: float, board_cz: float, min_bounds: Vector2, max_bounds: Vector2) -> Variant:
	var ext_x := clampf(raw_point.x, board_cx + min_bounds.x, board_cx + max_bounds.x)
	var ext_z := clampf(raw_point.z, board_cz + min_bounds.y, board_cz + max_bounds.y)

	# 1. Use extended bounds clamp if it lands on walkable ground
	var hit_ext = _probe_walkable_point(ext_x, ext_z, global_position.y)
	if hit_ext is Vector3:
		return hit_ext

	# 2. Clamp to edge if avatar is on an elevated terrace outside deck
	var rel_avatar_x := global_position.x - board_cx
	var rel_avatar_z := global_position.z - board_cz
	if absf(rel_avatar_x) > 15.6 or absf(rel_avatar_z) > 13.6 or global_position.y > 0.25:
		var edge_hit = _binary_search_walkable_edge(Vector2(global_position.x, global_position.z), Vector2(ext_x, ext_z), global_position.y)
		if edge_hit is Vector3:
			return edge_hit

	# 3. Clamp to base board footprint for smooth edge walking
	var base_min_x := maxf(min_bounds.x, -15.45)
	var base_max_x := minf(max_bounds.x, 15.45)
	var base_min_z := maxf(min_bounds.y, -13.45)
	var base_max_z := minf(max_bounds.y, 13.45)
	var base_x := clampf(raw_point.x, board_cx + base_min_x, board_cx + base_max_x)
	var base_z := clampf(raw_point.z, board_cz + base_min_z, board_cz + base_max_z)
	var hit_base = _probe_walkable_point(base_x, base_z, 0.0)
	if hit_base is Vector3:
		return hit_base

	# 4. Fallback: binary search furthest walkable point along segment
	return _binary_search_walkable_edge(Vector2(global_position.x, global_position.z), Vector2(ext_x, ext_z), global_position.y)


func _binary_search_walkable_edge(start_xz: Vector2, end_xz: Vector2, ref_y: float) -> Variant:
	var best: Variant = _probe_walkable_point(start_xz.x, start_xz.y, ref_y)
	var lo := 0.0
	var hi := 1.0
	for _i in range(7):
		var mid := (lo + hi) * 0.5
		var p := start_xz.lerp(end_xz, mid)
		var probe = _probe_walkable_point(p.x, p.y, ref_y)
		if probe is Vector3:
			best = probe
			lo = mid
		else:
			hi = mid
	return best


func _update_move_target_from_screen(screen_pos: Vector2, show_feedback: bool) -> void:
	# Disable movement when interacting with UI
	if _is_pointer_over_ui():
		is_right_mouse_held = false
		return

	# Disable movement when interacting with a unit
	if _is_interacting_with_unit():
		is_right_mouse_held = false
		return

	var camera: Camera3D = get_viewport().get_camera_3d()
	if not camera:
		return

	var ray_origin: Vector3 = camera.project_ray_origin(screen_pos)
	var ray_normal: Vector3 = camera.project_ray_normal(screen_pos)
	if _cached_drag_ctrl != null and is_instance_valid(_cached_drag_ctrl) and bool(_cached_drag_ctrl.call("IsUnitUnderPointer", screen_pos)):
		is_right_mouse_held = false
		return

	# Current board center from avatar position in 180m overworld grid
	var board_cx: float = round(global_position.x / 180.0) * 180.0
	var board_cz: float = round(global_position.z / 180.0) * 180.0

	# Raycast walkable floor and layer 8 surfaces, ignoring obstacles
	var result := _raycast_walkable_surface(ray_origin, ray_normal)
	var collider: Object = result.get("collider", null) if not result.is_empty() else null
	var hit_same_board_walkable := false
	var resolved_target: Vector3 = Vector3.ZERO

	if collider != null:
		var hit_point: Vector3 = result.position
		if abs(hit_point.x - board_cx) <= 75.0 and abs(hit_point.z - board_cz) <= 75.0:
			var bounds := _get_current_board_bounds(board_cx, board_cz, collider)
			var min_b: Vector2 = bounds[0]
			var max_b: Vector2 = bounds[1]
			resolved_target = Vector3(
				clamp(hit_point.x, board_cx + min_b.x, board_cx + max_b.x),
				maxf(hit_point.y, 0.0),
				clamp(hit_point.z, board_cz + min_b.y, board_cz + max_b.y)
			)
			hit_same_board_walkable = true

	if not hit_same_board_walkable:
		# Outside click: project ray to ground plane and clamp to walkable edge
		var ground_plane := Plane(Vector3.UP, maxf(global_position.y, 0.0))
		var plane_hit = ground_plane.intersects_ray(ray_origin, ray_normal)
		if plane_hit == null:
			plane_hit = Plane(Vector3.UP, 0.0).intersects_ray(ray_origin, ray_normal)
		if plane_hit == null:
			return

		var bounds := _get_current_board_bounds(board_cx, board_cz, null)
		var snapped_pos = _resolve_outside_walkable_target(plane_hit as Vector3, board_cx, board_cz, bounds[0], bounds[1])
		if snapped_pos == null:
			return
		resolved_target = Vector3(snapped_pos.x, maxf(snapped_pos.y, 0.0), snapped_pos.z)

	var target_offset := resolved_target - global_position
	if show_feedback:
		_play_click_feedback(resolved_target)
	if Vector2(target_offset.x, target_offset.z).length() <= arrival_threshold:
		_halt_movement_preserve_hold()
		return

	target_position = resolved_target
	var was_moving := is_moving
	is_moving = true
	if not was_moving:
		_prev_phys_pos = global_position
		_curr_phys_pos = global_position
		_prev_phys_yaw = rotation.y
		_curr_phys_yaw = rotation.y
	set_physics_process(true)
	set_process(true)
	current_state = AvatarState.MOVING
	_is_playing_stop_anim = false


func _process(_delta: float) -> void:
	if not controllable or not is_moving or not visual_model or not is_instance_valid(visual_model):
		set_process(false)
		return
	var frac := clampf(Engine.get_physics_interpolation_fraction(), 0.0, 1.0)
	var interp_pos := _prev_phys_pos.lerp(_curr_phys_pos, frac)
	var interp_yaw := lerp_angle(_prev_phys_yaw, _curr_phys_yaw, frac)
	visual_model.global_position = interp_pos + (global_basis * _visual_rest_pos)
	visual_model.rotation.y = _visual_rest_rot.y + angle_difference(rotation.y, interp_yaw)


func _physics_process(delta: float) -> void:
	_prev_phys_pos = global_position
	_prev_phys_yaw = rotation.y

	if not controllable:
		stop_movement()
		velocity = Vector3.ZERO
		return

	var current_flat := Vector3(global_position.x, 0.0, global_position.z)
	var target_flat := Vector3(target_position.x, 0.0, target_position.z)
	var diff := target_flat - current_flat
	var distance := diff.length()

	if is_moving and distance > arrival_threshold:
		current_state = AvatarState.MOVING
		var dir := diff.normalized()
		velocity.x = dir.x * speed
		velocity.z = dir.z * speed
		turn(dir, delta)
		_is_playing_stop_anim = false
		_play_walk_anim()
	else:
		velocity.x = 0.0
		velocity.z = 0.0
		if is_moving:
			_on_stopped_moving()
		if is_on_floor() or global_position.y <= 0.02:
			set_physics_process(false)
			set_process(false)
			_reset_visual_interpolation()

	# Smooth gravity & ramp hugging for elevated 3D stairs/terraces
	if is_on_floor():
		velocity.y = -0.15
	else:
		velocity.y = maxf(velocity.y - gravity * 1.8 * delta, -20.0)

	move_and_slide()

	# Keep avatar on walkable surfaces and prevent stepping off ledges
	if _probe_walkable_point(global_position.x, global_position.z, global_position.y, true) == null:
		var slide_x = _probe_walkable_point(global_position.x, _prev_phys_pos.z, _prev_phys_pos.y, true)
		var slide_z = _probe_walkable_point(_prev_phys_pos.x, global_position.z, _prev_phys_pos.y, true)
		if slide_x is Vector3 and absf(global_position.x - _prev_phys_pos.x) > 0.001:
			global_position.z = _prev_phys_pos.z
			velocity.z = 0.0
		elif slide_z is Vector3 and absf(global_position.z - _prev_phys_pos.z) > 0.001:
			global_position.x = _prev_phys_pos.x
			velocity.x = 0.0
		else:
			global_position.x = _prev_phys_pos.x
			global_position.z = _prev_phys_pos.z
			velocity.x = 0.0
			velocity.z = 0.0
			if is_moving:
				_halt_movement_preserve_hold()

	# Safety floor guard: never fall below the playable deck
	if global_position.y < -0.35:
		global_position.y = 0.0
		velocity.y = 0.0
	_curr_phys_pos = global_position
	_curr_phys_yaw = rotation.y

	# Check actual displacement after resolving walls and ledges.
	if is_moving:
		var moved_xz := Vector2(global_position.x - _prev_phys_pos.x, global_position.z - _prev_phys_pos.z).length()
		if moved_xz >= maxf(speed * delta * 0.12, 0.001):
			_stalled_frames = 0
		else:
			_stalled_frames += 1
			if is_on_wall() or _stalled_frames >= STALLED_FRAME_LIMIT:
				_halt_movement_preserve_hold()


# Smoothly rotates avatar toward target direction
func turn(target_dir: Vector3, delta: float) -> void:
	if target_dir.length_squared() < 0.0001:
		return
	# Godot forward is -Z; compute target yaw with atan2(-x, -z)
	var target_angle := atan2(-target_dir.x, -target_dir.z)
	rotation.y = rotate_toward(rotation.y, target_angle, turn_speed * delta)


func _on_stopped_moving() -> void:
	if is_moving or current_state == AvatarState.MOVING:
		current_state = AvatarState.STOPPED
	is_moving = false
	_stalled_frames = 0
	_stop_walk_animation()


func _stop_walk_animation(blend_time: float = 0.15) -> void:
	var has_player := is_instance_valid(_anim_player)
	var walking := has_player and _anim_player.is_playing() and _anim_player.current_animation == _cached_walk
	if not walking and current_state != AvatarState.STOPPED:
		return

	if is_holding_unit:
		_is_playing_stop_anim = false
		current_state = AvatarState.HOLDING_UNIT
		if walking and not _play_unit_hold_anim(blend_time):
			_play_idle_anim(blend_time)
		return

	if has_player and _cached_walk_stop != &"" and _cached_walk_stop != _cached_walk and _anim_player.has_animation(_cached_walk_stop):
		if _is_playing_stop_anim and _anim_player.is_playing() and _anim_player.current_animation == _cached_walk_stop:
			return
		if walking:
			current_state = AvatarState.STOPPED
			_is_playing_stop_anim = true
			var stop_anim = _anim_player.get_animation(_cached_walk_stop)
			if stop_anim.loop_mode != Animation.LOOP_NONE:
				stop_anim.loop_mode = Animation.LOOP_NONE
			_anim_player.play(_cached_walk_stop, blend_time)
			return

	_is_playing_stop_anim = false
	current_state = AvatarState.IDLE
	_play_idle_anim(blend_time)


func _on_animation_finished(anim_name: StringName) -> void:
	if _is_playing_stop_anim and anim_name == _cached_walk_stop:
		_is_playing_stop_anim = false
		if not is_moving and not is_holding_unit:
			current_state = AvatarState.IDLE
			_play_idle_anim(0.25)
	elif anim_name == _cached_unit_drop or anim_name == &"unit_drop" or anim_name == &"2":
		if not is_moving and not is_holding_unit:
			current_state = AvatarState.IDLE
			_play_idle_anim(0.25)


func play_unit_hold() -> void:
	stop_movement()
	is_holding_unit = true
	current_state = AvatarState.HOLDING_UNIT
	_is_playing_stop_anim = false
	_play_unit_hold_anim()


func _play_unit_hold_anim(blend_time: float = 0.2) -> bool:
	if not is_instance_valid(_anim_player) or _cached_unit_hold == &"" or _cached_unit_hold == _cached_walk or not _anim_player.has_animation(_cached_unit_hold):
		return false
	var hold_anim = _anim_player.get_animation(_cached_unit_hold)
	if hold_anim.loop_mode != Animation.LOOP_LINEAR:
		hold_anim.loop_mode = Animation.LOOP_LINEAR
	_anim_player.play(_cached_unit_hold, blend_time)
	return true


func play_unit_drop() -> void:
	is_holding_unit = false
	current_state = AvatarState.DROPPING_UNIT
	if not _anim_player:
		return
	if _cached_unit_drop != &"":
		var anim = _anim_player.get_animation(_cached_unit_drop)
		if anim and anim.loop_mode != Animation.LOOP_NONE:
			anim.loop_mode = Animation.LOOP_NONE
		_anim_player.play(_cached_unit_drop, 0.2)
	else:
		current_state = AvatarState.IDLE
		_play_idle_anim(0.25)


func stop_unit_hold() -> void:
	play_unit_drop()


func play_win() -> void:
	stop_movement()
	current_state = AvatarState.VICTORY
	if _anim_player and _cached_win != &"":
		_is_playing_stop_anim = false
		_anim_player.play(_cached_win, 0.2)


func _resolve_anim_name(explicit_name: String, fallback_candidates: Array[String]) -> StringName:
	if not _anim_player:
		return &""
	if explicit_name != "" and _anim_player.has_animation(explicit_name):
		return StringName(explicit_name)
	var found = _find_animation(fallback_candidates)
	return StringName(found) if found != "" else &""


func _setup_animation() -> void:
	_anim_player = find_child("AnimationPlayer", true, false) as AnimationPlayer
	if not _anim_player and visual_model:
		_anim_player = visual_model.find_child("AnimationPlayer", true, false) as AnimationPlayer

	if _anim_player:
		if _anim_player.callback_mode_process == AnimationMixer.ANIMATION_CALLBACK_MODE_PROCESS_PHYSICS:
			_anim_player.callback_mode_process = AnimationMixer.ANIMATION_CALLBACK_MODE_PROCESS_IDLE
		if not _anim_player.animation_finished.is_connected(_on_animation_finished):
			_anim_player.animation_finished.connect(_on_animation_finished)

		# Cache StringNames once for fast O(1) animation playback at 100+ FPS
		_cached_idle = _resolve_anim_name(anim_idle, ["stand_normal", "stand 1", "stand", "Stand", "9", "idle"])
		_cached_walk = _resolve_anim_name(anim_walk, ["walk_normal", "Walk", "walk", "run"])
		_cached_walk_stop = _resolve_anim_name(anim_walk_stop, ["walk_stop", "10", "stop"])
		if _cached_walk_stop == _cached_walk or _cached_walk_stop == _cached_idle:
			_cached_walk_stop = &""
		_cached_unit_hold = _resolve_anim_name(anim_unit_hold, ["unit_hold", "1", "hold"])
		_cached_unit_drop = _resolve_anim_name(anim_unit_drop, ["unit_drop", "2", "drop"])
		_cached_win = _resolve_anim_name(anim_win, ["win", "Stand - 2", "victory"])

		_play_idle_anim()
		print("[Player] Animation configured for node '%s': idle='%s' walk='%s' hold='%s' drop='%s'" % [name, _cached_idle, _cached_walk, _cached_unit_hold, _cached_unit_drop])
	else:
		print("[Player] Node '%s' using static rest pose." % name)


func _play_idle_anim(blend_time: float = 0.25) -> void:
	if not is_instance_valid(_anim_player):
		return
	if _cached_idle == &"" or _cached_idle == _cached_walk or not _anim_player.has_animation(_cached_idle):
		if _anim_player.is_playing() and _anim_player.current_animation == _cached_walk:
			_anim_player.stop()
			var auxiliary := find_child("WarcraftAnimationPlayer", true, false) as AnimationPlayer
			if auxiliary and auxiliary.current_animation == _cached_walk:
				auxiliary.stop()
		return
	if _anim_player.current_animation != _cached_idle or not _anim_player.is_playing():
		var anim = _anim_player.get_animation(_cached_idle)
		if anim and anim.loop_mode != Animation.LOOP_LINEAR:
			anim.loop_mode = Animation.LOOP_LINEAR
		if blend_time > 0.0:
			_anim_player.play(_cached_idle, blend_time)
		else:
			_anim_player.play(_cached_idle)


func _play_walk_anim() -> void:
	if not _anim_player or _cached_walk == &"":
		return
	if _anim_player.current_animation != _cached_walk or not _anim_player.is_playing():
		var anim = _anim_player.get_animation(_cached_walk)
		if anim and anim.loop_mode != Animation.LOOP_LINEAR:
			anim.loop_mode = Animation.LOOP_LINEAR
		_anim_player.play(_cached_walk, 0.2)


func _find_animation(candidates: Array[String]) -> String:
	if not _anim_player:
		return ""
	for c in candidates:
		if _anim_player.has_animation(c):
			return c
	var anim_list = _anim_player.get_animation_list()
	for allow_prefix in [false, true]:
		for c in candidates:
			var c_norm := c.to_lower().replace(" ", "").replace("-", "").replace("_", "")
			if c_norm.is_empty():
				continue
			for a in anim_list:
				var a_norm := a.to_lower().replace(" ", "").replace("-", "").replace("_", "")
				if a_norm == c_norm or (allow_prefix and a_norm.begins_with(c_norm)):
					return a
	return ""


func _create_click_marker() -> void:
	_click_marker = MeshInstance3D.new()
	_click_marker.name = "ClickMarker"

	var torus = TorusMesh.new()
	torus.inner_radius = 0.28
	torus.outer_radius = 0.35
	torus.rings = 24
	torus.ring_segments = 16

	var mat = StandardMaterial3D.new()
	mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	mat.albedo_color = Color(0.2, 0.85, 1.0, 0.9)
	mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	mat.cull_mode = BaseMaterial3D.CULL_DISABLED
	torus.material = mat

	_click_marker.mesh = torus
	_click_marker.visible = false
	_click_marker.top_level = true
	add_child(_click_marker)


func _play_click_feedback(pos: Vector3) -> void:
	if not _click_marker:
		return

	if _click_marker_tween and _click_marker_tween.is_valid():
		_click_marker_tween.kill()

	_click_marker.global_position = Vector3(pos.x, maxf(pos.y, 0.0) + 0.05, pos.z)
	_click_marker.scale = Vector3(0.5, 0.5, 0.5)
	_click_marker.visible = true

	var mat = _click_marker.mesh.material as StandardMaterial3D
	if mat:
		mat.albedo_color = Color(0.2, 0.85, 1.0, 0.9)

	_click_marker_tween = create_tween().set_parallel(true)
	_click_marker_tween.tween_property(_click_marker, "scale", Vector3(1.2, 1.2, 1.2), 0.35).set_trans(Tween.TRANS_QUAD).set_ease(Tween.EASE_OUT)
	if mat:
		_click_marker_tween.tween_property(mat, "albedo_color:a", 0.0, 0.35).set_trans(Tween.TRANS_QUAD).set_ease(Tween.EASE_IN)
	_click_marker_tween.chain().tween_callback(func(): _click_marker.visible = false)
