Shader "CharacterCustomize/PaintToolMasked"
{
    Properties
    {
        _ModelTex ("Model (RGB)", 2D) = "white" {}
        _MaskTex ("Mas (RGB)", 2D) = "white" {}
        _BaseTex ("Base (RGB)", 2D) = "white" {}
        _Color ("Color", Color) = (1, 0, 0, 1)
        _PointSize ("Point size from height", Range(0, 1)) = 0.05
        _FalloffSize ("Faloff size from height", Range(0, 1)) = 0.01
        _PointPos ("Point position", Vector) = (512, 200, 0, 0)
        _ScreenSize ("Screen size", Vector) = (1024, 768, 0, 0)
        _TexSize ("Texture size", Float) = 2048
        _Mask1 ("Mask1", Range(0, 1)) = 1
        _Mask2 ("Mask2", Range(0, 1)) = 1
        _Mask3 ("Mask3", Range(0, 1)) = 1
        _PaintBackface ("Paint backface", Range(0, 1)) = 0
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
            sampler2D _BaseTex;
            fixed4 _Color;
            float _PointSize;
            float _FalloffSize;
            float4 _PointPos;
            float4 _ScreenSize;
            float _TexSize;
            float _Mask1;
            float _Mask2;
            float _Mask3;
            float _PaintBackface;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 texcoord : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 uv : TEXCOORD0;
                float4 screenPos : TEXCOORD1;
                float4 pointData : TEXCOORD2;
                float3 worldNormal : TEXCOORD3;
                float3 viewDir : TEXCOORD4;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = float4(v.texcoord.xy * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
                o.uv.xy = v.texcoord.xy;
                float4 worldPos = mul(unity_ObjectToWorld, v.vertex);
                o.screenPos = mul(UNITY_MATRIX_VP, worldPos);
                o.pointData = float4(_PointPos.xy, _PointSize * _ScreenSize.y, _FalloffSize * _ScreenSize.y);
                o.worldNormal = mul((float3x3)unity_ObjectToWorld, v.normal);
                o.viewDir = normalize(worldPos.xyz - _WorldSpaceCameraPos.xyz);
                return o;
            }

            struct fout
            {
                float4 modelColor : SV_Target0;
                float4 paintedColor : SV_Target1;
            };

            fout frag(v2f i)
            {
                fout o;

                // Brush distance/falloff in screen pixel space
                float2 scr = i.screenPos.xy / i.screenPos.ww;
                scr = scr * 0.5 + 0.5;
                scr.y = 1.0 - scr.y;
                float2 dp = scr.xy * _ScreenSize.xy - i.pointData.xy;
                float dist = length(dp);

                float outer = i.pointData.z + i.pointData.w;
                float inner = i.pointData.z - outer;
                float t = saturate((dist - outer) * (1.0 / inner));
                float paint = t * t * (-2.0 * t + 3.0);

                // Backface rejection
                float3 wn = normalize(i.worldNormal);
                float3 vd = normalize(i.viewDir);
                float f = saturate(50.0 * (0.01 - dot(wn, vd)));
                f = f * f * (-2.0 * f + 3.0);
                paint *= max(_PaintBackface, f);

                // Composite paint over base
                float blend = _Color.w * paint;
                float invBlend = 1.0 - _Color.w * paint;
                float4 base = tex2D(_BaseTex, i.uv.xy);
                float4 painted;
                painted.xyz = blend * (_Color.xyz - base.xyz) + base.xyz;
                painted.w = base.w * invBlend + blend;

                // Mask
                float4 mask = tex2D(_MaskTex, i.uv.xy);
                float m = saturate(dot(mask.xyz, float3(_Mask1, _Mask2, _Mask3)));

                float4 paintedMasked = painted * m;
                o.paintedColor = painted;

                float4 model = tex2D(_ModelTex, i.uv.xy);
                o.modelColor = model * (1.0 - painted.w * m) + paintedMasked;
                return o;
            }
            ENDCG
        }
    }
}
