using System.Collections.Generic;
using Godot;

// Advances gameplay effects on the existing combat clock.
[GlobalClass]
public partial class VfxSimulationManager : GodotObject
{
	private static readonly OrderedActiveSet<SpecialEffect> _activeLifecycles = new();
	private static readonly List<SpecialEffect> _tickLifecycles = new(128);
	private static readonly OrderedActiveSet<ProjectileEffect> _activeProjectiles = new();
	private static readonly OrderedActiveSet<BeamEffect3D> _activeBeams = new();
	private static readonly OrderedActiveSet<SpecialEffect> _activeOverlapEffects = new();
	private static readonly List<ProjectileEffect> _tickProjectiles = new(64);
	private static readonly List<BeamEffect3D> _tickBeams = new(32);
	private static readonly List<SpecialEffect> _tickOverlaps = new(64);

	public static bool IsSimulationActive =>
		CombatSimulationController.Instance != null
		&& CombatSimulationController.Instance.IsSimulating
		&& CombatSimulationController.Instance.IsCombatPhase;

	// Sub-tick interpolation factor (0..1) for smooth visual rendering.
	public static float InterpolationAlpha { get; set; } = 1.0f;

	public static void RegisterLifecycle(SpecialEffect effect)
	{
		if (effect is not ProjectileEffect && effect is not BeamEffect3D && !_activeLifecycles.Contains(effect))
			_activeLifecycles.Add(effect);
	}

	public static void UnregisterLifecycle(SpecialEffect effect) => _activeLifecycles.Remove(effect);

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
			_activeProjectiles.CopyTo(_tickProjectiles);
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

			_activeBeams.CopyTo(_tickBeams);
			for (int i = 0; i < _tickBeams.Count; i++)
			{
				var beam = _tickBeams[i];
				if (beam == null || !GodotObject.IsInstanceValid(beam) || beam.IsQueuedForDeletion() || (beam.IsFinished && !beam.HasPendingFinish))
				{
					_activeBeams.Remove(beam);
					continue;
				}
				if (!_activeBeams.Contains(beam)) continue;

				if (!beam.AdvancePendingFinish(dt)) beam.AdvanceBeamSimulation(dt);
			}

			_activeLifecycles.CopyTo(_tickLifecycles);
			for (int i = 0; i < _tickLifecycles.Count; i++)
			{
				var effect = _tickLifecycles[i];
				if (!GodotObject.IsInstanceValid(effect) || effect.IsQueuedForDeletion() || effect.IsFinished || effect.IsPooled)
				{
					_activeLifecycles.Remove(effect);
					continue;
				}
				if (_activeLifecycles.Contains(effect)) effect.AdvanceLifecycleSimulation(dt);
			}

			_activeOverlapEffects.CopyTo(_tickOverlaps);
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
			for (int i = 0; i < _tickLifecycles.Count; i++)
			{
				var effect = _tickLifecycles[i];
				if (GodotObject.IsInstanceValid(effect) && !effect.IsQueuedForDeletion() && _activeLifecycles.Contains(effect))
					effect.CompleteLifecycleSimulation();
			}
		}
		finally
		{
			_tickLifecycles.Clear();
			_tickProjectiles.Clear();
			_tickBeams.Clear();
			_tickOverlaps.Clear();
		}
	}

	public static void Clear()
	{
		_activeLifecycles.Clear();
		_activeProjectiles.Clear();
		_activeBeams.Clear();
		_activeOverlapEffects.Clear();
	}
}
