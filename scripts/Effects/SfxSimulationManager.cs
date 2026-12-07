using System.Collections.Generic;
using Godot;

// Syncs moving projectiles with the 30 Hz combat loop for determinism.
[GlobalClass]
public partial class SfxSimulationManager : GodotObject
{
	private static readonly List<ProjectileEffect> _activeProjectiles = new(64);
	private static readonly List<BeamEffect3D> _activeBeams = new(32);
	private static readonly List<SpecialEffect> _activeOverlapEffects = new(64);
	private static readonly List<ProjectileEffect> _tickProjectiles = new(64);
	private static readonly List<BeamEffect3D> _tickBeams = new(32);
	private static readonly List<SpecialEffect> _tickOverlaps = new(64);

	public static bool IsSimulationActive =>
		CombatSimulationController.Instance != null
		&& CombatSimulationController.Instance.IsSimulating
		&& CombatSimulationController.Instance.IsCombatPhase;

	// Sub-tick interpolation factor (0..1) for smooth visual rendering.
	public static float InterpolationAlpha { get; set; } = 1.0f;

	public static void Register(ProjectileEffect proj)
	{
		if (proj != null && GodotObject.IsInstanceValid(proj) && !_activeProjectiles.Contains(proj))
		{
			_activeProjectiles.Add(proj);
		}
	}

	public static void Unregister(ProjectileEffect proj)
	{
		if (proj != null)
		{
			_activeProjectiles.Remove(proj);
		}
	}

	public static void RegisterOverlap(SpecialEffect effect)
	{
		if (effect != null && GodotObject.IsInstanceValid(effect) && !_activeOverlapEffects.Contains(effect))
		{
			_activeOverlapEffects.Add(effect);
		}
	}

	public static void UnregisterOverlap(SpecialEffect effect)
	{
		if (effect != null)
		{
			_activeOverlapEffects.Remove(effect);
		}
	}

	public static void RegisterBeam(BeamEffect3D beam)
	{
		if (beam != null && GodotObject.IsInstanceValid(beam) && !_activeBeams.Contains(beam))
		{
			_activeBeams.Add(beam);
		}
	}

	public static void UnregisterBeam(BeamEffect3D beam)
	{
		if (beam != null)
		{
			_activeBeams.Remove(beam);
		}
	}

	public static void RunSimulationTick(float dt)
	{
		_tickProjectiles.Clear();
		_tickBeams.Clear();
		_tickOverlaps.Clear();
		try
		{
			_tickProjectiles.AddRange(_activeProjectiles);
			for (int i = 0; i < _tickProjectiles.Count; i++)
			{
				var proj = _tickProjectiles[i];
				if (proj == null || !GodotObject.IsInstanceValid(proj) || proj.IsQueuedForDeletion() || proj.IsFinished)
				{
					_activeProjectiles.Remove(proj);
					continue;
				}
				if (!_activeProjectiles.Contains(proj)) continue;

				proj.AdvanceSimulation(dt);
			}

			_tickBeams.AddRange(_activeBeams);
			for (int i = 0; i < _tickBeams.Count; i++)
			{
				var beam = _tickBeams[i];
				if (beam == null || !GodotObject.IsInstanceValid(beam) || beam.IsQueuedForDeletion() || beam.IsFinished)
				{
					_activeBeams.Remove(beam);
					continue;
				}
				if (!_activeBeams.Contains(beam)) continue;

				beam.AdvanceBeamSimulation(dt);
			}

			_tickOverlaps.AddRange(_activeOverlapEffects);
			for (int i = 0; i < _tickOverlaps.Count; i++)
			{
				var eff = _tickOverlaps[i];
				if (eff == null || !GodotObject.IsInstanceValid(eff) || eff.IsQueuedForDeletion() || eff.IsFinished)
				{
					_activeOverlapEffects.Remove(eff);
					continue;
				}
				if (!_activeOverlapEffects.Contains(eff)) continue;

				if (!eff.AdvanceOverlapSimulation())
				{
					_activeOverlapEffects.Remove(eff);
				}
			}
		}
		finally
		{
			_tickProjectiles.Clear();
			_tickBeams.Clear();
			_tickOverlaps.Clear();
		}
	}

	public static void Clear()
	{
		_activeProjectiles.Clear();
		_activeBeams.Clear();
		_activeOverlapEffects.Clear();
	}
}
