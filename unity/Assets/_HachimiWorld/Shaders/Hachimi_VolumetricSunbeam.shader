Shader "HachimiWorld/VolumetricSunbeam"
{
    Properties
    {
        _Color ("Sunbeam Tint", Color) = (1.0, 0.86, 0.58, 0.26)
        _MainTex ("Soft Beam Gradient", 2D) = "white" {}
        _FresnelPower ("Edge View Fade Power", Range(0.5, 4.0)) = 1.85
        _WispSpeed ("Atmospheric Wisp Speed", Float) = 0.08
        _WispStrength ("Atmospheric Wisp Strength", Range(0, 0.5)) = 0.22
    }

    SubShader
    {
        Tags { "Queue"="Transparent+20" "RenderType"="Transparent" "IgnoreProjector"="True" }
        LOD 200

        Pass
        {
            Cull Off
            ZWrite Off
            Blend SrcAlpha One

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;
            float _FresnelPower;
            float _WispSpeed;
            float _WispStrength;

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

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                fixed4 tex = tex2D(_MainTex, i.uv);

                // Smooth view-angle fade so beam NEVER looks like a sharp flat card when viewed edge-on!
                float3 viewDir = normalize(_WorldSpaceCameraPos - i.worldPos);
                float facing = saturate(abs(dot(normalize(i.worldNormal), viewDir)));
                float viewFade = pow(facing, _FresnelPower);

                // Gentle camera-distance fade so walking straight through a sunbeam never clips harshly
                float dist = length(_WorldSpaceCameraPos - i.worldPos);
                float nearFade = smoothstep(0.45, 1.85, dist);

                // Subtle organic animated dust-wisp shimmer along the beam
                float wisp = 1.0 - _WispStrength * 0.5
                    + _WispStrength * 0.5 * sin(i.uv.x * 14.0 + _Time.y * _WispSpeed * 4.0)
                                          * cos(i.uv.y * 8.0 - _Time.y * _WispSpeed * 2.5);

                float alpha = tex.a * _Color.a * viewFade * nearFade * wisp;
                return fixed4(tex.rgb * _Color.rgb, saturate(alpha));
            }
            ENDCG
        }
    }
    Fallback Off
}
