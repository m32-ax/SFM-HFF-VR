Shader "Hidden/ProBuilder/VertexPicker"
{
    Properties
    {
    }
    SubShader
    {
        Tags { "DisableBatching" = "True" "IgnoreProjector" = "True" "ProBuilderPicker" = "VertexPass" "RenderType" = "Transparent" }
        Pass
        {
            Name "Vertices"
            Tags { "DisableBatching" = "True" "IgnoreProjector" = "True" "ProBuilderPicker" = "VertexPass" "RenderType" = "Transparent" }
            Cull Off
            Offset -1, -1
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
                float3 normal : NORMAL;
                float4 color : COLOR;
                float4 texcoord0 : TEXCOORD0;
                float2 texcoord1 : TEXCOORD1;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };

            v2f vert(appdata v)
            {
                v2f o;

                float4 worldPos = mul(unity_ObjectToWorld, v.vertex);
                float3 viewPos = mul(UNITY_MATRIX_V, worldPos).xyz * 0.95;
                float4 clipPos = mul(UNITY_MATRIX_P, float4(viewPos, 1.0));

                // Offset the vertex in screen space by texcoord1 * 3.5 pixels
                float2 screenPos = clipPos.xy / clipPos.w * 0.5 + 0.5;
                screenPos = screenPos * _ScreenParams.xy + 3.5 * v.texcoord1.xy;
                screenPos = screenPos / _ScreenParams.xy;
                screenPos = (screenPos - 0.5) * clipPos.w;

                o.pos.xy = screenPos + screenPos;
                o.pos.z = clipPos.z + (UNITY_MATRIX_P[3][3] - 1.0) * 1e-5;
                o.pos.w = clipPos.w;

                o.uv = v.texcoord0.xy;
                o.color = v.color;

                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                return i.color;
            }
            ENDCG
        }
    }
}
