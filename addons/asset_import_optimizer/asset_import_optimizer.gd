@tool
extends EditorPlugin

const ASSET_ROOT := "res://assets"
const ICON_ROOT := "res://assets/icons"
const CHARACTER_ROOT := "res://assets/characters"
const EFFECT_ROOT := "res://assets/effects"
const STAR_PARTICLE_IMPORT := "res://assets/effects/textures/star_particle.png.import"

var _scan_queued := false
var _applying := false


func _enter_tree() -> void:
	var filesystem := get_editor_interface().get_resource_filesystem()
	if filesystem != null and not filesystem.filesystem_changed.is_connected(_queue_scan):
		filesystem.filesystem_changed.connect(_queue_scan)
	_queue_scan()


func _exit_tree() -> void:
	var filesystem := get_editor_interface().get_resource_filesystem()
	if filesystem != null and filesystem.filesystem_changed.is_connected(_queue_scan):
		filesystem.filesystem_changed.disconnect(_queue_scan)


func _queue_scan() -> void:
	if _scan_queued:
		return
	_scan_queued = true
	call_deferred("_apply_queued_policy")


func _apply_queued_policy() -> void:
	_scan_queued = false
	apply_import_policy()


# Applies import-only settings; unchanged files are left untouched.
func apply_import_policy() -> int:
	if _applying:
		return 0

	_applying = true
	var changed_files := 0
	for import_path in _collect_import_files(ASSET_ROOT):
		if _update_import_file(import_path):
			changed_files += 1
	_applying = false

	if changed_files > 0:
		var filesystem := get_editor_interface().get_resource_filesystem()
		if filesystem != null:
			filesystem.scan_sources()
		print("Asset Import Optimizer: updated %d import file(s)." % changed_files)
	return changed_files


func _collect_import_files(directory_path: String) -> Array[String]:
	var result: Array[String] = []
	var directory := DirAccess.open(directory_path)
	if directory == null:
		return result

	directory.list_dir_begin()
	while true:
		var entry := directory.get_next()
		if entry.is_empty():
			break
		if entry == "." or entry == "..":
			continue

		var entry_path := directory_path.path_join(entry)
		if directory.current_is_dir():
			result.append_array(_collect_import_files(entry_path))
		elif entry.ends_with(".import"):
			result.append(entry_path)
	directory.list_dir_end()
	return result


func _update_import_file(import_path: String) -> bool:
	var normalized_path := import_path.replace("\\", "/")
	var is_texture_import := normalized_path.ends_with(".png.import") or normalized_path.ends_with(".jpg.import") or normalized_path.ends_with(".jpeg.import") or normalized_path.ends_with(".webp.import")
	var is_icon := normalized_path.begins_with(ICON_ROOT + "/") or normalized_path.contains("_icon.")
	var disable_star_particle_mipmaps := normalized_path == STAR_PARTICLE_IMPORT
	var is_3d_texture := is_texture_import and not is_icon and not disable_star_particle_mipmaps and (normalized_path.begins_with(CHARACTER_ROOT + "/") or normalized_path.begins_with(EFFECT_ROOT + "/"))
	var disable_effect_geometry_data := normalized_path.begins_with(EFFECT_ROOT + "/") and normalized_path.ends_with(".glb.import")
	if not is_icon and not disable_star_particle_mipmaps and not is_3d_texture and not disable_effect_geometry_data:
		return false

	var source_file := FileAccess.open(import_path, FileAccess.READ)
	if source_file == null:
		return false
	var original := source_file.get_as_text()
	source_file.close()

	var updated := original
	if is_icon and is_texture_import:
		updated = updated.replace("compress/mode=2", "compress/mode=0")
		updated = updated.replace("mipmaps/generate=false", "mipmaps/generate=true")
	if is_3d_texture:
		updated = updated.replace("compress/mode=0", "compress/mode=2")
		updated = updated.replace("compress/high_quality=false", "compress/high_quality=true")
		updated = updated.replace("mipmaps/generate=false", "mipmaps/generate=true")
	if disable_star_particle_mipmaps:
		updated = updated.replace("mipmaps/generate=true", "mipmaps/generate=false")
	if disable_effect_geometry_data:
		updated = updated.replace("meshes/ensure_tangents=true", "meshes/ensure_tangents=false")
		updated = updated.replace("meshes/create_shadow_meshes=true", "meshes/create_shadow_meshes=false")

	if updated == original:
		return false

	var target_file := FileAccess.open(import_path, FileAccess.WRITE)
	if target_file == null:
		push_error("Asset Import Optimizer: cannot write " + import_path)
		return false
	target_file.store_string(updated)
	target_file.close()
	return true
