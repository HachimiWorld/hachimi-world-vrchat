Shader "HachimiWorld/TelescopeViewfinder"
{
    Properties
    {
        _MainTex ("Peek Texture", 2D) = "black" {}
        _Opacity ("Master Opacity", Range(0, 1)) = 1.0
        _Zoom ("Lens Zoom", Range(0.5, 1.8)) = 1.0
        _Tilt ("Head Tilt (Rad)", Range(-0.35, 0.35)) = 0.0
        _PanX ("Lens Pan X", Range(-0.15, 0.15)) = 0.0
        _PanY ("Lens Pan Y", Range(-0.15, 0.15)) = 0.0
        _Aspect ("Quad Aspect (W/H)", Float) = 1.5
        _LensRadius ("Eyepiece Radius", Range(0.05, 0.48)) = 0.112
        _RimWidth ("Brass Rim Width", Range(0.002, 0.04)) = 0.0075
        _Fisheye ("Wide-Angle Fisheye Strength", Range(0.0, 1.0)) = 0.80
        _FocusX ("Fisheye Focal Center X", Range(-0.4, 0.4)) = 0.24
        _FocusY ("Fisheye Focal Center Y", Range(-0.4, 0.4)) = -0.15
        _BaseOffsetX ("Texture Horizontal Offset", Range(-0.25, 0.25)) = 0.06
        _BaseOffsetY ("Texture Vertical Offset", Range(-0.25, 0.25)) = -0.07
    }
    SubShader
    {
        Tags { "Queue"="Overlay+100" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        ZWrite Off
        ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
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

            sampler2D _MainTex;
            float _Opacity;
            float _Zoom;
            float _Tilt;
            float _PanX;
            float _PanY;
            float _Aspect;
            float _LensRadius;
            float _RimWidth;
            float _Fisheye;
            float _FocusX;
            float _FocusY;
            float _BaseOffsetX;
            float _BaseOffsetY;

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
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                if (_Opacity <= 0.001) return fixed4(0, 0, 0, 0);

                // Aspect-corrected centered coordinates so the circular eyepiece is ALWAYS a true circle
                float2 p = i.uv - 0.5;
                p.x *= _Aspect;
                float r = length(p);

                float innerR = _LensRadius;
                float outerR = _LensRadius + _RimWidth;

                // Smooth masks (tight crisp anti-aliasing for 0.112 UV-space eyepiece radius)
                float insideLens = 1.0 - smoothstep(innerR - 0.0015, innerR + 0.0012, r);
                float rimMask = smoothstep(innerR - 0.0012, innerR + 0.0010, r) * (1.0 - smoothstep(outerR - 0.0010, outerR + 0.0016, r));

                // Subtle handheld breathing + curious leaning tilt inside the eyepiece
                float2 lp = p / max(innerR, 0.001); // normalized [-1..1] inside circle
                float rNorm = length(lp);

                // True wide-angle peephole fisheye focused on Preset C (right eye curious tilt):
                float2 focus = float2(_FocusX, _FocusY);
                float2 rel = lp - focus;
                float rFocus = length(rel);
                float rF2 = rFocus * rFocus;
                float rScale = (1.0 - _Fisheye * 0.62) + (_Fisheye * 0.72) * rF2;
                float2 warped = (focus + rel * rScale) / max(_Zoom, 0.25);

                // Rotate by subtle curious head tilt
                float s = sin(_Tilt);
                float c = cos(_Tilt);
                float2 rotP = float2(warped.x * c - warped.y * s, warped.x * s + warped.y * c);
                float2 sampleUv = rotP * 0.495 + float2(0.5 + _BaseOffsetX + _PanX, 0.5 + _BaseOffsetY + _PanY);

                // Optical chromatic aberration near glass rim for authentic wide-angle peephole feel
                float r2 = rNorm * rNorm;
                float ca = 0.0055 * r2 * rNorm;
                float2 dir = (rNorm > 0.001) ? (lp / rNorm) : float2(0, 0);
                fixed rCh = tex2D(_MainTex, saturate(sampleUv + dir * ca)).r;
                fixed gCh = tex2D(_MainTex, saturate(sampleUv)).g;
                fixed bCh = tex2D(_MainTex, saturate(sampleUv - dir * ca)).b;
                fixed3 lensCol = fixed3(rCh, gCh, bCh);

                // Optical glass edge darkening (natural lens vignette) + delicate curved glass glint
                float edgeVig = 1.0 - smoothstep(0.68, 1.02, rNorm) * 0.42;
                lensCol *= edgeVig;

                // Soft crescent optical specular highlight in upper-left of glass
                float glintDist = length(lp - float2(-0.42, 0.46));
                float glint = smoothstep(0.32, 0.04, glintDist) * 0.14;
                lensCol += fixed3(1.0, 0.98, 0.94) * glint;

                // Brushed antique brass eyepiece ring with metallic highlight gradient
                float rimT = saturate((r - innerR) / max(_RimWidth, 0.001));
                float bevel = sin(rimT * 3.14159);
                float ang = atan2(p.y, p.x);
                float spec = 0.65 + 0.35 * cos(ang * 2.0 + 0.8);
                fixed3 brassBase = fixed3(0.76, 0.58, 0.28);
                fixed3 brassBright = fixed3(0.98, 0.86, 0.54);
                fixed3 rimCol = lerp(brassBase * 0.55, brassBright, bevel * spec);

                // Deep matte barrel black outside the brass eyepiece
                fixed3 barrelBlack = fixed3(0.015, 0.013, 0.012);

                fixed3 finalRgb = barrelBlack;
                finalRgb = lerp(finalRgb, rimCol, rimMask);
                finalRgb = lerp(finalRgb, lensCol, insideLens);

                return fixed4(finalRgb, _Opacity);
            }
            ENDCG
        }
    }
}
