using System;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Live Instance Guest Counter & Join/Leave Room Log Board on South Entrance Wall.
    /// Uses Manual Sync so the Instance Master maintains a rolling 10-entry join/leave log
    /// (with HH:mm timestamps & total session visitor count) that late-joiners immediately see.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class HachimiGuestCounter : UdonSharpBehaviour
    {
        private const int MaxLogEntries = 10;

        [SerializeField] private Text countText;
        [SerializeField] private Text moodBadgeText;
        [SerializeField] private Text logBodyText;
        [SerializeField] private Text footerStatsText;
        [SerializeField] private EnvironmentController environmentController;

        // Compact newline-delimited ring buffer: "HH:mm\t1|0\tdisplayName" (newest first, <= 10 lines)
        [UdonSynced] private string _syncedLogPayload = "";
        [UdonSynced] private int _totalJoinCount = 0;

        private string[] _entries;
        private int _entryCount = 0;
        private int _lastDisplayedCount = 0;
        private bool _initialized = false;

        private void EnsureInitialized()
        {
            if (_initialized) return;
            _initialized = true;
            _entries = new string[MaxLogEntries];
            _entryCount = 0;
            if (!string.IsNullOrEmpty(_syncedLogPayload))
            {
                HydrateEntriesFromPayload(_syncedLogPayload);
            }
        }

        private void Start()
        {
            EnsureInitialized();
            RefreshDisplay();
            RenderLog();
        }

        public override void OnPlayerJoined(VRCPlayerApi player)
        {
            EnsureInitialized();
            if (Networking.IsOwner(gameObject) && Utilities.IsValid(player))
            {
                string rawName = !string.IsNullOrEmpty(player.displayName) ? player.displayName : "访客";
                AppendLogEntry(true, rawName);
                _totalJoinCount++;
                SerializeLogAndSync();
            }
            RefreshDisplay();
            RenderLog();
        }

        public override void OnPlayerLeft(VRCPlayerApi player)
        {
            EnsureInitialized();
            if (Networking.IsOwner(gameObject) && player != null)
            {
                string rawName = !string.IsNullOrEmpty(player.displayName) ? player.displayName : "访客";
                AppendLogEntry(false, rawName);
                SerializeLogAndSync();
            }
            // During OnPlayerLeft in VRChat, GetPlayerCount() may still include the leaving player on that frame;
            // schedule a 0.25s delayed refresh in addition to immediate update for 100% accuracy!
            RefreshDisplay();
            RenderLog();
            SendCustomEventDelayedSeconds(nameof(RefreshDisplay), 0.25f);
        }

        public override void OnOwnershipTransferred(VRCPlayerApi newOwner)
        {
            EnsureInitialized();
            if (newOwner != null && newOwner.isLocal && !string.IsNullOrEmpty(_syncedLogPayload))
            {
                HydrateEntriesFromPayload(_syncedLogPayload);
                RenderLog();
            }
        }

        public override void OnDeserialization()
        {
            EnsureInitialized();
            HydrateEntriesFromPayload(_syncedLogPayload);
            RefreshDisplay();
            RenderLog();
        }

        private void AppendLogEntry(bool isJoin, string rawName)
        {
            DateTime now = DateTime.Now;
            string hm = $"{now.Hour:00}:{now.Minute:00}";
            string cleanName = SanitizePayloadName(rawName);
            string record = $"{hm}\t{(isJoin ? "1" : "0")}\t{cleanName}";

            // Shift existing entries down (newest at index 0)
            int newCount = Mathf.Min(_entryCount + 1, MaxLogEntries);
            for (int i = newCount - 1; i > 0; i--)
            {
                _entries[i] = _entries[i - 1];
            }
            _entries[0] = record;
            _entryCount = newCount;
        }

        private void SerializeLogAndSync()
        {
            string payload = "";
            for (int i = 0; i < _entryCount; i++)
            {
                if (string.IsNullOrEmpty(_entries[i])) continue;
                if (payload.Length > 0) payload += "\n";
                payload += _entries[i];
            }
            _syncedLogPayload = payload;
            RequestSerialization();
        }

        private void HydrateEntriesFromPayload(string payload)
        {
            _entryCount = 0;
            if (string.IsNullOrEmpty(payload)) return;

            string[] lines = payload.Split('\n');
            int limit = Mathf.Min(lines.Length, MaxLogEntries);
            for (int i = 0; i < limit; i++)
            {
                if (string.IsNullOrEmpty(lines[i])) continue;
                _entries[_entryCount] = lines[i];
                _entryCount++;
            }
        }

        private void RenderLog()
        {
            if (logBodyText != null)
            {
                if (_entryCount <= 0)
                {
                    logBodyText.text = "<color=#7E756B>暂无进出记录……</color>";
                }
                else
                {
                    string built = "";
                    for (int i = 0; i < _entryCount; i++)
                    {
                        string line = _entries[i];
                        if (string.IsNullOrEmpty(line)) continue;
                        string[] parts = line.Split('\t');
                        if (parts.Length < 3) continue;

                        string hm = parts[0];
                        bool isJoin = parts[1] == "1";
                        string safeName = EscapeRichText(TruncateVisualWidth(parts[2], 14));

                        string row = isJoin
                            ? $"<color=#8C8275>{hm}</color>  <color=#FF7E32>◆</color>  <color=#F6F0E6>{safeName}</color>  <color=#A89E92>加入了房间</color>"
                            : $"<color=#8C8275>{hm}</color>  <color=#94C33E>◆</color>  <color=#D4CBBF>{safeName}</color>  <color=#857B70>离开了房间</color>";

                        if (built.Length > 0) built += "\n";
                        built += row;
                    }
                    logBodyText.text = built;
                }
            }

            if (footerStatsText != null)
            {
                int total = Mathf.Max(_totalJoinCount, Mathf.Max(1, VRCPlayerApi.GetPlayerCount()));
                footerStatsText.text = $"本场累计到访 {total} 人次  ·  保留最近 {MaxLogEntries} 条";
            }
        }

        public void RefreshDisplay()
        {
            int count = VRCPlayerApi.GetPlayerCount();
            if (count < 1) count = 1;
            _lastDisplayedCount = count;

            string moodName = "深夜小酒馆";
            if (environmentController != null)
            {
                int preset = environmentController.GetCurrentPreset();
                if (preset == 1) moodName = "雨夜黑胶";
                else if (preset == 2) moodName = "午后阳光";
            }

            if (countText != null)
            {
                countText.text = $"当前在线 {count} 人  ·  {moodName}";
            }

            if (moodBadgeText != null)
            {
                moodBadgeText.text = $"当前氛围：{moodName}";
            }
        }

        private string SanitizePayloadName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "访客";
            string s = raw.Replace("\t", " ").Replace("\n", " ").Replace("\r", "").Trim();
            if (s.Length > 28) s = s.Substring(0, 28);
            return string.IsNullOrEmpty(s) ? "访客" : s;
        }

        private string EscapeRichText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("<", "‹").Replace(">", "›");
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

        public int GetLastDisplayedCount() => _lastDisplayedCount;
    }
}
