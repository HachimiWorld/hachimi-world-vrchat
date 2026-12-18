using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

namespace HachimiWorld
{
    /// <summary>
    /// Hachimi Shrine Omikuji Fortune Shaker ("基米神社求签筒").
    /// Clicking shakes the hexagonal walnut box with authentic bamboo-stick rattle SFX,
    /// pops up the fortune stick, syncs the witty fortune to everyone in the room,
    /// and bursts golden sparkles on 大吉 / 隐藏 SSR draws!
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class HachimiFortuneShaker : UdonSharpBehaviour
    {
        [Header("Animated Parts")]
        [SerializeField] private Transform shakerBoxTransform;
        [SerializeField] private Transform fortuneStickTransform;

        [Header("Audio & Celebration VFX")]
        [SerializeField] private AudioSource shakeAudio;
        [SerializeField] private AudioSource jackpotChimeAudio;
        [SerializeField] private ParticleSystem celebrationParticles;

        [Header("Synced Fortune Display Plaque")]
        [SerializeField] private Text fortuneRankText;
        [SerializeField] private Text fortuneBodyText;
        [SerializeField] private Text fortuneDrawerText;

        [Header("Timing")]
        [SerializeField] private float drawCooldownSeconds = 1.6f;

        [UdonSynced] private int _fortuneIndex = -1;
        [UdonSynced] private string _drawerName = "";
        [UdonSynced] private int _drawEpoch = 0;

        private Vector3 _boxHomeLocalPos;
        private Quaternion _boxHomeLocalRot;
        private Vector3 _stickHomeLocalPos;
        private float _shakeTimer = 0f;
        private float _lastDrawTime = -10f;
        private int _appliedEpoch = -1;

        private string[] _ranks;
        private string[] _bodies;
        private bool[] _isJackpot;

        private void Start()
        {
            InteractionText = "摇签";
            InitFortuneTable();
            if (shakerBoxTransform != null)
            {
                _boxHomeLocalPos = shakerBoxTransform.localPosition;
                _boxHomeLocalRot = shakerBoxTransform.localRotation;
            }
            if (fortuneStickTransform != null)
            {
                _stickHomeLocalPos = fortuneStickTransform.localPosition;
            }
            RefreshPlaque();
        }

        private void InitFortuneTable()
        {
            _ranks = new string[]
            {
                "★ 特别签 · 深夜留白",
                "★ 大吉 · 顺心如意",
                "★ 大吉 · 好歌相逢",
                "★ 大吉 · 窗外晴空",
                "中吉 · 慢调时光",
                "中吉 · 暖茶一杯",
                "中吉 · 渐入佳境",
                "中吉 · 阁楼好梦",
                "吉 · 偶遇同好",
                "吉 · 一曲入耳",
                "吉 · 诸事平稳",
                "吉 · 晚风正好",
                "小吉 · 放慢脚步",
                "小吉 · 随手一首",
                "小吉 · 偷得半日闲",
                "末吉 · 静待转机"
            };

            _bodies = new string[]
            {
                "今晚不必急着赶路，\n挑一张顺眼的唱片，听完这一整面再走。",
                "今天的好运气藏在细节里，\n适合和朋友在吧台边聊聊天、喝一杯。",
                "随手点开的一首歌，\n也许正好就是今晚想听的那段旋律。",
                "夜色刚好，窗外灯火安静，\n适合去西窗台摇一下风铃，看一颗流星。",
                "把灯光调暗一点，靠在沙发上发会儿呆，\n什么都不做，也算度过了一个好夜晚。",
                "热饮已经温好，节奏不必太快，\n去二楼阁楼坐一会儿，听几首轻缓的歌。",
                "最近卡住的小事很快会有眉目，\n先让耳朵休息一下，答案自然会浮出来。",
                "阁楼上的小夜灯已经点亮，\n今晚会睡个安稳的好觉。",
                "等会儿走进房间的人，\n说不定刚好也喜欢你正在听的这一首。",
                "试试切到「实时推荐」换一批，\n角落里也许藏着今天最对胃口的那张黑胶。",
                "平平淡淡但踏实顺遂的一天，\n忙完手头的事，记得早点休息。",
                "窗外虽然是深夜，但屋里一直暖着，\n可以在茶几上随手画点什么留作纪念。",
                "觉得节奏太赶的时候，不如换一首慢歌，\n深呼吸一次，把今天剩下的事慢慢收尾。",
                "不知道下一首听什么也没关系，\n把选择交给全站随机播放就好。",
                "难得有一段只属于自己的安静时间，\n关掉外界的催促，专心听完手边这首歌。",
                "暂时的留白也是乐章的一部分，\n今晚好好休息，明天状态会慢慢回升。"
            };

            _isJackpot = new bool[]
            {
                true, true, true, true,
                false, false, false, false,
                false, false, false, false,
                false, false, false, false
            };
        }

        private void Update()
        {
            if (_shakeTimer > 0f)
            {
                _shakeTimer -= Time.deltaTime;
                float norm = Mathf.Clamp01(_shakeTimer / 0.85f);
                if (shakerBoxTransform != null)
                {
                    float sway = Mathf.Sin(norm * Mathf.PI * 10f) * 14f * norm;
                    float bob = Mathf.Abs(Mathf.Sin(norm * Mathf.PI * 8f)) * 0.022f * norm;
                    shakerBoxTransform.localPosition = _boxHomeLocalPos + new Vector3(0f, bob, 0f);
                    shakerBoxTransform.localRotation = _boxHomeLocalRot * Quaternion.Euler(sway * 0.45f, 0f, sway);
                }
                if (fortuneStickTransform != null)
                {
                    // Stick slides upward smoothly while staying physically anchored inside the brass rim (zero air gap!)
                    float pop = (1f - norm) * 0.020f;
                    fortuneStickTransform.localPosition = _stickHomeLocalPos + new Vector3(0f, pop, 0f);
                }

                if (_shakeTimer <= 0f && shakerBoxTransform != null)
                {
                    shakerBoxTransform.localPosition = _boxHomeLocalPos;
                    shakerBoxTransform.localRotation = _boxHomeLocalRot;
                }
            }
        }

        public override void Interact()
        {
            DrawFortune();
        }

        public void DrawFortune()
        {
            float now = Time.realtimeSinceStartup;
            if (now - _lastDrawTime < drawCooldownSeconds) return;
            _lastDrawTime = now;

            if (_ranks == null || _ranks.Length == 0) InitFortuneTable();

            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }

            // Pick a fresh fortune (slightly rarer SSR weight at index 0)
            int roll = UnityEngine.Random.Range(0, 100);
            int picked = (roll < 7) ? 0 : UnityEngine.Random.Range(1, _ranks.Length);
            if (picked == _fortuneIndex && _ranks.Length > 2)
            {
                picked = (picked % (_ranks.Length - 1)) + 1;
            }

            _fortuneIndex = picked;
            _drawerName = (Networking.LocalPlayer != null && !string.IsNullOrEmpty(Networking.LocalPlayer.displayName))
                ? Networking.LocalPlayer.displayName
                : "深夜旅人";
            _drawEpoch++;
            _appliedEpoch = _drawEpoch;

            RequestSerialization();
            PlayDrawFx();
            RefreshPlaque();
        }

        public int GetLastFortuneIndex()
        {
            return _fortuneIndex;
        }

        public string GetCurrentRankText()
        {
            return fortuneRankText != null ? fortuneRankText.text : "";
        }

        public override void OnDeserialization()
        {
            if (_drawEpoch != _appliedEpoch)
            {
                _appliedEpoch = _drawEpoch;
                PlayDrawFx();
            }
            RefreshPlaque();
        }

        private void PlayDrawFx()
        {
            _shakeTimer = 0.85f;
            if (shakeAudio != null && shakeAudio.clip != null)
            {
                shakeAudio.pitch = UnityEngine.Random.Range(0.95f, 1.05f);
                shakeAudio.PlayOneShot(shakeAudio.clip, 0.90f);
            }

            bool jackpot = _isJackpot != null && _fortuneIndex >= 0 && _fortuneIndex < _isJackpot.Length && _isJackpot[_fortuneIndex];
            if (jackpot)
            {
                if (celebrationParticles != null) celebrationParticles.Play();
                if (jackpotChimeAudio != null && jackpotChimeAudio.clip != null)
                {
                    jackpotChimeAudio.PlayOneShot(jackpotChimeAudio.clip, 0.55f);
                }
            }
        }

        private void RefreshPlaque()
        {
            if (_ranks == null) InitFortuneTable();

            if (_fortuneIndex < 0 || _fortuneIndex >= _ranks.Length)
            {
                if (fortuneRankText != null) fortuneRankText.text = "深夜求签";
                if (fortuneBodyText != null) fortuneBodyText.text = "摇动左侧签筒\n抽取今日一签";
                if (fortuneDrawerText != null) fortuneDrawerText.text = "全房间同步";
                return;
            }

            bool jackpot = _isJackpot[_fortuneIndex];
            if (fortuneRankText != null)
            {
                fortuneRankText.text = _ranks[_fortuneIndex];
                fortuneRankText.color = jackpot
                    ? new Color(1.0f, 0.72f, 0.28f)
                    : new Color(0.96f, 0.92f, 0.84f);
            }
            if (fortuneBodyText != null)
            {
                fortuneBodyText.text = _bodies[_fortuneIndex];
            }
            if (fortuneDrawerText != null)
            {
                fortuneDrawerText.text = $"抽签人：{_drawerName} · 第 {_drawEpoch} 签";
            }
        }
    }
}
