Shader "Oculus/OVRMRCameraFrame"
{
    Properties
    {
        _Color ("Main Color", Color) = (1, 1, 1, 1)
        _MainTex ("Main Texture", 2D) = "white" {}
        _Visible ("Visible", Range(0, 1)) = 1
        _ChromaAlphaCutoff ("ChromaAlphaCutoff", Range(0, 1)) = 0.01
        _ChromaToleranceA ("ChromaToleranceA", Range(0, 50)) = 20
        _ChromaToleranceB ("ChromaToleranceB", Range(0, 50)) = 15
        _ChromaShadows ("ChromaShadows", Range(0, 1)) = 0.02
    }
    SubShader
    {
        Tags { "IgnoreProjector" = "True" "Queue" = "Transparent" "RenderType" = "Transparent" }
        LOD 100
        Pass
        {
            Tags { "IgnoreProjector" = "True" "Queue" = "Transparent" "RenderType" = "Transparent" }
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            Stencil
            {
                Ref 0
                Comp Always
            }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MaskTex;
            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;
            float _Visible;
            float4 _FlipParams;
            float4 _ChromaKeyColor;
            float _ChromaKeySimilarity;
            float _ChromaKeySmoothRange;
            float _ChromaKeySpillRange;
            float4 _TextureDimension;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.vertex *= _Visible;
                float2 uv = v.uv * float2(1.0, -1.0) + float2(0.0, 1.0);
                o.uv = uv * _MainTex_ST.xy + _MainTex_ST.zw;
                return o;
            }

            float2 Chroma(float3 c)
            {
                float u = -0.09991 * c.r - 0.33609 * c.g + 0.436 * c.b;
                float v = 0.615 * c.r - 0.55861 * c.g - 0.05639 * c.b;
                return float2(u, v);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 uv = i.uv;
                uv.x = _FlipParams.x > 0.0 ? 1.0 - uv.x : uv.x;
                uv.y = _FlipParams.y > 0.0 ? 1.0 - uv.y : uv.y;

                fixed mask = tex2D(_MaskTex, float2(uv.x, 1.0 - uv.y)).r;
                if (mask == 0.0) discard;

                float2 keyChroma = Chroma(_ChromaKeyColor.rgb);

                float avg = 0.0;
                for (int x = 0; x < 3; x++)
                {
                    for (int y = 0; y < 3; y++)
                    {
                        float2 texel = float2(x - 1, y - 1) * _TextureDimension.zw;
                        fixed4 c = tex2D(_MainTex, uv + texel) * _Color;
                        float lum = dot(c.rgb, float3(0.2126, 0.7152, 0.0722));
                        float2 chroma = Chroma(c.rgb);
                        float2 d = chroma - keyChroma;
                        avg += sqrt(dot(d, d)) + saturate(lum - 0.9);
                    }
                }
                avg *= 0.111111112;

                avg -= _ChromaKeySimilarity;
                float2 inv = 1.0 / float2(_ChromaKeySmoothRange, _ChromaKeySpillRange);
                float2 t = saturate(inv * avg);
                float2 s = t * t * (-2.0 * t + 3.0);

                fixed4 col = tex2D(_MainTex, uv);
                float3 rgb = col.rgb * _Color.rgb;
                float lum = dot(rgb, float3(0.2126, 0.7152, 0.0722));
                float spill3 = s.y * s.y * s.y;
                fixed4 o;
                o.rgb = spill3 * (rgb - lum) + lum;
                o.a = s.x * s.x;
                return o;
            }
            ENDCG
        }
    }
}
