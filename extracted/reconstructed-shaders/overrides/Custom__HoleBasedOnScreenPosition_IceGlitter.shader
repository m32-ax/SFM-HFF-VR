Shader "Custom/HoleBasedOnScreenPosition"
{
    Properties
    {
        _Fresnel ("Edge", Range(0, 3)) = 0.5
        _EFresnel (" Emission Edge", Range(0, 3)) = 0.5
        _Color ("Core Color", Color) = (1, 1, 1, 1)
        _EdgeColor ("Edge Color", Color) = (1, 1, 1, 1)
        _Emission ("Core Emission", Color) = (0, 0, 0, 1)
        _EdgeEmission ("Edge Emission", Color) = (0, 0, 0, 1)
        _Glitter ("Glitter texture", 2D) = "black" {}
        _Scale ("Glitter Scale", Range(0, 5)) = 1
        _Glossiness ("Smoothness", Range(0, 1)) = 0.5
        _Metallic ("Metallic", Range(0, 1)) = 0
        _BumpMap ("Normal", 2D) = "bump" {}
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Standard addshadow
        #pragma target 3.0
        #pragma multi_compile_instancing

        sampler2D _Glitter;
        float _Fresnel;
        float _EFresnel;
        float4 _Color;
        float4 _EdgeColor;
        float4 _Emission;
        float4 _EdgeEmission;
        float _Scale;

        float3 _PlayerToCamera;
        float _CosAngleThreshold;
        float _CosFloorAngleThreshold;
        float _CutoutSize;
        float4 _CutoutPosition;
        float4 _PlayerPosition;
        float _CameraHeight;
        float _EyeOffset;

        struct Input
        {
            float2 uv_Glitter;
            float3 viewDir;
            float4 screenPos;
            float3 worldNormal;
            float3 worldPos;
        };

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            float2 screenUV = IN.screenPos.xy / IN.screenPos.w;
            float aspect = _ScreenParams.x / _ScreenParams.y;
            float eye = (float)(unity_StereoEyeIndex * 2 - 1);
            float eyeOffset = _ScreenParams.x * _EyeOffset * 0.000484496122 * eye;
            float2 delta = screenUV - float2(_CutoutPosition.x + eyeOffset, _CutoutPosition.y);
            delta.x *= aspect;
            float radius = sqrt(dot(delta, delta));

            float3 toPlayer = normalize(IN.worldPos - _PlayerPosition.xyz);
            float cosAngle = dot(_PlayerToCamera.xyz, toPlayer);
            float3 normal = normalize(IN.worldNormal);

            bool normalUp = normal.y >= _CosFloorAngleThreshold;
            float floorFactor = normalUp ? (IN.worldPos.y >= _CameraHeight + 0.5 ? 1.0 : 0.0) : 1.0;
            float active = (cosAngle >= _CosAngleThreshold ? 1.0 : 0.0) * (IN.worldPos.y >= _CameraHeight ? 1.0 : 0.0);
            float factor = 1.0 - active * floorFactor;

            clip(factor + radius - _CutoutSize);

            float3 vdir = normalize(IN.viewDir);
            float ndotv = dot(vdir, IN.worldNormal);
            float fresnel = saturate(-ndotv * _Fresnel + _Fresnel);
            float efresnel = saturate(-ndotv * _EFresnel + _EFresnel);
            float3 albedo = lerp(_Color.rgb, _EdgeColor.rgb, fresnel);
            float3 emis = lerp(_Emission.rgb, _EdgeEmission.rgb, efresnel);
            float4 g1 = tex2D(_Glitter, IN.uv_Glitter * _Scale);
            float2 suv = screenUV * (vdir.xy + float2(8.0, 6.0));
            float4 g2 = tex2D(_Glitter, suv);
            float glit = g2.b * (g1.g - g1.r) + g1.r;

            o.Albedo = albedo + glit;
            o.Emission = emis + glit * 0.2;
            o.Metallic = 0;
            o.Smoothness = 0;
            o.Occlusion = 1;
            o.Alpha = 1;
        }
        ENDCG
    }
    Fallback "Diffuse"
}
