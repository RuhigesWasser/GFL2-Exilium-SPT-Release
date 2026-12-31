using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.MainMenu
{
    internal static class BridgeMusicFallback
    {
        private const BindingFlags PubStatic = BindingFlags.Public | BindingFlags.Static;
        private const BindingFlags PubInst = BindingFlags.Public | BindingFlags.Instance;

        private static Type _api;
        private static PropertyInfo _readyProp;
        private static MethodInfo _getAlbums;
        private static MethodInfo _getState;
        private static MethodInfo _selectTrack;
        private static MethodInfo _resetTrack;
        private static MethodInfo _setPlayMode;
        private static MethodInfo _cyclePlayMode;
        private static MethodInfo _togglePlaylistTrack;
        private static MethodInfo _setPlaylistAlbum;
        private static MethodInfo _clearPlaylist;
        private static MethodInfo _nextTrack;
        private static MethodInfo _previousTrack;
        private static float _nextProbe;

        internal static string PlayMode { get; private set; } = "single";
        internal static int PlaylistCount { get; private set; }
        internal static int[] PlaylistIds { get; private set; } = Array.Empty<int>();
        internal static bool SupportsPlaylist => _cyclePlayMode != null && _togglePlaylistTrack != null;

        internal sealed class TrackEntry
        {
            public int AudioId;
            public int Order;
            public int Slot;
            public string Title;
            public double Length;
            public bool Available;
        }

        internal sealed class AlbumEntry
        {
            public int CdId;
            public string Title;
            public string CoverKey;
            public int MinOrder;
            public List<TrackEntry> Tracks = new List<TrackEntry>();
        }

        private static MethodInfo _getAlbumArt;
        internal static int PlayingId { get; private set; }
        internal static double Seconds { get; private set; }
        internal static double Length { get; private set; }

        internal static Sprite BorrowArtwork(string key)
        {
            if (!Ready || string.IsNullOrEmpty(key)) return null;
            try { return _getAlbumArt?.Invoke(null, new object[] { key }) as Sprite; }
            catch { return null; }
        }

        private static bool EnsureResolved()
        {
            if (_api != null) return true;
            if (Time.unscaledTime < _nextProbe) return false;
            _nextProbe = Time.unscaledTime + 1.0f;

            try
            {
                _api = Type.GetType("Gfl2.ElmoAudio.ElmoMusicApi, Gfl2ElmoAudio", false);
                if (_api == null)
                {
                    foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        var t = asm.GetType("Gfl2.ElmoAudio.ElmoMusicApi", false);
                        if (t != null) { _api = t; break; }
                    }
                }
                if (_api == null) return false;
                _readyProp = _api.GetProperty("Ready", PubStatic);
                _getAlbums = _api.GetMethod("GetAlbums", PubStatic);
                _getState = _api.GetMethod("GetState", PubStatic);
                _selectTrack = _api.GetMethod("SelectTrack", PubStatic);
                _resetTrack = _api.GetMethod("ResetTrack", PubStatic);
                _setPlayMode = _api.GetMethod("SetPlayMode", PubStatic);
                _cyclePlayMode = _api.GetMethod("CyclePlayMode", PubStatic);
                _togglePlaylistTrack = _api.GetMethod("TogglePlaylistTrack", PubStatic);
                _setPlaylistAlbum = _api.GetMethod("SetPlaylistAlbum", PubStatic);
                _clearPlaylist = _api.GetMethod("ClearPlaylist", PubStatic);
                _nextTrack = _api.GetMethod("NextTrack", PubStatic);
                _previousTrack = _api.GetMethod("PreviousTrack", PubStatic);
                // A partially loaded provider must not become ready on the next cached lookup.
                if (_readyProp == null || _getAlbums == null || _getState == null || _selectTrack == null)
                {
                    _api = null;
                    return false;
                }
                // Older audio builds expose the catalog without the optional cover API.
                _getAlbumArt = _api.GetMethod("GetAlbumArt", PubStatic, null, new[] { typeof(string) }, null);
                return true;
            }
            catch
            {
                _api = null;
                return false;
            }
        }

        internal static bool Ready
        {
            get
            {
                if (!EnsureResolved()) return false;
                try { return _readyProp.GetValue(null) is bool ok && ok; }
                catch { return false; }
            }
        }

        internal static bool TryReadState(out int selectedId, out string selectedTitle, out bool playing, out bool muted)
        {
            selectedId = 0;
            selectedTitle = null;
            playing = false;
            muted = false;
            PlayMode = "single";
            PlaylistCount = 0;
            PlaylistIds = Array.Empty<int>();
            PlayingId = 0;
            Length = Seconds = 0;
            if (!Ready) return false;
            try
            {
                object st = _getState.Invoke(null, new object[] { "bridge" });
                if (st == null) return false;
                var t = st.GetType();
                if (t.GetField("SelectedId", PubInst)?.GetValue(st) is int sid) selectedId = sid;
                selectedTitle = t.GetField("SelectedTitle", PubInst)?.GetValue(st) as string;
                if (t.GetField("Playing", PubInst)?.GetValue(st) is bool pl) playing = pl;
                if (t.GetField("Muted", PubInst)?.GetValue(st) is bool mu) muted = mu;
                if (t.GetField("PlayMode", PubInst)?.GetValue(st) is string pm && !string.IsNullOrEmpty(pm)) PlayMode = pm;
                if (t.GetField("PlaylistIds", PubInst)?.GetValue(st) is int[] pids)
                {
                    PlaylistIds = pids;
                    PlaylistCount = pids.Length;
                }
                else if (t.GetField("PlaylistCount", PubInst)?.GetValue(st) is int pc) PlaylistCount = pc;
                PlayingId = t.GetField("PlayingId", PubInst)?.GetValue(st) is int pid ? pid : selectedId;
                if (t.GetField("Seconds", PubInst)?.GetValue(st) is double sec) Seconds = sec;
                if (t.GetField("Length", PubInst)?.GetValue(st) is double len) Length = len;
                return true;
            }
            catch { return false; }
        }

        internal static List<AlbumEntry> ReadAlbums()
        {
            var result = new List<AlbumEntry>();
            if (!Ready) return result;
            try
            {
                var rawAlbums = _getAlbums.Invoke(null, new object[] { "bridge" }) as Array;
                if (rawAlbums == null) return result;
                for (int i = 0; i < rawAlbums.Length; i++)
                {
                    object a = rawAlbums.GetValue(i);
                    if (a == null) continue;
                    var at = a.GetType();
                    int cdId = at.GetField("CdId", PubInst)?.GetValue(a) is int cid ? cid : i;
                    string aTitle = at.GetField("Title", PubInst)?.GetValue(a) as string ?? (ExiliumLanguage.Choice("唱片 ","Album ") + (i + 1));
                    var rawTracks = at.GetField("Tracks", PubInst)?.GetValue(a) as Array;
                    if (rawTracks == null || rawTracks.Length == 0) continue;

                    var album = new AlbumEntry { CdId = cdId, Title = aTitle, MinOrder = int.MaxValue };
                    album.CoverKey = at.GetField("CoverKey", PubInst)?.GetValue(a) as string;
                    for (int j = 0; j < rawTracks.Length; j++)
                    {
                        object r = rawTracks.GetValue(j);
                        if (r == null) continue;
                        var rt = r.GetType();
                        bool avail = rt.GetField("Available", PubInst)?.GetValue(r) is bool av && av;
                        if (!avail) continue;
                        int aid = rt.GetField("AudioId", PubInst)?.GetValue(r) is int id ? id : 0;
                        int ord = rt.GetField("Order", PubInst)?.GetValue(r) is int o ? o : j;
                        int slot = rt.GetField("Slot", PubInst)?.GetValue(r) is int sl ? sl : j;
                        string rTitle = rt.GetField("Title", PubInst)?.GetValue(r) as string ?? ("#" + aid);
                        double len = rt.GetField("Length", PubInst)?.GetValue(r) is double l ? l : 0d;
                        if (ord < album.MinOrder) album.MinOrder = ord;
                        album.Tracks.Add(new TrackEntry
                        {
                            AudioId = aid,
                            Order = ord,
                            Slot = slot,
                            Title = rTitle,
                            Length = len,
                            Available = true
                        });
                    }
                    if (album.Tracks.Count > 0)
                    {
                        album.Tracks.Sort((x, y) => x.Slot.CompareTo(y.Slot));
                        result.Add(album);
                    }
                }
                result.Sort((x, y) =>
                {
                    int c = x.MinOrder.CompareTo(y.MinOrder);
                    return c != 0 ? c : x.CdId.CompareTo(y.CdId);
                });
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("[Bridge] Music catalog read failed: " + ex.Message);
            }
            return result;
        }

        internal static bool SelectTrack(int audioId)
        {
            if (!Ready) return false;
            try { return _selectTrack.Invoke(null, new object[] { "bridge", audioId }) is bool ok && ok; }
            catch { return false; }
        }

        internal static bool ResetTrack()
        {
            if (!Ready || _resetTrack == null) return false;
            try { return _resetTrack.Invoke(null, new object[] { "bridge" }) is bool ok && ok; }
            catch { return false; }
        }

        internal static bool SetPlayMode(string mode)
        {
            if (!Ready || _setPlayMode == null) return false;
            try { return _setPlayMode.Invoke(null, new object[] { "bridge", mode }) is bool ok && ok; }
            catch { return false; }
        }

        internal static string CyclePlayMode()
        {
            if (!Ready || _cyclePlayMode == null) return PlayMode;
            try { return _cyclePlayMode.Invoke(null, new object[] { "bridge" }) as string ?? PlayMode; }
            catch { return PlayMode; }
        }

        internal static bool TogglePlaylistTrack(int audioId)
        {
            if (!Ready || _togglePlaylistTrack == null) return false;
            try { return _togglePlaylistTrack.Invoke(null, new object[] { "bridge", audioId }) is bool ok && ok; }
            catch { return false; }
        }

        internal static bool SetPlaylistAlbum(int cdId, bool include)
        {
            if (!Ready || _setPlaylistAlbum == null) return false;
            try { return _setPlaylistAlbum.Invoke(null, new object[] { "bridge", cdId, include }) is bool ok && ok; }
            catch { return false; }
        }

        internal static bool ClearPlaylist()
        {
            if (!Ready || _clearPlaylist == null) return false;
            try { return _clearPlaylist.Invoke(null, new object[] { "bridge" }) is bool ok && ok; }
            catch { return false; }
        }

        internal static bool NextTrack()
        {
            if (!Ready || _nextTrack == null) return false;
            try { return _nextTrack.Invoke(null, new object[] { "bridge" }) is bool ok && ok; }
            catch { return false; }
        }

        internal static bool PreviousTrack()
        {
            if (!Ready || _previousTrack == null) return false;
            try { return _previousTrack.Invoke(null, new object[] { "bridge" }) is bool ok && ok; }
            catch { return false; }
        }
    }

    internal sealed partial class SchemeADeckHud
    {
        private GameObject _musicModal;
        private ScrollRect _musicAlbumScroll;
        private ScrollRect _musicTrackScroll;
        private RectTransform _musicAlbumList;
        private RectTransform _musicTrackList;
        private RectTransform _musicAlbumThumb;
        private RectTransform _musicTrackThumb;
        private TextMeshProUGUI _musicNowLabel;
        private TextMeshProUGUI _musicModeLabel;
        private TextMeshProUGUI _musicPlaylistTabLabel;
        private TextMeshProUGUI _musicClearLabel;
        private BridgeChartGraphic _musicModePlate;
        private BridgeChartGraphic _musicPlaylistTabPlate;
        private BridgeChartGraphic _musicClearPlate;
        private Button _musicClearButton;
        private List<BridgeMusicFallback.AlbumEntry> _musicAlbums = new List<BridgeMusicFallback.AlbumEntry>();
        private readonly HashSet<int> _musicPlaylistSet = new HashSet<int>();
        private int _musicSelectedAlbumIdx;
        private bool _musicPlaylistView;
        private int _musicLastShownId = -1;
        private string _musicLastShownMode;
        private int _musicLastShownPlaylistCount = -1;
        private const int MusicNativeOff = 91000000;
        // The header rule is at y=137. Both lists have eight complete rows.
        private const float MusicDeckWidth = 1120f, MusicDeckHeight = 604f;
        private const float AlbumLeft = 325f, AlbumWidth = 302f;
        private const float MusicListTop = 154f;
        private const float MusicRowHeight = 44f;
        private const float MusicRowGap = 8f;
        private const float MusicListHeight = 8 * MusicRowHeight + 7 * MusicRowGap + 2 * MusicListInset;
        private const int MusicListInset = 6;

        private bool MusicModalOpen => _musicModal != null && _musicModal.activeSelf;

        private void CloseMusicModal()
        {
            if (_musicModal != null) _musicModal.SetActive(false);
        }

        private static void ConfigureScrollListButton(GameObject row, Image rowImg, bool emphasized, Action onClick)
        {
            var btn = row.AddComponent<Button>();
            btn.targetGraphic = rowImg;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            var colors = btn.colors;
            colors.normalColor = emphasized ? Color.white : new Color(.92f, .96f, 1f, .95f);
            colors.highlightedColor = Color.white;
            colors.pressedColor = new Color(.78f, .94f, 1f, 1f);
            colors.selectedColor = colors.normalColor;
            colors.fadeDuration = .06f;
            btn.colors = colors;
            btn.onClick.AddListener((UnityEngine.Events.UnityAction)onClick);
        }

        private void AddMusicRowActionButton(Transform row, string name, float x, float y, float w, float h, string symbol, bool active, bool partial, Action onClick)
        {
            Color face = active
                ? new Color(.24f, .18f, .05f, .92f)
                : partial ? new Color(.07f, .21f, .27f, .88f) : new Color(.04f, .12f, .17f, .78f);
            Color edge = active ? AmberInk : partial ? LightInk : Thin;
            var plate = Surface(name, row, BridgeChartGraphic.Form.Row, x, y, w, h, face, edge, Color.clear, 5f);
            BindChart(plate, onClick);
            var lbl = Ink(plate.transform, "Symbol", symbol, 0f, 0f, w, h, 14f, active ? AmberInk : partial ? LightInk : EtchedInk, TextAlignmentOptions.Center, true);
            ExiliumLanguage.MenuFace(lbl);
        }

        private void BuildMusicControlBar(RectTransform panel, float deckWidth)
        {
            bool demoDeck = deckWidth >= 1000f;
            float y = demoDeck ? 88f : 92f;
            float h = demoDeck ? 34f : 32f;
            float prevX = demoDeck ? 612f : 420f;
            float modeX = prevX + 48f;
            float modeW = demoDeck ? 142f : 134f;
            float nextX = modeX + modeW + 6f;
            float plX = nextX + 52f;
            float plW = demoDeck ? 152f : 146f;
            float clrX = plX + plW + 6f;
            float clrW = demoDeck ? 76f : 72f;

            var prevPlate = Surface("Btn_PrevMusic", panel, BridgeChartGraphic.Form.Row, prevX, y, 42f, h,
                new Color(.05f, .15f, .21f, .86f), Thin, Color.clear, 6f);
            BindChart(prevPlate, () =>
            {
                if (!BridgeMusicFallback.Ready) return;
                PortCue("SubChip_Music", true);
                if (BridgeMusicFallback.PreviousTrack())
                {
                    RefreshMusicModalContents(autoLocateSelectedAlbum: !_musicPlaylistView, resetTrackScroll: false);
                    _musicNextPoll = 0f;
                    SyncTrack();
                }
            });
            var prevLbl = Ink(prevPlate.transform, "Lbl", "◀", 0f, 0f, 42f, h, 14f, LightInk, TextAlignmentOptions.Center, true);
            ExiliumLanguage.MenuFace(prevLbl);

            _musicModePlate = Surface("Btn_MusicPlayMode", panel, BridgeChartGraphic.Form.Row, modeX, y, modeW, h,
                new Color(.05f, .15f, .21f, .88f), Thin, Color.clear, 6f);
            BindChart(_musicModePlate, () =>
            {
                if (!BridgeMusicFallback.Ready) return;
                PortCue("SubChip_Music", true);
                BridgeMusicFallback.CyclePlayMode();
                RefreshMusicModalContents(autoLocateSelectedAlbum: false, resetTrackScroll: false);
                _musicNextPoll = 0f;
                SyncTrack();
            });
            _musicModeLabel = Ink(_musicModePlate.transform, "Lbl", "", 6f, 0f, modeW - 12f, h, 13.5f, CloudInk, TextAlignmentOptions.Center, true);
            ExiliumLanguage.MenuFace(_musicModeLabel);

            var nextPlate = Surface("Btn_NextMusic", panel, BridgeChartGraphic.Form.Row, nextX, y, 42f, h,
                new Color(.05f, .15f, .21f, .86f), Thin, Color.clear, 6f);
            BindChart(nextPlate, () =>
            {
                if (!BridgeMusicFallback.Ready) return;
                PortCue("SubChip_Music", true);
                if (BridgeMusicFallback.NextTrack())
                {
                    RefreshMusicModalContents(autoLocateSelectedAlbum: !_musicPlaylistView, resetTrackScroll: false);
                    _musicNextPoll = 0f;
                    SyncTrack();
                }
            });
            var nextLbl = Ink(nextPlate.transform, "Lbl", "▶", 0f, 0f, 42f, h, 14f, LightInk, TextAlignmentOptions.Center, true);
            ExiliumLanguage.MenuFace(nextLbl);

            _musicPlaylistTabPlate = Surface("Btn_MusicPlaylist", panel, BridgeChartGraphic.Form.Row, plX, y, plW, h,
                new Color(.05f, .15f, .21f, .88f), Thin, Color.clear, 6f);
            BindChart(_musicPlaylistTabPlate, () =>
            {
                PortCue("SubChip_Music", true);
                _musicPlaylistView = !_musicPlaylistView;
                UpdateMusicControlBarVisuals();
                RebuildMusicAlbumList(resetScroll: false);
                RebuildMusicTrackList(resetScroll: true);
            });
            _musicPlaylistTabLabel = Ink(_musicPlaylistTabPlate.transform, "Lbl", "", 6f, 0f, plW - 12f, h, 13.5f, CloudInk, TextAlignmentOptions.Center, true);
            ExiliumLanguage.MenuFace(_musicPlaylistTabLabel);

            _musicClearPlate = Surface("Btn_ClearPlaylist", panel, BridgeChartGraphic.Form.Row, clrX, y, clrW, h,
                new Color(.04f, .12f, .17f, .78f), Thin, Color.clear, 6f);
            _musicClearButton = BindChart(_musicClearPlate, () =>
            {
                if (!BridgeMusicFallback.Ready || BridgeMusicFallback.PlaylistCount <= 0) return;
                PortCue("SubChip_Music", true);
                if (BridgeMusicFallback.ClearPlaylist())
                {
                    RefreshMusicModalContents(autoLocateSelectedAlbum: false, resetTrackScroll: false);
                    _musicNextPoll = 0f;
                    SyncTrack();
                }
            });
            _musicClearLabel = Ink(_musicClearPlate.transform, "Lbl", ExiliumLanguage.Choice("清空", "Clear"), 4f, 0f, clrW - 8f, h, 13.5f, EtchedInk, TextAlignmentOptions.Center, true);
            ExiliumLanguage.MenuFace(_musicClearLabel);
        }

        private static void UpdateMusicScrollThumb(ScrollRect scroll, RectTransform thumb)
        {
            if (scroll == null || scroll.content == null || thumb == null) return;
            float viewH = scroll.viewport != null && scroll.viewport.rect.height > 1f
                ? scroll.viewport.rect.height
                : MusicListHeight;
            float contentH = scroll.content.rect.height;
            float excess = contentH - viewH;
            bool scrollable = excess > 2f;
            thumb.gameObject.SetActive(scrollable);
            if (!scrollable) return;
            float thumbH = Mathf.Clamp(viewH * viewH / contentH, 54f, viewH);
            float travel = Mathf.Max(0f, viewH - thumbH);
            float progress = Mathf.Clamp01(scroll.content.anchoredPosition.y / Mathf.Max(1f, excess));
            float top = progress * travel;
            thumb.sizeDelta = new Vector2(4f, thumbH);
            thumb.anchoredPosition = new Vector2(thumb.anchoredPosition.x, -(MusicListTop + top));
        }

        private void BuildMusicModal(Transform parent)
        {
            const float AlbumRight = AlbumLeft + AlbumWidth;
            const float TrackLeft = AlbumRight + 20f, TrackRight = MusicDeckWidth - 40f;
            _musicModal = CreatePanel("BridgeMusicModal", parent, new Color(.012f, .028f, .042f, .62f));
            var screen = _musicModal.GetComponent<RectTransform>();
            StretchFull(screen);

            var panel = ChartRoot("MusicDeck", screen);
            panel.anchorMin = panel.anchorMax = panel.pivot = Vector2.one * .5f;
            panel.sizeDelta = new Vector2(MusicDeckWidth, MusicDeckHeight);
            var bg = Art(panel, "helm_dock", 0, 0, MusicDeckWidth, MusicDeckHeight);
            bg.raycastTarget = true;

            var title = Ink(panel, "Title", ExiliumLanguage.Choice("艾莫号唱片机 · 舰桥音乐","Elmo Jukebox · Bridge Music"), 30f, 20f, 440f, 40f, 26f, CloudInk, TextAlignmentOptions.MidlineLeft, true);
            _musicNowLabel = Ink(panel, "NowPlaying", ExiliumLanguage.Choice("当前：—","Current track: —"), 32f, 62f, 520f, 22f, 14.5f, LightInk, TextAlignmentOptions.MidlineLeft);
            _musicNowLabel.enableWordWrapping = false;
            _musicNowLabel.overflowMode = TextOverflowModes.Ellipsis;

            ExiliumLanguage.MenuFace(title);
            ExiliumLanguage.MenuFace(_musicNowLabel);
            BuildMusicTurntable(panel);

            // Reset to default 《长路叙语》 button
            var resetBtnGo = CreateSpriteImage("Btn_ResetMusic", panel, Master("link"), false);
            var resetImg = resetBtnGo.GetComponent<Image>();
            if (resetImg != null) resetImg.preserveAspect = false;
            var resetRt = resetBtnGo.GetComponent<RectTransform>();
            Box(resetRt, MusicDeckWidth - 284f, 28f, 188f, 46f);
            AddScaleAndColorHover(resetBtnGo, resetImg, new Color(.93f, .96f, 1f, .97f), Color.white, 1.02f);
            Action onReset = () =>
            {
                if (!BridgeMusicFallback.Ready) return;
                PortCue("SubChip_Music", true);
                if (BridgeMusicFallback.ResetTrack())
                {
                    RefreshMusicModalContents(autoLocateSelectedAlbum: true, resetTrackScroll: true);
                    _musicNextPoll = 0f;
                    SyncTrack();
                }
            };
            resetBtnGo.AddComponent<Button>().onClick.AddListener((UnityEngine.Events.UnityAction)onReset);
            var resetLbl = CreateModernTmp("Lbl", resetBtnGo.transform, ExiliumLanguage.Choice("默认 · 长路叙语","Reset to Default"), 14.5f, TextAlignmentOptions.Center);
            ExiliumLanguage.MenuFace(resetLbl);
            StretchFull(resetLbl.rectTransform);
            resetLbl.color = CloudInk;

            PlateButton(panel, "Pill_CloseMusicModal", "exit", "", MusicDeckWidth - 80f, 26f, 54f, 52f, CloseMusicModal);
            BuildMusicControlBar(panel, MusicDeckWidth);

            // Left: Album Scroll List (no EventTrigger on child rows so mouse wheel always bubbles cleanly)
            var albumBox = CreatePanel("AlbumScroll", panel, new Color(.02f, .05f, .075f, .42f));
            var albumVp = Box(albumBox.GetComponent<RectTransform>(), AlbumLeft, MusicListTop, AlbumWidth, MusicListHeight);
            albumBox.AddComponent<RectMask2D>();
            _musicAlbumScroll = albumBox.AddComponent<ScrollRect>();
            _musicAlbumScroll.horizontal = false;
            _musicAlbumScroll.vertical = true;
            _musicAlbumScroll.inertia = true;
            _musicAlbumScroll.decelerationRate = .105f;
            _musicAlbumScroll.movementType = ScrollRect.MovementType.Clamped;
            _musicAlbumScroll.scrollSensitivity = 80f;
            _musicAlbumScroll.viewport = albumVp;
            _musicAlbumList = ChartRoot("Albums", albumVp);
            _musicAlbumList.anchorMin = new Vector2(0, 1);
            _musicAlbumList.anchorMax = Vector2.one;
            _musicAlbumList.pivot = new Vector2(.5f, 1);
            _musicAlbumList.sizeDelta = Vector2.zero;
            _musicAlbumScroll.content = _musicAlbumList;
            var albumVlg = _musicAlbumList.gameObject.AddComponent<VerticalLayoutGroup>();
            albumVlg.padding = new RectOffset(8, 8, MusicListInset, MusicListInset);
            albumVlg.spacing = MusicRowGap;
            albumVlg.childAlignment = TextAnchor.UpperLeft;
            albumVlg.childControlWidth = true;
            albumVlg.childControlHeight = true;
            albumVlg.childForceExpandWidth = true;
            albumVlg.childForceExpandHeight = false;
            var albumFitter = _musicAlbumList.gameObject.AddComponent<ContentSizeFitter>();
            albumFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            Surface("AlbumTrack", panel, BridgeChartGraphic.Form.Rule, AlbumRight + 5f, MusicListTop, 2f, MusicListHeight, new Color(.36f, .57f, .63f, .28f));
            _musicAlbumThumb = Surface("AlbumThumb", panel, BridgeChartGraphic.Form.Rule, AlbumRight + 4f, MusicListTop, 4f, 96f, LightInk).rectTransform;
            var albumRail = CreatePanel("AlbumScroller", panel, Color.clear);
            Box(albumRail.GetComponent<RectTransform>(), AlbumRight - 2f, MusicListTop, 16f, MusicListHeight);
            albumRail.AddComponent<DutyScrollHandle>().Initialize(_musicAlbumScroll);
            _musicAlbumScroll.onValueChanged.AddListener((UnityEngine.Events.UnityAction<Vector2>)(_ => UpdateMusicScrollThumb(_musicAlbumScroll, _musicAlbumThumb)));

            // Right: Track Scroll List
            var trackBox = CreatePanel("TrackScroll", panel, new Color(.02f, .05f, .075f, .42f));
            var trackVp = Box(trackBox.GetComponent<RectTransform>(), TrackLeft, MusicListTop, TrackRight - TrackLeft, MusicListHeight);
            trackBox.AddComponent<RectMask2D>();
            _musicTrackScroll = trackBox.AddComponent<ScrollRect>();
            _musicTrackScroll.horizontal = false;
            _musicTrackScroll.vertical = true;
            _musicTrackScroll.inertia = true;
            _musicTrackScroll.decelerationRate = .105f;
            _musicTrackScroll.movementType = ScrollRect.MovementType.Clamped;
            _musicTrackScroll.scrollSensitivity = 84f;
            _musicTrackScroll.viewport = trackVp;
            _musicTrackList = ChartRoot("Tracks", trackVp);
            _musicTrackList.anchorMin = new Vector2(0, 1);
            _musicTrackList.anchorMax = Vector2.one;
            _musicTrackList.pivot = new Vector2(.5f, 1);
            _musicTrackList.sizeDelta = Vector2.zero;
            _musicTrackScroll.content = _musicTrackList;
            var trackVlg = _musicTrackList.gameObject.AddComponent<VerticalLayoutGroup>();
            trackVlg.padding = new RectOffset(8, 8, MusicListInset, MusicListInset);
            trackVlg.spacing = MusicRowGap;
            trackVlg.childAlignment = TextAnchor.UpperLeft;
            trackVlg.childControlWidth = true;
            trackVlg.childControlHeight = true;
            trackVlg.childForceExpandWidth = true;
            trackVlg.childForceExpandHeight = false;
            var trackFitter = _musicTrackList.gameObject.AddComponent<ContentSizeFitter>();
            trackFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            Surface("TrackScrollRail", panel, BridgeChartGraphic.Form.Rule, TrackRight + 6f, MusicListTop, 2f, MusicListHeight, new Color(.36f, .57f, .63f, .28f));
            _musicTrackThumb = Surface("TrackScrollThumb", panel, BridgeChartGraphic.Form.Rule, TrackRight + 5f, MusicListTop, 4f, 96f, LightInk).rectTransform;
            var trackRail = CreatePanel("TrackScroller", panel, Color.clear);
            Box(trackRail.GetComponent<RectTransform>(), TrackRight - 1f, MusicListTop, 16f, MusicListHeight);
            trackRail.AddComponent<DutyScrollHandle>().Initialize(_musicTrackScroll);
            _musicTrackScroll.onValueChanged.AddListener((UnityEngine.Events.UnityAction<Vector2>)(_ => UpdateMusicScrollThumb(_musicTrackScroll, _musicTrackThumb)));

            _musicModal.SetActive(false);
        }

        private void SyncMusicPlaylistCache()
        {
            _musicPlaylistSet.Clear();
            var ids = BridgeMusicFallback.PlaylistIds;
            if (ids == null) return;
            for (int i = 0; i < ids.Length; i++)
                _musicPlaylistSet.Add(ids[i]);
        }

        private void CountAlbumInPlaylist(BridgeMusicFallback.AlbumEntry album, out int inCount, out int totalCount)
        {
            inCount = 0;
            totalCount = 0;
            if (album == null || album.Tracks == null) return;
            for (int i = 0; i < album.Tracks.Count; i++)
            {
                int aid = album.Tracks[i].AudioId;
                if (aid == MusicNativeOff) continue;
                totalCount++;
                if (_musicPlaylistSet.Contains(aid)) inCount++;
            }
        }

        private static string FormatPlayModeLabel(string mode)
        {
            if (string.Equals(mode, "sequence", StringComparison.OrdinalIgnoreCase))
                return ExiliumLanguage.Choice("顺序播放", "In Order");
            if (string.Equals(mode, "shuffle", StringComparison.OrdinalIgnoreCase))
                return ExiliumLanguage.Choice("随机播放", "Shuffle");
            return ExiliumLanguage.Choice("单曲循环", "Single Loop");
        }

        private void UpdateMusicControlBarVisuals()
        {
            string mode = BridgeMusicFallback.PlayMode ?? "single";
            bool seq = string.Equals(mode, "sequence", StringComparison.OrdinalIgnoreCase);
            bool shuf = string.Equals(mode, "shuffle", StringComparison.OrdinalIgnoreCase);
            if (_musicModeLabel != null)
            {
                _musicModeLabel.text = FormatPlayModeLabel(mode);
                _musicModeLabel.color = shuf ? AmberInk : seq ? LightInk : CloudInk;
            }
            if (_musicModePlate != null)
            {
                Color face = shuf ? new Color(.22f, .16f, .05f, .92f)
                    : seq ? new Color(.06f, .20f, .26f, .92f)
                    : new Color(.05f, .15f, .21f, .86f);
                Color edge = shuf ? AmberInk : seq ? LightInk : Thin;
                _musicModePlate.Tint(face, edge, Color.clear, seq || shuf);
            }
            int count = BridgeMusicFallback.PlaylistCount;
            if (_musicPlaylistTabLabel != null)
            {
                _musicPlaylistTabLabel.text = ExiliumLanguage.Choice("播放列表 (", "Playlist (") + count + ")";
                _musicPlaylistTabLabel.color = _musicPlaylistView ? AmberInk : count > 0 ? LightInk : CloudInk;
            }
            if (_musicPlaylistTabPlate != null)
            {
                Color face = _musicPlaylistView ? new Color(.24f, .18f, .05f, .94f)
                    : count > 0 ? new Color(.06f, .20f, .26f, .90f)
                    : new Color(.05f, .15f, .21f, .86f);
                Color edge = _musicPlaylistView ? AmberInk : count > 0 ? LightInk : Thin;
                _musicPlaylistTabPlate.Tint(face, edge, Color.clear, _musicPlaylistView);
            }
            bool hasItems = count > 0;
            if (_musicClearButton != null) _musicClearButton.interactable = hasItems;
            if (_musicClearLabel != null) _musicClearLabel.color = hasItems ? CloudInk : EtchedInk;
            if (_musicClearPlate != null)
                _musicClearPlate.Tint(hasItems ? new Color(.14f, .11f, .12f, .86f) : new Color(.04f, .10f, .14f, .55f),
                    hasItems ? new Color(.65f, .42f, .38f, .65f) : Thin, Color.clear, false);
        }

        private void OnMusicPolledStateChanged()
        {
            if (!MusicModalOpen) return;
            string mode = BridgeMusicFallback.PlayMode ?? "single";
            int plCount = BridgeMusicFallback.PlaylistCount;
            if (_musicSelectedId == _musicLastShownId &&
                string.Equals(mode, _musicLastShownMode, StringComparison.Ordinal) &&
                plCount == _musicLastShownPlaylistCount)
                return;
            RefreshMusicModalContents(autoLocateSelectedAlbum: false, resetTrackScroll: false);
        }

        private void ToggleMusicModal()
        {
            if (_musicModal == null) return;
            if (DutyOpen) CloseDuty(false);
            if (_modDockModal != null) _modDockModal.SetActive(false);
            bool open = !_musicModal.activeSelf;
            _musicModal.SetActive(open);
            if (open)
            {
                _musicPlaylistView = false;
                ResetMusicArtworkProbe();
                _musicNextPoll = 0f;
                SyncTrack();
                RefreshMusicModalContents(autoLocateSelectedAlbum: true, resetTrackScroll: true);
            }
        }

        private void RefreshMusicModalContents(bool autoLocateSelectedAlbum, bool resetTrackScroll)
        {
            if (_musicAlbumList == null || _musicTrackList == null) return;
            _musicAlbums = BridgeMusicFallback.ReadAlbums();
            BridgeMusicFallback.TryReadState(out _musicSelectedId, out _musicSelectedTitle, out _musicPlaying, out _musicMuted);
            SyncMusicPlaylistCache();
            _musicLastShownId = _musicSelectedId;
            _musicLastShownMode = BridgeMusicFallback.PlayMode ?? "single";
            _musicLastShownPlaylistCount = BridgeMusicFallback.PlaylistCount;
            UpdateMusicControlBarVisuals();

            if (_musicNowLabel != null)
            {
                string titleText = string.IsNullOrWhiteSpace(_musicSelectedTitle)
                    ? ExiliumLanguage.Choice("未选择", "None selected")
                    : ExiliumTypography.Display(_musicSelectedTitle);
                string modeTag = "";
                if (!string.Equals(_musicLastShownMode, "single", StringComparison.OrdinalIgnoreCase))
                {
                    string scopeTag = _musicLastShownPlaylistCount > 0
                        ? ExiliumLanguage.Choice("列表 ", "List ") + _musicLastShownPlaylistCount + ExiliumLanguage.Choice(" 首", "")
                        : ExiliumLanguage.Choice("全部曲目", "All tracks");
                    modeTag = "  ·  " + FormatPlayModeLabel(_musicLastShownMode) + " (" + scopeTag + ")";
                }
                _musicNowLabel.text = ExiliumLanguage.Choice("当前曲目：", "Current track: ") + titleText + modeTag;
            }

            if (autoLocateSelectedAlbum && _musicAlbums.Count > 0)
            {
                int found = -1;
                for (int i = 0; i < _musicAlbums.Count; i++)
                {
                    if (_musicAlbums[i].Tracks.Any(t => t.AudioId == _musicSelectedId))
                    {
                        found = i;
                        break;
                    }
                }
                _musicSelectedAlbumIdx = found >= 0 ? found : 0;
            }
            if (_musicSelectedAlbumIdx < 0 || _musicSelectedAlbumIdx >= _musicAlbums.Count)
                _musicSelectedAlbumIdx = 0;

            ShowMusicAlbum();
            RebuildMusicAlbumList(resetScroll: autoLocateSelectedAlbum);
            RebuildMusicTrackList(resetScroll: resetTrackScroll);
        }

        private void RebuildMusicAlbumList(bool resetScroll)
        {
            _albumMarker = null;
            float savedY = _musicAlbumList != null ? _musicAlbumList.anchoredPosition.y : 0f;
            for (int i = _musicAlbumList.childCount - 1; i >= 0; i--)
            {
                var c = _musicAlbumList.GetChild(i);
                c.gameObject.SetActive(false);
                Destroy(c.gameObject);
            }

            var idleSp = Master("link");
            var activeSp = Master("link_on");

            for (int i = 0; i < _musicAlbums.Count; i++)
            {
                var album = _musicAlbums[i];
                bool isSel = !_musicPlaylistView && i == _musicSelectedAlbumIdx;
                var sp = isSel ? activeSp : idleSp;
                var row = sp != null
                    ? CreateSpriteImage("Album_" + album.CdId, _musicAlbumList, sp, false)
                    : CreatePanel("Album_" + album.CdId, _musicAlbumList, isSel ? new Color(.10f, .24f, .30f, .95f) : ColCardIdle);
                var rowImg = row.GetComponent<Image>();
                if (rowImg != null) rowImg.preserveAspect = false;
                var le = row.AddComponent<LayoutElement>();
                le.minHeight = le.preferredHeight = MusicRowHeight;

                int idx = i;
                int albumCdId = album.CdId;
                CountAlbumInPlaylist(album, out int inPlCount, out int playableCount);
                bool albumAllIn = playableCount > 0 && inPlCount == playableCount;
                bool albumPartialIn = playableCount > 0 && inPlCount > 0 && inPlCount < playableCount;
                ConfigureScrollListButton(row, rowImg, isSel, () =>
                {
                    bool leftPlaylist = _musicPlaylistView;
                    _musicPlaylistView = false;
                    if (leftPlaylist && idx == _musicSelectedAlbumIdx)
                    {
                        PortCue("SubChip_Music", true);
                        UpdateMusicControlBarVisuals();
                        RebuildMusicAlbumList(resetScroll: false);
                        RebuildMusicTrackList(resetScroll: true);
                    }
                    else BrowseMusicAlbum(idx);
                });
                BuildAlbumLabel(row.transform, album, isSel, album.Tracks.Any(t => t.AudioId == _musicSelectedId));
                if (playableCount > 0 && BridgeMusicFallback.SupportsPlaylist)
                {
                    float w = AlbumWidth - 16f;
                    AddMusicRowActionButton(row.transform, "QueueAlbum", w - 76f, 8f, 28f, 28f,
                        albumAllIn ? "✓" : "+", albumAllIn, albumPartialIn, () =>
                        {
                            PortCue("SubChip_Music", true);
                            if (BridgeMusicFallback.SetPlaylistAlbum(albumCdId, !albumAllIn))
                            {
                                RefreshMusicModalContents(autoLocateSelectedAlbum: false, resetTrackScroll: false);
                                _musicNextPoll = 0f;
                                SyncTrack();
                            }
                        });
                }
            }
            LayoutRebuilder.ForceRebuildLayoutImmediate(_musicAlbumList);
            if (_musicAlbumScroll != null)
            {
                _musicAlbumScroll.StopMovement();
                float maxY = Mathf.Max(0f, _musicAlbumList.rect.height - MusicListHeight);
                _musicAlbumList.anchoredPosition = new Vector2(0f, MusicListOffset(_musicSelectedAlbumIdx, maxY, savedY, resetScroll));
                UpdateMusicScrollThumb(_musicAlbumScroll, _musicAlbumThumb);
            }
        }

        private void RebuildMusicTrackList(bool resetScroll)
        {
            _trackMarker = null;
            float savedY = _musicTrackList != null ? _musicTrackList.anchoredPosition.y : 0f;
            for (int i = _musicTrackList.childCount - 1; i >= 0; i--)
            {
                var c = _musicTrackList.GetChild(i);
                c.gameObject.SetActive(false);
                Destroy(c.gameObject);
            }

            if (_musicPlaylistView)
            {
                RebuildMusicPlaylistTrackRows(resetScroll, savedY);
                return;
            }

            if (_musicSelectedAlbumIdx < 0 || _musicSelectedAlbumIdx >= _musicAlbums.Count)
            {
                if (_musicTrackScroll != null) _musicTrackScroll.StopMovement();
                _musicTrackList.anchoredPosition = Vector2.zero;
                if (_musicTrackThumb != null) _musicTrackThumb.gameObject.SetActive(false);
                return;
            }

            var album = _musicAlbums[_musicSelectedAlbumIdx];
            var idleSp = Master("link");
            var activeSp = Master("link_on");
            bool canQueue = BridgeMusicFallback.SupportsPlaylist;

            for (int i = 0; i < album.Tracks.Count; i++)
            {
                var tr = album.Tracks[i];
                // Keep the selected row highlighted for Off, without a play marker.
                bool selected = tr.AudioId == _musicSelectedId;
                var sp = selected ? activeSp : idleSp;
                var row = sp != null
                    ? CreateSpriteImage("Track_" + tr.AudioId, _musicTrackList, sp, false)
                    : CreatePanel("Track_" + tr.AudioId, _musicTrackList, selected ? new Color(.12f, .27f, .32f, .96f) : ColCardIdle);
                var rowImg = row.GetComponent<Image>();
                if (rowImg != null) rowImg.preserveAspect = false;
                var le = row.AddComponent<LayoutElement>();
                le.minHeight = le.preferredHeight = MusicRowHeight;

                int aid = tr.AudioId;
                bool inPlaylist = _musicPlaylistSet.Contains(aid);
                ConfigureScrollListButton(row, rowImg, selected, () =>
                {
                    PortCue("SubChip_Music", true);
                    if (BridgeMusicFallback.SelectTrack(aid))
                    {
                        RefreshMusicModalContents(autoLocateSelectedAlbum: false, resetTrackScroll: false);
                        _musicNextPoll = 0f;
                        SyncTrack();
                    }
                });
                BuildTrackLabel(row.transform, tr, i, selected, selected && AudibleTrackId != 0, canQueue && aid != MusicNativeOff);
                if (canQueue && aid != MusicNativeOff)
                {
                    float width = MusicDeckWidth - 40f - (AlbumLeft + AlbumWidth + 20f) - 16f;
                    AddMusicRowActionButton(row.transform, "QueueTrack", width - 38f, 8f, 28f, 28f,
                        inPlaylist ? "✓" : "+", inPlaylist, false, () =>
                        {
                            PortCue("SubChip_Music", true);
                            if (BridgeMusicFallback.TogglePlaylistTrack(aid))
                            {
                                RefreshMusicModalContents(autoLocateSelectedAlbum: false, resetTrackScroll: false);
                                _musicNextPoll = 0f;
                                SyncTrack();
                            }
                        });
                }
            }
            LayoutRebuilder.ForceRebuildLayoutImmediate(_musicTrackList);
            if (_musicTrackScroll != null)
            {
                _musicTrackScroll.StopMovement();
                float maxY = Mathf.Max(0f, _musicTrackList.rect.height - MusicListHeight);
                int current = album.Tracks.FindIndex(t => t.AudioId == _musicSelectedId);
                _musicTrackList.anchoredPosition = new Vector2(0f, resetScroll
                    ? MusicListOffset(current, maxY, savedY, true) : Mathf.Clamp(savedY, 0f, maxY));
                UpdateMusicScrollThumb(_musicTrackScroll, _musicTrackThumb);
            }
        }

        private void RebuildMusicPlaylistTrackRows(bool resetScroll, float savedY)
        {
            var ids = BridgeMusicFallback.PlaylistIds;
            var trackLookup = new Dictionary<int, (BridgeMusicFallback.TrackEntry Track, string AlbumTitle)>();
            for (int a = 0; a < _musicAlbums.Count; a++)
            {
                var alb = _musicAlbums[a];
                for (int t = 0; t < alb.Tracks.Count; t++)
                {
                    var tr = alb.Tracks[t];
                    if (!trackLookup.ContainsKey(tr.AudioId))
                        trackLookup[tr.AudioId] = (tr, alb.Title);
                }
            }

            var items = new List<(BridgeMusicFallback.TrackEntry Track, string AlbumTitle)>();
            if (ids != null)
            {
                for (int i = 0; i < ids.Length; i++)
                    if (trackLookup.TryGetValue(ids[i], out var hit)) items.Add(hit);
            }

            if (items.Count == 0)
            {
                var emptyRow = CreatePanel("PlaylistEmpty", _musicTrackList, Color.clear);
                var le = emptyRow.AddComponent<LayoutElement>();
                le.minHeight = le.preferredHeight = 140f;
                string hint = ExiliumLanguage.Choice(
                    "可选播放列表为空\n点击专辑或歌曲右侧「+」加入；留空时顺序/随机将覆盖全部曲目",
                    "Playlist is empty\nClick '+' on any album or track to add. When empty, Order/Shuffle plays all tracks.");
                float width = MusicDeckWidth - 40f - (AlbumLeft + AlbumWidth + 20f) - 16f;
                var lbl = Ink(emptyRow.transform, "EmptyHint", hint, 16f, 24f, width - 32f, 96f, 14.5f, EtchedInk, TextAlignmentOptions.Center);
                lbl.enableWordWrapping = true;
                ExiliumLanguage.MenuFace(lbl);
                LayoutRebuilder.ForceRebuildLayoutImmediate(_musicTrackList);
                if (_musicTrackScroll != null) _musicTrackScroll.StopMovement();
                _musicTrackList.anchoredPosition = Vector2.zero;
                UpdateMusicScrollThumb(_musicTrackScroll, _musicTrackThumb);
                return;
            }

            var idleSp = Master("link");
            var activeSp = Master("link_on");
            for (int i = 0; i < items.Count; i++)
            {
                var tr = items[i].Track;
                string albTitle = items[i].AlbumTitle;
                bool selected = tr.AudioId == _musicSelectedId;
                var sp = selected ? activeSp : idleSp;
                var row = sp != null
                    ? CreateSpriteImage("PlTrack_" + tr.AudioId, _musicTrackList, sp, false)
                    : CreatePanel("PlTrack_" + tr.AudioId, _musicTrackList, selected ? new Color(.12f, .27f, .32f, .96f) : ColCardIdle);
                var rowImg = row.GetComponent<Image>();
                if (rowImg != null) rowImg.preserveAspect = false;
                var le = row.AddComponent<LayoutElement>();
                le.minHeight = le.preferredHeight = MusicRowHeight;

                int aid = tr.AudioId;
                ConfigureScrollListButton(row, rowImg, selected, () =>
                {
                    PortCue("SubChip_Music", true);
                    if (BridgeMusicFallback.SelectTrack(aid))
                    {
                        RefreshMusicModalContents(autoLocateSelectedAlbum: false, resetTrackScroll: false);
                        _musicNextPoll = 0f;
                        SyncTrack();
                    }
                });
                BuildTrackLabel(row.transform, tr, i, selected, selected && AudibleTrackId != 0, true, albTitle);
                float width = MusicDeckWidth - 40f - (AlbumLeft + AlbumWidth + 20f) - 16f;
                AddMusicRowActionButton(row.transform, "RemoveTrack", width - 38f, 8f, 28f, 28f,
                    "×", false, false, () =>
                    {
                        PortCue("SubChip_Music", true);
                        if (BridgeMusicFallback.TogglePlaylistTrack(aid))
                        {
                            RefreshMusicModalContents(autoLocateSelectedAlbum: false, resetTrackScroll: false);
                            _musicNextPoll = 0f;
                            SyncTrack();
                        }
                    });
            }
            LayoutRebuilder.ForceRebuildLayoutImmediate(_musicTrackList);
            if (_musicTrackScroll != null)
            {
                _musicTrackScroll.StopMovement();
                float maxY = Mathf.Max(0f, _musicTrackList.rect.height - MusicListHeight);
                int current = items.FindIndex(x => x.Track.AudioId == _musicSelectedId);
                _musicTrackList.anchoredPosition = new Vector2(0f, resetScroll
                    ? MusicListOffset(current, maxY, savedY, true) : Mathf.Clamp(savedY, 0f, maxY));
                UpdateMusicScrollThumb(_musicTrackScroll, _musicTrackThumb);
            }
        }
    }
}
