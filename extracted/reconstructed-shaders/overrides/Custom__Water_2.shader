Shader "Custom/Water 2"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _MainTex ("Albedo (RGB)", 2D) = "white" {}
        _Glossiness ("Smoothness", Range(0, 1)) = 0.5
        _Metallic ("Metallic", Range(0, 1)) = 0
        _Scale ("Scale", Range(0, 2)) = 1
        _Time2 ("Time", Range(0, 1000000)) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        LOD 200
        Cull Off
        Stencil
        {
            Ref 0
            Comp Always
        }

        CGPROGRAM
        #pragma surface surf Standard vertex:vert addshadow
        #pragma target 3.0
        #pragma multi_compile_instancing

        sampler2D _MainTex;

        struct Input
        {
            float2 uv_MainTex;
        };

        half _Glossiness;
        half _Metallic;
        fixed4 _Color;
        float _Scale;
        float _Time2;

        void vert (inout appdata_full v)
        {
            float wave = 0.13 * sin((v.vertex.x * 21113.0 + _Time2 * 2.5) + v.vertex.y * 12115.0)
                       + 0.2 * sin((v.vertex.x * 0.5 + _Time2) + v.vertex.y * 0.2);
            v.vertex.z = _Scale * wave + v.vertex.z;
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
