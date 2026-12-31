using Comfort.Common;
using EFT;
using System;
using UnityEngine;
using UnityEngine.UI;

namespace HudBreakout
{
    internal class HudRoot : MonoBehaviour
    {
        public HudRoot(IntPtr ptr) : base(ptr) { }

        public static Player MainPlayer { get; private set; }
        public static RectTransform Canvas { get; private set; }
        public static bool IsInventoryOpen { get; private set; }
        public static bool IsExtracted { get; private set; }

        private const float EscapeMenuDelay = 0.5f; // longest wait for the cursor after Esc

        private CanvasGroup _group;
        private CanvasGroup _contentGroup;
        private RectTransform _content;
        private Theme _theme;
        private GridView _grid;
        private VitalsView _vitals;
        private EffectsView _effects;
        private EquipmentView _equipment;
        private MovementView _movement;
        private CombatView _combat;
        private KillFeedView _killFeed;
        private ScalePivot[] _pivots;

        private string _builtTheme;
        private string _builtLanguage;
        private string _profileId;
        private float _previewUntil;
        private bool _previewDone;
        private bool _wasInRaid;
        private bool _audioInRaid;
        private bool _escapeMenu;
        private float _escapePressedAt = float.NegativeInfinity;

        internal static void SetInventoryOpen(bool open) => IsInventoryOpen = open;
        internal static void SetExtracted() => IsExtracted = true;

        private void Awake()
        {
            try
            {
                var canvas = gameObject.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 50;

                var scaler = gameObject.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920, 1080);
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
                // Height only, so ultrawide doesn't enlarge the HUD (0.5 blended in the width)
                scaler.matchWidthOrHeight = 1f;

                _group = gameObject.AddComponent<CanvasGroup>();
                _group.blocksRaycasts = false;
                _group.interactable = false;
                Canvas = (RectTransform)transform;

                _grid = new GridView(transform);
                Rebuild();
                HudBreakoutPlugin.LogSource.LogInfo("HUD ready");
            }
            catch (Exception ex)
            {
                HudBreakoutPlugin.LogSource.LogError("HUD build failed: " + ex);
                enabled = false;
            }
        }

        private void Rebuild()
        {
            _builtTheme = Settings.ThemeName.Value;
            _builtLanguage = Settings.Language.Value;
            Unsubscribe();
            _previewDone = false;

            if (_content)
            {
                // Destroy() is deferred, so hide the old one now or it flashes over the new HUD
                _content.gameObject.SetActive(false);
                Destroy(_content.gameObject);
            }

            _theme?.Dispose();
            _theme = Theme.Load(HudBreakoutPlugin.ThemesDir, _builtTheme);
            UiKit.CurrentTheme = _theme;

            _content = UiKit.CreateNode(transform, "Content", Vector2.zero, new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero);
            UiKit.StretchToFillParent(_content);
            _contentGroup = _content.gameObject.AddComponent<CanvasGroup>();
            _contentGroup.blocksRaycasts = false;
            _contentGroup.interactable = false;

            _vitals = new VitalsView(_content, _theme);
            _effects = new EffectsView(_content, _theme);
            _equipment = new EquipmentView(_content, _theme);
            _movement = new MovementView(_content, _theme);
            _combat = new CombatView(_content, _theme);
            _killFeed = new KillFeedView(_content, _theme);
            _pivots = new[]
            {
                new ScalePivot(_vitals.Root, _vitals.ThemeScale),
                new ScalePivot(_effects.Root, _effects.ThemeScale),
                new ScalePivot(_equipment.Root, _equipment.ThemeScale),
                new ScalePivot(_movement.Root, _movement.ThemeScale)
            };

            HudEvents.DamageTaken += OnDamageTaken;
            HudEvents.HitDealt += OnHitDealt;
            HudEvents.Kill += _killFeed.OnKill;

            _profileId = null;
            HudBreakoutPlugin.LogSource.LogInfo("theme: " + _builtTheme);
        }

        private void Unsubscribe()
        {
            HudEvents.DamageTaken -= OnDamageTaken;
            HudEvents.HitDealt -= OnHitDealt;
            if (_killFeed != null) HudEvents.Kill -= _killFeed.OnKill;
        }

        private void OnDestroy()
        {
            Unsubscribe();
            _theme?.Dispose();
            IsInventoryOpen = false;
            IsExtracted = false;
            if (Canvas == transform)
            {
                MainPlayer = null;
                Canvas = null;
            }
        }

        private void OnDamageTaken(DamageTakenEvent e)
        {
            _vitals.OnDamage(e);
            _combat.OnDamageTaken(e);
        }

        private void OnHitDealt(HitEvent e)
        {
            _combat.OnHit(e);
            HudBreakoutPlugin.HitAudio?.OnHit(e);
        }

        private void Update()
        {
            if (Settings.Language.Value != _builtLanguage)
            {
                TextLocalization.SetLanguage(Settings.Language.Value);
                Rebuild();
            }

            if (Settings.ReloadKey.Value.IsDown() || Settings.ThemeName.Value != _builtTheme)
                Rebuild();

            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            MainPlayer = FindMainPlayer(world);
            var inRaid = IsInRaid(world, MainPlayer);
            if (inRaid != _audioInRaid)
            {
                _audioInRaid = inRaid;
                HudBreakoutPlugin.HitAudio?.ReloadClips();
            }
            if (!inRaid) IsExtracted = false;
            // Fika keeps the raid running while dead or extracted (until its extract key), so hide the HUD then too
            inRaid = inRaid && !IsExtracted && MainPlayer.HealthController.IsAlive;

            if (Settings.PreviewKey.Value.IsDown())
            {
                if (inRaid)
                {
                    _previewUntil = Time.unscaledTime + 5f;
                    _previewDone = false;
                }
                else
                {
                    HudBreakoutPlugin.HitAudio?.PlayPreview();
                }
            }

            TrackEscapeMenu();

            var preview = inRaid && Time.unscaledTime < _previewUntil;
            var rootAlpha = inRaid && !_escapeMenu ? 1f : 0f;
            if (!Mathf.Approximately(_group.alpha, rootAlpha)) _group.alpha = rootAlpha;
            var contentAlpha = inRaid && Settings.ShowAllHud.Value && !_escapeMenu
                ? (IsInventoryOpen ? 0.2f : Settings.Opacity.Value)
                : 0f;
            if (!Mathf.Approximately(_contentGroup.alpha, contentAlpha)) _contentGroup.alpha = contentAlpha;
            _grid.Update(Settings.EnableGrid.Value);

            if (!inRaid)
            {
                IsInventoryOpen = false;
                _escapeMenu = false;
                _escapePressedAt = float.NegativeInfinity;
                if (_wasInRaid)
                {
                    ResetAll();
                    _profileId = null;
                }
                _wasInRaid = false;
                return;
            }

            // profile ids can repeat between raids, so always reset on entry
            if (!_wasInRaid || _profileId != MainPlayer.ProfileId)
            {
                _profileId = MainPlayer.ProfileId;
                ResetAll();
            }
            _wasInRaid = true;

            var scale = Settings.Scale.Value;
            Place(_vitals.Root, _vitals.ThemeShow, Settings.ShowVitals.Value, preview);
            Place(_effects.Root, _effects.ThemeShow, Settings.ShowEffects.Value, preview);
            Place(_equipment.Root, _equipment.ThemeShow, Settings.ShowEquipment.Value, preview);
            Place(_movement.Root, _movement.ThemeShow, Settings.ShowMovement.Value, preview);
            Place(_killFeed.Root, _killFeed.ThemeShow, Settings.ShowKillFeed.Value, preview);
            SetActive(_combat.Root.gameObject, true);

            var dt = Time.unscaledDeltaTime;
            if (preview)
            {
                if (!_previewDone)
                {
                    _vitals.Preview();
                    _effects.Preview();
                    _equipment.Preview();
                    _movement.Preview();
                    _combat.Preview();
                    _killFeed.Preview();
                    HudBreakoutPlugin.HitAudio?.PlayPreview();
                    _previewDone = true;
                }
            }
            else
            {
                if (_vitals.Root.gameObject.activeSelf) _vitals.Update(MainPlayer, dt);
                if (_effects.Root.gameObject.activeSelf) _effects.Update(MainPlayer);
                if (_equipment.Root.gameObject.activeSelf) _equipment.Update(MainPlayer);
                if (_movement.Root.gameObject.activeSelf) _movement.Update(MainPlayer, dt);
            }

            // After the views have laid themselves out
            foreach (var pivot in _pivots)
                pivot.Update(scale);
            ScalePivot.Separate(_pivots);
            SetScale(_killFeed.Root, _killFeed.ThemeScale * scale);
            SetScale(_combat.Root, scale);

            _combat.Update(dt);
            _killFeed.Update(dt);
        }

        // The pause menu has no event we can hook, so watch the cursor:
        // Esc and then a cursor means it opened, cursor going away again means it closed.
        // Esc alone proves nothing, other mods use it too (closing a map) and the cursor never shows
        private void TrackEscapeMenu()
        {
            if (Input.GetKeyDown(KeyCode.Escape) && !IsInventoryOpen && !Cursor.visible)
                _escapePressedAt = Time.unscaledTime;

            if (!Cursor.visible)
            {
                _escapeMenu = false;
                return;
            }

            if (!IsInventoryOpen && Time.unscaledTime - _escapePressedAt < EscapeMenuDelay)
                _escapeMenu = true;
        }

        private static Player FindMainPlayer(GameWorld world)
        {
            if (world == null) return null;
            if (world.MainPlayer != null) return world.MainPlayer;

            var alive = world.AllAlivePlayersList;
            if (alive == null) return null;
            foreach (var p in alive)
                if (p != null && p.IsYourPlayer) return p;
            return null;
        }

        private void ResetAll()
        {
            _vitals.Reset();
            _combat.Reset();
            _equipment.Reset();
            _killFeed.Reset();
        }

        private static void Place(RectTransform root, bool themeShow, bool settingOn, bool preview)
        {
            SetActive(root.gameObject, preview || (themeShow && settingOn));
        }

        private static void SetScale(RectTransform rt, float scale)
        {
            var s = Vector3.one * scale;
            if (rt.localScale != s) rt.localScale = s;
        }

        private static void SetActive(GameObject go, bool active)
        {
            if (go.activeSelf != active) go.SetActive(active);
        }

        private static bool IsInRaid(GameWorld world, Player p)
        {
            if (world == null || p == null || !p.IsYourPlayer || p.HealthController == null)
                return false;
            if (string.Equals(world.LocationId, "hideout", StringComparison.OrdinalIgnoreCase))
                return false;
            // trader visits are a full game with a local player, and their world can outlive the visit in the menu
            if (p.TryCast<NarratePlayer>() != null)
                return false;

            // player and world exist during the loading screen, so wait for the game to really start
            var game = Singleton<AbstractGame>.Instantiated ? Singleton<AbstractGame>.Instance : null;
            return game != null && game.Status == GameStatus.Started
                && game.TryCast<NarrateGame>() == null && game.TryCast<HideoutGame>() == null;
        }
    }
}