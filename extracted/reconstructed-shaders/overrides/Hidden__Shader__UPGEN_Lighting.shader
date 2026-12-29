Shader "Hidden/Shader/UPGEN_Lighting"
{
    Properties
    {
    }
    SubShader
    {
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Always
            Stencil
            {
                Ref 0
                Comp Always
            }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            sampler2D _CameraDepthTexture;
            sampler2D _CameraGBufferTexture0;
            sampler2D _CameraGBufferTexture2;
            sampler2D _Colors;

            float _RenderViewportScaleFactor;
            float _Intensity;
            float4x4 _LeftWorldFromView;
            float4x4 _RightWorldFromView;
            float4x4 _LeftViewFromScreen;
            float4x4 _RightViewFromScreen;
            int _LightsCount;
            float4 _LightsPositions[128];

            static const float kLightLut[128] = {
                0.003906, 0.011719, 0.019531, 0.027344, 0.035156, 0.042969, 0.050781, 0.058594,
                0.066406, 0.074219, 0.082031, 0.089844, 0.097656, 0.105469, 0.113281, 0.121094,
                0.128906, 0.136719, 0.144531, 0.152344, 0.160156, 0.167969, 0.175781, 0.183594,
                0.191406, 0.199219, 0.207031, 0.214844, 0.222656, 0.230469, 0.238281, 0.246094,
                0.253906, 0.261719, 0.269531, 0.277344, 0.285156, 0.292969, 0.300781, 0.308594,
                0.316406, 0.324219, 0.332031, 0.339844, 0.347656, 0.355469, 0.363281, 0.371094,
                0.378906, 0.386719, 0.394531, 0.402344, 0.410156, 0.417969, 0.425781, 0.433594,
                0.441406, 0.449219, 0.457031, 0.464844, 0.472656, 0.480469, 0.488281, 0.496094,
                0.503906, 0.511719, 0.519531, 0.527344, 0.535156, 0.542969, 0.550781, 0.558594,
                0.566406, 0.574219, 0.582031, 0.589844, 0.597656, 0.605469, 0.613281, 0.621094,
                0.628906, 0.636719, 0.644531, 0.652344, 0.660156, 0.667969, 0.675781, 0.683594,
                0.691406, 0.699219, 0.707031, 0.714844, 0.722656, 0.730469, 0.738281, 0.746094,
                0.753906, 0.761719, 0.769531, 0.777344, 0.785156, 0.792969, 0.800781, 0.808594,
                0.816406, 0.824219, 0.832031, 0.839844, 0.847656, 0.855469, 0.863281, 0.871094,
                0.878906, 0.886719, 0.894531, 0.902344, 0.910156, 0.917969, 0.925781, 0.933594,
                0.941406, 0.949219, 0.957031, 0.964844, 0.972656, 0.980469, 0.988281, 0.996094
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 uv1 : TEXCOORD1;
            };

            v2f vert(float3 vertex : POSITION)
            {
                v2f o;
                o.pos = float4(vertex.xy, 0.0, 1.0);

                float2 p = float2(1.0, 1.0) + vertex.xy;
                p = p * float2(0.5, -0.5) + float2(0.0, 1.0);
                o.uv1 = p * _RenderViewportScaleFactor;

                o.uv = vertex.xy * float2(0.5, -0.5) + float2(0.5, 0.5);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float4 baseColor = tex2D(_MainTex, i.uv);
                float depth = tex2D(_CameraDepthTexture, i.uv).r;
                if (depth == 0.0)
                {
                    return float4(baseColor.rgb, 1.0);
                }

                float4 gbuffer0 = tex2D(_CameraGBufferTexture0, i.uv);
                float4 gbuffer2 = tex2D(_CameraGBufferTexture2, i.uv);
                float3 normal = gbuffer2.xyz * 2.0 - 1.0;

                float4x4 viewFromScreen;
                float4x4 worldFromView;
                if (unity_StereoEyeIndex == 0.0)
                {
                    viewFromScreen = _LeftViewFromScreen;
                    worldFromView = _LeftWorldFromView;
                }
                else
                {
                    viewFromScreen = _RightViewFromScreen;
                    worldFromView = _RightWorldFromView;
                }

                float4 screenPos = float4(i.uv * 2.0 - 1.0, depth, 1.0);
                float4 viewPos = mul(viewFromScreen, screenPos);
                viewPos /= viewPos.w;
                float3 worldPos = mul(worldFromView, viewPos).xyz;

                float3 lighting = float3(0.0, 0.0, 0.0);
                [unroll]
                for (int lightIndex = 0; lightIndex < 128; ++lightIndex)
                {
                    if (lightIndex >= _LightsCount)
                    {
                        break;
                    }
                    float4 lightPosRange = _LightsPositions[lightIndex];
                    float3 toLight = lightPosRange.xyz - worldPos;
                    float dist = sqrt(dot(toLight, toLight));
                    if (dist < lightPosRange.w)
                    {
                        float u = 1.0 - dist / lightPosRange.w;
                        float atten = u * u;
                        atten = atten * u;
                        atten = -atten * 0.5 + 1.0;
                        atten = atten * u;
                        atten = atten * atten;

                        float3 lightDir = toLight / dist;
                        float ndl = max(0.0, dot(normal, lightDir));
                        ndl = ndl * atten;

                        float4 lightColor = tex2D(_Colors, float2(kLightLut[lightIndex], 0.0));
                        lighting = lightColor.rgb * ndl + lighting;
                    }
                }

                lighting = saturate(lighting);
                lighting = gbuffer0.rgb * lighting;
                lighting = lighting * gbuffer0.a;
                return float4(lighting * _Intensity + baseColor.rgb, 1.0);
            }
            ENDCG
        }
    }
}
