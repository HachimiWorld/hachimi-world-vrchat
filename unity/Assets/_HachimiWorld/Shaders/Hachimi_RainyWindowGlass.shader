Shader "HachimiWorld/RainyWindowGlass"
{
    Properties
    {
        _RainAmount ("Rain Intensity", Range(0, 1)) = 0.52
        _DropScale ("Droplet Grid Scale", Float) = 3.85
        _GlassTint ("Glass Base Tint", Color) = (0.05, 0.10, 0.18, 0.045)
        _FresnelColor ("Edge Reflection Tint", Color) = (0.74, 0.84, 0.96, 1.0)
        _FresnelPower ("Fresnel Power", Range(1, 6)) = 3.8
        _FresnelStrength ("Fresnel Strength", Range(0, 0.6)) = 0.12
        _DropHighlight ("Droplet Specular", Range(0, 2.0)) = 0.56
        _DropContrast ("Droplet Rim Alpha", Range(0, 1.0)) = 0.14
        _MistAlpha ("Condensation Mist Alpha", Range(0, 0.3)) = 0.022
        _Speed ("Rain Slide Speed", Float) = 0.20
    }

    SubShader
    {
        // Pure alpha-blended procedural rainy glass — ZERO GrabPass, 100% VR Single-Pass Instanced & Quest safe!
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" "IgnoreProjector"="True" }
        LOD 200

        Pass
        {
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            float _RainAmount;
            float _DropScale;
            fixed4 _GlassTint;
            fixed4 _FresnelColor;
            float _FresnelPower;
            float _FresnelStrength;
            float _DropHighlight;
            float _DropContrast;
            float _MistAlpha;
            float _Speed;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                float3 worldPos : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float N21(float2 p)
            {
                p = frac(p * float2(123.34, 345.45));
                p += dot(p, p + 34.345);
                return frac(p.x * p.y);
            }

            float3 N13(float p)
            {
                float3 p3 = frac(float3(p, p, p) * float3(0.1031, 0.11369, 0.13787));
                p3 += dot(p3, p3.yzx + 19.19);
                return frac(float3((p3.x + p3.y) * p3.z, (p3.x + p3.z) * p3.y, (p3.y + p3.z) * p3.x));
            }

            float Saw(float b, float t)
            {
                return smoothstep(0.0, b, t) * smoothstep(1.0, b, t);
            }

            float2 DropLayer(float2 uv, float t)
            {
                float2 UV = uv;
                uv.y += t * 0.75;
                float2 a = float2(6.0, 1.0);
                float2 grid = a * 2.0;
                float2 id = floor(uv * grid);

                float colShift = N21(id.x);
                uv.y += colShift;

                id = floor(uv * grid);
                float3 n = N13(id.x * 35.2 + id.y * 2376.1);
                float2 st = frac(uv * grid) - float2(0.5, 0.0);

                float x = n.x - 0.5;
                float y = UV.y * 20.0;
                float wiggle = sin(y + sin(y));
                x += wiggle * (0.5 - abs(x)) * (n.z - 0.5);
                x *= 0.7;
                float ti = frac(t + n.z);
                y = (Saw(0.85, ti) - 0.5) * 0.9 + 0.5;
                float2 p = float2(x, y);

                float d = length((st - p) * a.yx);
                float mainDrop = smoothstep(0.42, 0.0, d);

                float r = sqrt(smoothstep(1.0, y, st.y));
                float cd = abs(st.x - x);
                float trail = smoothstep(0.22 * r, 0.14 * r * r, cd);
                float trailFront = smoothstep(-0.02, 0.02, st.y - y);
                trail *= trailFront * r * r;

                float y2 = frac(UV.y * 10.0) + (st.y - 0.5);
                float dd = length(st - float2(x, y2));
                float droplets = smoothstep(0.30, 0.0, dd);
                float m = mainDrop + droplets * r * trailFront;

                return float2(m, trail);
            }

            float StaticDrops(float2 uv, float t)
            {
                uv *= 38.0;
                float2 id = floor(uv);
                uv = frac(uv) - 0.5;
                float3 n = N13(id.x * 107.45 + id.y * 3543.654);
                float2 p = (n.xy - 0.5) * 0.7;
                float d = length(uv - p);
                float fade = Saw(0.025, frac(t + n.z));
                return smoothstep(0.32, 0.0, d) * frac(n.z * 10.0) * fade;
            }

            float2 RainDrops(float2 uv, float t)
            {
                float s = StaticDrops(uv, t) * _RainAmount;
                float2 m1 = DropLayer(uv, t) * _RainAmount;
                float2 m2 = DropLayer(uv * 1.85 + float2(0.37, 0.19), t * 1.12) * (_RainAmount * 0.8);
                float c = s + m1.x + m2.x;
                c = smoothstep(0.28, 1.0, c);
                return float2(c, max(m1.y, m2.y));
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                // Aspect-corrected UVs across the 6.8m x 4.2m floor-to-ceiling window
                float2 rainUV = i.uv * float2(1.62, 1.0) * _DropScale;
                float t = _Time.y * _Speed;

                float2 c = RainDrops(rainUV, t);
                float2 e = float2(0.0025, 0.0);
                float cx = RainDrops(rainUV + e, t).x;
                float cy = RainDrops(rainUV + e.yx, t).x;
                float2 nrm = float2(cx - c.x, cy - c.x);

                // Curved water droplet normal for crisp dual-light specular glints (cool city moonlight + warm lounge amber!)
                float3 dropNormal = normalize(float3(nrm * 7.5, 1.0));
                float glintCool = pow(saturate(dot(dropNormal, normalize(float3(0.35, 0.68, 0.64)))), 14.0);
                float glintWarm = pow(saturate(dot(dropNormal, normalize(float3(-0.42, -0.35, 0.84)))), 10.0) * 0.55;
                float dropEdge = saturate(length(nrm) * 3.8);
                float trailMask = saturate(c.y * 0.85);
                float dropMask = saturate(c.x);

                // Subtle grazing glass Fresnel reflection (never opaque, never copies framebuffer!)
                float3 viewDir = normalize(_WorldSpaceCameraPos - i.worldPos);
                float ndotv = abs(dot(normalize(i.worldNormal), viewDir));
                float fresnel = pow(1.0 - saturate(ndotv), _FresnelPower) * _FresnelStrength;

                // Subtle cool condensation mist outside freshly wiped droplet trails
                float mist = (1.0 - saturate(max(dropMask, trailMask))) * _MistAlpha * _RainAmount;

                // Compose delicate transparent rainy glass + fine glistening water beads (keeps night skyline crisp!)
                fixed3 baseCol = _GlassTint.rgb;
                fixed3 specCol = fixed3(0.84, 0.92, 1.0) * (glintCool * _DropHighlight + dropEdge * 0.16)
                               + fixed3(1.0, 0.86, 0.64) * (glintWarm * _DropHighlight * 0.75);
                fixed3 col = baseCol + _FresnelColor.rgb * fresnel * 0.48 + specCol;

                // Ultra-delicate translucent alpha: fine sparkling raindrop edges & wet trails without heavy grey blobs!
                float alpha = saturate(_GlassTint.a + mist + fresnel * 0.32 + dropEdge * _DropContrast + (glintCool + glintWarm) * 0.36 + trailMask * 0.03);
                return fixed4(col, alpha);
            }
            ENDCG
        }
    }
    Fallback Off
}
