Shader "Star03/Indicators/RingFlow"
{
    Properties
    {
        _Texture ("主纹理", 2D) = "white" {}
        _DetailTex ("细节纹理", 2D) = "white" {}
        [HDR] _Color ("颜色", Color) = (1,1,1,1)
        _Uscroll ("主纹理U滚动", Float) = 0.2
        _Vscroll ("主纹理V滚动", Float) = 0
        _DetailTexSpeed_U ("细节纹理U滚动", Float) = -0.3
        _DetailTexSpeed_V ("细节纹理V滚动", Float) = 0
        _DetailTexStrength ("细节强度", Float) = 1
        _MainTexStrength ("主纹理强度", Float) = 1
        _AlphaAdjust ("透明度", Float) = 1
        _Brightness ("亮度", Float) = 1
    }
    SubShader
    {
        Tags { "Queue"="Transparent+6" "IgnoreProjector"="True" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha One
            ZWrite Off
            ZTest LEqual
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _Texture;
            sampler2D _DetailTex;
            float4 _Texture_ST;
            float4 _DetailTex_ST;
            float4 _Color;
            float _Uscroll;
            float _Vscroll;
            float _DetailTexSpeed_U;
            float _DetailTexSpeed_V;
            float _DetailTexStrength;
            float _MainTexStrength;
            float _AlphaAdjust;
            float _Brightness;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uvMain : TEXCOORD0;
                float2 uvDetail : TEXCOORD1;
                fixed4 color : COLOR;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                float t = _Time.y;
                o.uvMain = TRANSFORM_TEX(v.uv, _Texture) + float2(_Uscroll, _Vscroll) * t;
                o.uvDetail = TRANSFORM_TEX(v.uv, _DetailTex) + float2(_DetailTexSpeed_U, _DetailTexSpeed_V) * t;
                o.color = v.color;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float4 mainTex = tex2D(_Texture, i.uvMain) * _MainTexStrength;
                float4 detailTex = tex2D(_DetailTex, i.uvDetail);
                float4 mixed = mainTex * lerp(float4(1,1,1,1), detailTex, saturate(_DetailTexStrength));
                float4 col = mixed * _Color * i.color;
                col.rgb *= _Brightness;
                col.a = saturate(col.a * _AlphaAdjust);
                return col;
            }
            ENDCG
        }
    }
}
