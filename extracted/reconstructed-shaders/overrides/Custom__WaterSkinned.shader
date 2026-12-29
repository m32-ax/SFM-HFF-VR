Shader "Custom/WaterSkinned"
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
        #pragma multi_compile_fog
        #pragma multi_compile_instancing

        sampler2D _MainTex;

        struct Input
        {
            float2 uv_MainTex;
        };

        float _Glossiness;
        float _Metallic;
        fixed4 _Color;
        float _Scale;
        float _Time2;

        float WaveDisp(float3 p)
        {
            float a = sin(p.x * 21113.0 + _Time2 * 2.5 + p.y * 12115.0) * 0.13;
            float b = sin(p.x * 0.5 + _Time2 + p.y * 0.2) * 0.2;
            return a + b;
        }

        void vert (inout appdata_full v)
        {
            v.vertex.z = v.vertex.z + _Scale * WaveDisp(v.vertex.xyz);

            float3 p0 = float3(v.texcoord.xy, v.texcoord.z + _Scale * WaveDisp(v.texcoord.xyz));
            float3 p1 = float3(v.texcoord2.xy, v.texcoord2.z + _Scale * WaveDisp(v.texcoord2.xyz));
            float3 p2 = float3(v.texcoord3.xy, v.texcoord3.z + _Scale * WaveDisp(v.texcoord3.xyz));

            v.normal = normalize(cross(p0 - p1, p2 - p1));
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
