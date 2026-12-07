using Godot;
using MoeChess.Players;
using MoeChess.Settings;

// Manages arena shadows, board atmosphere, post-processing, and sun dir.
public static class ArenaLightingController
{
	private static DirectionalLight3D _cachedKeyLight;
	private static Vector3 _sunDirection = new Vector3(0.32f, 0.75f, 0.58f).Normalized();

	private static Environment _defaultEnvironment;
	private static bool _hasCachedDefaultSun;
	private static Color _defaultSunColor = new Color(1f, 0.96f, 0.88f, 1f);
	private static float _defaultSunEnergy = 1.0f;
	private static float _defaultSunSpecular = 0.08f;
	private static float _defaultSunShadowOpacity = 0.52f;

	public static Vector3 SunDirection
	{
		get
		{
			if (_cachedKeyLight != null && GodotObject.IsInstanceValid(_cachedKeyLight))
			{
				Vector3 live = (_cachedKeyLight.IsInsideTree() ? _cachedKeyLight.GlobalTransform.Basis.Z : _cachedKeyLight.Transform.Basis.Z).Normalized();
				if (live.LengthSquared() > 0.001f) _sunDirection = live;
			}
			return _sunDirection;
		}
	}

	// Horizontal unit vector away from the key sun for blob-shadow lean.
	public static Vector2 SunGroundLean
	{
		get
		{
			Vector3 sun = SunDirection;
			Vector2 horiz = new Vector2(-sun.X, -sun.Z);
			float len = horiz.Length();
			return len > 0.001f ? horiz / len : new Vector2(0.35f, -0.55f);
		}
	}

	public static void UpdateSunDirectionFromLight(DirectionalLight3D keyLight)
	{
		if (keyLight == null || !GodotObject.IsInstanceValid(keyLight)) return;
		_cachedKeyLight = keyLight;
		Vector3 dir = (keyLight.IsInsideTree() ? keyLight.GlobalTransform.Basis.Z : keyLight.Transform.Basis.Z).Normalized();
		if (dir.LengthSquared() > 0.001f)
		{
			_sunDirection = dir;
		}
	}

	public static void ApplyBoardAtmosphere(Node sceneRoot, PlayerBoard viewedBoard, GraphicsSettingsData settings = null)
	{
		if (sceneRoot == null || !GodotObject.IsInstanceValid(sceneRoot)) return;
		settings ??= SettingsManager.Instance?.Current;

		var worldEnv = sceneRoot.GetNodeOrNull<WorldEnvironment>("WorldEnvironment") ?? sceneRoot.FindChild("WorldEnvironment", true, false) as WorldEnvironment;
		if (worldEnv != null && GodotObject.IsInstanceValid(worldEnv))
		{
			if (_defaultEnvironment == null && worldEnv.Environment != null)
			{
				_defaultEnvironment = worldEnv.Environment;
			}

			Environment targetEnv = (viewedBoard != null && GodotObject.IsInstanceValid(viewedBoard) && viewedBoard.BoardAtmosphereEnvironment != null)
				? viewedBoard.BoardAtmosphereEnvironment
				: _defaultEnvironment;

			if (targetEnv != null && worldEnv.Environment != targetEnv)
			{
				worldEnv.Environment = targetEnv;
			}
		}

		var dirLight = sceneRoot.GetNodeOrNull<DirectionalLight3D>("DirectionalLight3D") ?? sceneRoot.FindChild("DirectionalLight3D", true, false) as DirectionalLight3D;
		if (dirLight != null && GodotObject.IsInstanceValid(dirLight))
		{
			if (!_hasCachedDefaultSun)
			{
				_hasCachedDefaultSun = true;
				_defaultSunColor = dirLight.LightColor;
				_defaultSunEnergy = dirLight.LightEnergy;
				_defaultSunSpecular = dirLight.LightSpecular;
				_defaultSunShadowOpacity = dirLight.ShadowOpacity;
			}

			if (viewedBoard != null && GodotObject.IsInstanceValid(viewedBoard) && viewedBoard.HasCustomSunLighting)
			{
				dirLight.LightColor = viewedBoard.BoardSunColor;
				dirLight.LightEnergy = viewedBoard.BoardSunEnergy;
				dirLight.LightSpecular = viewedBoard.BoardSunSpecular;
				dirLight.ShadowOpacity = viewedBoard.BoardSunShadowOpacity;
			}
			else
			{
				dirLight.LightColor = _defaultSunColor;
				dirLight.LightEnergy = _defaultSunEnergy;
				dirLight.LightSpecular = _defaultSunSpecular;
				dirLight.ShadowOpacity = _defaultSunShadowOpacity;
			}
		}

		if (settings != null)
		{
			ApplyPostProcessingToCurrentNodes(worldEnv, dirLight, settings);
		}
	}

	public static void ApplyLightingAndPostProcessing(Node sceneRoot, GraphicsSettingsData settings)
	{
		if (settings == null || sceneRoot == null || !GodotObject.IsInstanceValid(sceneRoot)) return;

		// Apply viewed board atmosphere before user graphics settings
		var pm = PlayerManager.Instance;
		if (pm != null && GodotObject.IsInstanceValid(pm))
		{
			int viewedBoardId = pm.GetActiveBoardForScouting(pm.CurrentScoutedPlayerId);
			ApplyBoardAtmosphere(sceneRoot, pm.GetBoard(viewedBoardId), settings);
			return;
		}

		var dirLight = sceneRoot.GetNodeOrNull<DirectionalLight3D>("DirectionalLight3D") ?? sceneRoot.FindChild("DirectionalLight3D", true, false) as DirectionalLight3D;
		var worldEnv = sceneRoot.GetNodeOrNull<WorldEnvironment>("WorldEnvironment") ?? sceneRoot.FindChild("WorldEnvironment", true, false) as WorldEnvironment;
		ApplyPostProcessingToCurrentNodes(worldEnv, dirLight, settings);
	}

	private static void ApplyPostProcessingToCurrentNodes(WorldEnvironment worldEnv, DirectionalLight3D dirLight, GraphicsSettingsData settings)
	{
		// 1. DirectionalLight3D shadow mode & distance
		if (dirLight != null && GodotObject.IsInstanceValid(dirLight))
		{
			dirLight.ShadowEnabled = settings.ShadowMode == ShadowModeSetting.Dynamic;
			dirLight.DirectionalShadowMaxDistance = settings.ShadowMaxDistance;
			// Exclude Layer 19 silhouette mask; keep Layer 20 drag viewport lit
			dirLight.LightCullMask = (dirLight.LightCullMask | (1u << 19)) & ~ScreenSilhouetteOutline.SilhouetteLayerBit;
			UpdateSunDirectionFromLight(dirLight);
		}

		// Shadow filter quality & atlas size
		var quality = settings.SoftShadowQuality switch
		{
			SoftShadowQualitySetting.Hard => RenderingServer.ShadowQuality.Hard,
			SoftShadowQualitySetting.SoftLow => RenderingServer.ShadowQuality.SoftLow,
			SoftShadowQualitySetting.SoftMedium => RenderingServer.ShadowQuality.SoftMedium,
			SoftShadowQualitySetting.SoftUltra => RenderingServer.ShadowQuality.SoftUltra,
			_ => RenderingServer.ShadowQuality.SoftMedium
		};
		RenderingServer.DirectionalSoftShadowFilterSetQuality(quality);

		if (settings.DirectionalShadowSize >= 1024)
		{
			RenderingServer.DirectionalShadowAtlasSetSize(settings.DirectionalShadowSize, true);
		}

		// 2. WorldEnvironment: Glow and SSAO
		if (worldEnv?.Environment != null)
		{
			var env = worldEnv.Environment;
			env.GlowEnabled = settings.GlowEnabled;
			env.SsaoEnabled = settings.SsaoEnabled;
			env.SsilEnabled = false;
			env.AdjustmentColorCorrection = null;

			var ssaoQuality = settings.Preset switch
			{
				GraphicsPreset.Low => RenderingServer.EnvironmentSsaoQuality.VeryLow,
				GraphicsPreset.Medium => RenderingServer.EnvironmentSsaoQuality.Low,
				GraphicsPreset.Ultra => RenderingServer.EnvironmentSsaoQuality.High,
				_ => RenderingServer.EnvironmentSsaoQuality.Medium
			};
			RenderingServer.EnvironmentSetSsaoQuality(ssaoQuality, true, 0.5f, 2, 50.0f, 300.0f);
		}
	}
}
