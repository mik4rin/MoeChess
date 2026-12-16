using Godot;

// One-shot explosion-star VFX that frees itself after particle lifetime.
public partial class StarExplodeEffect : SpecialEffect
{
	public const string ScenePath = "res://scenes/effects/star_explode.tscn";

	[Export] public StarExplodeProfile Profile { get; set; } = new();

	private StarExplodeProfile _profile;
	private bool _profileConfigured;
	private StarBurstPart _burst;
	private Color _pendingTint;
	private bool _hasPendingTint;
	private bool _cleanupScheduled;
	private bool _hasEmitted;

	public override void _Ready()
	{
		StarGlowShared.Ensure();

		NoDuration = true;
		AutoFreeOnEnd = true;

		_profile = _profileConfigured ? _profile : (Profile ?? new StarExplodeProfile());
		_profile ??= new StarExplodeProfile();

		_burst = new StarBurstPart { Name = "Explode" };
		_burst.Apply(_profile);
		AddChild(_burst);

		base._Ready();

		if (_hasPendingTint)
		{
			ApplyColor(_pendingTint);
			_hasPendingTint = false;
		}

		if (Visible && !_hasEmitted)
		{
			Trigger();
		}

		if (TargetNode == null && FaceTargetNode == null && !HasHitListeners)
		{
			SetProcess(false);
		}
	}

	public override void _Notification(int what)
	{
		base._Notification(what);
		if (what == NotificationVisibilityChanged && Visible && !_hasEmitted && IsInsideTree())
		{
			Trigger();
		}
	}

	public void Trigger()
	{
		if (_hasEmitted) return;
		_hasEmitted = true;
		Visible = true;
		if (_burst != null)
		{
			_burst.Visible = true;
			_burst.Emit();
		}
		ScheduleCleanup();
	}

	public void Configure(StarExplodeProfile profile)
	{
		_profile = profile ?? new StarExplodeProfile();
		_profileConfigured = true;

		if (_burst != null)
		{
			_burst.Apply(_profile);
		}
	}

	public void ApplyProfile(StarExplodeProfile profile)
	{
		Configure(profile);
	}

	public override void ApplyColor(Color color)
	{
		if (_burst == null)
		{
			_pendingTint = color;
			_hasPendingTint = true;
			return;
		}

		_burst.SetTint(color);
	}

	public override void EndEffect(bool immediate = false)
	{
		if (immediate)
		{
			base.EndEffect(immediate: true);
			return;
		}

		ScheduleCleanup();
	}

	private void ScheduleCleanup()
	{
		if (_cleanupScheduled)
		{
			return;
		}

		_cleanupScheduled = true;
		float delay = _burst?.LifetimeSeconds ?? Mathf.Max(0.05f, _profile?.Lifetime ?? 0.5f);
		delay += 0.1f;

		if (!IsInsideTree())
		{
			base.EndEffect(immediate: true);
			return;
		}

		var timer = new Timer
		{
			OneShot = true,
			WaitTime = delay,
			Autostart = false
		};
		AddChild(timer);
		timer.Timeout += () => base.EndEffect(immediate: true);
		timer.Start();
	}
}
