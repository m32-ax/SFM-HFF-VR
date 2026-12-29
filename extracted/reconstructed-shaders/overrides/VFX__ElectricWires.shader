Shader "VFX/ElectricWires"
{
    Properties
    {
        _MainTex ("Base (RGB) Trans (A)", 2D) = "white" {}
        [HDR] _Colour ("Colour", Color) = (1, 1, 1, 1)
        _Cutoff ("Alpha cutoff", Range(0, 1)) = 0.5
        _USpeed ("U Speed", Float) = 0
        _VSpeed ("V Speed", Float) = 2
        _Frames ("Num U Frames", Float) = 3
    }
    SubShader
    {
        Tags { "IgnoreProjector" = "True" "Queue" = "AlphaTest" "RenderType" = "TransparentCutout" }
        LOD 100
        Pass
        {
            Tags { "IgnoreProjector" = "True" "Queue" = "AlphaTest" "RenderType" = "TransparentCutout" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Colour;
            float _Cutoff;
            float _USpeed;
            float _VSpeed;
            float _Frames;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 texcoord : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_FOG_COORDS(1)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                o.pos = UnityObjectToClipPos(v.vertex);
                UNITY_TRANSFER_FOG(o, o.pos);

                // Scroll UVs; U scroll is quantized into _Frames steps
                float2 scroll = frac(_Time.yy * float2(_USpeed, _VSpeed));
                scroll.x = floor(scroll.x * _Frames) / _Frames;

                float2 uv = TRANSFORM_TEX(v.texcoord, _MainTex);
                o.uv = uv + scroll;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                fixed4 col = tex2D(_MainTex, i.uv);
                clip(col.a - _Cutoff);
                UNITY_APPLY_FOG(i.fogCoord, col);
                return col * _Colour;
            }
            ENDCG
        }
    }
}
