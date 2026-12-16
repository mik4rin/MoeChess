@tool
extends Node3D

@export var animation_name: String = ""
@export var speed_scale: float = 1.0

func _ready() -> void:
	var anim_player: AnimationPlayer = _find_animation_player(self)
	if anim_player:
		var target_anim = animation_name
		if target_anim == "" and anim_player.get_animation_list().size() > 0:
			target_anim = anim_player.get_animation_list()[0]
		
		if target_anim != "" and anim_player.has_animation(target_anim):
			var anim = anim_player.get_animation(target_anim)
			if anim and anim.loop_mode != Animation.LOOP_LINEAR:
				anim.loop_mode = Animation.LOOP_LINEAR
			anim_player.speed_scale = speed_scale
			anim_player.play(target_anim)

func _find_animation_player(node: Node) -> AnimationPlayer:
	if node is AnimationPlayer:
		return node
	for child in node.get_children():
		var res = _find_animation_player(child)
		if res:
			return res
	return null
