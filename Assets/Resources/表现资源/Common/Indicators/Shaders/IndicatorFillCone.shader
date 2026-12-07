Shader "Star03/Indicators/FillCone"
{
    Properties
    {
        _MainColor ("底框颜色", Color) = (1,1,1,1)
        _FillColor ("填充颜色", Color) = (1,1,1,1)
        _MainTex ("主贴图", 2D) = "white" {}
        [Toggle] _UseFillTex ("使用独立填充贴图", Float) = 1
        _FillTex ("填充贴图", 2D) = "white" {}
        _Fill ("填充进度", Range(0, 1)) = 0
        _Expand ("扇形张角比例", Range(0, 1)) = 1
    }
    SubShader
    {
        Tags { "Queue"="Transparent+5" "IgnoreProjector"="True" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            sampler2D _FillTex;
            float4 _MainTex_ST;
            float4 _MainColor;
            float4 _FillColor;
            float _UseFillTex;
            float _Fill;
            float _Expand;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_FOG_COORDS(1)
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 centered = i.uv - float2(0.5, 0.5);
                float dist = length(centered);
                float inCone = 1.0;
                if (_Expand < 0.9999)
                {
                    if (_Expand <= 0.0001)
                    {
                        inCone = 0.0;
                    }
                    else if (dist > 1e-5)
                    {
                        float cosTheta = clamp(centered.y / dist, -1.0, 1.0);
                        float angleDeg = acos(cosTheta) * 57.2957802;
                        inCone = (angleDeg <= _Expand * 180.0) ? 1.0 : 0.0;
                    }
                }

                float fillRadius = _Fill * 0.5;
                float unfilledMask = (dist > fillRadius) ? 1.0 : 0.0;
                float filledMask = (dist <= fillRadius && _Fill > 0.0) ? 1.0 : 0.0;
                float4 mainSample = tex2D(_MainTex, i.uv);
                float4 fillSample = (_UseFillTex > 0.5) ? tex2D(_FillTex, i.uv) : mainSample;
                float4 col = ((mainSample * _MainColor) * unfilledMask + (fillSample * _FillColor) * filledMask) * inCone;
                UNITY_APPLY_FOG(i.fogCoord, col);
                return col;
            }
            ENDCG
        }
    }
}
