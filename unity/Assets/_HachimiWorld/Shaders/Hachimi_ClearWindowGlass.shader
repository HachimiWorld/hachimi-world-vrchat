Shader "HachimiWorld/ClearWindowGlass"
{
    Properties
    {
        _Tint ("Subtle Glass Tint", Color) = (0.94, 0.96, 1.0, 0.08)
        _FresnelColor ("Interior Reflection", Color) = (1.0, 0.85, 0.68, 1.0)
        _FresnelPower ("Fresnel Power", Range(1, 6)) = 3.5
        _FresnelStrength ("Fresnel Strength", Range(0, 0.5)) = 0.24
    }

    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" "IgnoreProjector"="True" }
        LOD 100

        Pass
        {
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Tint;
            fixed4 _FresnelColor;
            float _FresnelPower;
            float _FresnelStrength;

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
                float3 worldPos : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 viewDir = normalize(_WorldSpaceCameraPos - i.worldPos);
                float ndotv = abs(dot(normalize(i.worldNormal), viewDir));
                float fresnel = pow(1.0 - saturate(ndotv), _FresnelPower) * _FresnelStrength;
                fixed3 col = lerp(_Tint.rgb, _FresnelColor.rgb, saturate(fresnel * 2.5));
                return fixed4(col, saturate(_Tint.a + fresnel));
            }
            ENDCG
        }
    }
    Fallback Off
}
