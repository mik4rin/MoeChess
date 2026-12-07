class_name ArenaCamera
extends Camera3D

# Camera Properties (Modifiable at runtime & in Inspector)
@export_group("Position & Target")
# Target focus position on board (look-at center)
@export var board_center: Vector3 = Vector3(0.0, 4.5, 9):
	set(val):
		board_center = val
		_update_camera_transform()

# Additional position offset added directly to camera
@export var camera_offset: Vector3 = Vector3.ZERO:
	set(val):
		camera_offset = val
		_update_camera_transform()

@export_group("Rotation & Angles")
# Vertical tilt/pitch angle (degrees)
@export var tilt_degrees: float = 52.5:
	set(val):
		tilt_degrees = val
		_refresh_ground_footprint()
		_update_camera_transform()

# Horizontal yaw angle (degrees)
@export var yaw_degrees: float = 0.0:
	set(val):
		yaw_degrees = val
		_update_camera_transform()

# Roll angle (degrees)
@export var roll_degrees: float = 0.0:
	set(val):
		roll_degrees = val
		_refresh_ground_footprint()
		_update_camera_transform()

@export_group("FOV & Perspective")
# Camera Field of View (degrees)
@export var camera_fov: float = 42.0:
	set(val):
		camera_fov = val
		fov = val
		_refresh_ground_footprint()
		_update_camera_transform()

@export_group("Zoom Distance")
# Minimum zoom distance
@export var min_zoom_distance: float = 3.5
# Default overview zoom distance
@export var default_zoom_distance: float = 27.5
# Maximum zoom-out distance
@export var max_zoom_distance: float = 27.5:
	set(val):
		max_zoom_distance = maxf(val, min_zoom_distance)
		var clamped := false
		if target_distance > max_zoom_distance:
			target_distance = max_zoom_distance
			clamped = true
		if current_distance > max_zoom_distance:
			current_distance = max_zoom_distance
			clamped = true
		_refresh_zoom_percent()
		if clamped:
			_update_camera_transform()
@export var zoom_step: float = 1.5
@export var zoom_smoothness: float = 10.0

@export_group("Pan Movement")
@export var pan_speed: float = 10.0
@export var pan_smoothness: float = 8.0
@export var pan_sensitivity: float = 0.011
@export var pan_bounds_x: Vector2 = Vector2(-6.0, 6.0)
@export var pan_bounds_z: Vector2 = Vector2(-5.0, 5.0)

# Current camera state
var current_distance: float = 27.5
var target_distance: float = 27.5
var preferred_distance: float = 27.5
var zoom_percent: float = 1.0 # 0.0 = min zoom, 1.0 = max zoom out

var _pan_fraction := Vector2.ZERO
var _target_pan_fraction := Vector2.ZERO
var _ground_footprint_per_zoom_unit := Rect2()
var is_mmb_dragging: bool = false
var is_lmb_dragging: bool = false
var is_lmb_pan_enabled: bool = true


func set_lmb_pan_enabled(enabled: bool) -> void:
	is_lmb_pan_enabled = enabled
	if not enabled:
		is_lmb_dragging = false


var target_board_center: Vector3 = Vector3(0.0, 4.5, 9.0)
func _ready() -> void:
	fov = camera_fov
	var start_dist := clampf(default_zoom_distance, min_zoom_distance, max_zoom_distance)
	current_distance = start_dist
	target_distance = start_dist
	preferred_distance = start_dist
	_refresh_zoom_percent()
	get_viewport().size_changed.connect(_on_viewport_resized)
	_refresh_ground_footprint()
	target_board_center = board_center
	_update_camera_transform(1.0)
	set_process(false)


func set_board_zoom_limits(new_default: float, new_max: float, immediate: bool = true) -> void:
	default_zoom_distance = maxf(new_default, min_zoom_distance)
	max_zoom_distance = maxf(new_max, default_zoom_distance)
	target_distance = clampf(preferred_distance, min_zoom_distance, max_zoom_distance)
	if immediate:
		current_distance = target_distance
	elif not is_equal_approx(current_distance, target_distance):
		set_process(true)
	_refresh_zoom_percent()
	_update_camera_transform()


func _refresh_zoom_percent() -> void:
	var span := maxf(max_zoom_distance - min_zoom_distance, 0.001)
	zoom_percent = clampf((current_distance - min_zoom_distance) / span, 0.0, 1.0)


func _is_pan_locked() -> bool:
	return false


func focus_board(center_pos: Vector3, yaw: float = 0.0) -> void:
	target_board_center = center_pos + _board_focus_offset(yaw)
	_target_pan_fraction = Vector2.ZERO
	yaw_degrees = yaw
	set_process(true)


func set_board_center_immediate(center_pos: Vector3, yaw: float = 0.0) -> void:
	var previous_anchor := target_board_center - _board_focus_offset(yaw_degrees)
	focus_board(center_pos, yaw)
	if not previous_anchor.is_equal_approx(center_pos):
		board_center = target_board_center
		_pan_fraction = Vector2.ZERO
		_update_camera_transform()


func _board_focus_offset(yaw: float) -> Vector3:
	return Vector3(0.0, 4.5, -9.0 if absf(yaw - 180.0) < 1.0 else 9.0)


func _unhandled_input(event: InputEvent) -> void:
	var ls := get_tree().current_scene.get_node_or_null("LoadingScreen") if get_tree() and get_tree().current_scene else null
	if ls != null and is_instance_valid(ls) and ls.visible:
		return
	# Zoom In / Zoom Out via Mouse Wheel
	if event is InputEventMouseButton:
		if event.button_index == MOUSE_BUTTON_WHEEL_UP and event.pressed:
			zoom_in()
		elif event.button_index == MOUSE_BUTTON_WHEEL_DOWN and event.pressed:
			zoom_out()
		elif event.button_index == MOUSE_BUTTON_MIDDLE:
			is_mmb_dragging = event.pressed
		elif event.button_index == MOUSE_BUTTON_LEFT:
			if is_lmb_pan_enabled:
				is_lmb_dragging = event.pressed
			else:
				is_lmb_dragging = false

	# Left- or middle-mouse drag panning at any zoom level
	elif event is InputEventMouseMotion and (is_mmb_dragging or is_lmb_dragging):
		var tilt_rad = deg_to_rad(tilt_degrees)
		var desired := _target_pan_fraction * _pan_reach(_target_pan_fraction)
		desired -= Vector2(event.relative.x, event.relative.y / sin(tilt_rad)) * pan_sensitivity
		var reach := _pan_reach(desired).max(Vector2(0.0001, 0.0001))
		_target_pan_fraction = (desired / reach).clamp(-Vector2.ONE, Vector2.ONE)
		set_process(true)


func _process(delta: float) -> void:
	# Frame-rate-independent exponential smoothing (identical feel at 60/144/240 Hz)
	var zoom_t = 1.0 - exp(-zoom_smoothness * delta)
	var pan_t = 1.0 - exp(-pan_smoothness * delta)

	var next_distance = lerp(current_distance, target_distance, zoom_t)
	var next_pan = _pan_fraction.lerp(_target_pan_fraction, pan_t)
	var next_center = board_center.lerp(target_board_center, pan_t)

	var dist_diff = absf(next_distance - current_distance)
	var pan_diff = next_pan.distance_squared_to(_pan_fraction)
	var center_diff = next_center.distance_squared_to(board_center)

	if dist_diff < 0.0001 and pan_diff < 0.000000001 and center_diff < 0.000001:
		if current_distance != target_distance or _pan_fraction != _target_pan_fraction or board_center != target_board_center:
			current_distance = target_distance
			_pan_fraction = _target_pan_fraction
			board_center = target_board_center
			_refresh_zoom_percent()
			_update_camera_transform()
		set_process(false)
		return

	current_distance = next_distance
	_refresh_zoom_percent()

	_pan_fraction = next_pan
	board_center = next_center

	_update_camera_transform()


func _update_camera_transform(_factor: float = 0.0) -> void:
	var tilt_rad = deg_to_rad(tilt_degrees)
	var yaw_rad = deg_to_rad(yaw_degrees)
	var pan := _pan_fraction * _pan_reach(_pan_fraction)
	var world_pan := Vector3(pan.x, 0.0, pan.y).rotated(Vector3.UP, yaw_rad)
	var focus = board_center + world_pan
	var offset = Vector3(
		current_distance * cos(tilt_rad) * sin(yaw_rad),
		current_distance * sin(tilt_rad),
		current_distance * cos(tilt_rad) * cos(yaw_rad)
	) + camera_offset
	if is_inside_tree():
		global_position = focus + offset
	else:
		position = focus + offset
	rotation_degrees = Vector3(-tilt_degrees, yaw_degrees, roll_degrees)


func zoom_in(amount: float = zoom_step) -> void:
	target_distance = clamp(target_distance - amount, min_zoom_distance, max_zoom_distance)
	preferred_distance = target_distance
	set_process(true)


func zoom_out(amount: float = zoom_step) -> void:
	target_distance = clamp(target_distance + amount, min_zoom_distance, max_zoom_distance)
	preferred_distance = target_distance
	set_process(true)


func set_zoom_percent(percent: float) -> void:
	percent = clamp(percent, 0.0, 1.0)
	target_distance = lerp(min_zoom_distance, max_zoom_distance, percent)
	preferred_distance = target_distance
	current_distance = target_distance
	zoom_percent = percent
	_update_camera_transform()


func _on_viewport_resized() -> void:
	_refresh_ground_footprint()
	_update_camera_transform()


func _refresh_ground_footprint() -> void:
	if not is_inside_tree():
		return
	var viewport_size := get_viewport().get_visible_rect().size
	if viewport_size.x <= 0 or viewport_size.y <= 0:
		return
	var tilt := deg_to_rad(tilt_degrees)
	var view_basis := Basis.from_euler(Vector3(-tilt, 0.0, deg_to_rad(roll_degrees)))
	var zoom_step_world := Vector3(0.0, sin(tilt), cos(tilt))
	var footprint := Rect2()
	for corner in [Vector2.ZERO, Vector2(viewport_size.x, 0), viewport_size, Vector2(0, viewport_size.y)]:
		var ray := view_basis * project_local_ray_normal(corner)
		if ray.y < -0.0001:
			# Movement of this corner's ground intersection per unit of zoom-out.
			var ground_step := zoom_step_world - ray * (zoom_step_world.y / ray.y)
			footprint = footprint.expand(Vector2(ground_step.x, ground_step.z))
	_ground_footprint_per_zoom_unit = footprint


func _pan_reach(direction: Vector2) -> Vector2:
	var zoom_gap := maxf(max_zoom_distance - current_distance, 0.0)
	var minimum := Vector2(pan_bounds_x.x, pan_bounds_z.x) + zoom_gap * _ground_footprint_per_zoom_unit.position
	var maximum := Vector2(pan_bounds_x.y, pan_bounds_z.y) + zoom_gap * _ground_footprint_per_zoom_unit.end
	return Vector2(-minimum.x if direction.x < 0 else maximum.x, -minimum.y if direction.y < 0 else maximum.y)
