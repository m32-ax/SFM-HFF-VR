Shader "Custom/Water"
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
        #pragma surface surf Standard fullforwardshadows addshadow vertex:vert
        #pragma target 3.0
        #pragma multi_compile_instancing

        sampler2D _MainTex;
        fixed4 _Color;
        half _Glossiness;
        half _Metallic;
        float _Scale;
        float _Time2;

        struct Input
        {
            float2 uv_MainTex;
        };

        float Wave(float2 p)
        {
            float t = _Time.y * _Scale;
            return 0.2 * (sin(5.0 * p.x + 0.2 * p.y + t) + sin(5.0 * p.x + 2.0 * p.y + 2.0 * t));
        }

        void vert(inout appdata_full v)
        {
            float3 p0 = v.vertex.xyz;
            float3 p1 = v.texcoord.xyz;
            float3 p2 = v.texcoord3.xyz;
            p0.z += Wave(p0.xy);
            p1.z += Wave(p1.xy);
            p2.z += Wave(p2.xy);
            v.vertex.xyz = p0;
            v.normal = normalize(cross(p1 - p0, p2 - p0));
        }

        void surf(Input IN, inout SurfaceOutputStandard o)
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
