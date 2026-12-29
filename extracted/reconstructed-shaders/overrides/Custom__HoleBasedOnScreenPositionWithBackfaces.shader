Shader "Custom/HoleBasedOnScreenPositionWithBackfaces"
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
        Cull Off
        Stencil
        {
            Ref 0
            Comp Always
        }
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow
        #pragma target 3.0
        #pragma multi_compile_instancing

        sampler2D _MainTexture;
        half _Metallic;
        half _Glossiness;

        float3 _PlayerToCamera;
        float _CosAngleThreshold;
        float _CosFloorAngleThreshold;
        float _CutoutSize;
        float4 _CutoutPosition;
        float4 _PlayerPosition;
        float3 _CameraHeight;
        float _EyeOffset;

        UNITY_INSTANCING_BUFFER_START(Props)
            UNITY_DEFINE_INSTANCED_PROP(fixed4, _Tint)
        UNITY_INSTANCING_BUFFER_END(Props)

        struct Input
        {
            float2 uv_MainTexture;
            float3 worldNormal;
            float3 worldPos;
            float4 screenPos;
        };

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            float aspect = _ScreenParams.x / _ScreenParams.y;
            float2 screenUV = IN.screenPos.xy / IN.screenPos.w;
            float eyeOffset = _ScreenParams.x * _EyeOffset;
            eyeOffset = 0.000484496122 * eyeOffset;
            float stereo = (unity_StereoEyeIndex == 1) ? 1.0 : -1.0;
            float cutoutX = eyeOffset * stereo + _CutoutPosition.x;
            float2 delta = screenUV - float2(cutoutX, _CutoutPosition.y);
            delta.x *= aspect;
            float screenDist = sqrt(dot(delta, delta));

            float3 playerDir = normalize(IN.worldPos - _PlayerPosition.xyz);
            bool bAngle = dot(_PlayerToCamera, playerDir) >= _CosAngleThreshold;
            bool bHeight = IN.worldPos.y >= _CameraHeight.x;
            bool bHeight2 = IN.worldPos.y >= _CameraHeight.x + 0.5;
            float3 camAhead = _PlayerToCamera * 0.1 + _WorldSpaceCameraPos.xyz;
            bool bFront = dot(camAhead - IN.worldPos, _PlayerToCamera) >= 0.0;
            float3 worldN = normalize(IN.worldNormal);
            bool bFloor = worldN.y >= _CosFloorAngleThreshold;

            float ok = (bAngle ? 1.0 : 0.0) * (bHeight ? 1.0 : 0.0);
            float high = (bHeight2 ? 1.0 : 0.0);
            float condZ = (bFloor ? 1.0 : 0.0) * high + (bFloor ? 0.0 : 1.0);
            ok = ok * condZ;
            ok = -ok * (bFront ? 1.0 : 0.0) + 1.0;
            float cut = screenDist - _CutoutSize;
            cut = ok + cut;
            if (cut < 0.0) discard;

            fixed4 tex = tex2D(_MainTexture, IN.uv_MainTexture);
            fixed4 tint = UNITY_ACCESS_INSTANCED_PROP(Props, _Tint);
            o.Albedo = tex.rgb * tint.rgb;
            o.Metallic = _Metallic;
            o.Smoothness = _Glossiness;
            o.Occlusion = 1;
            o.Alpha = 1;
        }
        ENDCG
    }
    Fallback "Diffuse"
}
