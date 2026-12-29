Shader "Custom/Human"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _MainTex ("Albedo (RGB)", 2D) = "white" {}
        _Glossiness ("Smoothness", Range(0, 1)) = 0.5
        _Metallic ("Metallic", Range(0, 1)) = 0
        _Cutout ("Cutout", Range(0, 1)) = 0.5
        _ClipDist ("ClipDist", Range(0, 5)) = 1
    }
    SubShader
    {
        ColorMask RGB
        CGPROGRAM
        #pragma surface surf Standard keepalpha
        #pragma multi_compile_instancing
        #pragma target 2.5

        sampler2D _MainTex;
        half _ClipDist;
        half _Glossiness;
        half _Metallic;
        fixed4 _Color;
        half _Cutout;

        struct Input
        {
            float2 uv_MainTex;
            float3 worldNormal;
            float4 screenPos;
        };

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            o.Albedo = c.rgb;
            o.Metallic = _Metallic;
            o.Smoothness = _Glossiness;

        #ifdef UNITY_PASS_META
            float4 screenPos = float4(0, 0, 0, 0);
        #else
            float4 screenPos = IN.screenPos;
        #endif
            float2 uv = screenPos.xy / (screenPos.w + 1e-11);
            uv = frac(uv * float2(160.0, 90.0)) * 2.0 - 1.0;
            float d = dot(uv, uv);
            float clipVal = 1.0 - _ClipDist * d * 5.0 + (screenPos.z * 2.0 - 0.2);
            o.Alpha = clipVal;
            clip(clipVal - _Cutout);
        }
        ENDCG

        Pass
        {
            Name "DEFERRED"
            Tags { "LightMode" = "Deferred" }
            ColorMask RGBA
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct v2f { float4 pos : SV_POSITION; };
            v2f vert (appdata_base v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); return o; }
            float4 frag (v2f i) : SV_Target { return 0; }
            ENDCG
        }
        Pass
        {
            Name "Meta"
            Tags { "LightMode" = "Meta" }
            Cull Off
            ColorMask RGBA
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct v2f { float4 pos : SV_POSITION; };
            v2f vert (appdata_base v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); return o; }
            float4 frag (v2f i) : SV_Target { return 0; }
            ENDCG
        }
    }
    Fallback "Diffuse"
}
