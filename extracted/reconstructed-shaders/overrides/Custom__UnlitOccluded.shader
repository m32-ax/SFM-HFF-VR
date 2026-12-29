Shader "Custom/UnlitOccluded"
{
    Properties
    {
        _MainTex ("Albedo (RGB)", 2D) = "white" {}
        _Color ("Main Color", Color) = (1, 1, 1, 1)
        _OccludedColor ("Occluded Color", Color) = (1, 1, 1, 1)
    }
    SubShader
    {
        Pass
        {
            Tags { "Queue" = "Geometry+1" }
            ZWrite Off
            ZTest Greater
            Blend SrcAlpha OneMinusSrcAlpha
            Stencil
            {
                Ref 0
                Comp Always
            }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            float4 _OccludedColor;

            struct v2f
            {
                float4 pos : SV_POSITION;
            };

            v2f vert (appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float2 s = sin(20.0 * i.pos.xy);
                float mask = (s.x * s.y >= 0.2) ? 1.0 : 0.0;
                return float4(_OccludedColor.rgb * mask, mask);
            }
            ENDCG
        }
    }
    Fallback "Transparent/Diffuse"
}
