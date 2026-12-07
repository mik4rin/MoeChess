extends Node3D
# Pedestal stays visible; Blood Moon + drip toggle per 10-gold tier.

@export var is_active: bool = true:
	set(val):
		is_active = val
		_apply_active()

@onready var _active_visual: Node3D = $ActiveMoonVisual
@onready var _drip_particles: GPUParticles3D = $ActiveMoonVisual/BloodDripParticles


func _ready() -> void:
	_apply_active()


func set_interest_active(active: bool) -> void:
	is_active = active


func _apply_active() -> void:
	if is_instance_valid(_active_visual):
		_active_visual.visible = is_active
	if is_instance_valid(_drip_particles):
		_drip_particles.emitting = is_active
