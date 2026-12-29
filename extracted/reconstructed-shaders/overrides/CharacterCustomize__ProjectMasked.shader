Shader "CharacterCustomize/ProjectMasked"
{
    Properties
    {
        _ModelTex ("Model (RGB)", 2D) = "white" {}
        _MaskTex ("Mask (RGB)", 2D) = "white" {}
        _ProjectTex ("Project (RGB)", 2D) = "white" {}
        _ScreenSize ("Screen size", Vector) = (1024, 768, 0, 0)
        _TexSize ("Texture size", Float) = 2048
        _Mask1 ("Mask1", Range(0, 1)) = 1
        _Mask2 ("Mask2", Range(0, 1)) = 1
        _Mask3 ("Mask3", Range(0, 1)) = 1
        _PaintBackface ("Paint backface", Range(0, 1)) = 0
        _MirrorMultiplier ("Mirror Multiplier", Range(-1, 1)) = 1
    }
    SubShader
    {
        LOD 100
        Pass
        {
            Cull Off
            Stencil
            {
                Ref 0
                Comp Always
            }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _ModelTex;
            sampler2D _MaskTex;
            sampler2D _ProjectTex;
            float4 _ScreenSize;
            float _TexSize;
            float _Mask1;
            float _Mask2;
            float _Mask3;
            float _PaintBackface;
            float _MirrorMultiplier;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 uv : TEXCOORD0;
                float4 clip : TEXCOORD1;
                float3 wnormal : TEXCOORD3;
                float3 viewdir : TEXCOORD4;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = float4(v.uv * float2(2, -2) + float2(-1, 1), 0, 1);
                o.uv = float4(v.uv, 0, 0);
                float4 wpos = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0));
                o.clip = mul(unity_MatrixVP, wpos);
                o.wnormal = mul((float3x3)unity_ObjectToWorld, v.normal);
                o.viewdir = normalize(wpos.xyz - _WorldSpaceCameraPos);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 n = normalize(i.wnormal);
                float3 vd = normalize(i.viewdir);
                float facing = saturate(50.0 * (0.01 - dot(n, vd)));
                facing = facing * facing * (3.0 - 2.0 * facing);
                facing = max(_PaintBackface, facing);

                float2 uv = float2(_MirrorMultiplier * i.clip.x, i.clip.y) / i.clip.w;
                float2 p = uv * 0.5 + 0.5;
                float2 q = float2(p.x, 1.0 - p.y);

                float4 proj = tex2D(_ProjectTex, q);

                float mx = (q.x >= 0.0 ? 1.0 : 0.0) + (q.x >= 1.0 ? -1.0 : 0.0);
                float my = (q.y >= 0.0 ? 1.0 : 0.0) + (q.y >= 1.0 ? -1.0 : 0.0);
                float inb = mx * my;

                float fac = facing * inb;
                float4 projOut;
                projOut.rgb = proj.rgb * proj.rgb * fac * 1.1;
                projOut.a = proj.a * fac;

                float4 maskTex = tex2D(_MaskTex, i.uv.xy);
                float m = saturate(dot(maskTex.rgb, float3(_Mask1, _Mask2, _Mask3)));

                float4 model = tex2D(_ModelTex, i.uv.xy);
                float keep = 1.0 - projOut.a * m;
                return model * keep + projOut * m;
            }
            ENDCG
        }
    }
}
