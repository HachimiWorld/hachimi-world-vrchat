using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Data;
using VRC.SDK3.Image;
using VRC.SDK3.StringLoading;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

namespace HachimiWorld
{
    /// <summary>
    /// Official production /vrc/* multi-channel 4-buffer ring (A/B/C/D = 80 slots per channel) Vinyl Wall manager (#1641/#1676).
    /// Supports switching between Hot (本周热榜), Recommend (实时推荐), and Recent (最新发布)
    /// plus on-demand "换一批/刷新" (4-buffer ring rotation a->b->c->d via /vrc/channel/refresh without disrupting active playback).
    /// Syncs active channel & refresh epoch across all players via Manual Sync; remote clients always
    /// fetch read-only /vrc/channel/list so a single shuffle click never double-rotates the backend ring.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class ChartManager : UdonSharpBehaviour
    {
        private const int SlotsPerChannel = 80; // 4-buffer ring: a(0..19), b(20..39), c(40..59), d(60..79)

        [Header("Contributors VRCUrl")]
        [SerializeField] private VRCUrl contributorsUrl;

        [Header("Multi-Channel 4-Buffer Ring VRCUrls (0=hot, 1=recommend, 2=recent)")]
        [SerializeField] private VRCUrl[] channelListUrls;    // length 3
        [SerializeField] private VRCUrl[] channelRefreshUrls; // length 3
        [SerializeField] private VRCUrl[] channelCoverUrls;   // length 240 (channelIdx * 80 + backendSlot, direct R2 JPEG)

        [Header("Scene References")]
        [SerializeField] private VinylRecordItem[] vinylCatalog;
        [SerializeField] private TurntableController turntableController;
        [SerializeField] private PlayerBridge playerBridge;
        [SerializeField] private Text chartHeaderText;
        [SerializeField] private Text channelPanelStatusText;
        [SerializeField] private Text[] refreshButtonLabels;
        [SerializeField] private Text contributorsWallText;
        [SerializeField] private Text contributorsNamesText;
        [SerializeField] private Text contributorsLeftColText;
        [SerializeField] private Text contributorsRightColText;
        [SerializeField] private Text statusText;

        [Header("Throttling")]
        [SerializeField] private float initialDelaySeconds = 0.8f;
        [SerializeField] private float contributorsDelaySeconds = 12.5f;
        [SerializeField] private float coverThrottleSeconds = 0.65f;
        [SerializeField] private float autoRefreshIntervalSeconds = 180f;

        [UdonSynced] private int _syncedChannel = 0;      // 0=hot, 1=recommend, 2=recent
        [UdonSynced] private int _syncedRefreshEpoch = 0; // bumped when any player clicks 换一批/刷新

        private int _loadedChannel = -1;
        private int _loadedRefreshEpoch = -1;
        private string _currentBufferTag = "A";
        private int _currentBufferOffset = 0;
        private int _currentListRev = 0;
        private int _pendingRequestChannel = 0;
        private bool _pendingRequestIsRefresh = false;

        private VRCImageDownloader _imageDownloader;
        private string[] _pendingCoverRevs;
        private int[] _pendingFlatSlots;
        private int[] _pendingBackendSlots;
        private int[] _pendingChannels;
        private bool[] _coverNeedsDownload;
        private int _coverBatchId = 0;
        private int _inFlightBatchId = -1;
        private int _nextCoverCursor = 0;
        private int _prioritySlot = -1;
        private int _inFlightCoverSlot = -1;
        private int _coversLoadedCount = 0;
        private int _coversFailedCount = 0;
        private bool _coverQueueActive = false;
        private bool _chartLoaded = false;
        private float _lastRefreshRequestTime = -999f;
        private float _lastShuffleTime = -999f;
        private float _yieldUntilTime = 0f;

        private void Start()
        {
            int count = vinylCatalog != null ? vinylCatalog.Length : 20;
            _pendingCoverRevs = new string[count];
            _pendingFlatSlots = new int[count];
            _pendingBackendSlots = new int[count];
            _pendingChannels = new int[count];
            _coverNeedsDownload = new bool[count];
            _imageDownloader = new VRCImageDownloader();

            UpdateChannelPanelStatus("同步中……");
            UpdateRefreshButtonLabels(_syncedChannel);
            SetStatus("正在同步频道列表……");
            SendCustomEventDelayedSeconds(nameof(RefreshChart), initialDelaySeconds);
            SendCustomEventDelayedSeconds(nameof(LoadContributors), contributorsDelaySeconds);
            if (autoRefreshIntervalSeconds >= 30f)
            {
                SendCustomEventDelayedSeconds(nameof(AutoRefreshChartTick), autoRefreshIntervalSeconds);
            }
        }

        public int GetActiveChannel()
        {
            return _syncedChannel;
        }

        public string GetCurrentBufferTag()
        {
            return _currentBufferTag;
        }

        public int GetCurrentBufferOffset()
        {
            return _currentBufferOffset;
        }

        public int GetCurrentListRev()
        {
            return _currentListRev;
        }

        public void SelectChannelHot() => SwitchChannel(0);
        public void SelectChannelRecommend() => SwitchChannel(1);
        public void SelectChannelRecent() => SwitchChannel(2);

        public void SwitchChannel(int channelIdx)
        {
            channelIdx = Mathf.Clamp(channelIdx, 0, 2);
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
            _syncedChannel = channelIdx;
            _loadedChannel = channelIdx;
            _loadedRefreshEpoch = _syncedRefreshEpoch;
            RequestSerialization();

            LoadChannelList(channelIdx, false);
        }

        /// <summary>
        /// "换一批 / 刷新" — triggers backend 4-buffer ring rotation (a->b->c->d) via /vrc/channel/refresh
        /// for the caller (5.2s cooldown), and syncs _syncedRefreshEpoch so remote players pull read-only /vrc/channel/list.
        /// </summary>
        public void ShuffleBatch()
        {
            int ch = Mathf.Clamp(_syncedChannel, 0, 2);
            float now = Time.realtimeSinceStartup;
            if (now - _lastShuffleTime < 5.2f)
            {
                SetStatus("操作过于频繁，请 5 秒后再试");
                return;
            }
            _lastShuffleTime = now;

            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
            _loadedChannel = ch;
            LoadChannelList(ch, true);
        }

        public void AutoRefreshChartTick()
        {
            RequestRefreshIfStale(30f);
            if (autoRefreshIntervalSeconds >= 30f)
            {
                SendCustomEventDelayedSeconds(nameof(AutoRefreshChartTick), autoRefreshIntervalSeconds);
            }
        }

        public bool RequestRefreshIfStale(float minIntervalSeconds)
        {
            if (Time.realtimeSinceStartup - _lastRefreshRequestTime < minIntervalSeconds) return false;
            RefreshChart();
            return true;
        }

        public void RefreshChart()
        {
            int ch = Mathf.Clamp(_syncedChannel, 0, 2);
            _loadedChannel = ch;
            _loadedRefreshEpoch = _syncedRefreshEpoch;
            LoadChannelList(ch, false);
        }

        private void LoadChannelList(int channelIdx, bool triggerFlip)
        {
            if (turntableController != null)
            {
                turntableController.RefreshVinylWallHalo();
            }
            VRCUrl targetUrl = null;
            if (triggerFlip && channelRefreshUrls != null && channelIdx < channelRefreshUrls.Length)
            {
                targetUrl = channelRefreshUrls[channelIdx];
            }
            if ((targetUrl == null || string.IsNullOrEmpty(targetUrl.Get())) &&
                channelListUrls != null && channelIdx < channelListUrls.Length)
            {
                targetUrl = channelListUrls[channelIdx];
                triggerFlip = false;
            }
            if (targetUrl == null || string.IsNullOrEmpty(targetUrl.Get()))
            {
                SetStatus("频道地址未配置");
                return;
            }

            _lastRefreshRequestTime = Time.realtimeSinceStartup;
            _pendingRequestChannel = channelIdx;
            _pendingRequestIsRefresh = triggerFlip;

            string chName = GetChannelLabel(channelIdx);
            UpdateRefreshButtonLabels(channelIdx);
            string actionVerb = channelIdx == 1 ? "换一批" : "刷新";
            SetStatus(triggerFlip ? $"正在{actionVerb}「{chName}」……" : $"正在加载「{chName}」……");
            UpdateChannelPanelStatus(triggerFlip ? $"{chName} · {actionVerb}中" : $"{chName} · 加载中");

            Debug.Log($"[Hachimi#1641] CHANNEL_REQ ch={channelIdx} ({chName}, refresh={triggerFlip}) url={targetUrl.Get()}");
            VRCStringDownloader.LoadUrl(targetUrl, (IUdonEventReceiver)this);
        }

        public void LoadContributors()
        {
            if (contributorsUrl == null || string.IsNullOrEmpty(contributorsUrl.Get())) return;
            Debug.Log($"[Hachimi#1641] CONTRIBUTORS_REQ url={contributorsUrl.Get()}");
            VRCStringDownloader.LoadUrl(contributorsUrl, (IUdonEventReceiver)this);
        }

        public override void OnDeserialization()
        {
            if (_syncedChannel != _loadedChannel || _syncedRefreshEpoch != _loadedRefreshEpoch)
            {
                _loadedChannel = _syncedChannel;
                _loadedRefreshEpoch = _syncedRefreshEpoch;
                // Remote clients ALWAYS fetch read-only /vrc/channel/list so we never double-rotate the ring!
                LoadChannelList(Mathf.Clamp(_syncedChannel, 0, 2), false);
            }
        }

        public override void OnStringLoadSuccess(IVRCStringDownload result)
        {
            string url = result.Url != null ? result.Url.Get() : "";
            string body = result.Result;

            if (contributorsUrl != null && url == contributorsUrl.Get())
            {
                HandleContributorsJson(body);
                return;
            }

            int matchedChannel = MatchChannelIndexFromUrl(url, out bool wasRefresh);
            if (matchedChannel >= 0)
            {
                if (matchedChannel != _syncedChannel)
                {
                    Debug.Log($"[Hachimi#1641] Ignoring stale response for channel={matchedChannel} (active={_syncedChannel})");
                    return;
                }
                HandleChannelJson(body, matchedChannel, wasRefresh);
            }
        }

        public override void OnStringLoadError(IVRCStringDownload result)
        {
            string url = result.Url != null ? result.Url.Get() : "";
            Debug.LogWarning($"[Hachimi#1641] STRING_ERR code={result.ErrorCode} err={result.Error} url={url}");

            if (contributorsUrl != null && url == contributorsUrl.Get())
            {
                if (contributorsWallText != null)
                {
                    contributorsWallText.text = "开源贡献者荣誉墙";
                }
                if (contributorsNamesText != null)
                {
                    contributorsNamesText.text = "无法获取贡献者列表：请开启 Allow Untrusted URLs";
                }
                return;
            }

            SetStatus($"无法获取频道列表（{result.ErrorCode}）：请开启 Allow Untrusted URLs");
        }

        private int MatchChannelIndexFromUrl(string url, out bool isRefresh)
        {
            isRefresh = false;
            if (string.IsNullOrEmpty(url)) return -1;
            if (channelListUrls != null)
            {
                for (int i = 0; i < channelListUrls.Length; i++)
                {
                    if (channelListUrls[i] != null && channelListUrls[i].Get() == url) return i;
                }
            }
            if (channelRefreshUrls != null)
            {
                for (int i = 0; i < channelRefreshUrls.Length; i++)
                {
                    if (channelRefreshUrls[i] != null && channelRefreshUrls[i].Get() == url)
                    {
                        isRefresh = true;
                        return i;
                    }
                }
            }
            return -1;
        }

        private void HandleChannelJson(string json, int channelIdx, bool wasRefresh)
        {
            if (!VRCJson.TryDeserializeFromJson(json, out DataToken rootToken) || rootToken.TokenType != TokenType.DataDictionary)
            {
                Debug.LogError("[Hachimi#1641] Failed to deserialize channel JSON");
                SetStatus("无法解析频道数据");
                return;
            }

            DataDictionary root = rootToken.DataDictionary;
            string chTitle = GetString(root, "channel_title", GetChannelLabel(channelIdx));
            string bufRaw = GetString(root, "buffer", "a");
            string bufTag = string.IsNullOrEmpty(bufRaw) ? "A" : bufRaw.ToUpper();
            int bufOffset = GetInt(root, "buffer_offset", 0);
            int listRev = GetInt(root, "list_rev", 0);
            bool serverRefreshed = false;
            if (root.TryGetValue("refreshed", TokenType.Boolean, out DataToken refTok))
            {
                serverRefreshed = refTok.Boolean;
            }
            string updatedAt = GetString(root, "updated_at", "");
            if (updatedAt.Length >= 16) updatedAt = updatedAt.Substring(0, 16).Replace("T", " ");

            if (!root.TryGetValue("items", TokenType.DataList, out DataToken itemsToken))
            {
                Debug.LogError("[Hachimi#1641] Channel JSON missing items array");
                SetStatus("频道数据不完整");
                return;
            }

            // If this client triggered /vrc/channel/refresh, notify other players in room to pull read-only /vrc/channel/list!
            if (wasRefresh && Networking.IsOwner(gameObject))
            {
                _syncedChannel = channelIdx;
                _syncedRefreshEpoch++;
                _loadedChannel = channelIdx;
                _loadedRefreshEpoch = _syncedRefreshEpoch;
                RequestSerialization();
            }

            _currentBufferTag = bufTag;
            _currentBufferOffset = bufOffset;
            _currentListRev = listRev;

            // Bump batch ID so any in-flight cover download from a previous channel/batch is discarded cleanly!
            _coverBatchId++;
            int catalogLen = vinylCatalog != null ? vinylCatalog.Length : 0;
            for (int c = 0; c < catalogLen; c++)
            {
                _coverNeedsDownload[c] = false;
            }

            DataList items = itemsToken.DataList;
            int updatedSlots = 0;
            int queuedCovers = 0;
            float firstGainDb = 0f;

            for (int i = 0; i < items.Count; i++)
            {
                DataToken entryToken = items[i];
                if (entryToken.TokenType != TokenType.DataDictionary) continue;
                DataDictionary item = entryToken.DataDictionary;

                int backendSlot = GetInt(item, "slot", bufOffset + i);
                if (backendSlot < 0 || backendSlot >= SlotsPerChannel) continue;
                int wallIdx = GetInt(item, "wall_index", i);
                if (wallIdx < 0 || wallIdx >= catalogLen) continue;

                VinylRecordItem record = vinylCatalog[wallIdx];
                if (record == null) continue;

                string dispId = GetString(item, "display_id", "");
                string title = GetString(item, "title", $"Track #{wallIdx + 1}");
                string artist = GetString(item, "artist", "Unknown");
                string origin = GetString(item, "origin_title", "");
                int duration = GetInt(item, "duration_secs", 0);
                int plays = GetInt(item, "play_count", 0);
                float gainDb = ParseTrackGainDb(item);
                string coverRev = GetString(item, "cover_rev", "");

                if (wallIdx == 0) firstGainDb = gainDb;

                record.ApplyChannelMetadataWithGain(channelIdx, backendSlot, dispId, title, artist, origin, duration, plays, gainDb);
                updatedSlots++;

                if (turntableController != null)
                {
                    turntableController.OnWallTrackMetadataHydrated(channelIdx, backendSlot, dispId, title, artist, origin, duration, gainDb);
                }

                // Always re-download if cover is not fresh for this exact (channelIdx, backendSlot) or cover_rev changed!
                if (!record.HasFreshCoverFor(channelIdx, backendSlot) || string.IsNullOrEmpty(coverRev) || record.coverRev != coverRev)
                {
                    _pendingCoverRevs[wallIdx] = coverRev;
                    _pendingFlatSlots[wallIdx] = channelIdx * SlotsPerChannel + backendSlot;
                    _pendingBackendSlots[wallIdx] = backendSlot;
                    _pendingChannels[wallIdx] = channelIdx;
                    _coverNeedsDownload[wallIdx] = true;
                    queuedCovers++;
                }
            }

            _chartLoaded = true;
            Debug.Log($"[Hachimi#1641] CHANNEL_OK ch={channelIdx} ({chTitle}) buf={bufTag} offset={bufOffset} rev={listRev} refreshed={serverRefreshed} slots={updatedSlots} queuing={queuedCovers} rg0={firstGainDb:F2}");

            if (chartHeaderText != null)
            {
                chartHeaderText.text = $"基米黑胶唱片墙   <color=#FF8A3D>{chTitle} · {bufTag} 区</color>";
            }
            UpdateChannelPanelStatus($"{chTitle}（{bufTag} 区）");

            if (playerBridge != null)
            {
                playerBridge.OnChartMetadataUpdated();
            }

            string revPart = listRev > 0 ? $" · #{listRev}" : "";
            string timePart = (string.IsNullOrEmpty(updatedAt) || updatedAt.Length < 16) ? "" : $" · {updatedAt.Substring(11)} UTC";
            if (queuedCovers > 0)
            {
                _nextCoverCursor = 0;
                _coversLoadedCount = 0;
                _coversFailedCount = 0;
                _prioritySlot = -1;
                if (turntableController != null && !turntableController.IsPlayingRandomTrack() &&
                    turntableController.GetActiveChannel() == channelIdx)
                {
                    int activeNow = turntableController.GetActiveSlot();
                    if (activeNow >= 0 && activeNow < _coverNeedsDownload.Length && _coverNeedsDownload[activeNow])
                    {
                        _prioritySlot = activeNow;
                    }
                }
                SetStatus($"{chTitle}（{bufTag} 区）{revPart} · 正在加载封面（0/{queuedCovers}）");
                if (!_coverQueueActive)
                {
                    _coverQueueActive = true;
                    SendCustomEventDelayedSeconds(nameof(DownloadNextCover), 0.25f);
                }
            }
            else
            {
                SetStatus($"{chTitle}（{bufTag} 区）{revPart} · 封面已最新{timePart}");
            }
        }

        private void HandleContributorsJson(string json)
        {
            if (contributorsWallText == null && contributorsLeftColText == null) return;
            if (!VRCJson.TryDeserializeFromJson(json, out DataToken rootToken) || rootToken.TokenType != TokenType.DataDictionary)
            {
                Debug.LogWarning("[Hachimi#1641] CONTRIBUTORS_ERR failed to parse JSON");
                return;
            }

            DataDictionary root = rootToken.DataDictionary;
            string[] names = new string[0];
            int validCount = 0;

            if (root.TryGetValue("contributors", TokenType.DataList, out DataToken cListToken))
            {
                DataList cList = cListToken.DataList;
                names = new string[cList.Count];
                for (int i = 0; i < cList.Count; i++)
                {
                    DataToken item = cList[i];
                    string uname = "";
                    if (item.TokenType == TokenType.DataDictionary)
                    {
                        uname = GetString(item.DataDictionary, "username", "");
                    }
                    else if (item.TokenType == TokenType.String)
                    {
                        uname = item.String;
                    }
                    if (!string.IsNullOrEmpty(uname))
                    {
                        names[validCount] = uname;
                        validCount++;
                    }
                }
            }

            string summaryLine = "";
            int maxSummary = Mathf.Min(validCount, 6);
            for (int i = 0; i < maxSummary; i++)
            {
                if (summaryLine.Length > 0) summaryLine += " · ";
                summaryLine += names[i];
            }
            if (validCount > maxSummary) summaryLine += " …";
            if (string.IsNullOrEmpty(summaryLine)) summaryLine = "HachimiWorld Contributors";

            string leftCol = "";
            string rightCol = "";
            string fallbackLines = "";

            int maxDisplay = Mathf.Min(validCount, 8);
            int leftCount = (maxDisplay + 1) / 2;

            for (int i = 0; i < maxDisplay; i++)
            {
                string rankColor = i < 3 ? "#FF8A3D" : "#D9B26F";
                string numStr = (i + 1) < 10 ? "0" + (i + 1) : (i + 1).ToString();
                string displayName = TruncateVisualWidth(names[i], 18);
                string row = $"<color={rankColor}><b>{numStr}</b></color>  {displayName}";

                if (i < leftCount)
                {
                    if (leftCol.Length > 0) leftCol += "\n";
                    leftCol += row;
                }
                else
                {
                    if (rightCol.Length > 0) rightCol += "\n";
                    rightCol += row;
                }

                if (fallbackLines.Length > 0) fallbackLines += "\n";
                fallbackLines += $"{numStr}. {names[i]}";
            }

            if (validCount > maxDisplay)
            {
                if (rightCol.Length > 0) rightCol += "\n";
                rightCol += $"<color=#8F877C>…… 等共 {validCount} 位贡献者</color>";
            }

            if (contributorsNamesText != null)
            {
                contributorsNamesText.text = $"共 <color=#FF8A3D><b>{validCount}</b></color> 位开源贡献者  <color=#8C8275>·</color>  <color=#E8DFD2>{summaryLine}</color>";
            }
            if (contributorsLeftColText != null)
            {
                contributorsLeftColText.text = leftCol;
            }
            if (contributorsRightColText != null)
            {
                contributorsRightColText.text = rightCol;
            }
            if (contributorsWallText != null && contributorsLeftColText == null)
            {
                contributorsWallText.text = $"开源贡献者荣誉墙\n{summaryLine}\n\n{fallbackLines}";
            }
            Debug.Log($"[Hachimi#1641] CONTRIBUTORS_OK count={validCount} names={summaryLine}");
        }

        private string TruncateVisualWidth(string s, int maxUnits)
        {
            if (string.IsNullOrEmpty(s)) return "";
            int units = 0;
            for (int i = 0; i < s.Length; i++)
            {
                int w = s[i] > 127 ? 2 : 1;
                if (units + w > maxUnits)
                {
                    return s.Substring(0, i) + "…";
                }
                units += w;
            }
            return s;
        }

        private string GetChannelLabel(int channelIdx)
        {
            if (channelIdx == 1) return "实时推荐";
            if (channelIdx == 2) return "最新发布";
            return "本周热榜";
        }

        public void YieldCoverQueueForNowPlaying()
        {
            _yieldUntilTime = Time.realtimeSinceStartup + 7.5f;
        }

        public void ResumeCoverQueueNow()
        {
            _yieldUntilTime = 0f;
        }

        public void PrioritizeSlot(int wallSlot)
        {
            if (_coverNeedsDownload == null || wallSlot < 0 || wallSlot >= _coverNeedsDownload.Length) return;
            if (!_coverNeedsDownload[wallSlot] || wallSlot == _inFlightCoverSlot) return;
            _prioritySlot = wallSlot;
            if (!_coverQueueActive)
            {
                _coverQueueActive = true;
                SendCustomEventDelayedSeconds(nameof(DownloadNextCover), 0.15f);
            }
        }

        public void DownloadNextCover()
        {
            if (vinylCatalog == null)
            {
                _coverQueueActive = false;
                return;
            }

            float now = Time.realtimeSinceStartup;
            if (now < _yieldUntilTime)
            {
                float wait = Mathf.Clamp(_yieldUntilTime - now, 0.25f, 1.0f);
                SendCustomEventDelayedSeconds(nameof(DownloadNextCover), wait);
                return;
            }

            int maxLen = vinylCatalog.Length;
            int wallSlot = -1;
            if (_prioritySlot >= 0 && _prioritySlot < maxLen && _coverNeedsDownload[_prioritySlot])
            {
                wallSlot = _prioritySlot;
                _prioritySlot = -1;
            }
            else
            {
                _prioritySlot = -1;
                while (_nextCoverCursor < maxLen && !_coverNeedsDownload[_nextCoverCursor])
                {
                    _nextCoverCursor++;
                }
                if (_nextCoverCursor < maxLen)
                {
                    wallSlot = _nextCoverCursor;
                    _nextCoverCursor++;
                }
            }

            if (wallSlot < 0)
            {
                _coverQueueActive = false;
                _inFlightCoverSlot = -1;
                string chName = GetChannelLabel(_syncedChannel);
                SetStatus($"{chName}（{_currentBufferTag} 区）· 已加载 {_coversLoadedCount} 张封面");
                Debug.Log($"[Hachimi#1641] COVER_BATCH_DONE ch={_syncedChannel} buf={_currentBufferTag} loaded={_coversLoadedCount} failed={_coversFailedCount}");
                return;
            }

            int flatSlot = _pendingFlatSlots[wallSlot];
            VRCUrl url = null;
            if (channelCoverUrls != null && flatSlot >= 0 && flatSlot < channelCoverUrls.Length)
            {
                url = channelCoverUrls[flatSlot];
            }

            if (url == null || string.IsNullOrEmpty(url.Get()))
            {
                _coverNeedsDownload[wallSlot] = false;
                SendCustomEventDelayedSeconds(nameof(DownloadNextCover), 0.1f);
                return;
            }

            _inFlightCoverSlot = wallSlot;
            _inFlightBatchId = _coverBatchId;
            TextureInfo texInfo = new TextureInfo();
            texInfo.GenerateMipMaps = true;
            _imageDownloader.DownloadImage(url, null, (IUdonEventReceiver)this, texInfo);
        }

        public override void OnImageLoadSuccess(IVRCImageDownload result)
        {
            int wallSlot = _inFlightCoverSlot;
            int batchId = _inFlightBatchId;
            _inFlightCoverSlot = -1;

            // Ignore stale covers if the wall switched channels or rotated buffers while downloading!
            if (batchId == _coverBatchId && wallSlot >= 0 && vinylCatalog != null && wallSlot < vinylCatalog.Length)
            {
                _coverNeedsDownload[wallSlot] = false;
                _coversLoadedCount++;

                Texture2D tex = result.Result;
                VinylRecordItem record = vinylCatalog[wallSlot];
                if (record != null && tex != null)
                {
                    record.ApplyCoverTextureForSlot(_pendingChannels[wallSlot], _pendingBackendSlots[wallSlot], tex, _pendingCoverRevs[wallSlot]);
                }
                if (turntableController != null && tex != null)
                {
                    turntableController.OnWallCoverLoaded(_pendingChannels[wallSlot], _pendingBackendSlots[wallSlot], tex);
                }

                string chName = GetChannelLabel(_syncedChannel);
                string loadedUrl = result.Url != null ? result.Url.Get() : "";
                SetStatus($"{chName}（{_currentBufferTag} 区）· 正在加载封面（{_coversLoadedCount}/20）");
                Debug.Log($"[Hachimi#1641] COVER_OK wall={wallSlot} ch={_pendingChannels[wallSlot]} slot={_pendingBackendSlots[wallSlot]} size={(tex != null ? tex.width : 0)}x{(tex != null ? tex.height : 0)} url={loadedUrl}");
            }

            SendCustomEventDelayedSeconds(nameof(DownloadNextCover), coverThrottleSeconds);
        }

        public override void OnImageLoadError(IVRCImageDownload result)
        {
            int wallSlot = _inFlightCoverSlot;
            int batchId = _inFlightBatchId;
            _inFlightCoverSlot = -1;
            if (batchId == _coverBatchId && wallSlot >= 0 && wallSlot < _coverNeedsDownload.Length)
            {
                _coverNeedsDownload[wallSlot] = false;
                _coversFailedCount++;
            }
            string url = result != null && result.Url != null ? result.Url.Get() : "";
            string errStr = result != null ? result.Error.ToString() : "NullResult";
            string errMsg = result != null ? result.ErrorMessage : "";
            Debug.LogWarning($"[Hachimi#1641] COVER_ERR wall={wallSlot} err={errStr} msg={errMsg} url={url}");
            SendCustomEventDelayedSeconds(nameof(DownloadNextCover), coverThrottleSeconds);
        }

        private void OnDestroy()
        {
            if (_imageDownloader != null)
            {
                _imageDownloader.Dispose();
                _imageDownloader = null;
            }
        }

        public bool IsChartLoaded()
        {
            return _chartLoaded;
        }

        private void UpdateRefreshButtonLabels(int channelIdx)
        {
            if (refreshButtonLabels == null) return;
            string label = channelIdx == 1 ? "↻ 换一批" : "↻ 刷新";
            for (int i = 0; i < refreshButtonLabels.Length; i++)
            {
                if (refreshButtonLabels[i] != null)
                {
                    refreshButtonLabels[i].text = label;
                }
            }
        }

        private void UpdateChannelPanelStatus(string label)
        {
            if (channelPanelStatusText != null)
            {
                channelPanelStatusText.text = $"当前频道：{label}";
            }
        }

        private void SetStatus(string msg)
        {
            if (statusText != null)
            {
                statusText.text = msg;
            }
        }

        private string GetString(DataDictionary dict, string key, string fallback)
        {
            if (dict.TryGetValue(key, TokenType.String, out DataToken tok))
            {
                return tok.String;
            }
            return fallback;
        }

        private float ParseTrackGainDb(DataDictionary dict)
        {
            if (TryGetFloat(dict, "replay_gain", out float v)) return Mathf.Clamp(v, -18f, 6f);
            return 0f;
        }

        private bool TryGetFloat(DataDictionary dict, string key, out float value)
        {
            if (dict.TryGetValue(key, TokenType.Double, out DataToken dTok))
            {
                value = (float)dTok.Double;
                return true;
            }
            if (dict.TryGetValue(key, TokenType.Float, out DataToken fTok))
            {
                value = fTok.Float;
                return true;
            }
            if (dict.TryGetValue(key, TokenType.Int, out DataToken iTok))
            {
                value = iTok.Int;
                return true;
            }
            value = 0f;
            return false;
        }

        private int GetInt(DataDictionary dict, string key, int fallback)
        {
            if (dict.TryGetValue(key, TokenType.Double, out DataToken tok))
            {
                return (int)tok.Double;
            }
            if (dict.TryGetValue(key, TokenType.Int, out DataToken intTok))
            {
                return intTok.Int;
            }
            return fallback;
        }
    }
}
