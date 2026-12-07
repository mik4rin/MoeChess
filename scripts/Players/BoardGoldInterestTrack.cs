using Godot;

namespace MoeChess.Players
{
	// Fallback 5+5 gold interest indicator track (10 gold per tier, max 5).
	public partial class BoardGoldInterestTrack : Node3D
	{
		private const float CorridorX = 14.261f;
		private static readonly float[] SlotZOffsets = { 9.90f, 7.70f, 5.50f, 3.30f, 1.10f };

		private static CylinderMesh _sharedPedestalMesh;
		private static CylinderMesh _sharedRingMesh;
		private static SphereMesh _sharedOrbMesh;
		private static StandardMaterial3D _sharedPedestalMat;
		private static StandardMaterial3D _sharedRingMat;
		private static StandardMaterial3D _sharedOrbMat;

		private readonly MeshInstance3D[] _hostIndicators = new MeshInstance3D[5];
		private readonly MeshInstance3D[] _enemyIndicators = new MeshInstance3D[5];

		public int HostTier { get; private set; } = -1;
		public int EnemyTier { get; private set; } = -1;

		public BoardGoldInterestTrack()
		{
			Name = "DefaultGoldInterestTrack";
			BuildTrack();
		}

		private static void EnsureSharedResources()
		{
			if (_sharedPedestalMesh != null) return;

			_sharedPedestalMesh = new CylinderMesh
			{
				TopRadius = 0.62f,
				BottomRadius = 0.72f,
				Height = 0.16f,
				RadialSegments = 8
			};
			_sharedRingMesh = new CylinderMesh
			{
				TopRadius = 0.44f,
				BottomRadius = 0.48f,
				Height = 0.06f,
				RadialSegments = 8
			};
			_sharedOrbMesh = new SphereMesh
			{
				Radius = 0.34f,
				Height = 0.68f,
				RadialSegments = 16,
				Rings = 10
			};

			_sharedPedestalMat = new StandardMaterial3D
			{
				AlbedoColor = new Color(0.16f, 0.18f, 0.21f, 1f),
				Metallic = 0.35f,
				Roughness = 0.62f
			};
			_sharedRingMat = new StandardMaterial3D
			{
				AlbedoColor = new Color(0.62f, 0.48f, 0.20f, 1f),
				Metallic = 0.65f,
				Roughness = 0.38f
			};
			_sharedOrbMat = new StandardMaterial3D
			{
				AlbedoColor = new Color(1.0f, 0.84f, 0.24f, 1f),
				Metallic = 0.75f,
				Roughness = 0.22f,
				EmissionEnabled = true,
				Emission = new Color(1.0f, 0.76f, 0.16f, 1f),
				EmissionEnergyMultiplier = 1.65f
			};
		}

		private void BuildTrack()
		{
			EnsureSharedResources();

			var hostRoot = new Node3D { Name = "PlayerInterestSlots" };
			var enemyRoot = new Node3D { Name = "EnemyInterestSlots" };
			AddChild(hostRoot);
			AddChild(enemyRoot);

			for (int i = 0; i < SlotZOffsets.Length; i++)
			{
				float z = SlotZOffsets[i];
				_hostIndicators[i] = CreateSlot(hostRoot, i, new Vector3(-CorridorX, 0f, z));
				_enemyIndicators[i] = CreateSlot(enemyRoot, i, new Vector3(CorridorX, 0f, -z));
			}

			SetGoldInterest(0, 0);
		}

		private static MeshInstance3D CreateSlot(Node3D parent, int index, Vector3 localPos)
		{
			var slot = new Marker3D
			{
				Name = $"Slot_{index}",
				Position = localPos
			};

			var pedestal = new MeshInstance3D
			{
				Name = "Pedestal",
				Mesh = _sharedPedestalMesh,
				MaterialOverride = _sharedPedestalMat,
				Position = new Vector3(0f, 0.08f, 0f),
				Layers = 1,
				CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
			};
			slot.AddChild(pedestal);

			var ring = new MeshInstance3D
			{
				Name = "Rim",
				Mesh = _sharedRingMesh,
				MaterialOverride = _sharedRingMat,
				Position = new Vector3(0f, 0.18f, 0f),
				Layers = 1,
				CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
			};
			slot.AddChild(ring);

			var orb = new MeshInstance3D
			{
				Name = "InterestOrb",
				Mesh = _sharedOrbMesh,
				MaterialOverride = _sharedOrbMat,
				Position = new Vector3(0f, 0.58f, 0f),
				Layers = 1,
				CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
				Visible = false
			};
			slot.AddChild(orb);

			parent.AddChild(slot);
			return orb;
		}

		public void SetGoldInterest(int hostTier, int enemyTier)
		{
			hostTier = Mathf.Clamp(hostTier, 0, 5);
			enemyTier = Mathf.Clamp(enemyTier, 0, 5);

			if (hostTier != HostTier)
			{
				HostTier = hostTier;
				for (int i = 0; i < _hostIndicators.Length; i++)
				{
					if (_hostIndicators[i] != null && GodotObject.IsInstanceValid(_hostIndicators[i]))
						_hostIndicators[i].Visible = i < hostTier;
				}
			}

			if (enemyTier != EnemyTier)
			{
				EnemyTier = enemyTier;
				for (int i = 0; i < _enemyIndicators.Length; i++)
				{
					if (_enemyIndicators[i] != null && GodotObject.IsInstanceValid(_enemyIndicators[i]))
						_enemyIndicators[i].Visible = i < enemyTier;
				}
			}
		}
	}
}
