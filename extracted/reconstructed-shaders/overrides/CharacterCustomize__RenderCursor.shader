Shader "CharacterCustomize/RenderCursor"
{
    Properties
    {
        _Color ("Color", Color) = (1, 0, 0, 1)
        _PointSize ("Point size from height", Range(0, 1)) = 0.05
        _FalloffSize ("Faloff size from height", Range(0, 1)) = 0.01
        _PointPos ("Point position", Vector) = (512, 200, 0, 0)
        _ScreenSize ("Screen size", Vector) = (1024, 768, 0, 0)
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" }
        LOD 100
        Pass
        {
            Tags { "Queue" = "Transparent" }
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            Stencil
            {
                Ref 0
                Comp Always
            }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 screenPos : TEXCOORD1;
                float4 pointData : TEXCOORD2;
            };

            float4 _Color;
            float _PointSize;
            float _FalloffSize;
            float4 _PointPos;
            float4 _ScreenSize;

            v2f vert(appdata v)
            {
                v2f o;
                float4 clipPos = UnityObjectToClipPos(v.vertex);
                o.pos = clipPos;
                o.screenPos = clipPos * float4(1, -1, 1, 1) + float4(0, 1, 0, 0);
                o.pointData = float4(_PointPos.xy, _PointSize * _ScreenSize.y, _FalloffSize * _ScreenSize.y);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 screenUV = i.screenPos.xy / i.screenPos.w;
                screenUV = screenUV * float2(0.5, 0.5) + float2(0.5, 0.495);
                float2 d = screenUV * _ScreenSize.xy - i.pointData.xy;
                float dist = sqrt(dot(d, d));

                float outer = i.pointData.z + i.pointData.w + _ScreenSize.y * 0.002;
                float t1 = saturate((dist - outer) / (i.pointData.z - outer));
                t1 = t1 * t1 * (3.0 - 2.0 * t1);

                float inner = i.pointData.z - _ScreenSize.y * 0.002;
                float t2 = saturate((dist - inner) / (i.pointData.z - inner));
                t2 = t2 * t2 * (3.0 - 2.0 * t2);

                float alpha = t1 * t2;

                float4 col;
                col.rgb = _Color.rgb;
                col.a = _Color.a * alpha;
                return col;
            }
            ENDCG
        }
    }
}
