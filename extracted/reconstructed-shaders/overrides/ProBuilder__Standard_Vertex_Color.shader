Shader "ProBuilder/Standard Vertex Color"
{
    Properties
    {
        _MainTex ("Base Color", 2D) = "white" {}
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _Color ("Color", Color) = (1, 1, 1, 1)
        _Metallic ("Metallic", Range(0, 1)) = 0
        _Gloss ("Gloss", Range(0, 1)) = 0.8
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Pass
        {
            Name "FORWARD"
            Tags { "LightMode" = "ForwardBase" "RenderType" = "Opaque" "SHADOWSUPPORT" = "True" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma shader_feature_local _ DIRLIGHTMAP_OFF
            #pragma shader_feature_local _ DIRLIGHTMAP_SEPARATE
            #pragma shader_feature_local _ DYNAMICLIGHTMAP_OFF
            #pragma shader_feature_local _ LIGHTMAP_OFF
            #include "UnityCG.cginc"
            #include "UnityStandardConfig.cginc"
            #include "UnityStandardUtils.cginc"
            #include "UnityStandardBRDF.cginc"
            #include "UnityGlobalIllumination.cginc"
            #include "AutoLight.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            sampler2D _BumpMap;
            float4 _BumpMap_ST;
            half4 _Color;
            half _Metallic;
            half _Gloss;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float4 texcoord : TEXCOORD0;
                float2 texcoord1 : TEXCOORD1;
                float2 texcoord2 : TEXCOORD2;
                fixed4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv0 : TEXCOORD0;
                float4 lmapUV : TEXCOORD1;
                float3 posWorld : TEXCOORD2;
                float3 normalWorld : TEXCOORD3;
                float3 tangentWorld : TEXCOORD4;
                float3 binormalWorld : TEXCOORD5;
                fixed4 color : COLOR0;
                UNITY_FOG_COORDS(6)
            };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                float4 posWorld = mul(unity_ObjectToWorld, v.vertex);
                o.posWorld = posWorld.xyz;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv0 = v.texcoord.xy;

                float3 normalWorld = UnityObjectToWorldNormal(v.normal);
                float3 tangentWorld = UnityObjectToWorldDir(v.tangent.xyz);
                o.normalWorld = normalWorld;
                o.tangentWorld = tangentWorld;
                o.binormalWorld = normalize(cross(normalWorld, tangentWorld) * v.tangent.w);

                o.color = v.color;

                o.lmapUV = 0;
                #ifdef LIGHTMAP_ON
                    o.lmapUV.xy = v.texcoord1.xy * unity_LightmapST.xy + unity_LightmapST.zw;
                #endif
                #ifdef DYNAMICLIGHTMAP_ON
                    o.lmapUV.zw = v.texcoord2.xy * unity_DynamicLightmapST.xy + unity_DynamicLightmapST.zw;
                #endif

                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                float3 viewDir = normalize(_WorldSpaceCameraPos - i.posWorld);

                float3 normalWorld = normalize(i.normalWorld);
                half3 normalTangent = UnpackNormal(tex2D(_BumpMap, i.uv0 * _BumpMap_ST.xy + _BumpMap_ST.zw));
                normalWorld = normalize(normalTangent.x * i.tangentWorld + normalTangent.y * i.binormalWorld + normalTangent.z * normalWorld);

                half3 base = tex2D(_MainTex, i.uv0 * _MainTex_ST.xy + _MainTex_ST.zw).rgb;
                base = _Color.rgb * base;
                half3 albedo = i.color.rgb * base;

                half3 specColor;
                half oneMinusReflectivity;
                half3 diffColor = DiffuseAndSpecularFromMetallic(albedo, _Metallic, specColor, oneMinusReflectivity);
                half smoothness = 1.0 - _Gloss;

                UnityLight light;
                light.color = _LightColor0.rgb;
                light.dir = normalize(_WorldSpaceLightPos0.xyz);
                light.ndotl = 0;

                UnityGIInput d;
                d.light = light;
                d.worldPos = i.posWorld;
                d.worldViewDir = viewDir;
                d.atten = 1.0;
                d.ambient = 0;
                d.lightmapUV = i.lmapUV;
                d.probeHDR[0] = unity_SpecCube0_HDR;
                d.probeHDR[1] = unity_SpecCube1_HDR;
                #if defined(UNITY_SPECCUBE_BLENDING) || defined(UNITY_SPECCUBE_BOX_PROJECTION)
                    d.boxMin[0] = unity_SpecCube0_BoxMin;
                #endif
                #ifdef UNITY_SPECCUBE_BOX_PROJECTION
                    d.boxMax[0] = unity_SpecCube0_BoxMax;
                    d.probePosition[0] = unity_SpecCube0_ProbePosition;
                    d.boxMax[1] = unity_SpecCube1_BoxMax;
                    d.boxMin[1] = unity_SpecCube1_BoxMin;
                    d.probePosition[1] = unity_SpecCube1_ProbePosition;
                #endif

                Unity_GlossyEnvironmentData g = UnityGlossyEnvironmentSetup(smoothness, viewDir, normalWorld, specColor);
                UnityGI gi = UnityGlobalIllumination(d, 1.0, normalWorld, g);

                half3 color;
                #if defined(LIGHTMAP_ON) && !defined(LIGHTMAP_OFF)
                    half perceptualRoughness = SmoothnessToPerceptualRoughness(smoothness);
                    half roughness = PerceptualRoughnessToRoughness(perceptualRoughness);
                    half surfaceReduction = 1.0 / (roughness * roughness + 1.0);
                    half grazingTerm = saturate(smoothness + (1 - oneMinusReflectivity));
                    half nv = abs(dot(normalWorld, viewDir));
                    color = gi.indirect.diffuse * diffColor + surfaceReduction * gi.indirect.specular * FresnelLerp(specColor, grazingTerm, nv);
                #else
                    color = BRDF1_Unity_PBS(diffColor, specColor, oneMinusReflectivity, smoothness, normalWorld, viewDir, gi.light, gi.indirect).rgb;
                #endif

                half4 c = half4(color, 1);
                UNITY_APPLY_FOG(i.fogCoord, c);
                return c;
            }
            ENDCG
        }
        Pass
        {
            Name "FORWARD_DELTA"
            Tags { "LightMode" = "ForwardAdd" "RenderType" = "Opaque" "SHADOWSUPPORT" = "True" }
            Blend One One
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fwdadd
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma shader_feature_local _ DIRLIGHTMAP_OFF
            #pragma shader_feature_local _ DIRLIGHTMAP_SEPARATE
            #pragma shader_feature_local _ DYNAMICLIGHTMAP_OFF
            #pragma shader_feature_local _ LIGHTMAP_OFF
            #include "UnityCG.cginc"
            #include "UnityStandardConfig.cginc"
            #include "UnityStandardUtils.cginc"
            #include "UnityStandardBRDF.cginc"
            #include "AutoLight.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            sampler2D _BumpMap;
            float4 _BumpMap_ST;
            half4 _Color;
            half _Metallic;
            half _Gloss;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float4 texcoord : TEXCOORD0;
                float2 texcoord1 : TEXCOORD1;
                float2 texcoord2 : TEXCOORD2;
                fixed4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv0 : TEXCOORD0;
                float3 posWorld : TEXCOORD2;
                float3 normalWorld : TEXCOORD3;
                float3 tangentWorld : TEXCOORD4;
                float3 binormalWorld : TEXCOORD5;
                fixed4 color : COLOR0;
                LIGHTING_COORDS(6, 8)
                UNITY_FOG_COORDS(7)
            };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                float4 posWorld = mul(unity_ObjectToWorld, v.vertex);
                o.posWorld = posWorld.xyz;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv0 = v.texcoord.xy;

                float3 normalWorld = UnityObjectToWorldNormal(v.normal);
                float3 tangentWorld = UnityObjectToWorldDir(v.tangent.xyz);
                o.normalWorld = normalWorld;
                o.tangentWorld = tangentWorld;
                o.binormalWorld = normalize(cross(normalWorld, tangentWorld) * v.tangent.w);

                o.color = v.color;

                TRANSFER_VERTEX_TO_FRAGMENT(o);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                float3 viewDir = normalize(_WorldSpaceCameraPos - i.posWorld);

                float3 normalWorld = normalize(i.normalWorld);
                half3 normalTangent = UnpackNormal(tex2D(_BumpMap, i.uv0 * _BumpMap_ST.xy + _BumpMap_ST.zw));
                normalWorld = normalize(normalTangent.x * i.tangentWorld + normalTangent.y * i.binormalWorld + normalTangent.z * normalWorld);

                half3 base = tex2D(_MainTex, i.uv0 * _MainTex_ST.xy + _MainTex_ST.zw).rgb;
                base = _Color.rgb * base;
                half3 albedo = i.color.rgb * base;

                half3 specColor;
                half oneMinusReflectivity;
                half3 diffColor = DiffuseAndSpecularFromMetallic(albedo, _Metallic, specColor, oneMinusReflectivity);
                half smoothness = 1.0 - _Gloss;

                float3 lightDir = normalize(_WorldSpaceLightPos0.xyz - i.posWorld * _WorldSpaceLightPos0.w);
                half atten = LIGHT_ATTENUATION(i);

                UnityLight light;
                light.color = _LightColor0.rgb * atten;
                light.dir = lightDir;
                light.ndotl = 0;

                UnityIndirect indirect;
                indirect.diffuse = 0;
                indirect.specular = 0;

                half4 c = BRDF1_Unity_PBS(diffColor, specColor, oneMinusReflectivity, smoothness, normalWorld, viewDir, light, indirect);
                c.a = 0;
                UNITY_APPLY_FOG_COLOR(i.fogCoord, c.rgb, fixed4(0, 0, 0, 0));
                return c;
            }
            ENDCG
        }
        Pass
        {
            Name "Meta"
            Tags { "LightMode" = "Meta" "RenderType" = "Opaque" "SHADOWSUPPORT" = "True" }
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma shader_feature_local _ DIRLIGHTMAP_OFF
            #pragma shader_feature_local _ DIRLIGHTMAP_SEPARATE
            #pragma shader_feature_local _ DYNAMICLIGHTMAP_OFF
            #pragma shader_feature_local _ LIGHTMAP_OFF
            #include "UnityCG.cginc"
            #include "UnityStandardConfig.cginc"
            #include "UnityStandardBRDF.cginc"
            #include "UnityMetaPass.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            half4 _Color;
            half _Metallic;
            half _Gloss;

            struct appdata
            {
                float4 vertex : POSITION;
                float4 texcoord : TEXCOORD0;
                float2 texcoord1 : TEXCOORD1;
                float2 texcoord2 : TEXCOORD2;
                fixed4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv0 : TEXCOORD0;
                float3 posWorld : TEXCOORD3;
                fixed4 color : COLOR0;
            };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                o.pos = UnityMetaVertexPosition(v.vertex, v.texcoord1.xy, v.texcoord2.xy, unity_LightmapST, unity_DynamicLightmapST);
                o.uv0 = v.texcoord.xy;
                o.posWorld = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.color = v.color;
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                half3 base = tex2D(_MainTex, i.uv0 * _MainTex_ST.xy + _MainTex_ST.zw).rgb;
                base = _Color.rgb * base;
                half3 albedo = i.color.rgb * base;

                half3 specColor = _Metallic * (albedo - 0.04) + 0.04;
                half oneMinusReflectivity = 0.96 - _Metallic * 0.96;
                half3 diffColor = albedo * oneMinusReflectivity;
                half roughness = _Gloss * _Gloss;

                UnityMetaInput o;
                UNITY_INITIALIZE_OUTPUT(UnityMetaInput, o);
                o.Albedo = diffColor + specColor * roughness * 0.5;
                o.Emission = 0;
                o.SpecularColor = specColor;
                return UnityMetaFragment(o);
            }
            ENDCG
        }
    }
    Fallback "Standard"
}
