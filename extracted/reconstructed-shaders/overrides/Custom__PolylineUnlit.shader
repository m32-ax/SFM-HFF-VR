Shader "Custom/PolylineUnlit"
{
    Properties
    {
    }
    SubShader
    {
        Tags { "Queue" = "Geometry" }
        Pass
        {
            Tags { "Queue" = "Geometry" "SHADOWSUPPORT" = "True" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 5.0
            #include "UnityCG.cginc"

            StructuredBuffer<float4> _PositionBuffer;
            StructuredBuffer<float4> _ColorBuffer;
            float _Scale;
            float4x4 _LocalToWorld;

            struct appdata
            {
                float4 vertex : POSITION;
                float4 tangent : TANGENT;
                float3 normal : NORMAL;
                float4 texcoord : TEXCOORD0;
                float4 texcoord1 : TEXCOORD1;
                float4 texcoord2 : TEXCOORD2;
                float4 texcoord3 : TEXCOORD3;
                fixed4 color : COLOR;
                uint instanceID : SV_InstanceID;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 worldPos : TEXCOORD0;
                float4 segA : TEXCOORD1;   // xyz = segment start world pos, w = width
                float4 segB : TEXCOORD2;   // xyz = segment end world pos, w = width
                float4 colorA : TEXCOORD3;
                float4 colorB : TEXCOORD4;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                #ifdef UNITY_STEREO_INSTANCING_ENABLED
                    unity_StereoEyeIndex = v.instanceID & 0x01;
                #endif
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                uint id = v.instanceID;

                uint idx1 = (id << 1) | 1u;
                float4 p1 = _PositionBuffer[idx1];
                float4 c1 = _ColorBuffer[idx1];
                o.colorB = c1;

                uint idx0 = (id << 1);
                float4 p0 = _PositionBuffer[idx0];
                float4 c0 = _ColorBuffer[idx0];
                o.colorA = c0;

                float3 r0 = p1.zxy - p0.zxy;
                float len2 = dot(r0, r0);
                float rsqrtLen2 = rsqrt(len2);
                float len = sqrt(len2);
                float3 dir = r0 * rsqrtLen2;
                bool small = len < 9.99999975e-05;
                float rz = p0.w * 0.5 + len;
                dir = small ? float3(0, 1, 0) : dir;

                bool farZ = abs(dir.z) > 0.999989986;
                float3 axis = farZ ? float3(1, 0, 0) : float3(0, 1, 0);
                float3 r5 = axis * dir;
                float3 r3 = axis.zxy * dir.yzx - r5;
                r3 = r3.yxz * rsqrt(dot(r3, r3));

                float3 w = r3;
                float3 q = dir.xzy * w.zxy - (w.yxz * dir).yxz;

                bool cap = 0 < v.vertex.z;
                float4 r4;
                r4.x = v.vertex.x * p0.w;
                r4.y = v.vertex.y * p0.w;
                r4.z = cap ? rz : (-0.5 * p0.w);
                r4.w = 1.0;

                float3 local;
                local.x = dot(float4(w.z, q.y, dir.y, p0.x), r4);
                local.y = dot(float4(w.y, q.x, dir.z, p0.y), r4);
                local.z = dot(float4(w.x, q.z, dir.x, p0.z), r4);

                float3 worldPos = mul(_LocalToWorld, float4(local, 1.0)).xyz;
                o.pos = mul(UNITY_MATRIX_VP, float4(worldPos, 1.0));
                o.worldPos = float4(worldPos, 1.0);
                o.segA = float4(mul(_LocalToWorld, float4(p0.xyz, 1.0)).xyz, p0.w);
                o.segB = float4(mul(_LocalToWorld, float4(p1.xyz, 1.0)).xyz, p1.w);
                return o;
            }

            struct fragOut
            {
                float4 color : SV_Target0;
                float depth : SV_Depth;
            };

            fragOut frag(v2f i)
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 camPos = _WorldSpaceCameraPos;

                float r0x = _Scale * i.segA.w;
                r0x = 0.5 * r0x;
                float r0y = r0x * r0x;

                float3 r1 = camPos - i.segA.xyz;
                float r0z = dot(r1, r1);
                float3 r2 = i.segB.xyz - i.segA.xyz;
                float r0w = dot(r2, r1);
                float r1w = r0w * r0w;
                float r2w = dot(r2, r2);
                r0z = r2w * r0z + -r1w;
                r0y = -r0y * r2w + r0z;

                float3 r3 = i.worldPos.xyz - camPos;
                r0z = dot(r3, r3);
                r0z = rsqrt(r0z);
                r3 = r3 * r0z;

                r0z = dot(r2, r3);
                r1w = -r0z * r0z + r2w;
                r0y = r1w * r0y;

                float r3w = dot(r3, r1);
                float r4x = r0w * r0z;
                r3w = r2w * r3w + -r4x;
                r0y = r3w * r3w + -r0y;
                r4x = sqrt(r0y);
                bool discOk = r0y >= 0;
                r3w = -r4x + -r3w;
                r1w = r3w / r1w;
                r0z = r1w * r0z + r0w;

                bool nearA = 0 >= r0z;
                float3 r4 = camPos - i.segB.xyz;
                r1 = nearA ? r1 : r4;
                r0w = dot(r1, r1);
                float r1x = dot(r3, r1);
                r0x = -r0x * r0x + r0w;
                r0x = r1x * r1x + -r0x;
                r0w = sqrt(r0x);
                bool capOk = 0 < r0x;
                r0w = -r1x + -r0w;
                r0w = capOk ? r0w : r1w;

                bool inRange = r0z < r2w;
                bool sPos = 0 < r0z;
                bool sPosR = inRange ? sPos : false;
                r0w = sPosR ? r1w : r0w;
                bool ok = (sPosR || capOk) && discOk;
                float t = ok ? r0w : -1;

                bool miss = t < 0;
                float3 hit = r3 * t + camPos;
                if (miss) discard;

                float3 v = hit - i.segA.xyz;
                float proj = dot(v, r2);
                proj = proj / r2w;
                bool posB = 0 < r2w;
                proj = posB ? proj : 0;

                float3 col = proj * (i.colorB.xyz - i.colorA.xyz) + i.colorA.xyz;

                float4 clip = mul(UNITY_MATRIX_VP, float4(hit, 1.0));
                fragOut o;
                o.color = float4(col, 1.0);
                o.depth = clip.z / clip.w;
                return o;
            }
            ENDCG
        }
    }
}
