Shader "Fantastic Shaders/Cloth Wind(Standard)"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _MainTex ("Albedo", 2D) = "white" {}
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.5
        _Glossiness ("Smoothness", Range(0, 1)) = 0.5
        [Gamma] _Metallic ("Metallic", Range(0, 1)) = 0
        _Speed ("MoveSpeed", Range(1, 500)) = 30
        _WaveSize ("Wave Size", Range(0.05, 1)) = 0.5
        _SwayMaxX ("Sway Max X", Range(0, 0.1)) = 0.0025
        _SwayMaxY ("Sway Max Y", Range(0, 0.1)) = 0.0025
        _SwayMaxZ ("Sway Max Z", Range(0, 0.1)) = 0.0025
        [HideInInspector] _Mode ("__mode", Float) = 0
        [HideInInspector] _SrcBlend ("__src", Float) = 1
        [HideInInspector] _DstBlend ("__dst", Float) = 0
        [HideInInspector] _ZWrite ("__zw", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        LOD 200

        CGPROGRAM
        #pragma surface surf ClothStandard vertex:vert addshadow
        #pragma target 3.0
        #pragma multi_compile_instancing

        #undef UNITY_SHOULD_SAMPLE_SH
        #define UNITY_SHOULD_SAMPLE_SH (!defined(UNITY_PASS_FORWARDADD) && !defined(UNITY_PASS_SHADOWCASTER) && !defined(UNITY_PASS_META))

        #include "UnityPBSLighting.cginc"
        #include "UnityStandardUtils.cginc"

        sampler2D _MainTex;

        struct Input
        {
            float2 uv_MainTex;
        };

        half _Glossiness;
        half _Metallic;
        fixed4 _Color;

        half _Speed;
        half _WaveSize;
        half _SwayMaxX;
        half _SwayMaxY;
        half _SwayMaxZ;

        void vert (inout appdata_full v)
        {
            float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
            float3 phase = worldPos.yxy + worldPos.zzx;
            phase = phase / _WaveSize + _Time.x * _Speed;
            phase = sin(phase);
            phase.x *= _SwayMaxX;
            phase.yz *= float2(_SwayMaxY, _SwayMaxZ);
            phase *= v.color.r;
            v.vertex.xyz += phase * 5.0;
        }

        inline half4 LightingClothStandard (SurfaceOutputStandard s, float3 viewDir, UnityGI gi)
        {
            s.Normal = normalize(s.Normal);
            half oneMinusReflectivity;
            half3 specColor;
            s.Albedo = DiffuseAndSpecularFromMetallic (s.Albedo, s.Metallic, /*out*/ specColor, /*out*/ oneMinusReflectivity);
            half outputAlpha;
            s.Albedo = PreMultiplyAlpha (s.Albedo, s.Alpha, oneMinusReflectivity, /*out*/ outputAlpha);
            half4 c = UNITY_BRDF_PBS (s.Albedo, specColor, oneMinusReflectivity, s.Smoothness, s.Normal, viewDir, gi.light, gi.indirect);
            c.a = outputAlpha;
            return c;
        }

        inline half4 LightingClothStandard_Deferred (SurfaceOutputStandard s, float3 viewDir, UnityGI gi, out half4 outGBuffer0, out half4 outGBuffer1, out half4 outGBuffer2)
        {
            half oneMinusReflectivity;
            half3 specColor;
            s.Albedo = DiffuseAndSpecularFromMetallic (s.Albedo, s.Metallic, /*out*/ specColor, /*out*/ oneMinusReflectivity);
            half4 c = UNITY_BRDF_PBS (s.Albedo, specColor, oneMinusReflectivity, s.Smoothness, s.Normal, viewDir, gi.light, gi.indirect);
            UnityStandardData data;
            data.diffuseColor   = s.Albedo;
            data.occlusion      = s.Occlusion;
            data.specularColor  = specColor;
            data.smoothness     = s.Smoothness;
            data.normalWorld    = s.Normal;
            UnityStandardDataToGbuffer(data, outGBuffer0, outGBuffer1, outGBuffer2);
            half4 emission = half4(s.Emission + c.rgb, 1);
            return emission;
        }

        inline void LightingClothStandard_GI (SurfaceOutputStandard s, UnityGIInput data, inout UnityGI gi)
        {
            #if defined(UNITY_PASS_DEFERRED) && UNITY_ENABLE_REFLECTION_BUFFERS
            gi = UnityGlobalIllumination(data, s.Occlusion, s.Normal);
            #else
            Unity_GlossyEnvironmentData g = UnityGlossyEnvironmentSetup(s.Smoothness, data.worldViewDir, s.Normal, lerp(unity_ColorSpaceDielectricSpec.rgb, s.Albedo, s.Metallic));
            gi = UnityGlobalIllumination(data, s.Occlusion, s.Normal, g);
            #endif
            gi.indirect.diffuse += ShadeSHPerPixel(s.Normal, data.ambient, data.worldPos) * s.Occlusion;
        }

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            o.Albedo = c.rgb;
            o.Metallic = _Metallic;
            o.Smoothness = _Glossiness;
            o.Alpha = c.a;
        }
        ENDCG
    }
    Fallback "Diffuse"
}
