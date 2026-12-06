Shader "WhiteFog/Original Path Flow"
{
    Properties
    {
        [Toggle] _Revert ("反转出现", Float) = 0
        _ChangeAmount ("溶解出现", Range(0, 1)) = 1
        _Spread ("溶解柔和度", Float) = 0.5
        _BaseColor ("底颜色/透明度", Color) = (1,1,1,1)
        _MainTex ("底贴图/透明度", 2D) = "white" {}
        _AlphaControl ("整体透明度微调", Float) = 0
        _BaseTexNoise ("底贴图扰动/速度", 2D) = "white" {}
        _BaseTexNoiseInt ("底贴图扰动强度", Float) = 1
        [HDR] _Tex1Color ("路径贴图1颜色/透明度", Color) = (1,1,1,1)
        _Tex1 ("路径贴图1/速度", 2D) = "white" {}
        [HDR] _Tex2Color ("路径贴图2颜色/透明度", Color) = (1,1,1,1)
        _Tex2 ("路径贴图2/速度", 2D) = "white" {}
        _ColorControlTex1 ("颜色控制贴图1", 2D) = "white" {}
        _ColorControlTex2 ("颜色控制贴图2", 2D) = "white" {}
        _DissTex ("溶解噪声贴图", 2D) = "white" {}
        [HDR] _Color1 ("额外颜色1", Color) = (1,1,1,1)
        [HDR] _Color2 ("额外颜色2", Color) = (1,1,1,1)
        _BlendPivotPoint ("弯曲枢轴", Vector) = (0,0,0,0)
        _BendSize ("弯曲强度", Float) = 0
        _BendOffset ("弯曲偏移", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex, _BaseTexNoise, _Tex1, _Tex2, _DissTex, _ColorControlTex1, _ColorControlTex2;
            float4 _BaseColor, _MainTex_ST, _Tex1Color, _Tex2Color, _Tex1_ST, _Tex2_ST;
            float4 _DissTex_ST, _BaseTexNoise_ST, _Color1, _Color2, _ColorControlTex1_ST, _ColorControlTex2_ST;
            float _BaseTexNoiseInt, _AlphaControl, _Revert, _ChangeAmount, _Spread;
            float4 _BlendPivotPoint;
            float _BendSize, _BendOffset;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv0 : TEXCOORD0;
                float2 uv1 : TEXCOORD1;
                float2 uv2 : TEXCOORD2;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 uv01 : TEXCOORD0;
                float4 uv23 : TEXCOORD1;
            };

            v2f vert(appdata v)
            {
                v2f o;
                float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                float dz = worldPos.z - _BlendPivotPoint.z;
                float sgn = dz >= 0.0 ? 1.0 : -1.0;
                float bendDist = max(abs(dz) - _BendOffset, 0.0) * sgn;
                float bendY = (bendDist * bendDist) * (-_BendSize) * 0.001;
                float3 bentObj = v.vertex.xyz + unity_WorldToObject._m01_m11_m21 * bendY;
                o.pos = UnityObjectToClipPos(float4(bentObj, 1.0));
                float2 u1 = (abs(v.uv1.x) + abs(v.uv1.y)) > 1e-6 ? v.uv1 : v.uv0;
                float2 u2 = (abs(v.uv2.x) + abs(v.uv2.y)) > 1e-6 ? v.uv2 : v.uv0;
                o.uv01 = float4(v.uv0, u1);
                o.uv23 = float4(u2, 0.0, 0.0);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                float2 uvTex1 = i.uv01.zw * _Tex1_ST.xy + _Tex1_ST.zw;
                float2 uvCtrl1 = uvTex1 * _ColorControlTex1_ST.xy + _Time.y * _ColorControlTex1_ST.zw;
                half4 cTex1 = tex2D(_Tex1, uvTex1);
                half ctrl1 = tex2D(_ColorControlTex1, uvCtrl1).r;
                half4 mul1 = cTex1 * _Tex1Color;
                half3 layer1 = lerp(mul1.rgb, _Color1.rgb, ctrl1);

                float2 uvNoise = i.uv01.xy * _BaseTexNoise_ST.xy + _Time.y * _BaseTexNoise_ST.zw;
                float n = tex2D(_BaseTexNoise, uvNoise).r * 2.0 - 1.0;
                float2 uvMainBase = i.uv01.xy * _MainTex_ST.xy + _MainTex_ST.zw;

                float2 uvTex2 = i.uv23.xy * _Tex2_ST.xy + _Tex2_ST.zw;
                half4 cTex2 = tex2D(_Tex2, uvTex2);

                float noiseAmt = _BaseTexNoiseInt * 0.1 + cTex1.a * 0.1 + cTex2.a * 0.1;
                half4 cMain = tex2D(_MainTex, uvMainBase + n * noiseAmt);
                half3 baseRgb = cMain.rgb * _BaseColor.rgb;
                half mainAlpha = saturate(cMain.a + _AlphaControl);
                half3 comb1 = lerp(baseRgb, layer1, mul1.a);

                float2 uvCtrl2 = uvTex2 * _ColorControlTex2_ST.xy + _Time.y * _ColorControlTex2_ST.zw;
                half ctrl2 = tex2D(_ColorControlTex2, uvCtrl2).r;
                half4 mul2 = cTex2 * _Tex2Color;
                half3 layer2 = lerp(mul2.rgb, _Color2.rgb, ctrl2);
                half3 finalRgb = lerp(comb1, layer2, mul2.a);

                half combinedA = saturate(mainAlpha * (_BaseColor.a + cTex1.a + cTex2.a));

                float vCoord = (_Revert != 0.0) ? (1.0 - i.uv01.y) : i.uv01.y;
                float spreadSafe = max(abs(_Spread), 0.0001);
                float edge = _ChangeAmount * (_Spread + 1.0) - _Spread;
                float dTerm = (vCoord - edge) / spreadSafe;
                float2 uvDiss = i.uv01.xy * _DissTex_ST.xy + _Time.y * _DissTex_ST.zw;
                half diss = tex2D(_DissTex, uvDiss).r;
                float cut = saturate(dTerm * 2.0 - diss);
                half outAlpha = max(combinedA - cut, 0.0);

                return half4(finalRgb, outAlpha);
            }
            ENDCG
        }
    }
}
