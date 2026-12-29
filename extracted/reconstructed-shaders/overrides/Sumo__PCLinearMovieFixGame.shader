Shader "Sumo/PCLinearMovieFixGame"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _EmissionMap ("Albedo (RGB)", 2D) = "red" {}
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Standard
        #pragma target 3.0
        #pragma multi_compile_instancing

        sampler2D _EmissionMap;
        fixed4 _Color;

        struct Input
        {
            float2 uv_EmissionMap;
        };

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_EmissionMap, IN.uv_EmissionMap) * _Color;
            o.Albedo = fixed3(0.0, 0.0, 0.0);
            o.Metallic = 0.0;
            o.Smoothness = 0.0;
            o.Emission = c.rgb;
            o.Alpha = 1.0;
        }
        ENDCG
    }
    Fallback "Diffuse"
}
