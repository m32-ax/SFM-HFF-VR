Shader "Console/FXAA III (Console)"
{
    Properties
    {
        _MainTex ("-", 2D) = "white" {}
        _EdgeThresholdMin ("Edge threshold min", Float) = 0.125
        _EdgeThreshold ("Edge Threshold", Float) = 0.25
        _EdgeSharpness ("Edge sharpness", Float) = 4
    }
    SubShader
    {
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Always
            Stencil
            {
                Ref 0
                Comp Always
            }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float _EdgeThresholdMin;
            float _EdgeThreshold;
            float _EdgeSharpness;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv  : TEXCOORD0;
                float4 uv1 : TEXCOORD1;
                float4 uv2 : TEXCOORD2;
                float4 uv3 : TEXCOORD3;
            };

            v2f vert(appdata_img v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy;
                o.uv1.xy = v.texcoord.xy - _MainTex_TexelSize.xy * 0.5;
                o.uv1.zw = v.texcoord.xy + _MainTex_TexelSize.xy * 0.5;
                o.uv2 = _MainTex_TexelSize.xyxy * float4(-0.5, -0.5, 0.5, 0.5);
                o.uv3 = _MainTex_TexelSize.xyxy * float4(-2.0, -2.0, 2.0, 2.0);
                return o;
            }

            static const float3 kLuma = float3(0.0396819152, 0.45802179, 0.00609653955);

            float4 frag(v2f i) : SV_Target
            {
                float3 sA = tex2D(_MainTex, i.uv1.xy).rgb;
                float3 sB = tex2D(_MainTex, i.uv1.xw).rgb;
                float3 sC = tex2D(_MainTex, i.uv1.zy).rgb;
                float3 sD = tex2D(_MainTex, i.uv1.zw).rgb;
                float3 sM = tex2D(_MainTex, i.uv).rgb;

                float lA = dot(sA, kLuma);
                float lB = dot(sB, kLuma);
                float lC = dot(sC, kLuma) + 0.00260416674;
                float lD = dot(sD, kLuma);
                float lM = dot(sM, kLuma);

                float maxCorner = max(max(lA, lB), max(lC, lD));
                float minCorner = min(min(lA, lB), min(lC, lD));

                float thresh = max(_EdgeThresholdMin, _EdgeThreshold * maxCorner);
                float rangeMin = min(minCorner, lM);
                float rangeMax = max(maxCorner, lM);

                float3 result = sM;

                if (rangeMax - rangeMin >= thresh)
                {
                    float2 d = float2(lD - lA, lB - lC);
                    float2 t = float2(d.y + d.x, d.y - d.x);
                    float invLen = rsqrt(dot(t, t));
                    float2 nd = t * invLen;

                    float3 e1 = tex2D(_MainTex, i.uv - nd * i.uv2.zw).rgb;
                    float3 e2 = tex2D(_MainTex, i.uv + nd * i.uv2.zw).rgb;

                    float m = min(abs(nd.x), abs(nd.y));
                    m = _EdgeSharpness * m;
                    float2 d2 = clamp(nd / m, -2.0, 2.0);

                    float3 f1 = tex2D(_MainTex, i.uv - d2 * i.uv3.zw).rgb;
                    float3 f2 = tex2D(_MainTex, i.uv + d2 * i.uv3.zw).rgb;

                    float3 sumNear = e1 + e2;
                    float3 avg4 = 0.25 * sumNear + 0.25 * (f1 + f2);

                    float lumaNear = dot(sumNear, kLuma);
                    float lumaAvg4 = dot(avg4, kLuma);

                    bool outOfRange = (lumaNear < minCorner) || (maxCorner < lumaAvg4);

                    result = outOfRange ? (0.5 * sumNear) : avg4;
                }

                return float4(result, 1.0);
            }
            ENDCG
        }
    }
}
