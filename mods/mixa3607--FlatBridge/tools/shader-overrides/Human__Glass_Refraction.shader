Shader "Human/Glass Refraction"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _MainTex ("Albedo (RGB)", 2D) = "white" {}
        _BumpMap ("Normal", 2D) = "bump" {}
        _Distort ("Distortion Strength", Range(0, 2)) = 1
        _Glossiness ("Smoothness", Range(0.01, 1)) = 0.5
        _Metallic ("Metallic", Range(0.01, 1)) = 0
        _Extra ("Emission Boost", Range(0.01, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Overlay" }
        LOD 200
        GrabPass { "_GrabTexture" }

        CGPROGRAM
        #pragma surface surf Standard vertex:vert
        #pragma target 4.0
        #pragma multi_compile_fog

        #include "UnityCG.cginc"

        sampler2D _MainTex;
        sampler2D _BumpMap;
        UNITY_DECLARE_SCREENSPACE_TEXTURE(_GrabTexture)
        float4 _GrabTexture_ST;
        fixed4 _Color;
        half _Distort;
        half _Glossiness;
        half _Metallic;
        half _Extra;

        struct Input
        {
            float2 uv_MainTex;
            float2 uv2_BumpMap;
            float4 screenPos;
            float3 refrDir;
        };

        void vert (inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.refrDir = normalize(mul((float3x3)UNITY_MATRIX_MV, v.normal));
        }

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            fixed2 n = UnpackNormal(tex2D(_BumpMap, IN.uv2_BumpMap)).xy;
            float2 uvGrab = IN.screenPos.xy / max(IN.screenPos.w, 1e-5) + (IN.refrDir.xy + n * 5.0) * _Distort;
            uvGrab = UnityStereoScreenSpaceUVAdjust(saturate(uvGrab * 1.001), _GrabTexture_ST);
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            fixed4 grab = UNITY_SAMPLE_SCREENSPACE_TEXTURE(_GrabTexture, uvGrab);
            fixed3 albedo = lerp(grab.rgb, c.rgb, c.a);
            o.Albedo = albedo;
            o.Emission = albedo * _Extra;
            o.Metallic = _Metallic;
            o.Smoothness = _Glossiness;
            o.Alpha = 1;
        }
        ENDCG
    }
    Fallback "Diffuse"
}
