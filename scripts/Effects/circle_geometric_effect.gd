@tool
class_name CircleGeometricEffect
extends Node3D

@export var auto_play: bool = true
@export var is_vertical: bool = true

const MAT_PING4 = preload("res://assets/effects/aura/mat_circle_ping4.tres")
const MAT_PING5 = preload("res://assets/effects/aura/mat_circle_ping5.tres")
const MAT_STAR = preload("res://assets/effects/aura/mat_circle_star.tres")
const MAT_GLOW = preload("res://assets/effects/aura/mat_circle_glow.tres")

func _ready() -> void:
	_apply_materials()
	if is_vertical:
		var model = find_child("CircleModel", true, false)
		if model:
			model.rotation_degrees.x = -90

func _apply_materials() -> void:
	for m in find_children("*", "MeshInstance3D", true, false):
		m.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		var n = m.name.to_lower()
		if "001" in n:
			m.material_override = MAT_PING5
		elif "002" in n:
			m.material_override = MAT_STAR
		elif "003" in n:
			m.material_override = MAT_GLOW
		else:
			m.material_override = MAT_PING4

		# The whole effect is rendered only while it has useful screen coverage.
		m.visibility_range_end = 22.0
		m.visibility_range_end_margin = 2.0

		# Cull sub-pixel secondary spark meshes at board distance.
		if "001" in n or "002" in n or "003" in n:
			m.visibility_range_end = 26.0
			m.visibility_range_end_margin = 2.0


func replay() -> void:
	pass
