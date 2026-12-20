Shader "HachimiWorld/WhiskyGlass"
{
    Properties
    {
        _BaseColor ("Liquid / Glass Tint", Color) = (0.85, 0.44, 0.08, 0.48)
        _RimColor ("Fresnel Specular Rim", Color) = (1.0, 0.90, 0.72, 1.0)
        _FresnelPower ("Fresnel Power", Range(1.0, 6.0)) = 2.8
        _RimStrength ("Rim Strength", Range(0.0, 2.5)) = 1.35
        _GlowStrength ("Inner Amber Glow", Range(0.0, 1.5)) = 0.32
    }
    SubShader
    {
        Tags { "Queue"="Transparent-8" "RenderType"="Transparent" "IgnoreProjector"="True" }
        LOD 150
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Back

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
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldNormal : TEXCOORD0;
                float3 worldViewDir : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            fixed4 _BaseColor;
            fixed4 _RimColor;
            float _FresnelPower;
            float _RimStrength;
            float _GlowStrength;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.worldViewDir = UnityWorldSpaceViewDir(worldPos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 n = normalize(i.worldNormal);
                float3 v = normalize(i.worldViewDir);
                float ndotv = saturate(dot(n, v));
                float fresnel = pow(1.0 - ndotv, _FresnelPower);

                // Overhead warm bar pendant specular highlight
                float3 l = normalize(float3(0.35, 0.85, -0.40));
                float3 h = normalize(l + v);
                float spec = pow(saturate(dot(n, h)), 48.0) * 0.95;

                // Secondary subtle cool window rim highlight
                float3 l2 = normalize(float3(-0.85, 0.35, 0.25));
                float3 h2 = normalize(l2 + v);
                float spec2 = pow(saturate(dot(n, h2)), 36.0) * 0.35;

                fixed3 col = _BaseColor.rgb * (0.85 + _GlowStrength * ndotv);
                col += _RimColor.rgb * (fresnel * _RimStrength + spec) + fixed3(0.62, 0.82, 1.0) * spec2;
                float alpha = saturate(_BaseColor.a + fresnel * 0.52 + spec * 0.45);
                return fixed4(col, alpha);
            }
            ENDCG
        }
    }
}
