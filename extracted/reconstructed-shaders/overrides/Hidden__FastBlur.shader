Shader "Hidden/FastBlur"
{
    Properties
    {
        _MainTex ("Base (RGB)", 2D) = "white" {}
        _Bloom ("Bloom (RGB)", 2D) = "black" {}
    }
    SubShader
    {
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv[4] : TEXCOORD0;
            };

            v2f vert(appdata_img v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv[0] = v.texcoord.xy + _MainTex_TexelSize.xy;
                o.uv[1] = v.texcoord.xy + _MainTex_TexelSize.xy * float2(-0.5, -0.5);
                o.uv[2] = v.texcoord.xy + _MainTex_TexelSize.xy * float2(0.5, -0.5);
                o.uv[3] = v.texcoord.xy + _MainTex_TexelSize.xy * float2(-0.5, 0.5);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float4 sum = tex2D(_MainTex, i.uv[0]);
                sum += tex2D(_MainTex, i.uv[1]);
                sum += tex2D(_MainTex, i.uv[2]);
                sum += tex2D(_MainTex, i.uv[3]);
                return sum * 0.25;
            }
            ENDCG
        }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Always
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float _Parameter;

            static const float4 weights[7] = {
                float4(0.0205, 0, 0, 0),
                float4(0.0855, 0, 0, 0),
                float4(0.232, 0, 0, 0),
                float4(0.324, 0, 0, 1),
                float4(0.232, 0, 0, 0),
                float4(0.0855, 0, 0, 0),
                float4(0.0205, 0, 0, 0)
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 uv : TEXCOORD0;
                float2 offset : TEXCOORD1;
            };

            v2f vert(appdata_img v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = float4(v.texcoord.xy, 1, 1);
                o.offset = _MainTex_TexelSize.xy * _Parameter * float2(0, 1);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 uv = i.uv.xy - i.offset * 3;
                float4 sum = 0;
                for (int j = 0; j < 7; j++)
                {
                    sum += tex2D(_MainTex, uv) * weights[j].xxxw;
                    uv += i.offset;
                }
                return sum;
            }
            ENDCG
        }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Always
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float _Parameter;

            static const float4 weights[7] = {
                float4(0.0205, 0, 0, 0),
                float4(0.0855, 0, 0, 0),
                float4(0.232, 0, 0, 0),
                float4(0.324, 0, 0, 1),
                float4(0.232, 0, 0, 0),
                float4(0.0855, 0, 0, 0),
                float4(0.0205, 0, 0, 0)
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 uv : TEXCOORD0;
                float2 offset : TEXCOORD1;
            };

            v2f vert(appdata_img v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = float4(v.texcoord.xy, 1, 1);
                o.offset = _MainTex_TexelSize.xy * _Parameter * float2(1, 0);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 uv = i.uv.xy - i.offset * 3;
                float4 sum = 0;
                for (int j = 0; j < 7; j++)
                {
                    sum += tex2D(_MainTex, uv) * weights[j].xxxw;
                    uv += i.offset;
                }
                return sum;
            }
            ENDCG
        }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Always
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float _Parameter;

            static const float4 weights[7] = {
                float4(0.0205, 0, 0, 0),
                float4(0.0855, 0, 0, 0),
                float4(0.232, 0, 0, 0),
                float4(0.324, 0, 0, 1),
                float4(0.232, 0, 0, 0),
                float4(0.0855, 0, 0, 0),
                float4(0.0205, 0, 0, 0)
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 uv[4] : TEXCOORD0;
            };

            v2f vert(appdata_img v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv[0].xy = v.texcoord.xy;
                float2 texel = _MainTex_TexelSize.xy * _Parameter;
                o.uv[1] = v.texcoord.xyxy + texel.xyxy * float4(0, -3, 0, 3);
                o.uv[2] = v.texcoord.xyxy + texel.xyxy * float4(0, -2, 0, 2);
                o.uv[3] = v.texcoord.xyxy + texel.xyxy * float4(0, -1, 0, 1);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float4 sum = tex2D(_MainTex, i.uv[0].xy) * weights[3].xxxw;
                for (int j = 0; j < 3; j++)
                {
                    float4 c = tex2D(_MainTex, i.uv[j + 1].xy) + tex2D(_MainTex, i.uv[j + 1].zw);
                    sum += c * weights[j].xxxw;
                }
                return sum;
            }
            ENDCG
        }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Always
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float _Parameter;

            static const float4 weights[7] = {
                float4(0.0205, 0, 0, 0),
                float4(0.0855, 0, 0, 0),
                float4(0.232, 0, 0, 0),
                float4(0.324, 0, 0, 1),
                float4(0.232, 0, 0, 0),
                float4(0.0855, 0, 0, 0),
                float4(0.0205, 0, 0, 0)
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 uv[4] : TEXCOORD0;
            };

            v2f vert(appdata_img v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv[0].xy = v.texcoord.xy;
                float2 texel = _MainTex_TexelSize.xy * _Parameter;
                o.uv[1] = v.texcoord.xyxy + texel.xyxy * float4(-3, 0, 3, 0);
                o.uv[2] = v.texcoord.xyxy + texel.xyxy * float4(-2, 0, 2, 0);
                o.uv[3] = v.texcoord.xyxy + texel.xyxy * float4(-1, 0, 1, 0);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float4 sum = tex2D(_MainTex, i.uv[0].xy) * weights[3].xxxw;
                for (int j = 0; j < 3; j++)
                {
                    float4 c = tex2D(_MainTex, i.uv[j + 1].xy) + tex2D(_MainTex, i.uv[j + 1].zw);
                    sum += c * weights[j].xxxw;
                }
                return sum;
            }
            ENDCG
        }
    }
}
