Shader "ProBuilder/UnlitVertexColor"
{
    Properties
    {
    }
    SubShader
    {
        Tags { "IgnoreProjector" = "True" "Queue" = "AlphaTest" "RenderType" = "Transparent" }
        Pass
        {
            Tags { "IgnoreProjector" = "True" "Queue" = "AlphaTest" "RenderType" = "Transparent" }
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

            struct appdata
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                fixed4 color : COLOR;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                return i.color;
            }
            ENDCG
        }
    }
}
