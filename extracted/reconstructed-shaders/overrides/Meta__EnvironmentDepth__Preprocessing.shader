Shader "Meta/EnvironmentDepth/Preprocessing"
{
    Properties
    {
    }
    SubShader
    {
        Pass
        {
            Name "Environment Depth Preprocessing Pass"
            ZWrite Off
            Stencil
            {
                Ref 0
                Comp Always
            }
            CGPROGRAM
            #pragma target 5.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            UNITY_DECLARE_TEX2DARRAY(_EnvironmentDepthTexture);
            float4 _EnvironmentDepthTexture_TexelSize;

            struct v2f
            {
                float4 pos   : SV_POSITION;
                float2 uv    : TEXCOORD0;
                uint   slice : SV_RenderTargetArrayIndex;
            };

            v2f vert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
            {
                v2f o;
                float2 f = float2((vid << 1) & 2u, vid & 2u);
                o.pos = float4(f * 2.0 - 1.0, 1.0, 1.0);
                o.uv = float2(f.x, 1.0 - f.y);
                o.slice = iid;
                return o;
            }

            float4 GatherDepth(float2 coord, uint slice)
            {
            #if SHADER_TARGET >= 45
                return _EnvironmentDepthTexture.Gather(sampler_EnvironmentDepthTexture, float3(coord, (float)slice));
            #else
                uint w, h, elements;
                _EnvironmentDepthTexture.GetDimensions(w, h, elements);
                int2 sz = int2(w, h);
                int2 hi = sz - int2(1, 1);
                int2 base = (int2)floor(coord * float2(sz) - 0.5);
                int2 p00 = clamp(base, int2(0, 0), hi);
                int2 p10 = clamp(base + int2(1, 0), int2(0, 0), hi);
                int2 p01 = clamp(base + int2(0, 1), int2(0, 0), hi);
                int2 p11 = clamp(base + int2(1, 1), int2(0, 0), hi);
                int sl = (int)slice;
                // D3D11 Gather component order: x=(0,1), y=(1,1), z=(1,0), w=(0,0)
                return float4(
                    _EnvironmentDepthTexture.Load(int4(p01, sl, 0)).r,
                    _EnvironmentDepthTexture.Load(int4(p11, sl, 0)).r,
                    _EnvironmentDepthTexture.Load(int4(p10, sl, 0)).r,
                    _EnvironmentDepthTexture.Load(int4(p00, sl, 0)).r
                );
            #endif
            }

            float Max4(float4 v)
            {
                float2 a = max(v.xz, v.yw);
                return max(a.x, a.y);
            }

            float Min4(float4 v)
            {
                float2 a = min(v.xz, v.yw);
                return min(a.x, a.y);
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 uv = i.uv;
                float2 ts = _EnvironmentDepthTexture_TexelSize.xy;
                uint slice = i.slice;

                float4 gR = GatherDepth(uv + float2( 2.5,  0.5) * ts, slice);
                float4 gT = GatherDepth(uv + float2( 0.5,  2.5) * ts, slice);
                float4 gL = GatherDepth(uv + float2(-1.5,  0.5) * ts, slice);
                float4 gC = GatherDepth(uv + float2( 0.5,  0.5) * ts, slice);
                float4 gB = GatherDepth(uv + float2( 0.5, -1.5) * ts, slice);

                float mx = max(0.0, Max4(gR));
                mx = max(mx, Max4(gT));
                mx = max(mx, Max4(gL));
                mx = max(mx, Max4(gC));
                mx = max(mx, Max4(gB));

                float mn = min(1.0, Min4(gR));
                mn = min(mn, Min4(gT));
                mn = min(mn, Min4(gL));
                mn = min(mn, Min4(gC));
                mn = min(mn, Min4(gB));

                float highT = mx * 1.17647064 - 0.176470593;
                float lowT  = mn * 0.869565189 + 0.130434781;

                float4 mR = step(highT, gR);
                float4 mT = step(highT, gT);
                float4 mL = step(highT, gL);
                float4 mC = step(highT, gC);
                float4 mB = step(highT, gB);

                float sumHigh = dot(mR, gR) + dot(mT, gT) + dot(mL, gL) + dot(mC, gC) + dot(mB, gB);
                float cntHigh = dot(mR + mT + mL + mC + mB, float4(1, 1, 1, 1));
                float avgHigh = sumHigh / cntHigh;

                float4 lR = step(gR, lowT);
                float4 lT = step(gT, lowT);
                float4 lL = step(gL, lowT);
                float4 lC = step(gC, lowT);
                float4 lB = step(gB, lowT);

                float sumLow = dot(lR, gR) + dot(lT, gT) + dot(lL, gL) + dot(lC, gC) + dot(lB, gB);
                float cntLow = dot(lR + lT + lL + lC + lB, float4(1, 1, 1, 1));
                float avgLow = sumLow / cntLow;

                float sumAvg = dot(gR, 0.25) + dot(gT, 0.25) + dot(gL, 0.25) + dot(gC, 0.25) + dot(gB, 0.25);
                float avgAll = sumAvg * 0.2;

                float4 outEdge = float4(1.0 - avgLow, 1.0 - avgHigh, avgAll - avgLow, avgHigh - avgLow);
                float4 outFlat = float4(1.0 - avgAll, 1.0 - avgAll, 0.0, 0.0);

                bool flat = (mx < lowT) && (highT < mn);
                return flat ? outFlat : outEdge;
            }
            ENDCG
        }
    }
}
