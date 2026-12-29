Shader "Custom/HumanMetallic"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _MainTex ("Albedo (RGB)", 2D) = "white" {}
        _MetallicGlossMap ("Metallic", 2D) = "white" {}
        _GlossMapScale ("Smoothness", Range(0, 1)) = 0.5
        _MetallicFactor ("Metallic Factor", Range(0, 1)) = 1
        _Glossiness ("Smoothness", Range(0, 1)) = 0.5
        _Metallic ("Metallic", Range(0, 1)) = 0
        _Cutout ("Cutout", Range(0, 1)) = 0.5
        _ClipDist ("ClipDist", Range(0, 5)) = 1
    }
    SubShader
    {
        ColorMask RGB
        CGPROGRAM
        #pragma surface surf Standard keepalpha nometa exclude_path:deferred
        #pragma target 2.5
        #pragma multi_compile_instancing
        #include "UnityPBSLighting.cginc"

        sampler2D _MainTex;
        sampler2D _MetallicGlossMap;
        fixed4 _Color;
        half _GlossMapScale;
        half _MetallicFactor;
        half _Glossiness;
        half _Metallic;
        half _Cutout;
        half _ClipDist;

        struct Input
        {
            float2 uv_MainTex;
            float4 screenPos;
        };

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            fixed4 m = tex2D(_MetallicGlossMap, IN.uv_MainTex);
            o.Albedo = c.rgb;
            o.Metallic = _MetallicFactor * m.r;
            o.Smoothness = _GlossMapScale * m.a;
        #ifdef UNITY_PASS_META
            half alpha = -1.0 - _ClipDist;
        #else
            float2 scrUV = IN.screenPos.xy / (IN.screenPos.w + 1e-11);
            scrUV = frac(scrUV * float2(160.0, 90.0)) * 2.0 - 1.0;
            half d = 1.0 - dot(scrUV, scrUV);
            half alpha = d + (IN.screenPos.z * 2.0 - _ClipDist);
        #endif
            o.Alpha = alpha;
            clip(alpha - _Cutout);
        }
        ENDCG

        Pass
        {
            Name "DEFERRED"
            Tags { "LightMode" = "Deferred" }
            ColorMask RGBA
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma target 2.5
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            sampler2D _MetallicGlossMap;
            fixed4 _Color;
            half _GlossMapScale;
            half _MetallicFactor;
            half _Cutout;
            half _ClipDist;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 texcoord : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 uv : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float3 worldPos : TEXCOORD2;
                float4 screenPos : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float4 posWorld = mul(unity_ObjectToWorld, v.vertex);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv.xy = v.texcoord.xy * _MainTex_ST.xy + _MainTex_ST.zw;
                o.uv.zw = 0;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.worldPos = posWorld.xyz;
                o.screenPos = ComputeScreenPos(o.pos);
                return o;
            }

            void frag (v2f i,
                       out half4 outGBuffer0 : SV_Target0,
                       out half4 outGBuffer1 : SV_Target1,
                       out half4 outGBuffer2 : SV_Target2,
                       out half4 outEmission : SV_Target3)
            {
                float2 scrUV = i.screenPos.xy / (i.screenPos.w + 1e-11);
                scrUV = frac(scrUV * float2(160.0, 90.0)) * 2.0 - 1.0;
                half alpha = (1.0 - dot(scrUV, scrUV)) + (i.screenPos.z * 2.0 - _ClipDist);
                clip(alpha - _Cutout);

                fixed4 c = tex2D(_MainTex, i.uv.xy);
                fixed4 g = tex2D(_MetallicGlossMap, i.uv.xy);
                half3 albedo = _Color.rgb * c.rgb;
                half metallic = _MetallicFactor * g.r;
                half smoothness = _GlossMapScale * g.a;

                half oneMinusReflectivity = 0.96 - metallic * 0.96;
                half3 specColor = metallic * (albedo - 0.04) + 0.04;

                outGBuffer0 = half4(albedo * oneMinusReflectivity, 1);
                outGBuffer1 = half4(specColor, smoothness);
                outGBuffer2 = half4(i.normal * 0.5 + 0.5, 1);
                outEmission = half4(1, 1, 1, 1);
            }
            ENDCG
        }

        Pass
        {
            Name "Meta"
            Tags { "LightMode" = "Meta" }
            Cull Off
            ColorMask RGBA
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma target 2.5
            #include "UnityCG.cginc"
            #include "UnityMetaPass.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;
            half _Cutout;
            half _ClipDist;

            struct appdata
            {
                float4 vertex : POSITION;
                float4 texcoord : TEXCOORD0;
                float4 texcoord1 : TEXCOORD1;
                float4 texcoord2 : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 uv : TEXCOORD0;
                float3 worldPos : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                o.pos = UnityMetaVertexPosition(v.vertex, v.texcoord1.xy, v.texcoord2.xy, unity_LightmapST, unity_DynamicLightmapST);
                o.uv.xy = v.texcoord.xy * _MainTex_ST.xy + _MainTex_ST.zw;
                o.uv.zw = 0;
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                clip(-1.0 - _ClipDist - _Cutout);

                half4 c = tex2D(_MainTex, i.uv.xy) * _Color;
                UnityMetaInput meta;
                meta.Albedo = c.rgb;
                meta.Emission = half3(0, 0, 0);
                meta.SpecularColor = half3(0, 0, 0);
                return UnityMetaFragment(meta);
            }
            ENDCG
        }
    }
    Fallback "Diffuse"
}
