Shader "Grid"
{
    Properties
    {
        _Color ("Main Color", Color) = (0.5, 1, 1, 1)
        _SecondaryColor ("Secondary Color", Color) = (0, 0, 0, 1)
        _BackgroundColor ("Background Color", Color) = (0, 0, 0, 0)
        _MaskTexture ("Texture", 2D) = "white" {}
        [Header(Grid)] _Scale ("Scale", Float) = 1
        _GraduationScale ("Graduation Scale", Float) = 1
        _Thickness ("Lines Thickness", Range(0.0001, 0.01)) = 0.005
        _SecondaryFadeInSpeed ("Secondary Fade In Speed", Range(0.1, 4)) = 0.5
        _Fade ("Fade", Float) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" }
        LOD 100
        Pass
        {
            Tags { "Queue" = "Transparent" "RenderType" = "Transparent" }
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                float2 uv2 : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float2 grad : TEXCOORD0;
                float2 maskuv : TEXCOORD1;
                float4 pos : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MaskTexture;
            float4 _MaskTexture_ST;

            float _Scale;
            float _GraduationScale;
            float _Thickness;
            float _SecondaryFadeInSpeed;
            float _Fade;
            float4 _Color;
            float4 _SecondaryColor;
            float4 _BackgroundColor;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.grad = _GraduationScale * (v.uv - 0.5);
                o.maskuv = TRANSFORM_TEX(v.uv2, _MaskTexture);
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float S = _Scale;
                float T = _Thickness;
                float F = _SecondaryFadeInSpeed;
                float2 uv = i.grad;

                // x offset for alternating rows
                float a1 = floor((2.0 + uv.y) / S) * 0.5;
                float a2 = fmod(a1, 1.0);
                float ux = (0.25 < a2) ? (S * 0.5 + uv.x) : uv.x;

                float b = fmod(ux, 1.0);
                float b2 = b - T * 0.5;

                // major cell size derived from _Scale
                float L = pow(10.0, ceil(log10(S)));
                float cell = S / L;
                float inv = 1.0 / cell;

                // secondary (fine) fade-in factor
                float fy = cell - 0.1;
                fy = fy * 1.11108887 + 9.99999975e-06;
                fy = 1.0 - fy;
                fy = pow(fy, F);
                float maxFy = max(1.0 - fy, fy);

                float vx = uv.y - T * 0.5 + 0.5;

                // coarse grid lines
                float coarse1 = floor(frac(b2 * inv) + T * inv);
                float coarse2 = floor(frac(vx * inv) + T * inv);
                bool coarse = (coarse1 == 1.0) || (coarse2 == 1.0);

                // fine grid lines (10x finer)
                float z = 10.0 * inv;
                float fine1 = floor(frac(b2 * z) + T * z);
                float fine2 = floor(frac(vx * z) + T * z);
                bool fine = (fine1 == 1.0) || (fine2 == 1.0);

                float3 col = coarse ? _Color.rgb : (fine ? _SecondaryColor.rgb : _BackgroundColor.rgb);
                float a = coarse ? maxFy : (fine ? (1.0 - fy) : _BackgroundColor.a);

                float mask = tex2D(_MaskTexture, i.maskuv).w;
                return float4(col, mask * (_Fade * a));
            }
            ENDCG
        }
    }
}
