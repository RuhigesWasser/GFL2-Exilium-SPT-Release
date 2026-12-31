using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Form = Gfl2.MainMenu.BridgeChartGraphic.Form;
using Album = Gfl2.MainMenu.BridgeMusicFallback.AlbumEntry;
using Track = Gfl2.MainMenu.BridgeMusicFallback.TrackEntry;

namespace Gfl2.MainMenu
{
    internal sealed partial class SchemeADeckHud
    {
        // Unity can create the next HUD before disposing the previous one. Both use
        // the same bank on the main thread until the last HUD releases its artwork.
        private static AssetBundle _albumBank;
        private static int _albumBankUsers;
        private bool _albumBankTried, _albumBankHeld;
        private readonly Dictionary<string, Sprite> _albumCovers = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        private Image _albumDisc;
        private TextMeshProUGUI _albumIndex, _albumTitle, _albumDetails, _trackClock, _albumQueueLabel;
        private BridgeChartGraphic _albumQueuePlate;
        private RectTransform _musicDeck, _trackProgress;
        private Vector2 _deckArea;
        private int _shownAlbumId, _clockSeconds = -1, _clockDuration = -1;
        private const float ClockWidth = 420f;
        private const int NativeOff = 91000000; // TarkovDisc.Off, also available when the original menu bank is empty.
        private TextMeshProUGUI _albumMarker, _trackMarker;
        private string _albumCount, _trackNumber;

        private int AudibleTrackId => _musicPlaying && !_musicMuted && _musicSelectedId != NativeOff &&
            BridgeMusicFallback.PlayingId == _musicSelectedId ? _musicSelectedId : 0;

        private static int MusicTrackCount(Album album)
        {
            int count = 0;
            foreach (var track in album.Tracks)
                if (track.AudioId != NativeOff) count++;
            return count;
        }

        // Only the selected album and track can change on mute, buffering or playback start.
        private void UpdateMusicMarkers(bool playing)
        {
            if (_albumMarker)
            {
                _albumMarker.text = playing ? "♪" : _albumCount;
                _albumMarker.color = playing ? AmberInk : EtchedInk;
            }
            if (_trackMarker)
            {
                _trackMarker.text = playing ? "▶" : _trackNumber;
                _trackMarker.color = playing ? AmberInk : EtchedInk;
            }
        }

        // Retry missing artwork on the next open, never on each track change.
        private void ResetMusicArtworkProbe()
        {
            _albumCovers.Clear();
            _albumBankTried = false;
        }

        // The audio provider owns the native disc. This HUD borrows the shared art bundle.
        // Browsing uses the catalog key because native albums can be inserted between records.
        private Sprite AlbumCover(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (_albumCovers.TryGetValue(key, out var sprite) && (ReferenceEquals(sprite, null) || sprite))
                return sprite;
            sprite = null;
            try
            {
                if (key.StartsWith("Img_MusicAlbum_Cover", StringComparison.Ordinal))
                {
                    if (!_albumBank && !_albumBankTried)
                    {
                        _albumBankTried = true;
                        var path = Path.Combine(Plugin.PluginDir, "Assets", "bridge-records.bundle");
                        if (File.Exists(path)) _albumBank = AssetBundle.LoadFromFile(path);
                    }
                    if (_albumBank && !_albumBankHeld)
                    {
                        _albumBankHeld = true;
                        _albumBankUsers++;
                    }
                    string asset = "assets/disc/" + key.ToLowerInvariant() + ".sprite";
                    if (_albumBank && _albumBank.Contains(asset))
                        sprite = Il2CppBridge.LoadAsset<Sprite>(_albumBank, asset);
                }
                else sprite = BridgeMusicFallback.BorrowArtwork(key);
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("[Bridge] Album cover unavailable: " + ex.Message);
            }
            // Also cache misses. An older audio provider can still supply a playable catalog.
            return _albumCovers[key] = sprite ? sprite : null;
        }

        private void ReleaseMusicArtwork()
        {
            ResetMusicArtworkProbe();
            if (!_albumBankHeld) return;
            _albumBankHeld = false;
            if (--_albumBankUsers != 0) return;
            if (_albumBank) _albumBank.Unload(true);
            _albumBank = null;
        }

        private void BuildMusicTurntable(RectTransform panel)
        {
            _musicDeck = panel;
            _musicNowLabel.rectTransform.sizeDelta = new Vector2(784, 22);
            Surface("ElapsedRail", panel, Form.Rule, 32, 106, ClockWidth, 2, Thin);
            _trackProgress = Surface("Elapsed", panel, Form.Rule, 32, 106, 0, 2, LightInk).rectTransform;
            _trackClock = Ink(panel, "PlayTime", "", 464, 95, 140, 24, 13, EtchedInk, TextAlignmentOptions.Left);
            Surface("DiscPlate", panel, Form.Panel, 28, MusicListTop, 280, MusicListHeight,
                new Color(.012f,.054f,.080f,.68f), Thin, AmberInk, 12);
            _albumIndex = Ink(panel, "DiscIndex", "", 77, 160, 182, 28, 14, LightInk, TextAlignmentOptions.Center);
            DiscArrow(36, -1);
            DiscArrow(260, 1);
            Surface("Platter", panel, Form.Platter, 34, 192, 268, 268, Thin, EtchedInk, AmberInk);
            _albumDisc = Art(panel, "helm_record", 46, 204, 244, 244, Color.white);
            _albumDisc.preserveAspect = true;
            _albumDisc.rectTransform.pivot = new Vector2(.5f, .5f);
            _albumDisc.rectTransform.anchoredPosition = new Vector2(168, -326);
            _albumTitle = Ink(panel, "AlbumName", "", 40, 458, 256, 34, 19, CloudInk, TextAlignmentOptions.Center, true);
            _albumDetails = Ink(panel, "AlbumDetails", "", 40, 492, 256, 24, 13.5f, EtchedInk, TextAlignmentOptions.Center);
            ExiliumLanguage.MenuFace(_albumTitle);
            ExiliumLanguage.MenuFace(_albumDetails);
            _albumQueuePlate = Surface("Btn_AlbumQueue", panel, Form.Row, 44, 524, 248, 34,
                new Color(.05f, .15f, .21f, .88f), Thin, Color.clear, 6);
            BindChart(_albumQueuePlate, () =>
            {
                if (!BridgeMusicFallback.Ready || _musicSelectedAlbumIdx < 0 || _musicSelectedAlbumIdx >= _musicAlbums.Count) return;
                var album = _musicAlbums[_musicSelectedAlbumIdx];
                CountAlbumInPlaylist(album, out int inCount, out int totalCount);
                if (totalCount <= 0) return;
                PortCue("SubChip_Music", true);
                if (BridgeMusicFallback.SetPlaylistAlbum(album.CdId, inCount < totalCount))
                {
                    RefreshMusicModalContents(autoLocateSelectedAlbum: false, resetTrackScroll: false);
                    _musicNextPoll = 0f;
                    SyncTrack();
                }
            });
            _albumQueueLabel = Ink(_albumQueuePlate.transform, "Lbl", "", 8, 0, 232, 34, 13.5f, CloudInk, TextAlignmentOptions.Center, true);
            ExiliumLanguage.MenuFace(_albumQueueLabel);
            FitMusicDeck();

            void DiscArrow(float x, int step)
            {
                var button = Surface(step < 0 ? "PreviousAlbum" : "NextAlbum", panel, Form.Row, x, 159, 40, 30,
                    new Color(.06f,.18f,.24f,.8f), Thin, Color.clear, 6);
                var arrow = Surface("Arrow", button.transform, Form.Arrow, 0, 0, 40, 30, LightInk);
                if (step < 0)
                {
                    arrow.rectTransform.pivot = new Vector2(.5f, .5f);
                    arrow.rectTransform.anchoredPosition = new Vector2(20, -15);
                    arrow.rectTransform.localRotation = Quaternion.Euler(0, 0, 180);
                }
                BindChart(button, () =>
                {
                    int count = _musicAlbums.Count;
                    if (count > 1) BrowseMusicAlbum((_musicSelectedAlbumIdx + step + count) % count);
                });
            }
        }

        private void FitMusicDeck()
        {
            if (!_musicDeck || !_hudRoot) return;
            var size = _hudRoot.rect.size;
            if (size == _deckArea || size.x < 1 || size.y < 1) return;
            _deckArea = size;
            float scale = Mathf.Min(1f, Mathf.Min(size.x / (MusicDeckWidth + 24f), size.y / (MusicDeckHeight + 24f)));
            _musicDeck.localScale = new Vector3(scale, scale, 1f);
        }

        private void BrowseMusicAlbum(int index)
        {
            if (index < 0 || index >= _musicAlbums.Count || index == _musicSelectedAlbumIdx) return;
            PortCue("SubChip_Music", true);
            _musicSelectedAlbumIdx = index;
            ShowMusicAlbum();
            RebuildMusicAlbumList(resetScroll: false);
            RebuildMusicTrackList(resetScroll: true);
        }

        private static string MusicDuration(int seconds)
        {
            return (seconds / 60).ToString("D2", CultureInfo.InvariantCulture) + ":" +
                   (seconds % 60).ToString("D2", CultureInfo.InvariantCulture);
        }

        private static int MusicSeconds(double length)
        {
            return length > 0 && length < int.MaxValue ? (int)Math.Round(length) : 0;
        }

        // Reveal the selected row on opening. Paging through albums only scrolls when necessary.
        private static float MusicListOffset(int index, float max, float saved, bool opening)
        {
            if (index < 0) return 0;
            float top = index * (MusicRowHeight + MusicRowGap);
            float bottom = top + MusicRowHeight + 2 * MusicListInset;
            float y = opening ? top - 3 * (MusicRowHeight + MusicRowGap)
                              : Mathf.Clamp(saved, bottom - MusicListHeight, top);
            return Mathf.Clamp(y, 0, max);
        }

        private void ShowMusicAlbum()
        {
            FitMusicDeck();
            bool valid = _musicSelectedAlbumIdx >= 0 && _musicSelectedAlbumIdx < _musicAlbums.Count;
            var album = valid ? _musicAlbums[_musicSelectedAlbumIdx] : null;
            int id = album?.CdId ?? 0;
            if (_shownAlbumId != id) _albumDisc.rectTransform.localRotation = Quaternion.identity;
            _shownAlbumId = id;
            var cover = AlbumCover(album?.CoverKey);
            _albumDisc.sprite = cover ? cover : Master("helm_record");
            _albumDisc.color = cover ? Color.white : EtchedInk;
            _albumDisc.enabled = _albumDisc.sprite != null;
            _albumIndex.text = valid ? $"DISC   {_musicSelectedAlbumIdx + 1:D2}   /   {_musicAlbums.Count:D2}" : "";
            _albumTitle.text = valid ? ExiliumTypography.Display(album.Title) : ExiliumLanguage.Choice("暂无唱片", "No albums");
            int count = valid ? MusicTrackCount(album) : 0;
            double duration = 0;
            if (valid)
            {
                foreach (var t in album.Tracks)
                {
                    // The native Off entry controls playback and is not a song.
                    if (t.AudioId == NativeOff) continue;
                    duration += t.Length;
                }
            }
            _albumDetails.text = valid ? count + ExiliumLanguage.Choice(" 首", count == 1 ? " track" : " tracks") +
                (duration > 0 ? "    /    " + MusicDuration(MusicSeconds(duration)) : "") : "";
            if (_albumQueuePlate != null)
            {
                bool showQueue = valid && count > 0 && BridgeMusicFallback.SupportsPlaylist;
                _albumQueuePlate.gameObject.SetActive(showQueue);
                if (showQueue)
                {
                    CountAlbumInPlaylist(album, out int inCount, out int totalCount);
                    bool allIn = inCount == totalCount;
                    bool partial = inCount > 0 && inCount < totalCount;
                    if (_albumQueueLabel != null)
                    {
                        _albumQueueLabel.text = allIn
                            ? ExiliumLanguage.Choice("✓ 移除整张专辑", "✓ Remove Album")
                            : partial
                                ? ExiliumLanguage.Choice("+ 补全专辑 (", "+ Add Rest (") + inCount + "/" + totalCount + ")"
                                : ExiliumLanguage.Choice("+ 加入整张专辑", "+ Add Album");
                        _albumQueueLabel.color = allIn ? AmberInk : partial ? LightInk : CloudInk;
                    }
                    _albumQueuePlate.Tint(
                        allIn ? new Color(.24f, .18f, .05f, .92f)
                            : partial ? new Color(.06f, .20f, .26f, .90f)
                            : new Color(.05f, .15f, .21f, .86f),
                        allIn ? AmberInk : partial ? LightInk : Thin,
                        Color.clear, allIn);
                }
            }
            _discPlayingId = 0;
            _discInMotion = false;
            TickMusicTurntable();
        }

        private int _discPlayingId;
        private bool _discInMotion;

        private void TickMusicTurntable()
        {
            FitMusicDeck();
            int playingId = AudibleTrackId;
            if (playingId != _discPlayingId)
            {
                _discPlayingId = playingId;
                UpdateMusicMarkers(playingId != 0);
                _discInMotion = false;
                if (playingId > 0 && _musicSelectedAlbumIdx >= 0 && _musicSelectedAlbumIdx < _musicAlbums.Count)
                    foreach (var t in _musicAlbums[_musicSelectedAlbumIdx].Tracks)
                        if (t.AudioId == playingId) { _discInMotion = true; break; }
            }
            if (_discInMotion && _albumDisc)
                _albumDisc.rectTransform.Rotate(0f, 0f, -18f * Mathf.Min(.05f, Time.unscaledDeltaTime));

            int total = playingId > 0 && playingId == _musicSelectedId ? MusicSeconds(BridgeMusicFallback.Length) : 0;
            double elapsed = BridgeMusicFallback.Seconds;
            int seconds = elapsed > 0 && total > 0 ? (int)Math.Min(total, elapsed) : 0;
            if (seconds == _clockSeconds && total == _clockDuration) return;
            _clockSeconds = seconds;
            _clockDuration = total;
            _trackClock.text = total > 0 ? MusicDuration(seconds) + "  /  " + MusicDuration(total) : "";
            _trackProgress.sizeDelta = new Vector2(total > 0 ? ClockWidth * seconds / total : 0f, 2f);
        }

        private void BuildAlbumLabel(Transform row, Album album, bool selected, bool containsSelection)
        {
            var icon = Art(row, "helm_record", 10, 5, 34, 34, Color.white);
            var cover = AlbumCover(album.CoverKey);
            if (cover) icon.sprite = cover;
            icon.enabled = icon.sprite != null;
            icon.preserveAspect = true;
            float w = AlbumWidth - 16;
            bool hasQueueBtn = MusicTrackCount(album) > 0 && BridgeMusicFallback.SupportsPlaylist;
            var name = Ink(row, "Album", ExiliumTypography.Display(album.Title), 52, 0, w - (hasQueueBtn ? 132 : 96), MusicRowHeight,
                15, selected ? Color.white : CloudInk, TextAlignmentOptions.Left);
            name.enableWordWrapping = false;
            name.overflowMode = TextOverflowModes.Ellipsis;
            ExiliumLanguage.MenuFace(name);
            string count = MusicTrackCount(album).ToString(CultureInfo.InvariantCulture);
            bool playing = containsSelection && AudibleTrackId != 0;
            var number = Ink(row, "Count", playing ? "♪" : count, w - 42, 0, 32, MusicRowHeight, 14,
                playing ? AmberInk : EtchedInk, TextAlignmentOptions.Center);
            if (containsSelection) { _albumMarker = number; _albumCount = count; }
        }

        private void BuildTrackLabel(Transform row, Track track, int index, bool selected, bool playing, bool hasQueueBtn = false, string albumSuffix = null)
        {
            float width = MusicDeckWidth - 40f - (AlbumLeft + AlbumWidth + 20f) - 16f;
            string number = (index + 1).ToString("D2", CultureInfo.InvariantCulture);
            var marker = Ink(row, "Number", playing ? "▶" : number, 8, 0, 34, MusicRowHeight, 15, playing ? AmberInk : EtchedInk,
                TextAlignmentOptions.Center);
            if (selected) { _trackMarker = marker; _trackNumber = number; }
            int seconds = MusicSeconds(track.Length);
            string duration = seconds > 0 ? MusicDuration(seconds) : "";
            string title = track.Title;
            if (duration.Length > 0 && title.EndsWith("·   " + duration, StringComparison.Ordinal))
                title = title.Substring(0, title.Length - duration.Length - 4).TrimEnd();
            string display = ExiliumTypography.Display(title);
            if (!string.IsNullOrEmpty(albumSuffix))
                display += "  <size=78%><color=#7FA8BA>· " + ExiliumTypography.Display(albumSuffix) + "</color></size>";
            float durX = hasQueueBtn ? width - 98f : width - 66f;
            float nameW = hasQueueBtn ? width - 154f : width - 120f;
            var name = Ink(row, "Track", display, 48, 0, nameW, MusicRowHeight,
                15.5f, selected ? Color.white : CloudInk, TextAlignmentOptions.Left);
            name.enableWordWrapping = false;
            name.overflowMode = TextOverflowModes.Ellipsis;
            ExiliumLanguage.MenuFace(name);
            Ink(row, "Length", duration, durX, 0, 52, MusicRowHeight, 13, selected ? LightInk : EtchedInk,
                TextAlignmentOptions.Right);
        }
    }
}
