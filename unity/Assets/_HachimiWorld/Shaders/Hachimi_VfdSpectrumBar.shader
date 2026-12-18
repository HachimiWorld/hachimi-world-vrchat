Shader "HachimiWorld/VfdSpectrumBar"
{
    Properties
    {
        _Level ("Fill Level (0..1)", Range(0, 1)) = 0.12
        _Segments ("Segment Count", Float) = 12.0
        _GapRatio ("Vertical Gap Ratio", Range(0.05, 0.45)) = 0.24
        _LowColor ("Low Amber Color", Color) = (1.0, 0.72, 0.30, 1.0)
        _MidColor ("Mid Hachimi Orange", Color) = (1.0, 0.44, 0.13, 1.0)
        _HighColor ("High Crimson Coral", Color) = (1.0, 0.23, 0.12, 1.0)
        _UnlitColor ("Unlit Phosphor Cell", Color) = (0.12, 0.095, 0.075, 1.0)
        _BezelColor ("Dark Inter-Segment Gap", Color) = (0.035, 0.030, 0.026, 1.0)
        _EmissionGain ("Active HDR Gain", Float) = 2.15
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 100

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            float _Segments;
            float _GapRatio;
            fixed4 _LowColor;
            fixed4 _MidColor;
            fixed4 _HighColor;
            fixed4 _UnlitColor;
            fixed4 _BezelColor;
            float _EmissionGain;

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float, _Level)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 cellUv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                // PrimitiveType.Cube local vertices span [-0.5, +0.5]: consistent across front & side faces
                o.cellUv = float2(v.vertex.x + 0.5, v.vertex.y + 0.5);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float level = saturate(UNITY_ACCESS_INSTANCED_PROP(Props, _Level));
                float segCount = max(1.0, _Segments);
                float segScaled = saturate(i.cellUv.y) * segCount;
                float segIdx = floor(segScaled);
                float segFrac = frac(segScaled);
                float segCenterNorm = (segIdx + 0.5) / segCount;

                // Crisp horizontal & side micro-bezel around every VFD phosphor cell
                float halfGap = _GapRatio * 0.5;
                float inVertCell = step(halfGap, segFrac) * step(segFrac, 1.0 - halfGap);
                float inHorizCell = step(0.06, i.cellUv.x) * step(i.cellUv.x, 0.94);
                float cellMask = inVertCell * inHorizCell;

                // Quantized cell lit test (always illuminate at least the subtle bottom cell when level >= 0.05)
                float litMask = step(segIdx / segCount, max(level - 0.001, 0.0));

                // Classic audiophile McIntosh / Pioneer warm color ramp: Amber (0..55%) -> Orange (55..82%) -> Crimson (82..100%)
                float tMid = smoothstep(0.42, 0.68, segCenterNorm);
                float tHigh = smoothstep(0.76, 0.92, segCenterNorm);
                float3 rampCol = lerp(_LowColor.rgb, _MidColor.rgb, tMid);
                rampCol = lerp(rampCol, _HighColor.rgb, tHigh);

                // Subtle phosphor core brilliance inside each individual LED cell
                float localY = saturate((segFrac - halfGap) / max(0.01, 1.0 - _GapRatio));
                float coreGlow = 0.88 + 0.24 * sin(localY * 3.14159265);
                float3 litCol = rampCol * (_EmissionGain * coreGlow);

                float3 cellCol = lerp(_UnlitColor.rgb, litCol, litMask);
                float3 finalCol = lerp(_BezelColor.rgb, cellCol, cellMask);
                return fixed4(finalCol, 1.0);
            }
            ENDCG
        }
    }
    Fallback "Unlit/Color"
}
