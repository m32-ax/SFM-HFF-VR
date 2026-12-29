Shader "Oculus/OVRMRCameraFrameLit"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _MainTex ("Albedo (RGB)", 2D) = "white" {}
        _DepthTex ("Depth (cm)", 2D) = "black" {}
        _InconfidenceTex ("Inconfidence (0-100)", 2D) = "black" {}
        _Visible ("Visible", Range(0, 1)) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Lambert alpha:fade
        #pragma target 3.0
        #pragma multi_compile_instancing
        #include "UnityCG.cginc"

        sampler2D _MainTex;
        sampler2D _DepthTex;
        sampler2D _MaskTex;

        float4 _ChromaKeyColor;
        float  _ChromaKeySimilarity;
        float  _ChromaKeySmoothRange;
        float  _ChromaKeySpillRange;
        float4 _TextureDimension;
        float4 _TextureWorldSize;
        float  _SmoothFactor;
        float  _DepthVariationClamp;
        float  _CullingDistance;
        fixed4 _Color;
        float  _Visible;
        float4 _FlipParams;

        struct Input
        {
            float4 screenPos;
            float3 worldPos;
            float3 worldNormal;
            INTERNAL_DATA
        };

        void surf (Input IN, inout SurfaceOutput o)
        {
            float2 uv = IN.screenPos.xy / IN.screenPos.w;
            uv.y = 1.0 - uv.y;
            if (_FlipParams.x > 0.0)
                uv.x = 1.0 - uv.x;
            if (_FlipParams.y > 0.0)
                uv.y = 1.0 - uv.y;

            fixed4 mask = tex2D(_MaskTex, uv);
            if (mask.x == 0.0)
                discard;

            float2 keyChroma;
            keyChroma.x = -0.0999099985 * _ChromaKeyColor.x - 0.336089998 * _ChromaKeyColor.y + 0.43599999 * _ChromaKeyColor.z;
            keyChroma.y =  0.61500001   * _ChromaKeyColor.x - 0.558610022 * _ChromaKeyColor.y - 0.0563899986 * _ChromaKeyColor.z;

            float sum = 0.0;
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    float2 off = float2(i - 1, j - 1) * _TextureDimension.zw;
                    fixed4 c = tex2D(_MainTex, uv + off) * _Color;
                    float lum = dot(c.rgb, float3(0.212599993, 0.715200007, 0.0722000003));
                    float cb = -0.0999099985 * c.x - 0.336089998 * c.y + 0.43599999 * c.z;
                    float cr =  0.61500001   * c.x - 0.558610022 * c.y - 0.0563899986 * c.z;
                    float2 d = float2(cb, cr) - keyChroma;
                    sum += sqrt(dot(d, d)) + saturate(lum - 0.899999976);
                }
            }

            float depth = tex2D(_DepthTex, uv).x * 0.00999999978;
            if (_CullingDistance < depth)
                discard;

            fixed4 mainTex = tex2D(_MainTex, uv);
            float3 col = mainTex.rgb * _Color.rgb;

            float d = sum * 0.111111112 - _ChromaKeySimilarity;
            float2 t = saturate(d * float2(1.0 / _ChromaKeySmoothRange, 1.0 / _ChromaKeySpillRange));
            float2 sm = t * t * (3.0 - 2.0 * t);
            float alphaS = sm.x * sm.x;
            float spillT = sm.y * sm.y * sm.y;

            float lumMain = dot(col, float3(0.212599993, 0.715200007, 0.0722000003));
            o.Albedo = lumMain + spillT * (col - lumMain);
            o.Alpha = _Visible * alphaS;

            float dx = 0.00999999978 * (tex2D(_DepthTex, uv + float2(_TextureDimension.z, 0.0)).x
                                       - tex2D(_DepthTex, uv - float2(_TextureDimension.z, 0.0)).x);
            float dy = 0.00999999978 * (tex2D(_DepthTex, uv + float2(0.0, _TextureDimension.w)).x
                                       - tex2D(_DepthTex, uv - float2(0.0, _TextureDimension.w)).x);

            float2 delta = float2(clamp(dx, -_DepthVariationClamp, _DepthVariationClamp),
                                  clamp(dy, -_DepthVariationClamp, _DepthVariationClamp));
            float2 texWorld = _TextureWorldSize.xy * _TextureDimension.zw;
            float2 w = texWorld * _SmoothFactor;
            float3 n = float3(-delta.x * w.y, -w.x * delta.y, w.x * w.y);
            o.Normal = normalize(n);
        }
        ENDCG
    }
    Fallback "Alpha-Diffuse"
}
