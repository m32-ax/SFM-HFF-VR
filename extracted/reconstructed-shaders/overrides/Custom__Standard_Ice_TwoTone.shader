Shader "Custom/Standard Ice TwoTone"
{
    Properties
    {
        _Fresnel ("Edge", Range(0, 3)) = 0.5
        _Offset ("Edge", Range(0, 3)) = 0.5
        _MainTex ("Albedo (RGB)", 2D) = "white" {}
        _Color ("Core Color", Color) = (1, 1, 1, 1)
        _TopColor ("Edge Color", Color) = (1, 1, 1, 1)
        _Glossiness ("Smoothness", Range(0, 1)) = 0.5
        _Metallic ("Metallic", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Standard
        #pragma target 3.0
        #pragma multi_compile_instancing

        sampler2D _MainTex;

        half _Glossiness;
        half _Metallic;
        half _Fresnel;
        half _Offset;
        fixed4 _Color;
        fixed4 _TopColor;

        struct Input
        {
            float2 uv_MainTex;
            float3 worldNormal;
        };

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            half edge = saturate(IN.worldNormal.y * _Offset + _Fresnel);
            o.Albedo = lerp(c.rgb, _TopColor.rgb, edge);
            o.Metallic = _Metallic;
            o.Smoothness = -IN.worldNormal.y * _Glossiness;
            o.Alpha = c.a;
        }
        ENDCG
    }
    Fallback "Diffuse"
}
