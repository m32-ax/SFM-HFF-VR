Shader "MeshBaker/AlbedoShader"
{
    Properties
    {
        _MainTex ("Base (RGB)", 2D) = "white" {}
    }
    SubShader
    {
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;

            struct appdata
            {
                float4 vertex : POSITION;
                float4 texcoord : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                fixed4 color : COLOR0;
                float2 uv : TEXCOORD0;
                #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
                float fogCoord : TEXCOORD1;
                #endif
                float4 pos : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = fixed4(0, 0, 0, 1);
                o.uv = TRANSFORM_TEX(v.texcoord.xy, _MainTex);

                #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
                    float fogDist = length(UnityObjectToViewPos(v.vertex));
                    #if defined(FOG_LINEAR)
                        o.fogCoord = fogDist * unity_FogParams.z + unity_FogParams.w;
                    #elif defined(FOG_EXP)
                        float fogFac = unity_FogParams.y * fogDist;
                        o.fogCoord = exp2(-fogFac);
                    #elif defined(FOG_EXP2)
                        float fogFac = unity_FogParams.x * fogDist;
                        o.fogCoord = exp2(-fogFac * fogFac);
                    #endif
                #endif
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                fixed4 col = tex2D(_MainTex, i.uv);
                #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
                    col.rgb = i.fogCoord * (col.rgb - unity_FogColor.rgb) + unity_FogColor.rgb;
                #endif
                return col;
            }
            ENDCG
        }
    }
}
