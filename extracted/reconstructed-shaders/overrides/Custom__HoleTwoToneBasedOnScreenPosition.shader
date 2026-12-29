Shader "Custom/HoleTwoToneBasedOnScreenPosition"
{
    Properties
    {
        _Fresnel ("Edge", Range(0, 3)) = 0.5
        _Offset ("Edge", Range(0, 3)) = 0.5
        _MainTex ("Texture", 2D) = "white" {}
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
        #pragma surface surf Standard addshadow fullforwardshadows
        #pragma target 3.0
        #pragma multi_compile_fog
        #pragma multi_compile_instancing

        sampler2D _MainTex;
        half _Glossiness;
        half _Metallic;
        half _Fresnel;
        half _Offset;
        fixed4 _Color;
        fixed4 _TopColor;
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
            float2 uv_MainTex;
            float3 worldNormal;
            float3 worldPos;
            float4 screenPos;
        };

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            half edge = saturate(IN.worldNormal.y * _Offset + _Fresnel);
            fixed4 tex = tex2D(_MainTex, IN.uv_MainTex);
            fixed3 albedo = lerp(tex.rgb * _Color.rgb, _TopColor.rgb, edge);

            float2 screenUV = IN.screenPos.xy / IN.screenPos.w;
            float aspect = _ScreenParams.x / _ScreenParams.y;
            float cutX = _CutoutPosition.x + (unity_StereoEyeIndex * 2 - 1) * (_ScreenParams.x * _EyeOffset * 0.000484496122);
            float2 delta = (screenUV - float2(cutX, _CutoutPosition.y)) * float2(aspect, 1);
            float dist = length(delta);

            float3 toFragment = normalize(IN.worldPos - _PlayerPosition.xyz);
            float cosAngle = dot(_PlayerToCamera.xyz, toFragment);
            float3 n = normalize(IN.worldNormal);

            float inCone = (cosAngle >= _CosAngleThreshold ? 1 : 0) * (IN.worldPos.y >= _CameraHeight ? 1 : 0);
            float floorMask = n.y >= _CosFloorAngleThreshold
                ? (IN.worldPos.y >= _CameraHeight + 0.5 ? 1 : 0)
                : 1;
            float visible = inCone * floorMask;
            clip(dist - _CutoutSize + (1 - visible));

            o.Albedo = albedo;
            o.Metallic = _Metallic;
            o.Smoothness = -IN.worldNormal.y * _Glossiness;
            o.Occlusion = 1;
            o.Alpha = 1;
        }
        ENDCG
    }
    Fallback "Diffuse"
}
