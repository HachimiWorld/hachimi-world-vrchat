using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace HachimiWorld
{
    /// <summary>
    /// Lightweight local-only ambient micro-animation controller that brings the lounge alive:
    /// - Smoothly spins the twin cassette tape reels on the Secret 404 tabletop cassette deck.
    /// - Gently flickers candle flame tips across all 4 brass candelabras & 2 balcony hurricane lanterns via MPB (0 realtime lights!).
    /// - Gently twinkles Christmas tree, loft garland & terrace pine micro-LED fairy lights via MPB (0 material leaks!).
    /// - Slowly rotates the 2F Loft celestial constellation projection canopy when active.
    /// - Smoothly animates the bar turntable tonearm onto the LP groove while playing.
    /// - Pulses distant metropolitan skyline rooftop aviation beacons asynchronously via MPB.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HachimiAmbientLife : UdonSharpBehaviour
    {
        [Header("Secret 404 Cassette Deck Reels")]
        [SerializeField] private Transform cassetteReelLeft;
        [SerializeField] private Transform cassetteReelRight;
        [SerializeField] private float reelRpm = 22f;

        [Header("Organic Candle Flame Flicker Lights")]
        [SerializeField] private Light[] candleLights;
        [SerializeField] private float[] candleBaseIntensities;

        [Header("Sprint 6: MPB Candle Flame Flicker & Fairy-Light Micro-LED Twinkle (0 Realtime Lights!)")]
        [SerializeField] private Renderer[] candleFlameRenderers;
        [SerializeField] private int[] candleFlameMatIndices;
        [SerializeField] private Renderer[] fairyTwinkleRenderers;
        [SerializeField] private int[] fairyTwinkleMatIndices;

        [Header("2F Loft Constellation Dome")]
        [SerializeField] private Transform constellationDome;
        [SerializeField] private float domeRotateDegPerSec = 2.4f;

        [Header("Bar Turntable Tonearm Tracking")]
        [SerializeField] private Transform tonearmPivot;
        [SerializeField] private TurntableController turntableController;

        [Header("Metropolitan Skyline Pulsing Rooftop Beacons")]
        [SerializeField] private Renderer[] cityBeaconRenderers;

        private float _tonearmAngle = 0f;
        private Quaternion _tonearmRestRot;
        private bool _hasTonearmRest = false;
        private MaterialPropertyBlock _beaconMpb;
        private int _emId;
        private Color _beaconBaseColor = new Color(1.0f, 0.24f, 0.12f, 1.0f);
        private Color _candleFlameBaseColor = new Color(1.0f, 0.68f, 0.28f, 1.0f);
        private Color _fairyGoldBaseColor = new Color(1.0f, 0.82f, 0.44f, 1.0f);

        private void Start()
        {
            _beaconMpb = new MaterialPropertyBlock();
            _emId = VRCShader.PropertyToID("_EmissionColor");
            if (tonearmPivot != null)
            {
                _tonearmRestRot = tonearmPivot.localRotation;
                _hasTonearmRest = true;
            }
            if (candleLights != null && (candleBaseIntensities == null || candleBaseIntensities.Length != candleLights.Length))
            {
                candleBaseIntensities = new float[candleLights.Length];
                for (int i = 0; i < candleLights.Length; i++)
                {
                    candleBaseIntensities[i] = candleLights[i] != null ? candleLights[i].intensity : 1.0f;
                }
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            float t = Time.time;

            // 1. Spin 404 tabletop cassette deck twin brass reels (FBX Lcl Rotation -90,0,0 -> local +Y is spool axle)
            float reelDelta = reelRpm * 6f * dt;
            if (cassetteReelLeft != null) cassetteReelLeft.Rotate(0f, -reelDelta, 0f, Space.Self);
            if (cassetteReelRight != null) cassetteReelRight.Rotate(0f, -reelDelta * 0.86f, 0f, Space.Self);

            // 2. Gentle organic twin-sine candle flicker on optional lights
            if (candleLights != null && candleBaseIntensities != null)
            {
                for (int i = 0; i < candleLights.Length; i++)
                {
                    Light l = candleLights[i];
                    if (l == null || !l.gameObject.activeInHierarchy) continue;
                    float ph = t * (4.2f + i * 0.7f) + i * 1.9f;
                    float wave = Mathf.Sin(ph) * 0.55f + Mathf.Sin(ph * 2.37f) * 0.30f + Mathf.Sin(ph * 5.13f) * 0.15f;
                    l.intensity = candleBaseIntensities[i] * (1.0f + wave * 0.085f);
                }
            }

            // 2b. Sprint 6: Multi-harmonic organic MPB candle flame flicker across all 4 candelabras + 2 balcony lanterns!
            if (candleFlameRenderers != null && _beaconMpb != null)
            {
                for (int i = 0; i < candleFlameRenderers.Length; i++)
                {
                    Renderer r = candleFlameRenderers[i];
                    if (r == null || !r.gameObject.activeInHierarchy) continue;
                    int matIdx = (candleFlameMatIndices != null && i < candleFlameMatIndices.Length) ? candleFlameMatIndices[i] : 0;
                    float ph = t * (4.6f + (i % 5) * 0.65f) + i * 2.13f;
                    float wave = Mathf.Sin(ph) * 0.50f + Mathf.Sin(ph * 2.41f) * 0.32f + Mathf.Cos(ph * 5.27f) * 0.18f;
                    float hdr = Mathf.Lerp(1.18f, 2.28f, 0.5f + 0.5f * wave);
                    r.GetPropertyBlock(_beaconMpb, matIdx);
                    _beaconMpb.SetColor(_emId, _candleFlameBaseColor * hdr);
                    r.SetPropertyBlock(_beaconMpb, matIdx);
                }
            }

            // 2c. Sprint 6: Warm champagne-gold micro-LED fairy light twinkle on Christmas Tree, Loft Garlands & Balcony Pines!
            if (fairyTwinkleRenderers != null && _beaconMpb != null)
            {
                for (int i = 0; i < fairyTwinkleRenderers.Length; i++)
                {
                    Renderer r = fairyTwinkleRenderers[i];
                    if (r == null || !r.gameObject.activeInHierarchy) continue;
                    // Let HachimiChristmasTree own Tree_FairyLights & Tree_StarTopper MPB color + twinkle so cycling 4 holiday palettes is never overwritten!
                    if (r.gameObject.name == "Tree_FairyLights" || r.gameObject.name == "Tree_StarTopper") continue;
                    int matIdx = (fairyTwinkleMatIndices != null && i < fairyTwinkleMatIndices.Length) ? fairyTwinkleMatIndices[i] : 0;
                    float ph = t * (1.85f + (i % 4) * 0.42f) + i * 1.47f;
                    float twinkle = 0.5f + 0.5f * (Mathf.Sin(ph) * 0.68f + Mathf.Cos(ph * 2.17f) * 0.32f);
                    float hdr = Mathf.Lerp(1.55f, 2.65f, twinkle);
                    r.GetPropertyBlock(_beaconMpb, matIdx);
                    _beaconMpb.SetColor(_emId, _fairyGoldBaseColor * hdr);
                    r.SetPropertyBlock(_beaconMpb, matIdx);
                }
            }

            // 3. Slow dreamy rotation of the 2F Loft constellation ceiling SpotLight projection around World Y
            if (constellationDome != null && constellationDome.gameObject.activeInHierarchy)
            {
                constellationDome.Rotate(0f, domeRotateDegPerSec * dt, 0f, Space.World);
            }

            // 4. Subtle live turntable tonearm micro-tracking wobble while playing
            if (_hasTonearmRest && tonearmPivot != null)
            {
                float target = 16.5f + Mathf.Sin(t * 1.6f) * 0.35f;
                _tonearmAngle = Mathf.Lerp(_tonearmAngle, target, dt * 2.5f);
                tonearmPivot.localRotation = _tonearmRestRot * Quaternion.Euler(0f, _tonearmAngle, 0f);
            }

            // 5. Slow asynchronous aviation beacon breathing atop distant metropolitan skyscrapers (0 realtime lights, MPB-safe!)
            if (cityBeaconRenderers != null && _beaconMpb != null)
            {
                for (int i = 0; i < cityBeaconRenderers.Length; i++)
                {
                    Renderer r = cityBeaconRenderers[i];
                    if (r == null || !r.gameObject.activeInHierarchy) continue;
                    float speed = 1.65f + (i % 4) * 0.32f;
                    float pulse = 0.5f + 0.5f * Mathf.Sin(t * speed + i * 1.73f);
                    float hdr = Mathf.Lerp(0.32f, 2.60f, pulse * pulse);
                    r.GetPropertyBlock(_beaconMpb);
                    _beaconMpb.SetColor(_emId, _beaconBaseColor * hdr);
                    r.SetPropertyBlock(_beaconMpb);
                }
            }
        }
    }
}
