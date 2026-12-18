using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// 20-band McIntosh / Pioneer VFD Segmented LED Spectrum Analyzer + Falling Peak-Hold Caps
    /// mounted along the bottom of the Now Playing display.
    /// Driven 100% by REAL live audio (NO fake sine-wave loop!):
    /// 1) Primary: AudioLink 3.1+ live GPU-to-CPU readback (ALPASS_DFT rows y=4,5 + 4-band envelope)
    ///    which works identically for VRChat PC AVPro, Quest AVPro, and UnityVideo!
    /// 2) Fallback: Direct volume-compensated AudioSource GetSpectrumData / GetOutputData
    ///    across AudioLink.audioSource & ProTV stereo speakers (WITHOUT checking isPlaying,
    ///    since VRCAVProVideoSpeaker injects audio natively with isPlaying == false!).
    /// When paused or silent, bars gently settle to a calm minimal resting baseline.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HiFiSpectrumVisualizer : UdonSharpBehaviour
    {
        [SerializeField] private Transform[] bars;
        [SerializeField] private Renderer[] barRenderers;
        [SerializeField] private Transform[] peakCaps;
        [SerializeField] private TurntableController turntableController;
        [SerializeField] private AudioLink.AudioLink audioLink;
        [SerializeField] private AudioSource sampledAudioSource;
        [SerializeField] private AudioSource[] candidateSpeakers;
        [SerializeField] private float minHeight = 0.022f;
        [SerializeField] private float maxHeight = 0.176f;
        [SerializeField] private float baseLocalY = -0.668f;
        [SerializeField] private float smoothUp = 24f;
        [SerializeField] private float smoothDown = 9.5f;
        [SerializeField] private float peakHoldSeconds = 0.28f;
        [SerializeField] private float peakFallGravity = 1.65f;

        private float[] _fft = new float[64];
        private float[] _pcm = new float[128];
        private float[] _subE = new float[4];
        private float[] _levels;
        private float[] _baseY;
        private float[] _bandTargets;
        private float[] _peakLevels;
        private float[] _peakHoldTimers;
        private float[] _peakFallVels;

        private MaterialPropertyBlock _barMpb;
        private int _levelPropId;
        private bool _useVfdShader = false;

        [System.NonSerialized] public float CurrentBassEnergy = 0.06f;
        [System.NonSerialized] public float CurrentMidEnergy = 0.06f;

        private float _lastLiveEnergy = 0f;
        private bool _hasLiveSignal = false;
        private float _maxPeakCapLevel = 0.08f;

        private void Start()
        {
            if (audioLink != null)
            {
                audioLink.EnableReadback();
            }

            _barMpb = new MaterialPropertyBlock();
            _levelPropId = VRCShader.PropertyToID("_Level");
            _useVfdShader = barRenderers != null && barRenderers.Length > 0;

            int n = _useVfdShader ? barRenderers.Length : (bars != null ? bars.Length : 0);
            if (n <= 0) return;

            _levels = new float[n];
            _baseY = new float[n];
            _bandTargets = new float[n];
            _peakLevels = new float[n];
            _peakHoldTimers = new float[n];
            _peakFallVels = new float[n];

            for (int i = 0; i < n; i++)
            {
                _levels[i] = 0.08f;
                _peakLevels[i] = 0.085f;
                _peakHoldTimers[i] = 0f;
                _peakFallVels[i] = 0f;

                if (bars != null && i < bars.Length && bars[i] != null)
                {
                    _baseY[i] = _useVfdShader
                        ? baseLocalY
                        : (bars[i].localPosition.y - bars[i].localScale.y * 0.5f);
                }
                else
                {
                    _baseY[i] = baseLocalY;
                }

                if (_useVfdShader && barRenderers[i] != null)
                {
                    barRenderers[i].GetPropertyBlock(_barMpb);
                    _barMpb.SetFloat(_levelPropId, _levels[i]);
                    barRenderers[i].SetPropertyBlock(_barMpb);
                }
            }
        }

        private void Update()
        {
            if (audioLink != null && !audioLink.audioDataToggle)
            {
                audioLink.EnableReadback();
            }

            if (_levels == null || _bandTargets == null) return;
            int n = _levels.Length;
            if (n <= 0) return;

            // 1. Sample REAL AudioLink live DFT readback (ALPASS_DFT rows y=4,5: indices 512..767, 256 log frequency bins!)
            bool gotLive = SampleFromAudioLink(n);

            // 2. Fallback: direct volume-compensated AudioSource GetSpectrumData / GetOutputData (NO isPlaying gate!)
            if (!gotLive)
            {
                gotLive = SampleFromLiveSpeakers(n);
            }

            _hasLiveSignal = gotLive;
            float dt = Time.deltaTime;
            float maxPeak = 0f;

            for (int i = 0; i < n; i++)
            {
                // When silent/paused, settle cleanly to a calm minimal resting baseline (ZERO fake sine-wave dancing!)
                float target = gotLive ? _bandTargets[i] : 0.08f;
                float rate = target > _levels[i] ? smoothUp : smoothDown;
                _levels[i] = Mathf.Lerp(_levels[i], target, Mathf.Clamp01(dt * rate));

                if (_useVfdShader)
                {
                    if (barRenderers != null && i < barRenderers.Length && barRenderers[i] != null && _barMpb != null)
                    {
                        barRenderers[i].GetPropertyBlock(_barMpb);
                        _barMpb.SetFloat(_levelPropId, _levels[i]);
                        barRenderers[i].SetPropertyBlock(_barMpb);
                    }
                }
                else if (bars != null && i < bars.Length && bars[i] != null)
                {
                    float h = Mathf.Lerp(minHeight, maxHeight, _levels[i]);
                    Vector3 sc = bars[i].localScale;
                    sc.y = h;
                    bars[i].localScale = sc;

                    Vector3 lp = bars[i].localPosition;
                    lp.y = _baseY[i] + h * 0.5f;
                    bars[i].localPosition = lp;
                }

                // Classic audiophile VFD Peak-Hold Cap ballistics: instant snap-up -> crisp hold -> smooth gravity fall!
                float quantizedBarTop = Mathf.Ceil(_levels[i] * 12f) / 12f;
                if (quantizedBarTop >= _peakLevels[i])
                {
                    _peakLevels[i] = quantizedBarTop;
                    _peakHoldTimers[i] = peakHoldSeconds;
                    _peakFallVels[i] = 0f;
                }
                else if (_peakHoldTimers[i] > 0f)
                {
                    _peakHoldTimers[i] -= dt;
                }
                else
                {
                    _peakFallVels[i] += peakFallGravity * dt;
                    _peakLevels[i] -= _peakFallVels[i] * dt;
                    if (_peakLevels[i] < quantizedBarTop)
                    {
                        _peakLevels[i] = quantizedBarTop;
                        _peakFallVels[i] = 0f;
                    }
                }

                if (_peakLevels[i] > maxPeak) maxPeak = _peakLevels[i];

                if (peakCaps != null && i < peakCaps.Length && peakCaps[i] != null)
                {
                    Vector3 pp = peakCaps[i].localPosition;
                    pp.y = _baseY[i] + Mathf.Clamp(_peakLevels[i], 0.083f, 1.0f) * maxHeight + 0.004f;
                    peakCaps[i].localPosition = pp;
                }
            }

            _maxPeakCapLevel = maxPeak;

            // Expose real low-band bass energy & mid-high energy (0..1) for AudioLinkAmbientPulse & Twin Analog VU Meter!
            int bassCount = Mathf.Min(5, n);
            if (bassCount > 0)
            {
                float sum = 0f;
                for (int b = 0; b < bassCount; b++) sum += _levels[b];
                CurrentBassEnergy = Mathf.Clamp01(sum / bassCount);
            }
            int midStart = Mathf.Min(5, n);
            int midEnd = Mathf.Min(15, n);
            if (midEnd > midStart)
            {
                float sumM = 0f;
                for (int m = midStart; m < midEnd; m++) sumM += _levels[m];
                CurrentMidEnergy = Mathf.Clamp01(sumM / (midEnd - midStart));
            }
            else
            {
                CurrentMidEnergy = CurrentBassEnergy;
            }
        }

        private bool SampleFromAudioLink(int n)
        {
            if (audioLink == null || !audioLink.audioDataToggle) return false;
            Color[] data = audioLink.audioData;
            if (data == null || data.Length < 768) return false;

            // AudioLink 4-band real-time smoothed energy (rows y=0..3, column x=0 -> indices 0, 128, 256, 384)
            float b0 = data[0].r;
            float b1 = data[128].r;
            float b2 = data[256].r;
            float b3 = data[384].r;

            // AudioLink 256-bin logarithmic DFT spectrum (rows y=4,5 -> indices 512..767, .b = smoothed normalized mag, .r = instant)
            float totalEnergy = b0 + b1 + b2 + b3;
            int minBin = 4;
            int maxBin = 224;
            int span = maxBin - minBin;

            for (int i = 0; i < n; i++)
            {
                int binStart = minBin + (i * span) / Mathf.Max(1, n);
                int binEnd = minBin + ((i + 1) * span) / Mathf.Max(1, n);
                if (binEnd <= binStart) binEnd = binStart + 1;

                float peak = 0f;
                float avg = 0f;
                int count = 0;
                for (int b = binStart; b < binEnd && b < 256; b++)
                {
                    Color c = data[512 + b];
                    float val = Mathf.Max(c.b, c.r * 0.78f);
                    if (val > peak) peak = val;
                    avg += val;
                    count++;
                }
                float dftBand = count > 0 ? (peak * 0.65f + (avg / count) * 0.35f) : 0f;
                totalEnergy += dftBand;

                // Subtle harmonic blend with the corresponding AudioLink 4-band envelope for punchy bass/treble clarity
                float bandEnv = (i < 5) ? b0 : (i < 10) ? b1 : (i < 15) ? b2 : b3;
                float gain = 1.25f + (i / (float)Mathf.Max(1, n - 1)) * 0.45f;
                float combined = (dftBand * 0.78f + bandEnv * 0.22f) * gain;
                _bandTargets[i] = Mathf.Clamp(combined, 0.08f, 1.0f);
            }

            _lastLiveEnergy = totalEnergy;
            return totalEnergy > 0.015f;
        }

        private bool SampleFromLiveSpeakers(int n)
        {
            // Check AudioLink's active dynamically-switched ProTV speaker first, then fallback speakers!
            AudioSource active = null;
            if (audioLink != null && audioLink.audioSource != null && audioLink.audioSource.gameObject.activeInHierarchy)
            {
                if (TryReadSpeaker(audioLink.audioSource, n)) return true;
                active = audioLink.audioSource;
            }
            if (sampledAudioSource != null && sampledAudioSource != active && sampledAudioSource.gameObject.activeInHierarchy)
            {
                if (TryReadSpeaker(sampledAudioSource, n)) return true;
            }
            if (candidateSpeakers != null)
            {
                for (int s = 0; s < candidateSpeakers.Length; s++)
                {
                    AudioSource cand = candidateSpeakers[s];
                    if (cand != null && cand != active && cand != sampledAudioSource && cand.gameObject.activeInHierarchy)
                    {
                        if (TryReadSpeaker(cand, n)) return true;
                    }
                }
            }
            _lastLiveEnergy = 0f;
            return false;
        }

        private bool TryReadSpeaker(AudioSource src, int n)
        {
            if (src == null || src.mute || !src.enabled) return false;
            // NEVER gate on src.isPlaying — VRChat VRCAVProVideoSpeaker feeds live audio while isPlaying == false!
            float volComp = 1.0f / Mathf.Max(src.volume, 0.08f);
            volComp = Mathf.Clamp(volComp, 1.0f, 6.0f);

            src.GetSpectrumData(_fft, 0, FFTWindow.BlackmanHarris);
            float specSum = 0f;
            for (int k = 1; k < 44; k++)
            {
                specSum += _fft[k];
            }

            if (specSum * volComp > 0.0004f)
            {
                for (int i = 0; i < n; i++)
                {
                    // Logarithmic-ish bin mapping across 64-bin FFT
                    float norm0 = i / (float)Mathf.Max(1, n);
                    float norm1 = (i + 1) / (float)Mathf.Max(1, n);
                    int b0 = Mathf.Clamp(1 + Mathf.FloorToInt(norm0 * norm0 * 40f), 1, _fft.Length - 1);
                    int b1 = Mathf.Clamp(1 + Mathf.CeilToInt(norm1 * norm1 * 40f), b0 + 1, _fft.Length);
                    float peak = 0f;
                    for (int b = b0; b < b1 && b < _fft.Length; b++)
                    {
                        if (_fft[b] > peak) peak = _fft[b];
                    }
                    float scaled = peak * volComp * (16f + i * 2.2f);
                    _bandTargets[i] = Mathf.Clamp(Mathf.Sqrt(Mathf.Max(0f, scaled)), 0.09f, 1.0f);
                }
                _lastLiveEnergy = specSum * volComp;
                return true;
            }

            // Secondary PCM check via GetOutputData (works on AVPro even if FFT returns zeros!)
            src.GetOutputData(_pcm, 0);
            float rmsSq = 0f;
            for (int k = 0; k < _pcm.Length; k++)
            {
                float v = _pcm[k];
                rmsSq += v * v;
            }
            float rms = Mathf.Sqrt(rmsSq / _pcm.Length) * volComp;
            if (rms > 0.004f)
            {
                // Compute coarse real spectral tilt from zero-crossings & sub-block energy (100% derived from live PCM, 0 GC!)
                int subLen = _pcm.Length / 4;
                for (int g = 0; g < 4; g++)
                {
                    float e = 0f;
                    int off = g * subLen;
                    for (int j = 1; j < subLen; j++)
                    {
                        float d = (g == 0) ? _pcm[off + j] : (_pcm[off + j] - _pcm[off + j - 1]);
                        e += d * d;
                    }
                    _subE[g] = Mathf.Clamp01(Mathf.Sqrt(e / subLen) * volComp * (2.6f + g * 1.1f));
                }
                for (int i = 0; i < n; i++)
                {
                    float f = (i / (float)Mathf.Max(1, n - 1)) * 3.0f;
                    int idx0 = Mathf.Clamp(Mathf.FloorToInt(f), 0, 2);
                    float frac = f - idx0;
                    float val = Mathf.Lerp(_subE[idx0], _subE[idx0 + 1], frac);
                    _bandTargets[i] = Mathf.Clamp(val, 0.09f, 1.0f);
                }
                _lastLiveEnergy = rms;
                return true;
            }

            return false;
        }

        public float GetLiveAudioEnergy() => _lastLiveEnergy;
        public bool HasLiveAudioSignal() => _hasLiveSignal;
        public float GetMaxPeakCapLevel() => _maxPeakCapLevel;
    }
}
