Shader "HachimiWorld/NightCloudWisps"
{
    Properties
    {
        _Color ("Cloud Tint", Color) = (0.525, 0.620, 0.792, 0.22)
        _HighlightColor ("Moonlit Rim Tint", Color) = (0.76, 0.84, 0.96, 0.30)
        _Speed ("Drift Speed", Float) = 0.012
        _ScaleX ("Noise Scale X", Float) = 3.8
        _ScaleY ("Noise Scale Y", Float) = 2.6
        _Density ("Cloud Density", Range(0.1, 2.0)) = 1.05
    }
    SubShader
    {
        Tags { "Queue"="Transparent-20" "RenderType"="Transparent" "IgnoreProjector"="True" }
        LOD 100
        Blend SrcAlpha OneMinusSrcAlpha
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
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            fixed4 _Color;
            fixed4 _HighlightColor;
            float _Speed;
            float _ScaleX;
            float _ScaleY;
            float _Density;

            float hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float vnoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = hash21(i);
                float b = hash21(i + float2(1.0, 0.0));
                float c = hash21(i + float2(0.0, 1.0));
                float d = hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            float fbm3(float2 p)
            {
                float v = 0.0;
                v += 0.56 * vnoise(p);
                v += 0.29 * vnoise(p * 2.13 + float2(17.3, 9.1));
                v += 0.15 * vnoise(p * 4.31 + float2(3.7, 27.9));
                return v;
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float t = _Time.y * _Speed;
                float2 p1 = float2(i.uv.x * _ScaleX + t, i.uv.y * _ScaleY);
                float2 p2 = float2(i.uv.x * (_ScaleX * 1.45) + t * 1.65 + 4.2, i.uv.y * (_ScaleY * 1.35) + 1.8);

                float n1 = fbm3(p1);
                float n2 = fbm3(p2);
                float wisp = smoothstep(0.36, 0.78, n1 * 0.68 + n2 * 0.36);

                // Smooth 4-edge elliptical feather so the sky quad NEVER shows a rectangular border
                float edgeX = smoothstep(0.0, 0.22, i.uv.x) * smoothstep(1.0, 0.78, i.uv.x);
                float edgeY = smoothstep(0.0, 0.28, i.uv.y) * smoothstep(1.0, 0.72, i.uv.y);
                float2 centered = (i.uv - 0.5) * float2(2.0, 2.0);
                float radialFade = 1.0 - smoothstep(0.55, 1.0, length(centered));
                float mask = edgeX * edgeY * (0.45 + 0.55 * radialFade);

                float rim = smoothstep(0.45, 0.85, i.uv.y) * smoothstep(0.42, 0.82, n2);
                fixed3 rgb = lerp(_Color.rgb, _HighlightColor.rgb, rim * 0.55);
                fixed alpha = saturate(wisp * mask * _Color.a * _Density);

                return fixed4(rgb, alpha);
            }
            ENDCG
        }
    }
    Fallback Off
}
