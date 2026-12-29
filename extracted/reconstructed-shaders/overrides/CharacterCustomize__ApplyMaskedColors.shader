Shader "CharacterCustomize/ApplyMaskedColors"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _MaskTex ("Mask", 2D) = "white" {}
        _Color ("Color1", Color) = (1, 0, 0, 1)
        _Color ("Color2", Color) = (0, 1, 0, 1)
        _Color ("Color3", Color) = (0, 0, 1, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        LOD 100
        Pass
        {
            Tags { "RenderType" = "Opaque" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            sampler2D _MaskTex;
            float4 _Color1;
            float4 _Color2;
            float4 _Color3;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 texcoord : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD2;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float4 mask = tex2D(_MaskTex, i.uv);
                float sum = mask.x + mask.y + mask.z + 9.99999975e-05;
                float3 w = mask.xyz / sum;

                float4 c = _Color1 * w.x + _Color2 * w.y + _Color3 * w.z;
                float alphaW = c.w + 9.99999975e-05;
                c.xyz /= alphaW;

                float weight = min(c.w, mask.w);

                float4 mainTex = tex2D(_MainTex, i.uv);
                float4 outColor = weight * (c - mainTex) + mainTex;
                return outColor;
            }
            ENDCG
        }
    }
}
