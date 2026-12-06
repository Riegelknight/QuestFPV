using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
using UnityEngine.XR.OpenXR.Features.MetaQuestSupport;

namespace FPVSim.EditorTools
{
    /// <summary>
    /// One-click project configuration for Quest 3 (URP, OpenXR + Meta features, Android player
    /// settings, materials, scene) and APK build. Also usable in batch mode:
    ///   Unity.exe -batchmode -projectPath . -executeMethod FPVSim.EditorTools.ProjectSetup.BuildFromCommandLine -quit
    /// </summary>
    [InitializeOnLoad]
    public static class ProjectSetup
    {
        const string Root = "Assets/FPVSim";
        const string ResDir = Root + "/Resources/FPV";
        const string SettingsDir = Root + "/Settings";
        const string ScenePath = Root + "/Scenes/Main.unity";
        const string BuildsDir = "Builds";
        const string ApkPrefix = "QuestFPV-";

        /// <summary>Version-stamped APK, e.g. Builds/QuestFPV-fpv3.apk (QuestSaber scheme).</summary>
        static string ApkPath => BuildsDir + "/" + ApkPrefix + PlayerSettings.bundleVersion + ".apk";
        const string MarkerKey = "FPVSim.SetupDone.v1";

        static ProjectSetup()
        {
            if (Application.isBatchMode) return;
            if (!EditorPrefs.GetBool(MarkerKey + "." + Application.dataPath, false))
            {
                EditorApplication.delayCall += () =>
                {
                    if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
                    EditorPrefs.SetBool(MarkerKey + "." + Application.dataPath, true);
                    Debug.Log("[FPV] First open: running FPV > 1. Projekt einrichten");
                    Setup();
                };
            }
        }

        [MenuItem("FPV/1. Projekt einrichten (Quest 3)", priority = 1)]
        public static void Setup()
        {
            try
            {
                EnsureFolders();
                ConfigurePlayer();
                ConfigureUrp();
                CreateMaterials();
                EnsureHandPrefabs();
                ConfigureXR();
                CreateScene();
                AssetDatabase.SaveAssets();
                Debug.Log("[FPV] Setup fertig. Menü FPV > 2. APK bauen (oder Build & Run mit angeschlossener Quest).");
            }
            catch (Exception e)
            {
                Debug.LogError("[FPV] Setup-Fehler: " + e);
            }
        }

        [MenuItem("FPV/2. APK bauen", priority = 2)]
        public static void BuildApk() { Build(false); }

        [MenuItem("FPV/3. Build & Run (Quest per USB)", priority = 3)]
        public static void BuildAndRun() { Build(true); }

        public static void BuildFromCommandLine()
        {
            Setup();
            bool ok = Build(false);
            EditorApplication.Exit(ok ? 0 : 1);
        }

        static bool Build(bool run)
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);
            if (!File.Exists(ScenePath)) CreateScene();
            Directory.CreateDirectory(BuildsDir);

            // Every build gets a new version code, so the APK installs over the previous one
            // (Files app / no developer mode) without uninstalling - and the log header names it.
            int code = Math.Max(1, PlayerSettings.Android.bundleVersionCode) + 1;
            PlayerSettings.Android.bundleVersionCode = code;
            PlayerSettings.bundleVersion = "fpv" + code;
            AssetDatabase.SaveAssets();
            var opts = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = ApkPath,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = run ? BuildOptions.AutoRunPlayer : BuildOptions.None
            };
            EditorUserBuildSettings.buildAppBundle = false;
            RemoveStaleGameActivity();
            var report = BuildPipeline.BuildPlayer(opts);
            bool ok = report.summary.result == BuildResult.Succeeded && File.Exists(ApkPath);
            if (!ok)
            {
                Debug.LogError("[FPV] Build fehlgeschlagen: " + report.summary.result + " (" + report.summary.totalErrors + " Fehler)");
                return false;
            }
            long mb = new FileInfo(ApkPath).Length / (1024 * 1024);
            Debug.Log("[FPV] APK gebaut: " + Path.GetFullPath(ApkPath) + " (" + mb + " MB, versionCode " + code + ")");
            ArchiveOlderApks(ApkPath);
            if (!run && System.Environment.GetEnvironmentVariable("QUESTFPV_NO_PUSH") != "1")
                PushToQuest(Path.GetFullPath(ApkPath));
            else if (!Application.isBatchMode) EditorUtility.RevealInFinder(ApkPath);
            return true;
        }

        /// <summary>
        /// After switching the entry point GameActivity -> Activity, Unity's incremental Gradle
        /// project still contains UnityPlayerGameActivity.java, which no longer compiles (its
        /// GameActivity libraries are gone). Remove the stale copy before building.
        /// </summary>
        static void RemoveStaleGameActivity()
        {
            if ((PlayerSettings.Android.applicationEntry & AndroidApplicationEntry.GameActivity) != 0) return;
            string f = Path.Combine("Library", "Bee", "Android", "Prj", "IL2CPP", "Gradle", "unityLibrary",
                "src", "main", "java", "com", "unity3d", "player", "UnityPlayerGameActivity.java");
            try { if (File.Exists(f)) { File.Delete(f); Debug.Log("[FPV] veraltete UnityPlayerGameActivity.java entfernt"); } }
            catch (Exception e) { Debug.LogWarning("[FPV] " + f + ": " + e.Message); }
        }

        /// <summary>Builds/ holds exactly ONE APK: the newest.</summary>
        static void ArchiveOlderApks(string keep)
        {
            try
            {
                string archive = Path.Combine(BuildsDir, "archive");
                string keepFull = Path.GetFullPath(keep);
                foreach (var f in Directory.GetFiles(BuildsDir, "*.apk"))
                {
                    if (Path.GetFullPath(f) == keepFull) continue;
                    File.Delete(f);   // only the newest APK is kept (the headset copy stays untouched)
                }
            }
            catch (Exception e) { Debug.LogWarning("[FPV] Archivieren alter APKs: " + e.Message); }
        }

        /// <summary>
        /// Copies the APK into the Download folder of a USB-connected Quest over MTP
        /// (Tools/PushApkToQuest.ps1: no ADB, no developer mode, never overwrites anything).
        /// No headset connected is not an error.
        /// </summary>
        /// <summary>Runs the copy script and waits at most 5 min: the output is read asynchronously, so the timeout
        /// really works (a blocking ReadToEnd waited for the script's end, however long it hung).</summary>
        static string RunScript(System.Diagnostics.Process p, out int exit)
        {
            var sb = new System.Text.StringBuilder();
            p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
            p.BeginOutputReadLine();
            if (!p.WaitForExit(5 * 60 * 1000)) { try { p.Kill(); } catch (Exception) { } exit = -1; }
            else { p.WaitForExit(); exit = p.ExitCode; }   // the second wait lets the last output lines arrive
            p.Dispose();
            lock (sb) return sb.ToString();
        }

        static void PushToQuest(string apk)
        {
            string script = Path.GetFullPath("Tools/PushApkToQuest.ps1");
            if (Application.platform != RuntimePlatform.WindowsEditor || !File.Exists(script)) return;
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo("powershell.exe",
                    "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" -ApkPath \"" + apk + "\"")
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = false
                };
                var p = System.Diagnostics.Process.Start(psi);
                if (p == null) return;
                if (Application.isBatchMode)
                {
                    string output = RunScript(p, out int exit);
                    Debug.Log("[FPV] APK auf Quest kopieren (exit " + exit + "):\n" + output);
                }
                else
                {
                    p.OutputDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) Debug.Log(e.Data); };
                    p.BeginOutputReadLine();
                    Debug.Log("[FPV] Kopiere APK im Hintergrund auf die Quest (falls per USB verbunden) ...");
                }
            }
            catch (Exception e) { Debug.LogWarning("[FPV] Push auf Quest übersprungen: " + e.Message); }
        }

        // -------------------------------------------------------------------------------------
        static void EnsureFolders()
        {
            foreach (var d in new[] { Root + "/Resources", ResDir, SettingsDir, Root + "/Scenes" })
            {
                if (AssetDatabase.IsValidFolder(d)) continue;
                var parent = Path.GetDirectoryName(d).Replace('\\', '/');
                AssetDatabase.CreateFolder(parent, Path.GetFileName(d));
            }
        }

        static void ConfigurePlayer()
        {
            var android = NamedBuildTarget.Android;
            PlayerSettings.companyName = "FPVSim";
            PlayerSettings.productName = "FPV Quest Sim";
            if (!PlayerSettings.bundleVersion.StartsWith("fpv"))
                PlayerSettings.bundleVersion = "fpv" + Math.Max(1, PlayerSettings.Android.bundleVersionCode);
            PlayerSettings.SetApplicationIdentifier(android, "com.fpvsim.quest");   // was com.fpvsim.questfpv: that one got stuck as "untrusted" for room data
            PlayerSettings.SetScriptingBackend(android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel34;   // QuestSaber: min = target = 34
            // QuestSaber ships API 34. Unity 6.6 defaults to API 36, which is newer than the
            // Horizon OS runtime the headset actually provides.
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevel34;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.SetMobileMTRendering(android, true);
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            PlayerSettings.SetManagedStrippingLevel(android, ManagedStrippingLevel.Minimal);
            PlayerSettings.stripEngineCode = false;
            PlayerSettings.Android.forceSDCardPermission = false;
            PlayerSettings.Android.forceInternetPermission = false;
            EditorUserBuildSettings.androidBuildSubtarget = MobileTextureSubtarget.ASTC;

            // ---- taken over from QuestSaber (the game that already runs on this headset) ----
            // Classic Activity entry point: proven with this Unity/Meta stack; GameActivity
            // breaks the Quest system keyboard and needs the AppCompat theme.
            PlayerSettings.Android.applicationEntry = AndroidApplicationEntry.Activity;
            PlayerSettings.stereoRenderingPath = StereoRenderingPath.Instancing;
            PlayerSettings.runInBackground = true;
            PlayerSettings.gcIncremental = false;          // no incremental GC slices in the frame
            PlayerSettings.SplashScreen.show = false;       // straight into the app (black OS splash)
            PlayerSettings.SplashScreen.showUnityLogo = false;
            ApplyAppIcon();

            // Input System only (needs an editor restart to apply to the editor itself)
            var ps = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset").FirstOrDefault();
            if (ps != null)
            {
                var so = new SerializedObject(ps);
                var p = so.FindProperty("activeInputHandler");
                if (p != null && p.intValue != 1)
                {
                    p.intValue = 1;
                    so.ApplyModifiedProperties();
                    Debug.LogWarning("[FPV] Active Input Handling auf 'Input System Package (New)' gestellt. Bitte Unity einmal neu starten.");
                }
            }
        }

        static void SetProp(SerializedObject so, string name, object value)
        {
            var p = so.FindProperty(name);
            if (p == null) return;
            switch (value)
            {
                // For enums intValue is the underlying enum value (e.g. MSAA 4 = 4x);
                // enumValueIndex would select the n-th entry and can silently fall back.
                case int i: p.intValue = i; break;
                case bool b: p.boolValue = b; break;
                case float f: p.floatValue = f; break;
            }
        }

        static void ConfigureUrp()
        {
            var asset = GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null)
            {
                string rdPath = SettingsDir + "/URP-Quest-Renderer.asset";
                string aPath = SettingsDir + "/URP-Quest.asset";
                var rd = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rdPath);
                if (rd == null)
                {
                    rd = ScriptableObject.CreateInstance<UniversalRendererData>();
                    AssetDatabase.CreateAsset(rd, rdPath);
                }
                asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(aPath);
                if (asset == null)
                {
                    asset = UniversalRenderPipelineAsset.Create(rd);
                    AssetDatabase.CreateAsset(asset, aPath);
                }
                GraphicsSettings.defaultRenderPipeline = asset;
            }
            EnsureArRendererFeatures(asset);

            // Quest-friendly values on whatever URP asset is active
            var so = new SerializedObject(asset);
            SetProp(so, "m_MSAA", 2);   // 2x MSAA, QuestSaber's Quest 3 value (4x is fill-rate heavy)
            SetProp(so, "m_SupportsHDR", false);
            SetProp(so, "m_RenderScale", 1f);
            SetProp(so, "m_RequireDepthTexture", false);
            SetProp(so, "m_RequireOpaqueTexture", false);
            SetProp(so, "m_MainLightShadowsSupported", true);
            SetProp(so, "m_MainLightShadowmapResolution", 2048);
            SetProp(so, "m_ShadowCascadeCount", 1);
            SetProp(so, "m_ShadowDistance", 40f);
            SetProp(so, "m_SoftShadowsSupported", true);
            SetProp(so, "m_AdditionalLightsRenderingMode", 0);
            SetProp(so, "m_UseSRPBatcher", true);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);

            // all quality levels use the same asset
            int current = QualitySettings.GetQualityLevel();
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = asset;
                QualitySettings.vSyncCount = 0;
            }
            QualitySettings.SetQualityLevel(current, false);
        }

        /// <summary>
        /// Same renderer features as QuestSaber's working MR renderer: AR Foundation's background
        /// and command-buffer support features (needed for the AR camera on URP).
        /// </summary>
        static void EnsureArRendererFeatures(UniversalRenderPipelineAsset asset)
        {
            var aso = new SerializedObject(asset);
            var list = aso.FindProperty("m_RendererDataList");
            if (list == null || !list.isArray) return;
            for (int i = 0; i < list.arraySize; i++)
            {
                var rd = list.GetArrayElementAtIndex(i).objectReferenceValue as UniversalRendererData;
                if (rd == null) continue;
                bool changed = false;
                changed |= AddFeature<UnityEngine.XR.ARFoundation.ARBackgroundRendererFeature>(rd);
                changed |= AddFeature<UnityEngine.XR.ARFoundation.ARCommandBufferSupportRendererFeature>(rd);
                if (changed) { EditorUtility.SetDirty(rd); AssetDatabase.SaveAssets(); Debug.Log("[FPV] AR-Renderer-Features ergänzt: " + rd.name); }
            }
        }

        static bool AddFeature<T>(UniversalRendererData rd) where T : ScriptableRendererFeature
        {
            foreach (var f in rd.rendererFeatures) if (f is T) return false;
            var feature = ScriptableObject.CreateInstance<T>();
            feature.name = typeof(T).Name;
            AssetDatabase.AddObjectToAsset(feature, rd);
            rd.rendererFeatures.Add(feature);
            // keep the serialized id map in sync (Unity's own "Add Renderer Feature" does the same)
            var so = new SerializedObject(rd);
            var map = so.FindProperty("m_RendererFeatureMap");
            if (map != null && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out string _, out long localId))
            {
                map.arraySize++;
                map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            return true;
        }

        // -------------------------------------------------------------------------------------
        /// <summary>Own app icon (Assets/FPVSim/Branding/AppIcon.png) instead of the Unity default, for every platform.</summary>
        static void ApplyAppIcon()
        {
            const string path = "Assets/FPVSim/Branding/AppIcon.png";
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp == null) { Debug.LogWarning("[FPV] App-Icon fehlt: " + path); return; }
            if (imp.textureType != TextureImporterType.Default || imp.mipmapEnabled || imp.textureCompression != TextureImporterCompression.Uncompressed || imp.maxTextureSize != 1024)
            {
                imp.textureType = TextureImporterType.Default;
                imp.mipmapEnabled = false;
                imp.textureCompression = TextureImporterCompression.Uncompressed;
                imp.maxTextureSize = 1024;
                imp.alphaIsTransparency = true;
                imp.SaveAndReimport();
            }
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (icon == null) return;
            PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
            // Android ignores the default icon once its own icon slots exist - they were empty, so the APK kept Unity's
            // icon. The adaptive icon (the only Android kind in Unity 6): the icon as its background, an empty foreground.
            var clear = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/FPVSim/Branding/AppIconForeground.png");
            var android = NamedBuildTarget.Android;
            var adaptive = PlayerSettings.GetPlatformIcons(android, UnityEditor.Android.AndroidPlatformIconKind.Adaptive);
            foreach (var ic in adaptive) ic.SetTextures(icon, clear != null ? clear : icon);
            PlayerSettings.SetPlatformIcons(android, UnityEditor.Android.AndroidPlatformIconKind.Adaptive, adaptive);
        }

        static Material MakeMat(string name, string shaderName, Action<Material> setup = null)
        {
            string path = ResDir + "/" + name + ".mat";
            var shader = Shader.Find(shaderName);
            if (shader == null) { Debug.LogError("[FPV] Shader fehlt: " + shaderName); return null; }
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader) { name = name };
                setup?.Invoke(m);
                AssetDatabase.CreateAsset(m, path);
            }
            else if (m.shader != shader) { m.shader = shader; setup?.Invoke(m); EditorUtility.SetDirty(m); }
            return m;
        }

        /// <summary>
        /// Meta's OpenXR hand meshes (the same hand shape the Quest system shows; bones are named
        /// XRHand_&lt;joint&gt;, exactly the XR Hands joint ids) as Resources prefabs, so the game can
        /// load them at runtime. Built once from the package FBX.
        /// </summary>
        static void EnsureHandPrefabs()
        {
            string dir = Root + "/Resources/QuestHands";
            if (!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder(Root + "/Resources", "QuestHands");
            foreach (var side in new[] { "Left", "Right" })
            {
                string dst = dir + "/" + side + "Hand.prefab";
                if (File.Exists(dst)) continue;
                var fbx = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.meta.xr.sdk.core/Meshes/HandTracking/OpenXR" + side + "Hand.fbx");
                if (fbx == null) { Debug.LogWarning("[FPV] Hand-Modell fehlt: OpenXR" + side + "Hand.fbx"); continue; }
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
                PrefabUtility.SaveAsPrefabAsset(inst, dst);
                UnityEngine.Object.DestroyImmediate(inst);
                Debug.Log("[FPV] Hand-Prefab erstellt: " + dst);
            }
        }

        static void CreateMaterials()
        {
            // TextMeshPro shaders used by UiFactory at runtime. Materials in Resources keep the shaders
            // (and the OUTLINE_ON variant, a shader_feature) in the build.
            MakeMat("TMPWorld", "TextMeshPro/Mobile/Distance Field");
            MakeMat("TMPWorldOutline", "TextMeshPro/Mobile/Distance Field", m => m.EnableKeyword("OUTLINE_ON"));
            MakeMat("TMPOverlay", "TextMeshPro/Mobile/Distance Field Overlay");
            MakeMat("TMPOverlayOutline", "TextMeshPro/Mobile/Distance Field Overlay", m => m.EnableKeyword("OUTLINE_ON"));
            MakeMat("Lit", "Universal Render Pipeline/Simple Lit", m =>
            {
                m.SetColor("_BaseColor", Color.white);
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.2f);
            });
            MakeMat("Unlit", "FPV/Unlit");
            MakeMat("Transparent", "FPV/UnlitTransparent");
            MakeMat("Additive", "FPV/UnlitAdditive");
            MakeMat("Smoke", "FPV/Smoke");
            MakeMat("MRSurface", "FPV/MRSurface");
            MakeMat("UIOverlay", "FPV/UIOverlay");
            MakeMat("XRay", "FPV/XRayOutline");
            MakeMat("Grid", "FPV/Grid");
            MakeMat("Blueprint", "FPV/Blueprint");
            MakeMat("VoxelBlueprint", "FPV/VoxelBlueprint");
            MakeMat("VaporwaveSky", "Skybox/VaporwaveGrid");
            MakeMat("CloudVoidSky", "Skybox/CloudVoid");
            MakeMat("CloudGen", "Hidden/FPV/CloudGen");
            MakeMat("StereoScreen", "FPV/StereoScreen");
            MakeMat("Skybox", "Skybox/Procedural", m =>
            {
                if (m.HasProperty("_SunSize")) m.SetFloat("_SunSize", 0.035f);
                if (m.HasProperty("_AtmosphereThickness")) m.SetFloat("_AtmosphereThickness", 0.9f);
                if (m.HasProperty("_SkyTint")) m.SetColor("_SkyTint", new Color(0.45f, 0.55f, 0.7f));
                if (m.HasProperty("_GroundColor")) m.SetColor("_GroundColor", new Color(0.35f, 0.35f, 0.33f));
                if (m.HasProperty("_Exposure")) m.SetFloat("_Exposure", 1.15f);
            });
            AssetDatabase.SaveAssets();
        }

        // -------------------------------------------------------------------------------------
        static void ConfigureXR()
        {
            EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.settingsKey, out XRGeneralSettingsPerBuildTarget perTarget);
            if (perTarget == null)
            {
                perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                if (!AssetDatabase.IsValidFolder("Assets/XR")) AssetDatabase.CreateFolder("Assets", "XR");
                AssetDatabase.CreateAsset(perTarget, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.settingsKey, perTarget, true);
            }

            foreach (var group in new[] { BuildTargetGroup.Android, BuildTargetGroup.Standalone })
            {
                var gs = perTarget.SettingsForBuildTarget(group);
                if (gs == null)
                {
                    gs = ScriptableObject.CreateInstance<XRGeneralSettings>();
                    gs.name = group + " Settings";
                    var mgr = ScriptableObject.CreateInstance<XRManagerSettings>();
                    mgr.name = group + " Providers";
                    gs.Manager = mgr;
                    AssetDatabase.AddObjectToAsset(gs, perTarget);
                    AssetDatabase.AddObjectToAsset(mgr, perTarget);
                    perTarget.SetSettingsForBuildTarget(group, gs);
                }
                if (gs.Manager == null)
                {
                    var mgr = ScriptableObject.CreateInstance<XRManagerSettings>();
                    mgr.name = group + " Providers";
                    AssetDatabase.AddObjectToAsset(mgr, perTarget);
                    gs.Manager = mgr;
                }
                gs.InitManagerOnStart = true;
                bool has = gs.Manager.activeLoaders.Any(l => l != null && l.GetType().FullName == "UnityEngine.XR.OpenXR.OpenXRLoader");
                if (!has) XRPackageMetadataStore.AssignLoader(gs.Manager, "UnityEngine.XR.OpenXR.OpenXRLoader", group);
                EditorUtility.SetDirty(gs);
            }
            EditorUtility.SetDirty(perTarget);
            AssetDatabase.SaveAssets();

            ConfigureOpenXRFeatures(BuildTargetGroup.Android);
            ConfigureOpenXRFeatures(BuildTargetGroup.Standalone);
        }

        static readonly string[] WantedFeatures =
        {
            "MetaQuestFeature",                       // Meta Quest Support
            "OculusTouchControllerProfile",
            "MetaQuestTouchPlusControllerProfile",
            "MetaQuestTouchProControllerProfile",
            "ARSessionFeature",                       // Meta Quest: Session
            "ARCameraFeature",                        // Meta Quest: Camera (Passthrough)
            "MetaXRFeature",                          // Meta XR Core SDK (picks ONE OpenXR loader)
            // no planes / bounding boxes: the stored room scan is blocked for sideloaded apps
            "ARRaycastFeature",                       // live environment raycast (checks the depth image, fallback)
            "AROcclusionFeature",                     // Meta Quest: Occlusion = the depth image (room scan), hands removed
            "DisplayUtilitiesFeature",                // refresh rate
            "OpenXRCompositionLayersFeature",         // REQUIRED for passthrough: Meta's camera subsystem draws
                                                      // passthrough as a composition layer (QuestSaber has it on)
            "HandTracking",                           // XR Hands joints: "excavator" hand control
            "MetaHandTrackingAim",                    // left-hand system menu gesture -> opens our menu
            // FoveatedRenderingFeature: deliberately OFF (QuestSaber runs without it; suspected
            // in the "loading dots" start hang of fpv10)
        };

        static void ConfigureOpenXRFeatures(BuildTargetGroup group)
        {
            var settings = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
            if (settings == null) { Debug.LogWarning("[FPV] Keine OpenXR-Settings für " + group + " (Projekt neu öffnen und Setup erneut ausführen)."); return; }
            if (group == BuildTargetGroup.Android)
                settings.renderMode = OpenXRSettings.RenderMode.SinglePassInstanced;
            var enabled = new System.Collections.Generic.List<string>();
            foreach (var f in settings.GetFeatures())
            {
                if (f == null) continue;
                string n = f.GetType().Name;
                bool want = WantedFeatures.Contains(n);
                // on PC (Quest Link) only the controller profiles are needed
                if (group == BuildTargetGroup.Standalone)
                    want = n.Contains("ControllerProfile");
                if (want && !f.enabled) { f.enabled = true; EditorUtility.SetDirty(f); }
                if ((n == "FoveatedRenderingFeature" || n == "ARMeshFeature" || n == "BoundaryVisibilityFeature" || n == "ARPlaneFeature" || n == "ARBoundingBoxFeature") && f.enabled)
                { f.enabled = false; EditorUtility.SetDirty(f); }
                if (f.enabled) enabled.Add(n);
            }
            if (group == BuildTargetGroup.Android) ConfigureQuestOpenXR(settings);
            EditorUtility.SetDirty(settings);
            Debug.Log("[FPV] OpenXR " + group + " Features aktiv: " + string.Join(", ", enabled));
        }

        /// <summary>
        /// Quest 3 specific OpenXR tuning. Most of it is ported from QuestSaber:
        ///  - only Quest 3 / 3S are target devices (Quest 1 has no passthrough, Quest Pro would
        ///    make Android require eye tracking, which Quest 3 does not have),
        ///  - fixed foveation instead of eye-tracked foveation (Quest 3 has no eye tracking),
        ///  - symmetric projection + multiview render regions + memoryless MSAA buffers,
        ///  - input-polling latency priority (FPV sticks feel one frame fresher).
        /// </summary>
        static void ConfigureQuestOpenXR(OpenXRSettings settings)
        {
            settings.latencyOptimization = OpenXRSettings.LatencyOptimization.PrioritizeInputPolling;
            settings.symmetricProjection = true;
            // NO depth submission: the FPV view scales the rig (drone-sized eyes), so the submitted
            // depth does not match real metres and the compositor's reprojection cut objects in half
            // (fpv19/20 "half objects flickering")
            settings.depthSubmissionMode = OpenXRSettings.DepthSubmissionMode.None;
            settings.optimizeBufferDiscards = true;
            settings.multiviewRenderRegionsOptimizationMode =
                OpenXRSettings.MultiviewRenderRegionsOptimizationMode.FinalPass;

            var foveated = settings.GetFeature<FoveatedRenderingFeature>();
            if (foveated != null)
            {
                var so = new SerializedObject(foveated);
                var p = so.FindProperty("useEyeTracking");
                if (p != null && p.boolValue)
                {
                    p.boolValue = false;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(foveated);
                }
            }

            var quest = settings.GetFeature<MetaQuestFeature>();
            if (quest != null)
            {
                var so = new SerializedObject(quest);
                var devices = so.FindProperty("targetDevices");
                if (devices != null && devices.isArray)
                {
                    for (int i = 0; i < devices.arraySize; i++)
                    {
                        var e = devices.GetArrayElementAtIndex(i);
                        var name = e.FindPropertyRelative("manifestName");
                        var on = e.FindPropertyRelative("enabled");
                        if (name == null || on == null) continue;
                        // "eureka" is Quest 3, "quest3s" is Quest 3S.
                        on.boolValue = name.stringValue == "eureka" || name.stringValue == "quest3s";
                    }
                }
                // MetaQuestFeature.ApplySettingsOverride() overwrites the OpenXR settings at
                // build/start with its own copies, so the performance switch must live here too.
                var sym = so.FindProperty("m_symmetricProjection");
                if (sym != null) sym.boolValue = true;
                var mvr = so.FindProperty("m_multiviewRenderRegionsOptimizationMode");
                if (mvr != null) mvr.intValue = 1;   // FinalPass
                var discards = so.FindProperty("m_optimizeBufferDiscards");
                if (discards != null) discards.boolValue = true;
                // fully offline: the game never needs the network
                var net = so.FindProperty("forceRemoveInternetPermission");
                if (net != null) net.boolValue = true;
                var late = so.FindProperty("lateLatchingMode");
                if (late != null) late.boolValue = true; // head late latching (QuestSaber value)
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(quest);
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[FPV] Quest OpenXR: fixed foveation, symmetric projection, multiview final pass, input-latency priority");
        }

        // -------------------------------------------------------------------------------------
        static void CreateScene()
        {
            if (!File.Exists(ScenePath))
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var go = new GameObject("FPV Game");
                go.AddComponent<FpvGame>();
                EditorSceneManager.SaveScene(scene, ScenePath);
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            if (!Application.isBatchMode && SceneManager.GetActiveScene().path != ScenePath)
                EditorSceneManager.OpenScene(ScenePath);
        }
    }
}
