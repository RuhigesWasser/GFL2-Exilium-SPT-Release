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
        private static float _nextProbe;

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
        private List<BridgeMusicFallback.AlbumEntry> _musicAlbums = new List<BridgeMusicFallback.AlbumEntry>();
        private int _musicSelectedAlbumIdx;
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

            var title = Ink(panel, "Title", ExiliumLanguage.Choice("艾莫号唱片机 · 舰桥音乐","Elmo Jukebox · Bridge Music"), 30f, 24f, 440f, 42f, 26f, CloudInk, TextAlignmentOptions.MidlineLeft, true);
            _musicNowLabel = Ink(panel, "NowPlaying", ExiliumLanguage.Choice("当前：—","Current track: —"), 32f, 66f, 520f, 24f, 15f, LightInk, TextAlignmentOptions.MidlineLeft);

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
                    _musicNextPoll = 0f;
                    SyncTrack();
                    RefreshMusicModalContents(autoLocateSelectedAlbum: true, resetTrackScroll: true);
                }
            };
            resetBtnGo.AddComponent<Button>().onClick.AddListener((UnityEngine.Events.UnityAction)onReset);
            var resetLbl = CreateModernTmp("Lbl", resetBtnGo.transform, ExiliumLanguage.Choice("默认 · 长路叙语","Reset to Default"), 14.5f, TextAlignmentOptions.Center);
            ExiliumLanguage.MenuFace(resetLbl);
            StretchFull(resetLbl.rectTransform);
            resetLbl.color = CloudInk;

            PlateButton(panel, "Pill_CloseMusicModal", "exit", "", MusicDeckWidth - 80f, 26f, 54f, 52f, CloseMusicModal);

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

        private void ToggleMusicModal()
        {
            if (_musicModal == null) return;
            if (DutyOpen) CloseDuty(false);
            if (_modDockModal != null) _modDockModal.SetActive(false);
            bool open = !_musicModal.activeSelf;
            _musicModal.SetActive(open);
            if (open)
            {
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

            if (_musicNowLabel != null)
                _musicNowLabel.text = ExiliumLanguage.Choice("当前曲目：","Current track: ") +
                    (string.IsNullOrWhiteSpace(_musicSelectedTitle) ? ExiliumLanguage.Choice("未选择","None selected") : ExiliumTypography.Display(_musicSelectedTitle));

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
                bool isSel = i == _musicSelectedAlbumIdx;
                var sp = isSel ? activeSp : idleSp;
                var row = sp != null
                    ? CreateSpriteImage("Album_" + album.CdId, _musicAlbumList, sp, false)
                    : CreatePanel("Album_" + album.CdId, _musicAlbumList, isSel ? new Color(.10f, .24f, .30f, .95f) : ColCardIdle);
                var rowImg = row.GetComponent<Image>();
                if (rowImg != null) rowImg.preserveAspect = false;
                var le = row.AddComponent<LayoutElement>();
                le.minHeight = le.preferredHeight = MusicRowHeight;

                int idx = i;
                ConfigureScrollListButton(row, rowImg, isSel, () =>
                {
                    BrowseMusicAlbum(idx);
                });
                BuildAlbumLabel(row.transform, album, isSel, album.Tracks.Any(t => t.AudioId == _musicSelectedId));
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
                ConfigureScrollListButton(row, rowImg, selected, () =>
                {
                    PortCue("SubChip_Music", true);
                    if (BridgeMusicFallback.SelectTrack(aid))
                    {
                        _musicNextPoll = 0f;
                        SyncTrack();
                        RefreshMusicModalContents(autoLocateSelectedAlbum: false, resetTrackScroll: false);
                    }
                });
                BuildTrackLabel(row.transform, tr, i, selected, selected && AudibleTrackId != 0);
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
    }
}
