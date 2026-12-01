Shader "NOA/Botany Foliage"
{
    Properties
    {
        _BaseMap("Leaf color", 2D) = "white" {}
        _MaskMap("Leaf silhouette", 2D) = "white" {}
        _Cutoff("Cutoff", Range(0,1)) = 0.4
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="AlphaTest" "RenderType"="TransparentCutout" }
        Cull Off
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_MaskMap); SAMPLER(sampler_MaskMap);
            CBUFFER_START(UnityPerMaterial)
            float _Cutoff;
            CBUFFER_END
            struct Input { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varying { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; float2 uv : TEXCOORD2; };
            Varying Vert(Input input)
            {
                Varying output;
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = input.uv;
                return output;
            }
            half4 Frag(Varying input, FRONT_FACE_TYPE front : FRONT_FACE_SEMANTIC) : SV_Target
            {
                clip(SAMPLE_TEXTURE2D(_MaskMap, sampler_MaskMap, input.uv).r - _Cutoff);
                half3 color = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).rgb;
                half3 normal = normalize(input.normalWS) * IS_FRONT_VFACE(front, 1.0, -1.0);
                half3 illumination = max(SampleSH(normal), half3(.12, .15, .1));
                Light main = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                illumination += main.color * saturate(dot(normal, main.direction)) * main.shadowAttenuation;
                #ifdef _ADDITIONAL_LIGHTS
                uint count = GetAdditionalLightsCount();
                for (uint i = 0; i < count; i++)
                {
                    Light light = GetAdditionalLight(i, input.positionWS);
                    illumination += light.color * (.25 + .75 * saturate(dot(normal, light.direction))) * light.distanceAttenuation;
                }
                #endif
                return half4(color * illumination, 1);
            }
            ENDHLSL
        }
    }
}
