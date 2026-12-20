Shader "HachimiWorld/MoonlightWindowGobo"
{
    Properties
    {
        _Color ("Moonlight Color", Color) = (0.42, 0.68, 1.0, 0.24)
        _PaneCols ("Window Pane Columns", Range(1, 6)) = 3
        _PaneRows ("Window Pane Rows", Range(1, 4)) = 2
        _MullionWidth ("Mullion Thickness", Range(0.02, 0.20)) = 0.065
        _Feather ("Edge Feather", Range(0.05, 0.45)) = 0.22
    }
    SubShader
    {
        Tags { "Queue"="Transparent-20" "RenderType"="Transparent" "IgnoreProjector"="True" }
        LOD 100
        Blend SrcAlpha One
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
            float _PaneCols;
            float _PaneRows;
            float _MullionWidth;
            float _Feather;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 uv = i.uv;
                // Perspective skew simulating low-angle snowy moonlight through tall window
                float2 skewed = float2(uv.x, uv.y + (uv.x - 0.5) * 0.14);

                // Soft outer window silhouette falloff (brighter closer to window at uv.y -> 0)
                float edgeX = smoothstep(0.0, _Feather, skewed.x) * smoothstep(1.0, 1.0 - _Feather, skewed.x);
                float edgeY = smoothstep(0.0, 0.14, skewed.y) * smoothstep(1.0, 0.28, skewed.y);
                float falloff = edgeX * edgeY * lerp(1.15, 0.35, saturate(skewed.y));

                // Soft feathered window mullion grid bars
                float gx = abs(frac(skewed.x * _PaneCols) - 0.5) * 2.0;
                float gy = abs(frac(skewed.y * _PaneRows) - 0.5) * 2.0;
                float barX = smoothstep(1.0 - _MullionWidth * 2.2, 1.0 - _MullionWidth * 0.6, gx);
                float barY = smoothstep(1.0 - _MullionWidth * 2.2, 1.0 - _MullionWidth * 0.6, gy);
                float paneMask = (1.0 - barX * 0.82) * (1.0 - barY * 0.82);

                float alpha = saturate(falloff * paneMask) * _Color.a;
                return fixed4(_Color.rgb, alpha);
            }
            ENDCG
        }
    }
}
