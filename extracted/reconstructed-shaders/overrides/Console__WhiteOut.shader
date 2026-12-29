Shader "Console/WhiteOut"
{
    Properties
    {
        _MainTex ("-", 2D) = "white" {}
        _WhiteProportion ("WhiteProportion", Float) = 1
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
            float _WhiteProportion;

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
                o.uv = v.texcoord;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float4 tex = tex2D(_MainTex, i.uv);
                float4 target = float4(0.66, 0.66, 0.66, 1.0);
                return _WhiteProportion * (target - tex) + tex;
            }
            ENDCG
        }
    }
}
