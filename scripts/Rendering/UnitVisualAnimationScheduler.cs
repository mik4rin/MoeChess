using Godot;

// Facade ensuring PovRenderOptimizer activates when units enter tree.
public partial class UnitVisualAnimationScheduler : Node
{
	public static void Register(UnitBase unit)
	{
		if (unit == null) return;
		PovRenderOptimizer.EnsureInstance(unit);
	}

	public static void Unregister(UnitBase unit)
	{
		// Units are tracked via UnitBase.AllUnits inside PovRenderOptimizer.
	}
}
