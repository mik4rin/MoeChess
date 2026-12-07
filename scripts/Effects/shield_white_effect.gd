@tool
class_name ShieldWhiteEffect
extends Node3D

@export var auto_play: bool = true

const MAT_SHIELD_3 = preload("res://assets/effects/aura/mat_shield_white_3.tres")
const MAT_SHIELD_5 = preload("res://assets/effects/aura/mat_shield_white_5.tres")
const MAT_SHIELD_6 = preload("res://assets/effects/aura/mat_shield_white_6.tres")
const MAT_GROUND_HALO = preload("res://assets/effects/aura/mat_shield_ground_halo.tres")

var anim_player: AnimationPlayer

func _notification(what: int) -> void:
	if what == NOTIFICATION_ENTER_TREE or what == NOTIFICATION_POST_ENTER_TREE or what == NOTIFICATION_READY:
		_apply_materials()

func _enter_tree() -> void:
	_apply_materials()

func _ready() -> void:
	_apply_materials()
	if anim_player == null:
		anim_player = find_child("AnimationPlayer", true, false) as AnimationPlayer
	if auto_play and anim_player:
		if anim_player.has_animation("Stand"):
			var anim = anim_player.get_animation("Stand")
			if anim:
				anim.loop_mode = Animation.LOOP_LINEAR
			anim_player.play("Stand")

func _apply_materials() -> void:
	for m in find_children("*", "MeshInstance3D", true, false):
		m.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		var n = m.name.to_lower()
		if "halo" in n:
			m.material_override = MAT_GROUND_HALO
		elif "001" in n:
			m.material_override = MAT_SHIELD_3
		elif "002" in n:
			m.material_override = MAT_SHIELD_6
		else:
			m.material_override = MAT_SHIELD_5

func play_animation(anim_name: String) -> void:
	if anim_player == null:
		anim_player = find_child("AnimationPlayer", true, false) as AnimationPlayer
	if anim_player and anim_player.has_animation(anim_name):
		var anim = anim_player.get_animation(anim_name)
		if anim:
			anim.loop_mode = Animation.LOOP_LINEAR
		anim_player.play(anim_name)


func replay() -> void:
	play_animation("Stand")
	for p in find_children("*", "GPUParticles3D", true, false):
		p.restart()
		p.emitting = true
