Shader "HachimiWorld/CityTrafficTrails"
{
    Properties
    {
        _Color ("Trail Tint", Color) = (1.0, 0.78, 0.42, 1.0)
        _Speed ("Scroll Speed", Float) = 0.075
        _Density ("Car Density", Float) = 16.0
        _Intensity ("HDR Intensity", Float) = 2.6
        _Seed ("Lane Seed", Float) = 0.0
    }
    SubShader
    {
        Tags { "Queue"="Transparent+5" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend One One
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            fixed4 _Color;
            float _Speed;
            float _Density;
            float _Intensity;
            float _Seed;

            float hash11(float p)
            {
                p = frac(p * 0.1031);
                p *= p + 33.33;
                p *= p + p;
                return frac(p);
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                // Soft horizon fade at both ribbon ends so traffic streaks emerge & dissolve naturally
                float edgeFade = smoothstep(0.0, 0.14, i.uv.x) * smoothstep(1.0, 0.86, i.uv.x);

                // Vertical soft light-beam profile centered along highway lane (twin micro-streaks for depth)
                float dy = i.uv.y - 0.5;
                float laneCore = exp(-dy * dy * 48.0);
                float laneHalo = exp(-dy * dy * 10.0) * 0.35;

                // Dual layered procedural dashed traffic packets (varied organic spacing + long-exposure tail!)
                float u1 = i.uv.x * _Density - _Time.y * _Speed * _Density + _Seed;
                float cell1 = floor(u1);
                float f1 = frac(u1);
                float h1 = hash11(cell1 + _Seed * 7.13);
                float active1 = step(0.36, h1);
                float headPos1 = 0.25 + h1 * 0.50;
                float d1 = f1 - headPos1;
                // Asymmetric teardrop streak: bright crisp car head + silky tapered motion tail!
                float dir = _Speed >= 0.0 ? 1.0 : -1.0;
                float aligned1 = d1 * dir;
                float streak1 = aligned1 < 0.0
                    ? exp(aligned1 * 11.0)
                    : exp(-aligned1 * 38.0);
                streak1 *= active1 * (0.65 + 0.55 * hash11(cell1 * 2.31 + 1.7));

                // Secondary sparser fast lane for organic metropolitan flow
                float u2 = i.uv.x * (_Density * 0.62) - _Time.y * (_Speed * 1.38) * (_Density * 0.62) + _Seed + 19.4;
                float cell2 = floor(u2);
                float f2 = frac(u2);
                float h2 = hash11(cell2 + _Seed * 3.71 + 11.2);
                float active2 = step(0.54, h2);
                float aligned2 = (f2 - (0.30 + h2 * 0.40)) * dir;
                float streak2 = aligned2 < 0.0
                    ? exp(aligned2 * 9.0)
                    : exp(-aligned2 * 34.0);
                streak2 *= active2 * 0.85;

                // Subtle steady ambient viaduct glow beneath moving light packets
                float ambientRoad = 0.075 * laneHalo;

                float energy = ((streak1 + streak2) * (laneCore + laneHalo) + ambientRoad) * edgeFade * _Intensity;
                fixed3 col = _Color.rgb * energy;
                return fixed4(col, saturate(energy));
            }
            ENDCG
        }
    }
    Fallback Off
}
