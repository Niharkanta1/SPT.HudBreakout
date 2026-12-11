using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using System;
using System.IO;
using UnityEngine;

namespace HudBreakout
{
    [BepInPlugin("com.deadwolf.hudbreakout", "HudBreakout", PluginInfo.Version)]
    // Soft, Fika loads first when present (FikaExtractPatch checks for it)
    [BepInDependency(FikaExtractPatch.FikaGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class HudBreakoutPlugin : BasePlugin
    {
        internal static ManualLogSource LogSource;
        internal static string ThemesDir;
        internal static string LocalizationDir;
        internal static string AudioDir;
        internal static HitAudioPlayer HitAudio { get; set; }

        public override void Load()
        {
            LogSource = base.Log;
            var pluginDirectory = Path.GetDirectoryName(typeof(HudBreakoutPlugin).Assembly.Location);
            ThemesDir = Path.Combine(pluginDirectory, "Themes");
            LocalizationDir = Path.Combine(pluginDirectory, "Localization");
            AudioDir = Path.Combine(pluginDirectory, "Audio");
            Config.SaveOnConfigSet = true;
            FontHelper.Load();
            Settings.Bind(Config, ThemesDir, LocalizationDir);

            ClassInjector.RegisterTypeInIl2Cpp<HudBreakoutRuntime>();
            ClassInjector.RegisterTypeInIl2Cpp<HudRoot>();
            ClassInjector.RegisterTypeInIl2Cpp<HitAudioPlayer>();

            var runtimeObject = new GameObject("HudBreakoutHost") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(runtimeObject);
            runtimeObject.AddComponent<HudBreakoutRuntime>();
        }
    }

    internal sealed class HudBreakoutRuntime : MonoBehaviour
    {
        private GameObject _hudRoot;
        private Harmony _harmony;
        private float _nextHudRootCheckTime;

        public HudBreakoutRuntime(IntPtr ptr) : base(ptr) { }

        private void Awake()
        {
            HudBreakoutPlugin.HitAudio = gameObject.AddComponent<HitAudioPlayer>();
            HudBreakoutPlugin.HitAudio.Initialize(HudBreakoutPlugin.AudioDir);
            _harmony = new Harmony("com.deadwolf.hudbreakout");
            _harmony.PatchAll(typeof(HudBreakoutPlugin).Assembly);
            CreateHudRoot();
        }

        private void Update()
        {
            if (Time.unscaledTime < _nextHudRootCheckTime) return;
            _nextHudRootCheckTime = Time.unscaledTime + 2f;

            if (_hudRoot != null && _hudRoot.activeInHierarchy && _hudRoot.GetComponent<HudRoot>() != null) return;

            HudBreakoutPlugin.LogSource.LogWarning("HUD object missing/inactive, recreating");
            if (_hudRoot != null) Destroy(_hudRoot);
            CreateHudRoot();
        }

        private void OnDestroy()
        {
            if (_harmony != null) _harmony.UnpatchSelf();
            if (_hudRoot != null) Destroy(_hudRoot);
            HudBreakoutPlugin.HitAudio = null;
            UiKit.ReleaseOwnedResources();
        }

        private void CreateHudRoot()
        {
            _hudRoot = new GameObject("HudBreakout") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(_hudRoot);
            _hudRoot.AddComponent<HudRoot>();
        }
    }
}
