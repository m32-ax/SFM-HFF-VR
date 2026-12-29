Shader "Fantastic/Local Fog"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _Multiplier ("Multipler", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        LOD 100
        Pass
        {
            Tags { "RenderType" = "Opaque" }
            ZWrite Off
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
            #include "UnityCG.cginc"

            sampler2D _CameraDepthTexture;
            fixed4 _Color;
            float _Multiplier;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 screenPos : WORLDPOS;
                float4 pos : SV_POSITION;
                float eyeDepth : TEXCOORD0;
                UNITY_FOG_COORDS(1)
            };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.screenPos = ComputeScreenPos(o.pos);
                COMPUTE_EYEDEPTH(o.eyeDepth);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float2 uv = i.screenPos.xy / i.screenPos.w;
                float rawDepth = tex2D(_CameraDepthTexture, uv).r;
                float sceneDepth = LinearEyeDepth(rawDepth);
                float diff = sceneDepth - i.eyeDepth;
                fixed4 c;
                c.rgb = _Color.rgb;
                c.a = saturate(_Multiplier * diff);
                return c;
            }
            ENDCG
        }
    }
}
