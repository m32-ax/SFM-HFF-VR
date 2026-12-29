Shader "Custom/HoleBasedOnScreenPosition"
{
    Properties
    {
        _Metallic ("Metallic", Range(0, 1)) = 0
        _Glossiness ("Smoothness", Range(0, 1)) = 0
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _MainTexture ("Texture", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        LOD 200
        CGPROGRAM
        #pragma surface surf Standard deferred addshadow
        #pragma target 3.0
        #pragma multi_compile_instancing

        sampler2D _MainTexture;
        half _Metallic;
        half _Glossiness;
        fixed4 _Tint;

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
            float2 uv_MainTexture;
            float3 worldNormal;
            float3 worldPos;
            float4 screenPos;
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

            fixed4 c = tex2D(_MainTexture, IN.uv_MainTexture) * _Tint;
            o.Albedo = c.rgb;
            o.Metallic = _Metallic;
            o.Smoothness = _Glossiness;
            o.Alpha = 1;
        }
        ENDCG
    }
    Fallback "Diffuse"
}
