using System.IO;
using ABN;
using UnityEngine;

public class GameData
{
	public int patch;

	public const int PATCH_UPGRADE_PC = 1;

	public const int PATCH_UPGRADE_ANIM = 2;

	public const int PATCH_UPGRADE_MONITOR = 3;

	public const int PATCH_LAB_INC_ERROR = 4;

	public const int PATCH_GAMMA_INC_ERROR = 5;

	public const int PATCH_ADVMINER_BUG = 6;

	public const int PATCH_UPGRADE_DISPENSER_AND_STATION = 7;

	public const int PATCH_CARRYING_CAPACITY_OF_COURIER = 8;

	public const int PATCH_STATION_WARPER_MAX_COUNT = 9;

	public const int PATCH_BATTLE_BASE_FLEET_PORT = 10;

	public const int PATCH_REMOVE_EMPTY_FLEETS = 11;

	public const int PATCH_REMOTE_REMOVE_BASEPIT = 12;

	public const int PATCH_REMOVE_UNOWNED_UNITS = 13;

	public const int PATCH_CLEAR_GLOBAL_TARGETS = 14;

	public const int PATCH_CHECK_ALL_CRAFT_IS_VALID = 15;

	public const int PATCH_UPGRADE_GROUND_PLASMA = 16;

	public const int PATCH_CREATE_CONSTRUCT_STAT = 17;

	public const int PATCH_UPGRADE_DYSON_NODE_ABSORBING = 18;

	public const int PATCH_PRODUCTION_FIRST_CREATE_IDS = 19;

	public const int PATCH_CHART_DATA_DEPTH = 20;

	public const int PATCH_CUSTOM_MECHA_MATERIAL = 21;

	public const int PATCH_MARKER_BUILD_IN_WATER = 22;

	public const int PATCH_REFRESH_UNDERWATER_OIL = 23;

	public const int CURRENT_PATCH = 23;

	public AccountData account;

	public string gameName;

	public GameDesc gameDesc;

	public GalaxyData galaxy;

	public GameHistoryData history;

	public GameStatData statistics;

	public GamePrefsData preferences;

	public PlanetFactory[] factories;

	public int factoryCount;

	public SpaceSector spaceSector;

	public GalacticTransport galacticTransport;

	public GalacticDigitalSystem galacticDigital;

	public TrashSystem trashSystem;

	public DysonSphere[] dysonSpheres;

	public MilestoneSystem milestoneSystem;

	public GoalSystem goalSystem;

	public GameAchievementData gameAchievement;

	public GameAbnormalityData_0925 abnormalData;

	public byte[] screenShot;

	public VectorLF3 relativePos = VectorLF3.zero;

	public Quaternion relativeRot = Quaternion.identity;

	public VectorLF3 starmapViewPos = VectorLF3.zero;

	public StarData starmapViewStar;

	public WarningSystem warningSystem;

	public bool hidePlayerModel { get; set; }

	public bool disableController { get; set; }

	public StarData localStar { get; private set; }

	public PlanetData localPlanet { get; private set; }

	public Player mainPlayer { get; private set; }

	public PlanetFactory localLoadedPlanetFactory
	{
		get
		{
			if (localPlanet == null)
			{
				return null;
			}
			if (!localPlanet.factoryLoaded)
			{
				return null;
			}
			return localPlanet.factory;
		}
	}

	public CustomMission guideMission { get; private set; }

	public bool guideRunning => guideMission != null;

	public bool guideComplete => guideMission == null;

	public bool isLandReady
	{
		get
		{
			if (guideMission is GuideMissionStandardMode guideMissionStandardMode)
			{
				return guideMissionStandardMode.isLandReady;
			}
			return false;
		}
	}

	public bool NewGame(GameDesc _gameDesc)
	{
		if (_gameDesc.starCount <= 0)
		{
			return false;
		}
		patch = 23;
		account = AccountData.NULL;
		gameName = "";
		gameDesc = _gameDesc;
		galaxy = UniverseGen.CreateGalaxy(_gameDesc);
		galaxy.SetVegetationCollectionActive();
		preferences = new GamePrefsData();
		preferences.Init(this);
		history = new GameHistoryData();
		history.Init(this);
		hidePlayerModel = false;
		disableController = false;
		spaceSector = new SpaceSector();
		spaceSector.Init(this);
		galacticTransport = new GalacticTransport();
		galacticTransport.Init(this);
		galacticDigital = new GalacticDigitalSystem();
		galacticDigital.Init(this);
		dysonSpheres = new DysonSphere[galaxy.starCount];
		factories = new PlanetFactory[_gameDesc.starCount * 6];
		factoryCount = 0;
		mainPlayer = Player.Create(this, _gameDesc.playerProto);
		if (mainPlayer == null)
		{
			return false;
		}
		statistics = new GameStatData();
		statistics.Init(this);
		warningSystem = new WarningSystem();
		warningSystem.Init(this);
		abnormalData = new GameAbnormalityData_0925();
		abnormalData.Init(this);
		milestoneSystem = new MilestoneSystem();
		milestoneSystem.Init(this);
		goalSystem = new GoalSystem();
		goalSystem.Init(this);
		trashSystem = new TrashSystem(this);
		gameAchievement = new GameAchievementData();
		gameAchievement.Init();
		history.RegEvents();
		SetForNewGame();
		return true;
	}

	public void Destroy()
	{
		Debug.Log("GameData.Destroy()");
		if (gameAchievement != null)
		{
			gameAchievement.Free();
			gameAchievement = null;
		}
		if (abnormalData != null)
		{
			abnormalData.Free();
			abnormalData = null;
		}
		if (milestoneSystem != null)
		{
			milestoneSystem.Free();
			milestoneSystem = null;
		}
		if (goalSystem != null)
		{
			goalSystem.Free();
			goalSystem = null;
		}
		if (galaxy != null)
		{
			galaxy.Free();
			galaxy = null;
		}
		if (history != null)
		{
			history.UnregEvents();
			history.Free();
			history = null;
		}
		hidePlayerModel = false;
		disableController = false;
		if (factories != null)
		{
			for (int i = 0; i < factoryCount; i++)
			{
				if (factories[i] != null)
				{
					factories[i].Free();
				}
			}
			factories = null;
			factoryCount = 0;
		}
		if (spaceSector != null)
		{
			spaceSector.Free();
			spaceSector = null;
		}
		if (galacticTransport != null)
		{
			galacticTransport.Free();
			galacticTransport = null;
		}
		if (galacticDigital != null)
		{
			galacticDigital.Free();
			galacticDigital = null;
		}
		if (trashSystem != null)
		{
			trashSystem.Free();
			trashSystem = null;
		}
		if (dysonSpheres != null)
		{
			for (int j = 0; j < dysonSpheres.Length; j++)
			{
				if (dysonSpheres[j] != null)
				{
					dysonSpheres[j].Free();
					dysonSpheres[j] = null;
				}
			}
			dysonSpheres = null;
		}
		if (mainPlayer != null)
		{
			mainPlayer.Free();
			mainPlayer = null;
		}
		if (statistics != null)
		{
			statistics.Free();
			statistics = null;
		}
		if (preferences != null)
		{
			preferences.Free();
			preferences = null;
		}
		if (warningSystem != null)
		{
			warningSystem.Free();
			warningSystem = null;
		}
		if (guideMission != null)
		{
			guideMission.Free();
			guideMission = null;
		}
		localPlanet = null;
	}

	public void ArrivePlanet(PlanetData planet)
	{
		if (planet == localPlanet)
		{
			return;
		}
		if (localPlanet != null)
		{
			LeavePlanet();
		}
		if (planet != null)
		{
			if (localStar != planet.star)
			{
				ArriveStar(planet.star);
			}
			localPlanet = planet;
			mainPlayer.planetId = planet.id;
			if (localPlanet.loaded)
			{
				OnActivePlanetLoaded(localPlanet);
			}
			else
			{
				localPlanet.onLoaded += OnActivePlanetLoaded;
			}
		}
	}

	public void LeavePlanet()
	{
		if (localPlanet != null)
		{
			localPlanet.UnloadFactory();
			localPlanet.onLoaded -= OnActivePlanetLoaded;
			localPlanet.onFactoryLoaded -= OnActivePlanetFactoryLoaded;
			localPlanet = null;
		}
		mainPlayer.planetId = 0;
	}

	public void ArriveStar(StarData star)
	{
		if (star == localStar)
		{
			return;
		}
		if (localStar != null)
		{
			LeaveStar();
		}
		if (star != null)
		{
			localStar = star;
			if (!star.loaded && GameMain.isRunning)
			{
				star.Load();
			}
		}
	}

	public void LeaveStar()
	{
		LeavePlanet();
		if (localStar != null)
		{
			_ = localStar;
			localStar.Unload();
			localStar = null;
		}
	}

	public void OnActivePlanetLoaded(PlanetData planet)
	{
		if (localPlanet == planet)
		{
			if (planet.factoryLoaded)
			{
				OnActivePlanetFactoryLoaded(localPlanet);
			}
			else
			{
				planet.LoadFactory();
				localPlanet.onFactoryLoaded += OnActivePlanetFactoryLoaded;
			}
		}
		planet.onLoaded -= OnActivePlanetLoaded;
	}

	public void OnActivePlanetFactoryLoaded(PlanetData planet)
	{
		if (localPlanet == planet)
		{
			if (GameMain.gameTick == 0L && DSPGame.SkipPrologue)
			{
				InitLandingPlace();
			}
			mainPlayer.planetId = localPlanet.id;
		}
		if (!planet.vegeCollectionActive)
		{
			planet.factory.SetVegetationCollectionActive();
		}
		planet.onFactoryLoaded -= OnActivePlanetFactoryLoaded;
	}

	public PlanetFactory GetOrCreateFactory(PlanetData planet)
	{
		if (planet.factory != null)
		{
			return planet.factory;
		}
		PlanetFactory planetFactory = new PlanetFactory();
		planetFactory.Init(this, planet, factoryCount);
		factories[factoryCount] = planetFactory;
		planet.factory = planetFactory;
		planet.factoryIndex = factoryCount;
		statistics.production.CreateFactoryStat(factoryCount);
		factoryCount++;
		return planetFactory;
	}

	public void SetForNewGame()
	{
		account = AccountData.me;
		preferences.SetForNewGame();
		history.SetForNewGame();
		mainPlayer.SetForNewGame();
		spaceSector.SetForNewGame();
		galacticTransport.SetForNewGame();
		galacticDigital.SetForNewGame();
		trashSystem.SetForNewGame();
		statistics.SetForNewGame();
		milestoneSystem.SetForNewGame();
		goalSystem.SetForNewGame();
		PlanetData planet = galaxy.PlanetById(galaxy.birthPlanetId);
		ArrivePlanet(planet);
		mainPlayer.SetAfterGameDataReady();
		history.SetAfterGameDataReady();
	}

	public void SetReady()
	{
		mainPlayer.SetReady();
	}

	public void InitLandingPlace()
	{
		Vector3 birthPoint = localPlanet.birthPoint;
		Quaternion quaternion = Maths.SphericalRotation(birthPoint, 0f);
		mainPlayer.transform.localPosition = birthPoint;
		mainPlayer.transform.localRotation = quaternion;
		mainPlayer.transform.localScale = Vector3.one;
		mainPlayer.uPosition = localPlanet.uPosition + (VectorLF3)(localPlanet.runtimeRotation * birthPoint);
		mainPlayer.uRotation = localPlanet.runtimeRotation * quaternion;
		mainPlayer.uVelocity = VectorLF3.zero;
		mainPlayer.controller.velocityOnLanding = Vector3.zero;
	}

	public void StartStandardModeGuide()
	{
		guideMission = new GuideMissionStandardMode();
		guideMission.Init(this);
		guideMission.Start();
	}

	public void SkipStandardModeGuide()
	{
		new GuideMissionStandardMode().Skip(this);
	}

	public void EndStandardModeGuide(bool startGame = true)
	{
		if (guideMission != null)
		{
			if (startGame)
			{
				guideMission.BeforeStartGame();
			}
			guideMission.End();
			guideMission.Free();
			guideMission = null;
		}
	}

	public void QueryNearestStarPlanet(VectorLF3 uPos, out StarData nearestStar, out PlanetData nearestPlanet)
	{
		double num = 900.0;
		nearestStar = null;
		nearestPlanet = null;
		double num2 = 3239999.9141693115;
		for (int i = 0; i < galaxy.starCount; i++)
		{
			double magnitude = (uPos - galaxy.stars[i].uPosition).magnitude;
			if (magnitude < num2)
			{
				nearestStar = galaxy.stars[i];
				num2 = magnitude;
			}
		}
		num2 = num;
		int num3 = 0;
		while (nearestStar != null && num3 < nearestStar.planetCount)
		{
			double num4 = (uPos - nearestStar.planets[num3].uPosition).magnitude - (double)nearestStar.planets[num3].realRadius;
			if (num4 < num2)
			{
				nearestPlanet = nearestStar.planets[num3];
				num2 = num4;
			}
			num3++;
		}
	}

	public void GetNearestStarPlanet(ref StarData nearestStar, ref PlanetData nearestPlanet)
	{
		if (mainPlayer == null)
		{
			nearestStar = null;
			nearestPlanet = null;
		}
		double num = 3239999.9141693115;
		double num2 = 900.0;
		if (nearestStar != null)
		{
			double magnitude = (mainPlayer.uPosition - nearestStar.uPosition).magnitude;
			num = 3600000.0;
			if (magnitude > num * 0.5)
			{
				nearestStar = null;
			}
		}
		if (nearestPlanet != null)
		{
			double num3 = (mainPlayer.uPosition - nearestPlanet.uPosition).magnitude - (double)nearestPlanet.realRadius;
			num2 = 1000.0;
			if (num3 > num2 * 0.4000000059604645)
			{
				nearestPlanet = null;
			}
		}
		if (nearestStar == null)
		{
			double num4 = num;
			for (int i = 0; i < galaxy.starCount; i++)
			{
				double magnitude2 = (mainPlayer.uPosition - galaxy.stars[i].uPosition).magnitude;
				if (magnitude2 < num4)
				{
					nearestStar = galaxy.stars[i];
					num4 = magnitude2;
				}
			}
		}
		if (mainPlayer.warping)
		{
			nearestPlanet = null;
		}
		else
		{
			if (nearestPlanet != null)
			{
				return;
			}
			double num5 = num2;
			int num6 = 0;
			while (nearestStar != null && num6 < nearestStar.planetCount)
			{
				double num7 = (mainPlayer.uPosition - nearestStar.planets[num6].uPosition).magnitude - (double)nearestStar.planets[num6].realRadius;
				if (num7 < num5)
				{
					nearestPlanet = nearestStar.planets[num6];
					num5 = num7;
				}
				num6++;
			}
		}
	}

	public bool DetermineLocalPlanet()
	{
		StarData starData = localStar;
		PlanetData planetData = localPlanet;
		StarData nearestStar = starData;
		PlanetData nearestPlanet = planetData;
		if (starData != null && !starData.loaded)
		{
			return false;
		}
		if (planetData != null && (!planetData.loaded || !planetData.factoryLoaded || planetData.loading))
		{
			return false;
		}
		GetNearestStarPlanet(ref nearestStar, ref nearestPlanet);
		if (nearestStar != null && guideRunning && guideMission.forceLocalPlanet)
		{
			nearestPlanet = guideMission.localPlanet;
		}
		bool flag = false;
		if (starData != null)
		{
			if (planetData != null)
			{
				if (nearestPlanet != planetData)
				{
					LeavePlanet();
					flag = true;
				}
			}
			else if (nearestPlanet != null)
			{
				ArrivePlanet(nearestPlanet);
				flag = true;
			}
			if (nearestStar != starData)
			{
				LeaveStar();
				flag = true;
			}
		}
		else if (nearestStar != null)
		{
			ArriveStar(nearestStar);
			flag = true;
		}
		if (flag && mainPlayer != null)
		{
			mainPlayer.NotifyLocalAstroChange();
		}
		return flag;
	}

	public void DetermineRelative()
	{
		relativePos.x = (relativePos.y = (relativePos.z = (relativeRot.x = (relativeRot.y = (relativeRot.z = 0f)))));
		relativeRot.w = 1f;
		if (localPlanet != null)
		{
			relativePos.x = localPlanet.uPosition.x;
			relativePos.y = localPlanet.uPosition.y;
			relativePos.z = localPlanet.uPosition.z;
			relativeRot.x = localPlanet.runtimeRotation.x;
			relativeRot.y = localPlanet.runtimeRotation.y;
			relativeRot.z = localPlanet.runtimeRotation.z;
			relativeRot.w = localPlanet.runtimeRotation.w;
		}
		else
		{
			relativePos.x = mainPlayer.uPosition.x;
			relativePos.y = mainPlayer.uPosition.y;
			relativePos.z = mainPlayer.uPosition.z;
		}
	}

	public void DetermineStarmapRelative(UIStarmap starmap)
	{
		if (starmap != null)
		{
			starmapViewPos = starmap.viewTargetUPos;
			starmapViewStar = starmap.viewStarSystem;
		}
	}

	public long GetClusterSeedKey()
	{
		if (gameDesc != null)
		{
			return gameDesc.seedKey64;
		}
		return -1L;
	}

	public DysonSphere CreateDysonSphere(int starIndex)
	{
		if ((uint)starIndex >= galaxy.starCount)
		{
			return null;
		}
		if (dysonSpheres[starIndex] != null)
		{
			return dysonSpheres[starIndex];
		}
		dysonSpheres[starIndex] = new DysonSphere();
		dysonSpheres[starIndex].Init(this, galaxy.stars[starIndex]);
		dysonSpheres[starIndex].ResetNew();
		return dysonSpheres[starIndex];
	}

	public long GetDysonSphereTotalGen()
	{
		long num = 0L;
		DysonSphere[] array = dysonSpheres;
		foreach (DysonSphere dysonSphere in array)
		{
			if (dysonSphere != null)
			{
				num += dysonSphere.energyGenCurrentTick;
			}
		}
		return num;
	}

	public void Export(BinaryWriter w)
	{
		Stream baseStream = w.BaseStream;
		w.Write(13);
		patch = 23;
		w.Write(patch);
		if (account == AccountData.me)
		{
			account = AccountData.me;
		}
		account.Export(w);
		w.Write(gameName);
		gameDesc.Export(w);
		w.Write(GameMain.gameTick);
		gameAchievement.Export(w);
		PerformanceMonitor.EndData(ESaveDataEntry.Header);
		PerformanceMonitor.BeginData(ESaveDataEntry.Preference);
		preferences.CollectComplete();
		preferences.Export(w);
		PerformanceMonitor.EndData(ESaveDataEntry.Preference);
		PerformanceMonitor.BeginData(ESaveDataEntry.History);
		history.Export(w);
		PerformanceMonitor.EndData(ESaveDataEntry.History);
		PerformanceMonitor.BeginData(ESaveDataEntry.Planet);
		galaxy.ExportRuntimeData(w);
		PerformanceMonitor.EndData(ESaveDataEntry.Planet);
		w.Write(hidePlayerModel);
		w.Write(disableController);
		PerformanceMonitor.BeginData(ESaveDataEntry.Statistics);
		statistics.Export(w);
		PerformanceMonitor.EndData(ESaveDataEntry.Statistics);
		PerformanceMonitor.BeginData(ESaveDataEntry.Player);
		w.Write((localPlanet != null) ? localPlanet.id : 0);
		mainPlayer.Export(w);
		PerformanceMonitor.EndData(ESaveDataEntry.Player);
		w.Write(factoryCount);
		galacticTransport.Export(w);
		galacticDigital.Export(w);
		PerformanceMonitor.BeginData(ESaveDataEntry.Trash);
		trashSystem.Export(w);
		PerformanceMonitor.EndData(ESaveDataEntry.Trash);
		for (int i = 0; i < factoryCount; i++)
		{
			factories[i].Export(baseStream, w);
		}
		PerformanceMonitor.BeginData(ESaveDataEntry.DysonSphere);
		w.Write(dysonSpheres.Length);
		for (int j = 0; j < dysonSpheres.Length; j++)
		{
			if (dysonSpheres[j] != null)
			{
				w.Write(1);
				dysonSpheres[j].Export(w);
			}
			else
			{
				w.Write(0);
			}
		}
		PerformanceMonitor.EndData(ESaveDataEntry.DysonSphere);
		spaceSector.BeginSave();
		spaceSector.Export(w);
		spaceSector.EndSave();
		PerformanceMonitor.BeginData(ESaveDataEntry.History);
		w.Write(0);
		w.Write(0);
		abnormalData.Export(w);
		milestoneSystem.Export(w);
		goalSystem.Export(w);
		PerformanceMonitor.EndData(ESaveDataEntry.History);
		PerformanceMonitor.BeginData(ESaveDataEntry.Digital);
		warningSystem.Export(w);
		PerformanceMonitor.EndData(ESaveDataEntry.Digital);
	}

	public void Import(BinaryReader r)
	{
		Stream baseStream = r.BaseStream;
		int num = r.ReadInt32();
		patch = 0;
		if (num >= 4)
		{
			patch = r.ReadInt32();
		}
		account = AccountData.NULL;
		if (num >= 3)
		{
			account.Import(r);
		}
		if (account.isNull)
		{
			account = AccountData.me;
		}
		gameName = r.ReadString();
		gameDesc = new GameDesc();
		gameDesc.Import(r);
		DSPGame.GameDesc = gameDesc;
		DSPGame.LoadFile = "";
		GameMain.gameTick = r.ReadInt64();
		gameAchievement = new GameAchievementData();
		gameAchievement.Init();
		if (num >= 7)
		{
			gameAchievement.Import(r);
		}
		history = new GameHistoryData();
		galaxy = UniverseGen.CreateGalaxy(gameDesc);
		galaxy.UpdatePoses(GameMain.gameTime);
		spaceSector = new SpaceSector();
		spaceSector.Init(this);
		factories = new PlanetFactory[gameDesc.starCount * 6];
		factoryCount = 0;
		PerformanceMonitor.EndData(ESaveDataEntry.Header);
		PerformanceMonitor.BeginData(ESaveDataEntry.Preference);
		preferences = new GamePrefsData();
		preferences.Init(this);
		if (num >= 1)
		{
			preferences.Import(r);
		}
		else
		{
			preferences.SetForNewGame();
		}
		preferences.EarlyRestore();
		galaxy.RegeneratePlanetNames(gameDesc);
		PerformanceMonitor.EndData(ESaveDataEntry.Preference);
		PerformanceMonitor.BeginData(ESaveDataEntry.History);
		history.Init(this);
		history.Import(r);
		PerformanceMonitor.EndData(ESaveDataEntry.History);
		if (num >= 13)
		{
			PerformanceMonitor.BeginData(ESaveDataEntry.Planet);
			galaxy.ImportRuntimeData(r);
			PerformanceMonitor.EndData(ESaveDataEntry.Planet);
		}
		if (num >= 2)
		{
			hidePlayerModel = r.ReadBoolean();
			disableController = r.ReadBoolean();
		}
		else
		{
			hidePlayerModel = false;
			disableController = false;
		}
		PerformanceMonitor.BeginData(ESaveDataEntry.Statistics);
		statistics = new GameStatData();
		statistics.Init(this);
		statistics.Import(r);
		PerformanceMonitor.EndData(ESaveDataEntry.Statistics);
		PerformanceMonitor.BeginData(ESaveDataEntry.Player);
		int planetId = r.ReadInt32();
		PlanetData planetData = galaxy.PlanetById(planetId);
		mainPlayer = Player.Create(this, gameDesc.playerProto);
		mainPlayer.Import(r);
		PerformanceMonitor.EndData(ESaveDataEntry.Player);
		factoryCount = r.ReadInt32();
		galacticTransport = new GalacticTransport();
		galacticTransport.Init(this);
		galacticTransport.Import(r);
		galacticDigital = new GalacticDigitalSystem();
		galacticDigital.Init(this);
		if (num >= 12)
		{
			galacticDigital.Import(r);
		}
		else
		{
			galacticDigital.SetForNewGame();
		}
		PerformanceMonitor.BeginData(ESaveDataEntry.Trash);
		trashSystem = new TrashSystem(this);
		if (num >= 5)
		{
			trashSystem.Import(r);
		}
		else
		{
			trashSystem.SetForNewGame();
		}
		PerformanceMonitor.EndData(ESaveDataEntry.Trash);
		for (int i = 0; i < factoryCount; i++)
		{
			factories[i] = new PlanetFactory();
			factories[i].Import(i, this, baseStream, r);
		}
		if (patch < 19)
		{
			int[] firstCreateIds = statistics.production.firstCreateIds;
			int num2 = firstCreateIds.Length;
			for (int j = 0; j < factoryCount; j++)
			{
				int num3 = factories[j].planet.astroId / 100;
				for (int k = 0; k < num2; k++)
				{
					if (firstCreateIds[k] == 0)
					{
						firstCreateIds[k] = factories[j].planet.astroId;
						break;
					}
					if (num3 == firstCreateIds[k] / 100)
					{
						break;
					}
				}
			}
		}
		if (patch < 23)
		{
			for (int l = 0; l < galaxy.starCount; l++)
			{
				StarData starData = galaxy.stars[l];
				for (int m = 0; m < starData.planetCount; m++)
				{
					PlanetData planetData2 = starData.planets[m];
					if (planetData2.scanned && planetData2.factory == null)
					{
						ThemeProto themeProto = LDB.themes.Select(planetData2.theme);
						if (themeProto != null && themeProto.VeinSpot != null && themeProto.VeinSpot.Length >= 7 && themeProto.VeinSpot[6] > 0 && planetData2.algoId != 7 && planetData2.algoId != 13)
						{
							planetData2.scanned = false;
							planetData2.scanning = false;
							planetData2.veinGroups = null;
						}
					}
				}
			}
		}
		ConstructionModuleComponent constructionModule = mainPlayer.mecha.constructionModule;
		if (mainPlayer.factory != null && constructionModule.buildTargets != null && (constructionModule.buildTargets[0].objectId < 0 || constructionModule.buildTargets[0].objectId >= mainPlayer.factory.prebuildPool.Length))
		{
			constructionModule.buildTargets = null;
			constructionModule.buildTargets = new ConstructTarget[120];
			constructionModule.buildTargetTotalCount = 1;
		}
		for (int n = 0; n < factoryCount; n++)
		{
			PlanetFactory planetFactory = factories[n];
			ConstructionModuleComponent[] buffer = planetFactory.constructionSystem.constructionModules.buffer;
			int cursor = planetFactory.constructionSystem.constructionModules.cursor;
			for (int num4 = 1; num4 < cursor; num4++)
			{
				ConstructionModuleComponent constructionModuleComponent = buffer[num4];
				if (constructionModuleComponent != null && constructionModuleComponent.id == num4 && constructionModuleComponent.buildTargets != null && (constructionModuleComponent.buildTargets[0].objectId < 0 || constructionModuleComponent.buildTargets[0].objectId >= planetFactory.prebuildPool.Length))
				{
					constructionModuleComponent.buildTargets = null;
					constructionModuleComponent.buildTargets = new ConstructTarget[120];
					constructionModuleComponent.buildTargetTotalCount = 1;
				}
			}
		}
		galacticTransport.Arragement();
		galacticTransport.RefreshTraffic();
		galacticDigital.Arragement();
		PerformanceMonitor.BeginData(ESaveDataEntry.DysonSphere);
		int num5 = r.ReadInt32();
		Assert.True(num5 == galaxy.starCount);
		if (num5 < galaxy.starCount)
		{
			num5 = galaxy.starCount;
		}
		dysonSpheres = new DysonSphere[num5];
		for (int num6 = 0; num6 < num5; num6++)
		{
			int num7 = r.ReadInt32();
			if (num7 == 1)
			{
				dysonSpheres[num6] = new DysonSphere();
				dysonSpheres[num6].Init(this, galaxy.stars[num6 % galaxy.starCount]);
				dysonSpheres[num6].Import(r);
			}
			Assert.True(num7 == 1 || num7 == 0);
		}
		PerformanceMonitor.EndData(ESaveDataEntry.DysonSphere);
		if (num >= 10)
		{
			spaceSector.Import(r);
			mainPlayer.mecha.CheckCombatModuleDataIsValidPatch();
		}
		else
		{
			spaceSector.SetForNewGame();
		}
		PerformanceMonitor.BeginData(ESaveDataEntry.History);
		if (num >= 6)
		{
			int num8 = r.ReadInt32();
			if (num8 >= 2)
			{
				r.ReadInt32();
			}
			r.ReadInt32();
			if (num8 >= 1)
			{
				int num9 = r.ReadInt32();
				for (int num10 = 0; num10 < num9; num10++)
				{
					r.ReadInt64();
				}
			}
		}
		abnormalData = new GameAbnormalityData_0925();
		abnormalData.Init(this);
		if (num >= 8)
		{
			abnormalData.Import(r);
		}
		milestoneSystem = new MilestoneSystem();
		milestoneSystem.Init(this);
		if (num >= 7)
		{
			milestoneSystem.Import(r);
		}
		else
		{
			milestoneSystem.SetForNewGame();
		}
		goalSystem = new GoalSystem();
		goalSystem.Init(this);
		if (num >= 11)
		{
			goalSystem.Import(r);
		}
		else
		{
			goalSystem.SetForNewGame(needPatch: true);
		}
		PerformanceMonitor.EndData(ESaveDataEntry.History);
		PerformanceMonitor.BeginData(ESaveDataEntry.Digital);
		warningSystem = new WarningSystem();
		warningSystem.Init(this);
		if (num >= 9)
		{
			warningSystem.Import(r);
		}
		else
		{
			warningSystem.SetForNewGame();
		}
		PerformanceMonitor.EndData(ESaveDataEntry.Digital);
		if (planetData != null)
		{
			ArrivePlanet(planetData);
		}
		else
		{
			DetermineLocalPlanet();
		}
		DetermineRelative();
		mainPlayer.SetAfterGameDataReady();
		history.SetAfterGameDataReady();
		history.RegEvents();
	}

	public static GameDesc ImportGameDesc(BinaryReader r)
	{
		int num = r.ReadInt32();
		if (num >= 4)
		{
			r.ReadInt32();
		}
		AccountData nULL = AccountData.NULL;
		if (num >= 3)
		{
			nULL.Import(r);
		}
		if (nULL.isNull)
		{
			nULL = AccountData.me;
		}
		r.ReadString();
		GameDesc gameDesc = new GameDesc();
		gameDesc.Import(r);
		return gameDesc;
	}

	public static ClusterPropertyData ImportGamePropertyData(BinaryReader r)
	{
		int num = r.ReadInt32();
		if (num >= 4)
		{
			r.ReadInt32();
		}
		AccountData nULL = AccountData.NULL;
		if (num >= 3)
		{
			nULL.Import(r);
		}
		if (nULL.isNull)
		{
			nULL = AccountData.me;
		}
		r.ReadString();
		new GameDesc().Import(r);
		r.ReadInt64();
		if (num >= 7)
		{
			GameAchievementData gameAchievementData = new GameAchievementData();
			gameAchievementData.Init();
			gameAchievementData.Import(r);
		}
		if (num >= 1)
		{
			new GamePrefsData().Import(r);
		}
		GameHistoryData gameHistoryData = new GameHistoryData();
		gameHistoryData.Init(new GameData());
		gameHistoryData.Import(r, isPreview: true);
		return gameHistoryData.propertyData;
	}

	public void OnInserterTechChange()
	{
		byte b = (byte)history.inserterStackCountObsolete;
		byte b2 = (byte)history.inserterStackInput;
		byte stackOutput = (byte)history.inserterStackOutput;
		bool inserterBidirectional = history.inserterBidirectional;
		int delay = ((b > 1) ? 110000 : 0);
		int delay2 = ((b2 > 1) ? 40000 : 0);
		for (int i = 0; i < factoryCount; i++)
		{
			FactorySystem factorySystem = factories[i].factorySystem;
			for (int j = 1; j < factorySystem.inserterCursor; j++)
			{
				ref InserterComponent reference = ref factorySystem.inserterPool[j];
				if (reference.id == j)
				{
					if (reference.grade == 3)
					{
						reference.delay = delay;
						reference.stackInput = b;
						reference.stackOutput = 1;
						reference.bidirectional = false;
					}
					else if (reference.grade == 4)
					{
						reference.delay = delay2;
						reference.stackInput = b2;
						reference.stackOutput = stackOutput;
						reference.bidirectional = inserterBidirectional;
					}
					else
					{
						reference.delay = 0;
						reference.stackInput = 1;
						reference.stackOutput = 1;
						reference.bidirectional = false;
					}
				}
			}
		}
	}
}
