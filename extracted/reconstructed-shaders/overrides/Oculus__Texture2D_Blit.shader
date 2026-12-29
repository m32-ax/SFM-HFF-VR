Shader "Oculus/Texture2D Blit"
{
    Properties
    {
        _MainTex ("Base (RGB) Trans (A)", 2D) = "white" {}
        _premultiply ("Pre-multiply alpha", Float) = 0
        _unmultiply ("Un-multiply alpha", Float) = 0
        _flip ("Y-Flip", Float) = 0
    }
    SubShader
    {
        Tags { "IgnoreProjector" = "True" "Queue" = "Transparent" "RenderType" = "Transparent" }
        Pass
        {
            Tags { "IgnoreProjector" = "True" "Queue" = "Transparent" "RenderType" = "Transparent" }
            ZWrite Off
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
            float4 _MainTex_ST;
            float _premultiply;
            float _unmultiply;
            float _flip;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 texcoord : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.texcoord, _MainTex);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                float2 uv = i.uv;
                if (_flip)
                    uv.y = 1.0 - uv.y;

                half4 c = tex2D(_MainTex, uv);

                if (_premultiply)
                    c.rgb *= c.a;

                if (_unmultiply && c.a > 0.0)
                    c.rgb /= c.a;

                return c;
            }
            ENDCG
        }
    }
}
