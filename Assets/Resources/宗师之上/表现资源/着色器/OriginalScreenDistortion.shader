Shader "WhiteFog/Original Screen Distortion"
{
    Properties
    {
        _DistortionMask ("扰动噪声纹理", 2D) = "gray" {}
        _DistortionMask1 ("遮罩纹理", 2D) = "black" {}
        _DistortionIntensity ("扰动强度", Float) = 0.025
        _DistortVelocity ("扰动滚动速度", Vector) = (-0.3, 0, 0, 0)
    }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_CameraOpaqueTexture); SAMPLER(sampler_CameraOpaqueTexture);
            float4 _CameraOpaqueTexture_TexelSize;
            TEXTURE2D(_DistortionMask); SAMPLER(sampler_DistortionMask);
            TEXTURE2D(_DistortionMask1); SAMPLER(sampler_DistortionMask1);

            CBUFFER_START(UnityPerMaterial)
                float4 _DistortionMask_ST;
                float4 _DistortVelocity;
                float _DistortionIntensity;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uvNoise : TEXCOORD0;
                float2 uvMask : TEXCOORD1;
                float4 screenPos : TEXCOORD2;
                half4 color : COLOR;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uvNoise = v.uv * _DistortionMask_ST.xy + _DistortionMask_ST.zw + _Time.y * _DistortVelocity.xy;
                o.uvMask = v.uv;
                o.screenPos = ComputeScreenPos(o.positionCS);
                o.color = v.color;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // When Camera Opaque Texture is not active (fallback 1x1 texture), stay completely transparent instead of drawing a white mesh.
                if (_CameraOpaqueTexture_TexelSize.z <= 4.0)
                    return half4(0, 0, 0, 0);

                half maskA = SAMPLE_TEXTURE2D(_DistortionMask1, sampler_DistortionMask1, i.uvMask).a * i.color.a;
                if (maskA <= 0.001)
                    return half4(0, 0, 0, 0);

                float2 n = SAMPLE_TEXTURE2D(_DistortionMask, sampler_DistortionMask, i.uvNoise).rg - 0.5;
                float2 offset = n * (2.0 * _DistortionIntensity * maskA);
                float2 screenUV = saturate(i.screenPos.xy / max(i.screenPos.w, 1e-5) + offset);
                half3 sceneCol = SAMPLE_TEXTURE2D(_CameraOpaqueTexture, sampler_CameraOpaqueTexture, screenUV).rgb;
                return half4(sceneCol, saturate(maskA));
            }
            ENDHLSL
        }
    }
}
