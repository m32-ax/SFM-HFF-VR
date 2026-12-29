Shader "CharacterCustomize/ShowMask"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _MainTex ("Albedo (RGB)", 2D) = "white" {}
        _MaskTex ("Mask (RGB)", 2D) = "white" {}
        _Glossiness ("Smoothness", Range(0, 1)) = 0.5
        _Metallic ("Metallic", Range(0, 1)) = 0
        _Mask1 ("Mask1", Range(0, 1)) = 1
        _Mask2 ("Mask2", Range(0, 1)) = 1
        _Mask3 ("Mask3", Range(0, 1)) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Pass
        {
            Name "FORWARD"
            Tags { "LightMode" = "ForwardBase" "RenderType" = "Opaque" "SHADOWSUPPORT" = "True" }
            ColorMask RGB
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma target 2.5
            #include "UnityCG.cginc"
            #include "UnityStandardCore.cginc"

            sampler2D _MaskTex;
            half _Mask1;
            half _Mask2;
            half _Mask3;
            float _Cutout;

            struct v2f_surface
            {
                half3 albedo;
                half metallic;
                half smoothness;
                half occlusion;
            };

            v2f_surface ComputeSurface (float4 screenPos, float2 uv)
            {
                half3 albedo = _Color.rgb * tex2D(_MainTex, uv).rgb;

                float2 screenUV = screenPos.xy / (9.99999996e-12 + screenPos.w);
                screenUV *= float2(1.6, 0.9);
                float wave = sin((screenUV.x + screenUV.y) * 200 + _Time.y * 5) + 1;

                half3 maskSample = tex2D(_MaskTex, uv).rgb;
                half mask = saturate(dot(maskSample, half3(_Mask1, _Mask2, _Mask3)));
                half fac = 0.330000013 * (1 - mask);

                albedo = fac * (wave * 0.5 - albedo) + albedo;

                clip(-_Cutout);

                v2f_surface o;
                o.albedo = albedo;
                o.metallic = _Metallic;
                o.smoothness = _Glossiness;
                o.occlusion = 1;
                return o;
            }

            struct v2f
            {
                UNITY_POSITION(pos);
                float4 tex                            : TEXCOORD0;
                float4 eyeVec                         : TEXCOORD1;
                float4 tangentToWorldAndPackedData[3] : TEXCOORD2;
                half4 ambientOrLightmapUV             : TEXCOORD5;
                UNITY_LIGHTING_COORDS(6,7)
            #if UNITY_REQUIRE_FRAG_WORLDPOS && !UNITY_PACK_WORLDPOS_WITH_TANGENT
                float3 posWorld                       : TEXCOORD8;
            #endif
                float4 screenPos                      : TEXCOORD8;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (VertexInput v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                v2f o;
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float4 posWorld = mul(unity_ObjectToWorld, v.vertex);
                #if UNITY_REQUIRE_FRAG_WORLDPOS
                    #if UNITY_PACK_WORLDPOS_WITH_TANGENT
                        o.tangentToWorldAndPackedData[0].w = posWorld.x;
                        o.tangentToWorldAndPackedData[1].w = posWorld.y;
                        o.tangentToWorldAndPackedData[2].w = posWorld.z;
                    #else
                        o.posWorld = posWorld.xyz;
                    #endif
                #endif
                o.pos = UnityObjectToClipPos(v.vertex);

                o.tex.xy = TRANSFORM_TEX(v.uv0, _MainTex);
                o.tex.zw = 0;
                o.eyeVec.xyz = 0;
                float3 normalWorld = UnityObjectToWorldNormal(v.normal);
                #ifdef _TANGENT_TO_WORLD
                    float4 tangentWorld = float4(UnityObjectToWorldDir(v.tangent.xyz), v.tangent.w);
                    float3x3 tangentToWorld = CreateTangentToWorldPerVertex(normalWorld, tangentWorld.xyz, tangentWorld.w);
                    o.tangentToWorldAndPackedData[0].xyz = tangentToWorld[0];
                    o.tangentToWorldAndPackedData[1].xyz = tangentToWorld[1];
                    o.tangentToWorldAndPackedData[2].xyz = tangentToWorld[2];
                #else
                    o.tangentToWorldAndPackedData[0].xyz = 0;
                    o.tangentToWorldAndPackedData[1].xyz = 0;
                    o.tangentToWorldAndPackedData[2].xyz = normalWorld;
                #endif

                UNITY_TRANSFER_LIGHTING(o, v.uv1);
                o.ambientOrLightmapUV = VertexGIForward(v, posWorld, normalWorld);

                UNITY_TRANSFER_FOG_COMBINED_WITH_EYE_VEC(o, o.pos);
                o.screenPos = ComputeScreenPos(o.pos);
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_APPLY_DITHER_CROSSFADE(i.pos.xy);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float3 worldPos = IN_WORLDPOS(i);
                float3 normalWorld = normalize(PerPixelWorldNormal(i.tex, i.tangentToWorldAndPackedData));
                float3 eyeVec = normalize(worldPos - _WorldSpaceCameraPos);

                v2f_surface cs = ComputeSurface(i.screenPos, i.tex.xy);

                FragmentCommonData s = (FragmentCommonData)0;
                s.diffColor = DiffuseAndSpecularFromMetallic(cs.albedo, cs.metallic, s.specColor, s.oneMinusReflectivity);
                s.smoothness = cs.smoothness;
                s.normalWorld = normalWorld;
                s.eyeVec = eyeVec;
                s.alpha = 0;
                s.posWorld = worldPos;

                UnityLight mainLight = MainLight ();
                UNITY_LIGHT_ATTENUATION(atten, i, s.posWorld);
                half occlusion = cs.occlusion;

                UnityGI gi = FragmentGI (s, occlusion, i.ambientOrLightmapUV, atten, mainLight);
                half4 c = UNITY_BRDF_PBS (s.diffColor, s.specColor, s.oneMinusReflectivity, s.smoothness, s.normalWorld, -s.eyeVec, gi.light, gi.indirect);

                UNITY_EXTRACT_FOG_FROM_EYE_VEC(i);
                UNITY_APPLY_FOG(_unity_fogCoord, c.rgb);
                c.a = 0;
                return c;
            }
            ENDCG
        }
        Pass
        {
            Name "FORWARD"
            Tags { "LightMode" = "ForwardAdd" "RenderType" = "Opaque" }
            ZWrite Off
            Blend One One
            ColorMask RGB
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fadd
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma target 2.5
            #include "UnityCG.cginc"
            #include "UnityStandardCore.cginc"

            sampler2D _MaskTex;
            half _Mask1;
            half _Mask2;
            half _Mask3;
            float _Cutout;

            struct v2f_surface
            {
                half3 albedo;
                half metallic;
                half smoothness;
                half occlusion;
            };

            v2f_surface ComputeSurface (float4 screenPos, float2 uv)
            {
                half3 albedo = _Color.rgb * tex2D(_MainTex, uv).rgb;

                float2 screenUV = screenPos.xy / (9.99999996e-12 + screenPos.w);
                screenUV *= float2(1.6, 0.9);
                float wave = sin((screenUV.x + screenUV.y) * 200 + _Time.y * 5) + 1;

                half3 maskSample = tex2D(_MaskTex, uv).rgb;
                half mask = saturate(dot(maskSample, half3(_Mask1, _Mask2, _Mask3)));
                half fac = 0.330000013 * (1 - mask);

                albedo = fac * (wave * 0.5 - albedo) + albedo;

                clip(-_Cutout);

                v2f_surface o;
                o.albedo = albedo;
                o.metallic = _Metallic;
                o.smoothness = _Glossiness;
                o.occlusion = 1;
                return o;
            }

            struct v2f
            {
                UNITY_POSITION(pos);
                float4 tex                          : TEXCOORD0;
                float4 eyeVec                       : TEXCOORD1;
                float4 tangentToWorldAndLightDir[3] : TEXCOORD2;
                float3 posWorld                     : TEXCOORD5;
                UNITY_LIGHTING_COORDS(6, 7)
                float4 screenPos                    : TEXCOORD8;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (VertexInput v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                v2f o;
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float4 posWorld = mul(unity_ObjectToWorld, v.vertex);
                o.pos = UnityObjectToClipPos(v.vertex);

                o.tex.xy = TRANSFORM_TEX(v.uv0, _MainTex);
                o.tex.zw = 0;
                o.eyeVec.xyz = 0;
                o.posWorld = posWorld.xyz;
                float3 normalWorld = UnityObjectToWorldNormal(v.normal);
                #ifdef _TANGENT_TO_WORLD
                    float4 tangentWorld = float4(UnityObjectToWorldDir(v.tangent.xyz), v.tangent.w);
                    float3x3 tangentToWorld = CreateTangentToWorldPerVertex(normalWorld, tangentWorld.xyz, tangentWorld.w);
                    o.tangentToWorldAndLightDir[0].xyz = tangentToWorld[0];
                    o.tangentToWorldAndLightDir[1].xyz = tangentToWorld[1];
                    o.tangentToWorldAndLightDir[2].xyz = tangentToWorld[2];
                #else
                    o.tangentToWorldAndLightDir[0].xyz = 0;
                    o.tangentToWorldAndLightDir[1].xyz = 0;
                    o.tangentToWorldAndLightDir[2].xyz = normalWorld;
                #endif

                UNITY_TRANSFER_LIGHTING(o, v.uv1);

                o.tangentToWorldAndLightDir[0].w = 0;
                o.tangentToWorldAndLightDir[1].w = 0;
                o.tangentToWorldAndLightDir[2].w = 0;

                UNITY_TRANSFER_FOG_COMBINED_WITH_EYE_VEC(o, o.pos);
                o.screenPos = ComputeScreenPos(o.pos);
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                UNITY_APPLY_DITHER_CROSSFADE(i.pos.xy);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float3 worldPos = i.posWorld;
                float3 normalWorld = normalize(PerPixelWorldNormal(i.tex, i.tangentToWorldAndLightDir));
                float3 eyeVec = normalize(worldPos - _WorldSpaceCameraPos);

                v2f_surface cs = ComputeSurface(i.screenPos, i.tex.xy);

                FragmentCommonData s = (FragmentCommonData)0;
                s.diffColor = DiffuseAndSpecularFromMetallic(cs.albedo, cs.metallic, s.specColor, s.oneMinusReflectivity);
                s.smoothness = cs.smoothness;
                s.normalWorld = normalWorld;
                s.eyeVec = eyeVec;
                s.alpha = 0;
                s.posWorld = worldPos;

                UNITY_LIGHT_ATTENUATION(atten, i, s.posWorld)
                float3 lightDir = normalize(UnityWorldSpaceLightDir(worldPos));
                UnityLight light = AdditiveLight (lightDir, atten);
                UnityIndirect noIndirect = ZeroIndirect ();

                half4 c = UNITY_BRDF_PBS (s.diffColor, s.specColor, s.oneMinusReflectivity, s.smoothness, s.normalWorld, -s.eyeVec, light, noIndirect);

                UNITY_EXTRACT_FOG_FROM_EYE_VEC(i);
                UNITY_APPLY_FOG_COLOR(_unity_fogCoord, c.rgb, half4(0,0,0,0));
                c.a = 0;
                return c;
            }
            ENDCG
        }
        Pass
        {
            Name "DEFERRED"
            Tags { "LightMode" = "Deferred" "RenderType" = "Opaque" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma target 2.5
            #include "UnityCG.cginc"
            #include "UnityStandardCore.cginc"

            sampler2D _MaskTex;
            half _Mask1;
            half _Mask2;
            half _Mask3;
            float _Cutout;

            struct v2f_surface
            {
                half3 albedo;
                half metallic;
                half smoothness;
                half occlusion;
            };

            v2f_surface ComputeSurface (float4 screenPos, float2 uv)
            {
                half3 albedo = _Color.rgb * tex2D(_MainTex, uv).rgb;

                float2 screenUV = screenPos.xy / (9.99999996e-12 + screenPos.w);
                screenUV *= float2(1.6, 0.9);
                float wave = sin((screenUV.x + screenUV.y) * 200 + _Time.y * 5) + 1;

                half3 maskSample = tex2D(_MaskTex, uv).rgb;
                half mask = saturate(dot(maskSample, half3(_Mask1, _Mask2, _Mask3)));
                half fac = 0.330000013 * (1 - mask);

                albedo = fac * (wave * 0.5 - albedo) + albedo;

                clip(-_Cutout);

                v2f_surface o;
                o.albedo = albedo;
                o.metallic = _Metallic;
                o.smoothness = _Glossiness;
                o.occlusion = 1;
                return o;
            }

            struct v2f
            {
                UNITY_POSITION(pos);
                float4 tex                            : TEXCOORD0;
                float3 eyeVec                         : TEXCOORD1;
                float4 tangentToWorldAndPackedData[3] : TEXCOORD2;
                half4 ambientOrLightmapUV             : TEXCOORD5;
            #if UNITY_REQUIRE_FRAG_WORLDPOS && !UNITY_PACK_WORLDPOS_WITH_TANGENT
                float3 posWorld                       : TEXCOORD6;
            #endif
                float4 screenPos                      : TEXCOORD7;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (VertexInput v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                v2f o;
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float4 posWorld = mul(unity_ObjectToWorld, v.vertex);
                #if UNITY_REQUIRE_FRAG_WORLDPOS
                    #if UNITY_PACK_WORLDPOS_WITH_TANGENT
                        o.tangentToWorldAndPackedData[0].w = posWorld.x;
                        o.tangentToWorldAndPackedData[1].w = posWorld.y;
                        o.tangentToWorldAndPackedData[2].w = posWorld.z;
                    #else
                        o.posWorld = posWorld.xyz;
                    #endif
                #endif
                o.pos = UnityObjectToClipPos(v.vertex);

                o.tex.xy = TRANSFORM_TEX(v.uv0, _MainTex);
                o.tex.zw = 0;
                o.eyeVec = NormalizePerVertexNormal(posWorld.xyz - _WorldSpaceCameraPos);
                float3 normalWorld = UnityObjectToWorldNormal(v.normal);
                #ifdef _TANGENT_TO_WORLD
                    float4 tangentWorld = float4(UnityObjectToWorldDir(v.tangent.xyz), v.tangent.w);
                    float3x3 tangentToWorld = CreateTangentToWorldPerVertex(normalWorld, tangentWorld.xyz, tangentWorld.w);
                    o.tangentToWorldAndPackedData[0].xyz = tangentToWorld[0];
                    o.tangentToWorldAndPackedData[1].xyz = tangentToWorld[1];
                    o.tangentToWorldAndPackedData[2].xyz = tangentToWorld[2];
                #else
                    o.tangentToWorldAndPackedData[0].xyz = 0;
                    o.tangentToWorldAndPackedData[1].xyz = 0;
                    o.tangentToWorldAndPackedData[2].xyz = normalWorld;
                #endif

                o.ambientOrLightmapUV = 0;
                o.screenPos = ComputeScreenPos(o.pos);
                return o;
            }

            void frag (v2f i,
                out half4 outGBuffer0 : SV_Target0,
                out half4 outGBuffer1 : SV_Target1,
                out half4 outGBuffer2 : SV_Target2,
                out half4 outEmission : SV_Target3)
            {
                UNITY_SETUP_INSTANCE_ID(i);

                float3 normalWorld = i.tangentToWorldAndPackedData[2].xyz;

                v2f_surface cs = ComputeSurface(i.screenPos, i.tex.xy);

                half oneMinusReflectivity;
                half3 specColor;
                half3 diffColor = DiffuseAndSpecularFromMetallic(cs.albedo, cs.metallic, specColor, oneMinusReflectivity);

                UnityStandardData data;
                data.diffuseColor   = diffColor;
                data.occlusion      = cs.occlusion;
                data.specularColor  = specColor;
                data.smoothness     = cs.smoothness;
                data.normalWorld    = normalWorld;

                UnityStandardDataToGbuffer(data, outGBuffer0, outGBuffer1, outGBuffer2);
                outEmission = half4(1, 1, 1, 1);
            }
            ENDCG
        }
        Pass
        {
            Name "Meta"
            Tags { "LightMode" = "Meta" "RenderType" = "Opaque" }
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            #include "UnityMetaPass.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            half4 _Color;
            sampler2D _MaskTex;
            half _Mask1;
            half _Mask2;
            half _Mask3;
            float _Cutout;

            struct v2f
            {
                float4 pos       : SV_POSITION;
                float2 uv        : TEXCOORD0;
                float3 worldPos  : TEXCOORD1;
                float4 screenPos : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (appdata_full v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                v2f o;
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityMetaVertexPosition(v.vertex, v.texcoord1.xy, v.texcoord2.xy, unity_LightmapST, unity_DynamicLightmapST);
                o.uv = v.texcoord.xy * _MainTex_ST.xy + _MainTex_ST.zw;
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.screenPos = ComputeScreenPos(o.pos);
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                half3 albedo = _Color.rgb * tex2D(_MainTex, i.uv).rgb;

                float2 screenUV = i.screenPos.xy / (9.99999996e-12 + i.screenPos.w);
                screenUV *= float2(1.6, 0.9);
                float wave = sin((screenUV.x + screenUV.y) * 200 + _Time.y * 5) + 1;

                half3 maskSample = tex2D(_MaskTex, i.uv).rgb;
                half mask = saturate(dot(maskSample, half3(_Mask1, _Mask2, _Mask3)));
                half fac = 0.330000013 * (1 - mask);

                albedo = fac * (wave * 0.5 - albedo) + albedo;

                clip(-_Cutout);

                UnityMetaInput IN;
                IN.Albedo = albedo;
                IN.Emission = 0;
                IN.SpecularColor = 0;
                return UnityMetaFragment(IN);
            }
            ENDCG
        }
    }
    Fallback "Diffuse"
}
