# Legacy UI Migration Report (Dry Run)

- Generated: 2026-12-03 11:41 (local)
- Tool: UIMigrationScannerWindow.cs
- Options: ExcludeExamples=True, ScanScripts=True, ScanScenes=True, ScanPrefabs=True

## Summary
- Scripts scanned: 737
- Scenes scanned: 90
- Prefabs scanned: 302
- C# using UnityEngine.UI: 24
- C# OnGUI occurrences: 31
- C# TMPro references: 12
- C# UI Toolkit references: 1
- Scenes with uGUI markers: 33
- Scenes with UI Toolkit: 0
- Prefabs with uGUI markers: 1
- Prefabs with UI Toolkit: 0

### C# files using UnityEngine.UI (24)
- Assets/Editor/Tools/UIMigration/UIMigrationScannerWindow.cs
- Assets/Scripts/Camera/Cinematic/CinematicCameraController.cs
- Assets/Scripts/RegionMap/View/RegionCloudLayer.cs
- Assets/Scripts/RegionMap/View/RegionDetailLayer.cs
- Assets/Scripts/RegionMap/View/RegionExplorer.cs
- Assets/Scripts/RegionMap/View/RegionRingGraphic.cs
- Assets/Scripts/RegionMap/View/RegionWorldSession.cs
- Assets/Scripts/UI/InGameDebugUI.cs
- Assets/Scripts/UI/MenuManager.cs
- Assets/Scripts/UI/ModernUIStyleSystem.cs
- Assets/Scripts/UI/SliderBasedUISystem.cs
- Assets/Scripts/UI/SliderUIElement.cs
- Assets/Scripts/Voyage/VoyageScreens.cs
- Assets/Scripts/Voyage/VoyageUi.cs
- Assets/Tests/EditMode/CinematicCameraControllerTests.cs
- Assets/Tests/EditMode/InGameDebugUITests.cs
- Assets/Tests/EditMode/RegionDetailLayerTests.cs
- Assets/Tests/EditMode/SliderBasedUISystemTests.cs
- Assets/Tests/EditMode/UITestHelper.cs
- Assets/Tests/PlayMode/RegionSeamlessWorldPlayModeTests.cs
- Assets/WeatherMaker/Prefab/Scripts/Clouds/WeatherMakerCloudNoiseGeneratorScript.cs
- Assets/WeatherMaker/Prefab/Scripts/Manager/WeatherMakerConfigurationScript.cs
- Assets/WeatherMaker/Prefab/Scripts/Manager/WeatherMakerLauncherScript.cs
- Assets/WeatherMaker/Prefab/Scripts/Manager/WeatherMakerPlayerControllerScript.cs

### C# files with OnGUI (31)
- Assets/Art/ModernCity/Editor/CityKitMenu.cs
- Assets/Editor/StructureGenerator/Core/StructureGeneratorWindow.cs
- Assets/Editor/Tools/ProBuilderCsg/ProBuilderCsgScannerWindow.cs
- Assets/Editor/Tools/UIMigration/UIMigrationApplyWindow.cs
- Assets/Editor/Tools/UIMigration/UIMigrationRulesDryRunWindow.cs
- Assets/Editor/Tools/UIMigration/UIMigrationScannerWindow.cs
- Assets/Editor/VastCore/DesignerCockpit/VastCoreDesignerCockpitWindow.cs
- Assets/Environments/CoastalWater/CoastalWaterSample.cs
- Assets/Scripts/Core/VastcoreDebugVisualizer.cs
- Assets/Scripts/Editor/HeightmapTerrainGeneratorWindow.cs
- Assets/Scripts/Editor/StructureTagProfileDrawer.cs
- Assets/Scripts/Editor/TerrainAssetBrowser.cs
- Assets/Scripts/Editor/TerrainGenerationWindow.cs
- Assets/Scripts/Editor/TerrainTemplateEditor.cs
- Assets/Scripts/Editor/WorldGen/WorldGenGraphOverlayWindow.cs
- Assets/Scripts/Player/AdvancedPlayerController.cs
- Assets/Scripts/Player/EnhancedGrindSystem.cs
- Assets/Scripts/Player/Movement/EnhancedClimbingSystem.cs
- Assets/Scripts/RegionMap/Editor/RegionEnvironmentPackageMenu.cs
- Assets/Scripts/RegionMap/Editor/RegionRoadEnvironment.cs
- Assets/Scripts/RegionMap/View/RegionAlpineRiverVisit.cs
- Assets/Scripts/RegionMap/View/RegionBuildingWalk.cs
- Assets/Scripts/RegionMap/View/RegionCaveWalk.cs
- Assets/Scripts/RegionMap/View/RegionFootpath.cs
- Assets/Scripts/RegionMap/View/RegionResidentialHydrology.cs
- Assets/Scripts/RegionMap/View/RegionResidentialRain.cs
- Assets/Scripts/Terrain/GPU/GPUPerformanceMonitor.cs
- Assets/Scripts/Utilities/Utils/VastcoreLogger.cs
- Assets/WeatherMaker/Prefab/Editor/WeatherMakerCloudNoiseEditorWindow.cs
- Assets/WeatherMaker/Prefab/Editor/WeatherMakerEditorCommands.cs
- Assets/WeatherMaker/Prefab/Scripts/Manager/WeatherMakerEditorUtility.cs

### C# files referencing TMPro (12)
- Assets/Editor/Tools/UIMigration/UIMigrationScannerWindow.cs
- Assets/Scripts/Core/PerformanceMonitor.cs
- Assets/Scripts/UI/InGameDebugUI.cs
- Assets/Scripts/UI/MenuManager.cs
- Assets/Scripts/UI/Menus/TitleScreenManager.cs
- Assets/Scripts/UI/ModernUIStyleSystem.cs
- Assets/Scripts/UI/SliderBasedUISystem.cs
- Assets/Scripts/UI/SliderUIElement.cs
- Assets/Scripts/UI/TextClickHandler.cs
- Assets/Tests/EditMode/InGameDebugUITests.cs
- Assets/Tests/EditMode/SliderBasedUISystemTests.cs
- Assets/Tests/EditMode/UITestHelper.cs

### C# files referencing UI Toolkit (1)
- Assets/Editor/Tools/UIMigration/UIMigrationScannerWindow.cs

### Scenes with uGUI markers (33)
- Assets/_Scenes/2d/DestructibleTerrain2d.unity
- Assets/_Scenes/2d/MeshBool2d.unity
- Assets/Scenes/MenuScene.unity
- Assets/WeatherMaker/Demo/Scenes/DemoLauncher/DemoLauncherGameScene.unity
- Assets/WeatherMaker/Demo/Scenes/DemoLauncher/DemoLauncherMainMenuScene.unity
- Assets/WeatherMaker/Demo/Scenes/DemoLauncher/DemoLauncherScene.unity
- Assets/WeatherMaker/Demo/Scenes/DemoScene.unity
- Assets/WeatherMaker/Demo/Scenes/DemoScene2D.unity
- Assets/WeatherMaker/Demo/Scenes/DemoScene2DNo3D.unity
- Assets/WeatherMaker/Demo/Scenes/DemoSceneCloudBox.unity
- Assets/WeatherMaker/Demo/Scenes/DemoSceneCloudParticles.unity
- Assets/WeatherMaker/Demo/Scenes/DemoSceneCloudPostProcessing.unity
- Assets/WeatherMaker/Demo/Scenes/DemoSceneCloudPostProcessingCartoon.unity
- Assets/WeatherMaker/Demo/Scenes/DemoSceneFlythrough.unity
- Assets/WeatherMaker/Demo/Scenes/DemoSceneHeightFog.unity
- Assets/WeatherMaker/Demo/Scenes/DemoSceneHorizon.unity
- Assets/WeatherMaker/Demo/Scenes/DemoSceneIndoor.unity
- Assets/WeatherMaker/Demo/Scenes/DemoSceneMirror.unity
- Assets/WeatherMaker/Demo/Scenes/DemoSceneMultipleCameras.unity
- Assets/WeatherMaker/Demo/Scenes/DemoSceneNoPrefab.unity
- Assets/WeatherMaker/Demo/Scenes/DemoSceneNullZones.unity
- Assets/WeatherMaker/Demo/Scenes/DemoSceneOriginOffset.unity
- Assets/WeatherMaker/Demo/Scenes/DemoScenePrecipitationZones.unity
- Assets/WeatherMaker/Demo/Scenes/DemoSceneRollingStorm.unity
- Assets/WeatherMaker/Demo/Scenes/DemoSceneSkyFade.unity
- Assets/WeatherMaker/Demo/Scenes/DemoSceneSoundZones.unity
- Assets/WeatherMaker/Demo/Scenes/DemoSceneVR.unity
- Assets/WeatherMaker/Demo/Scenes/DemoSceneWater.unity
- Assets/WeatherMaker/Demo/Scenes/DemoSceneWeatherApi.unity
- Assets/WeatherMaker/Demo/Scenes/DemoSceneWeatherZones.unity
- Assets/WeatherMaker/Demo/Scenes/DemoSceneWetness.unity
- Assets/WeatherMaker/Prefab/Scenes/WeatherMakerCloudNoiseGeneratorScene.unity
- Assets/WeatherMaker/Prefab/ScriptableRenderPipeline/URP/DemoSceneURP.unity

### Scenes with UI Toolkit (UIDocument) (0)
- None

### Prefabs with uGUI markers (1)
- Assets/WeatherMaker/Prefab/WeatherMakerConfigurationCanvasPrefab.prefab

### Prefabs with UI Toolkit (UIDocument) (0)
- None

## Migration Rules (Draft)
- Canvas + RectTransform -> UIDocument + UXML layout (VisualTreeAsset) + USS for styling
- GraphicRaycaster -> PanelSettings (and Input System UI bindings) for UITK
- EventSystem/StandaloneInputModule -> UITK input via PanelSettings (or Input System package)
  Note: For hybrid approaches, keep EventSystem for remaining uGUI while introducing UIDocument side-by-side.
- TextMeshProUGUI/TMP_InputField -> UITK Label / TextElement / TextField equivalents
- Image/RawImage -> VisualElement with background-image or inline `Image` for UITK (2023.3+)
- Button/Toggle/Slider -> UITK Button/Toggle/Slider; rewrite listeners using UITK callbacks
- IMGUI (OnGUI) overlays -> replace with UITK runtime UI or IMGUIContainer bridge (temporary)

## Suggested Approach
- Start with non-interactive HUD panels to validate UIDocument + PanelSettings
- Introduce a hybrid scene: keep uGUI for menu while new HUD uses UITK
- Migrate TMP-driven text elements last; validate font assets for UITK
- Replace OnGUI-based debug overlays with a UITK Debug Window

## Notes
- This report is generated by a dry-run scanner based on simple token heuristics. Validate findings in Editor before changes.
- Example content (e.g., TextMesh Pro examples) may be excluded depending on the option.
