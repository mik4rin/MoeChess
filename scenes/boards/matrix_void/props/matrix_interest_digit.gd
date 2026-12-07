@tool
extends Node3D
# Gold interest pedestal showing rotating 3D "1" when active or "0" idle.

@export var is_active: bool = false:
	set(val):
		is_active = val
		_apply_active()

@export var rotation_speed_rad: float = 0.85
@export var ring_rotation_speed_rad: float = -0.55
@export var hover_amplitude: float = 0.032
@export var hover_speed: float = 1.85
@export var phase_offset: float = 0.0

@onready var _spinner: Node3D = $DigitSpinner
@onready var _digit_one: MeshInstance3D = $DigitSpinner/DigitOne
@onready var _digit_zero: MeshInstance3D = $DigitSpinner/DigitZero
@onready var _holo_ring: MeshInstance3D = $HoloSpinRing

var _base_y: float = 0.86
var _time: float = 0.0


func _ready() -> void:
	if is_instance_valid(_spinner):
		_base_y = _spinner.position.y
		_spinner.rotation.y = phase_offset
	if is_instance_valid(_holo_ring):
		_holo_ring.rotation.y = -phase_offset
	_time = phase_offset
	_apply_active()


func _process(delta: float) -> void:
	_time += delta
	if is_instance_valid(_spinner):
		_spinner.rotation.y = wrapf(_spinner.rotation.y + rotation_speed_rad * delta, 0.0, TAU)
		_spinner.position.y = _base_y + sin(_time * hover_speed) * hover_amplitude
	if is_instance_valid(_holo_ring):
		_holo_ring.rotation.y = wrapf(_holo_ring.rotation.y + ring_rotation_speed_rad * delta, 0.0, TAU)


func set_interest_active(active: bool) -> void:
	is_active = active


func _apply_active() -> void:
	if is_instance_valid(_digit_one):
		_digit_one.visible = is_active
	if is_instance_valid(_digit_zero):
		_digit_zero.visible = not is_active
