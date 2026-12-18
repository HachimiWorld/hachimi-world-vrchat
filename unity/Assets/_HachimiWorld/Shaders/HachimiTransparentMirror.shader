Shader "HachimiWorld/TransparentLQMirror"
{
    Properties
    {
        _Opacity ("Reflection Opacity", Range(0.1, 1.0)) = 0.96
        [HideInInspector] _ReflectionTex0 ("", 2D) = "black" {}
        [HideInInspector] _ReflectionTex1 ("", 2D) = "black" {}
    }
    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+50"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }
        LOD 100
        ZWrite Off
        Cull Back
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "UnityInstancing.cginc"

            half _Opacity;
            sampler2D _ReflectionTex0;
            sampler2D _ReflectionTex1;

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 refl : TEXCOORD0;
                float4 pos : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                o.pos = UnityObjectToClipPos(v.vertex);
                o.refl = ComputeNonStereoScreenPos(o.pos);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                half4 refl = unity_StereoEyeIndex == 0
                    ? tex2Dproj(_ReflectionTex0, UNITY_PROJ_COORD(i.refl))
                    : tex2Dproj(_ReflectionTex1, UNITY_PROJ_COORD(i.refl));

                // Mirror camera clears empty space to SolidColor(0,0,0,0).
                // Preserve smooth alpha for standard shaders, with a clean RGB fallback
                // for opaque avatar shaders that write alpha = 0.
                half rgbSum = dot(refl.rgb, half3(1.0h, 1.0h, 1.0h));
                half rgbFallback = saturate((rgbSum - 0.002h) * 20.0h);
                half mask = saturate(max(refl.a, rgbFallback));

                return half4(refl.rgb, mask * _Opacity);
            }
            ENDCG
        }
    }
}
