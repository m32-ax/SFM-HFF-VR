Shader "Oculus/Cubemap Blit"
{
    Properties
    {
        _MainTex ("Base (RGB) Trans (A)", Cube) = "white" {}
        _face ("Face", Float) = 0
        _premultiply ("Pre-multiply alpha", Float) = 0
        _unmultiply ("Un-multiply alpha", Float) = 0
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

            samplerCUBE _MainTex;
            float4 _MainTex_ST;
            int _face;
            float _premultiply;
            int _unmultiply;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 texcoord : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 dir : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);

                float4 x0[6];
                float4 x1[6];
                float4 x2[6];
                x0[0].xyz = float3(1, -1, 1);
                x0[1].xyz = float3(-1, -1, -1);
                x0[2].xyz = float3(-1, 1, 1);
                x0[3].xyz = float3(-1, -1, -1);
                x0[4].xyz = float3(-1, -1, 1);
                x0[5].xyz = float3(1, -1, -1);
                x1[0].xz = float2(0, -1);
                x1[1].xz = float2(0, 1);
                x1[2].xz = float2(1, 0);
                x1[3].xz = float2(1, 0);
                x1[4].xz = float2(1, 0);
                x1[5].xz = float2(-1, 0);
                x2[0].yz = float2(1, 0);
                x2[1].yz = float2(1, 0);
                x2[2].yz = float2(0, -1);
                x2[3].yz = float2(0, 1);
                x2[4].yz = float2(1, 0);
                x2[5].yz = float2(1, 0);

                int f = _face;
                float4 a1 = x1[f];
                float4 a2 = x2[f];
                float4 a0 = x0[f];
                float2 ua = a1.xz;
                float2 va = a2.yz;
                float3 b = a0.xyz;
                float2 uv = v.texcoord;
                float twoU = 2.0 * uv.x;
                float3 r0 = b + float3(twoU * ua.x, 0.0, twoU * ua.y);
                float3 r1 = uv.yyy * float3(-1.0, -2.0, -2.0) + float3(1.0, 2.0, 2.0);
                float3 r2 = float3(0.0, va.x, va.y);
                o.dir = r1 * r2 + r0;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float4 c = texCUBE(_MainTex, i.dir);
                float3 rgb = c.rgb * c.a;
                rgb = _premultiply ? rgb : c.rgb;
                float3 unmult = rgb / c.a;
                float useUnmult = (c.a > 0) && (_unmultiply != 0);
                c.rgb = useUnmult ? unmult : rgb;
                return c;
            }
            ENDCG
        }
    }
}
