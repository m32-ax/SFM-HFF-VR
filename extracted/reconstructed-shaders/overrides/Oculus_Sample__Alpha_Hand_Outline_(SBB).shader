Shader "Oculus Sample/Alpha Hand Outline (SBB)"
{
    Properties
    {
        _ColorPrimary ("Color Primary", Color) = (0.396078, 0.72549, 1, 1)
        _ColorTop ("Color Top", Color) = (0.031896, 0.0343398, 0.0368894, 1)
        _ColorBottom ("Color Bottom", Color) = (0.0137021, 0.0144438, 0.0152085, 1)
        _RimFactor ("Rim Factor", Range(0.01, 1)) = 0.65
        _FresnelPower ("Fresnel Power", Range(0.01, 1)) = 0.16
        _HandAlpha ("Hand Alpha", Range(0, 1)) = 1
        _MinVisibleAlpha ("Minimum Visible Alpha", Range(0, 1)) = 0.15
    }
    SubShader
    {
        Tags { "IgnoreProjector" = "True" "Queue" = "Transparent" "Render" = "Transparent" }
        LOD 100
        Pass
        {
            Tags { "IgnoreProjector" = "True" "Queue" = "Transparent" "Render" = "Transparent" }
            ColorMask 0
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
            };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                return fixed4(0, 0, 0, 0);
            }
            ENDCG
        }
        Pass
        {
            Name "FORWARD"
            Tags { "IgnoreProjector" = "True" "LightMode" = "ForwardBase" "Queue" = "Transparent" "Render" = "Transparent" }
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask RGB
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            float4 _ColorPrimary;
            float4 _ColorTop;
            float4 _ColorBottom;
            float _RimFactor;
            float _FresnelPower;
            float _HandAlpha;
            float _MinVisibleAlpha;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 normal : TEXCOORD0;
                float4 worldPos : TEXCOORD1;
                float3 ambient : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (appdata_full v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.pos = UnityObjectToClipPos(v.vertex);
                float3 worldNormal = UnityObjectToWorldNormal(v.normal);
                o.normal.xyz = worldNormal;
                o.worldPos.xyz = worldPos;
                o.ambient = max(0.0, ShadeSH9(half4(worldNormal, 1.0)));
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float3 viewDir = normalize(_WorldSpaceCameraPos - i.worldPos.xyz);
                float3 halfVec = normalize(viewDir + _WorldSpaceLightPos0.xyz);
                float3 normalDir = normalize(i.normal.xyz);

                float rim = 1.0 - saturate(dot(halfVec, normalDir));
                float fresnel = min(1.0, pow(rim, _FresnelPower));
                float rimFactor = saturate(sqrt(rim) * (1.0 - _RimFactor) + _RimFactor);

                float3 primary = (rimFactor * _ColorPrimary.rgb + 0.5 * rimFactor) * 0.95;
                float3 col = lerp(_ColorTop.rgb, _ColorBottom.rgb, fresnel) * primary;
                float alpha = _HandAlpha >= _MinVisibleAlpha ? _HandAlpha : 0.0;

                return fixed4(col, alpha);
            }
            ENDCG
        }
    }
}
