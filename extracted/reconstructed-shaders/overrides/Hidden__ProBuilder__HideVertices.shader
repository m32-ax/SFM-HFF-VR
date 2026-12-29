Shader "Hidden/ProBuilder/HideVertices"
{
    Properties
    {
    }
    SubShader
    {
        Tags { "IgnoreProjector" = "True" "RenderType" = "Geometry" }
        Pass
        {
            Tags { "IgnoreProjector" = "True" "RenderType" = "Geometry" }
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
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = float4(0, 0, 0, 0);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                return float4(0, 0, 0, 0);
            }
            ENDCG
        }
    }
}
