// DEAD LETTER - 텍스처 색조는 그대로 두고 '밝기'에만 조명을 쓰는 셰이더.
//
// 최종 색 = 텍스처 색 x 기본 색 x 밝기
//   밝기 = 기본 어둠(_DL_Ambient)
//        + 씬의 실제 조명(점광/스폿) 각각의 [거리 감쇠 x 그림자 x 면 방향]   ← 진짜 그림자
//   조명의 '색'은 쓰지 않고 세기(휘도)만 쓴다 → 주황/초록 조명이어도 텍스처 색은 그대로.
//   이후 카메라 거리 어둠, 천장 어둠, 화면 전체 깜빡임(_DL_Brightness)을 곱한다.
// HorrorAtmosphere가 없으면(_DL_Enabled = 0) 텍스처 색 그대로 100% 밝기로 보인다.
Shader "DeadLetter/FlatDark"
{
    Properties
    {
        [MainTexture] _BaseMap ("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0
        _SelfBrightness ("Self Brightness (lamps, screens)", Range(0, 1)) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _Cutoff;
            half _SelfBrightness;
            float _Cull;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            float2 uv : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
            float3 positionWS : TEXCOORD1;
            float3 normalWS : TEXCOORD2;
            UNITY_VERTEX_INPUT_INSTANCE_ID
            UNITY_VERTEX_OUTPUT_STEREO
        };

        Varyings vert(Attributes input)
        {
            Varyings output = (Varyings)0;
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_TRANSFER_INSTANCE_ID(input, output);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
            VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
            output.positionCS = pos.positionCS;
            output.positionWS = pos.positionWS;
            output.normalWS = TransformObjectToWorldNormal(input.normalOS);
            output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
            return output;
        }
        ENDHLSL

        Pass
        {
            Name "FlatDark"
            Tags { "LightMode" = "UniversalForward" }
            Cull [_Cull]
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            // HorrorAtmosphere 전역 값
            float _DL_Enabled;
            float _DL_Brightness;
            float _DL_MinBrightness;
            float _DL_Near;
            float _DL_Far;
            float _DL_FloorY;
            float _DL_CeilingY;
            float _DL_CeilingDarken;
            float _DL_Ambient;
            float _DL_LightScale;
            float _DL_Wrap;
            float _DL_GlowBoost;
            float _DL_GlowFog;   // 1 이면 램프·모니터 빛도 거리 어둠에 묻힘 (끝없는 복도)

            half Luma(half3 c) { return dot(c, half3(0.2126h, 0.7152h, 0.0722h)); }

            half4 frag(Varyings input, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                half4 col = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * _BaseColor;
                clip(col.a - _Cutoff);

                if (_DL_Enabled < 0.5)
                    return half4(col.rgb, 1.0h);

                float3 positionWS = input.positionWS;
                float3 normalWS = normalize(input.normalWS);
                if (!isFrontFace) normalWS = -normalWS; // 양면 재질의 뒷면

                // 1) 실제 조명: 색은 버리고 세기 x 감쇠 x 그림자 x 면 방향만 사용
                half lit = (half)_DL_Ambient;
                half direct = 0;

                InputData inputData = (InputData)0;
                inputData.positionWS = positionWS;
                inputData.normalWS = normalWS;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);

                #if defined(_ADDITIONAL_LIGHTS)
                uint pixelLightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    Light light = GetAdditionalLight(lightIndex, positionWS, half4(1, 1, 1, 1));
                    half ndl = saturate((dot(normalWS, light.direction) + _DL_Wrap) / (1.0 + _DL_Wrap));
                    // 빛을 등진 면은 자기 그림자를 쓰지 않음 → 둥근 소품·캐릭터 소품의 줄무늬(그림자 여드름)·검은 얼룩 방지
                    half facing = saturate(dot(normalWS, light.direction) * 4.0h + 0.2h);
                    half sh = lerp(1.0h, light.shadowAttenuation, facing);
                    direct += Luma(light.color) * light.distanceAttenuation * sh * ndl * _DL_LightScale;
                LIGHT_LOOP_END
                #endif
                // 조명이 겹치는 곳이 하얗게 날아가지 않도록 부드럽게 눌러 준다 (어두운 곳은 거의 그대로)
                half soft = 1.0h - exp(-direct * 1.1h);
                lit = saturate(lit + (1.0h - lit) * soft);

                // 2) 카메라에서 멀수록 어둠 속으로
                float dist = distance(_WorldSpaceCameraPos.xyz, positionWS);
                float fall = 1.0 - smoothstep(_DL_Near, max(_DL_Far, _DL_Near + 0.01), dist);
                half b = lit * lerp(_DL_MinBrightness, 1.0, fall);

                // 3) 천장 쪽 어둠
                float h = saturate((positionWS.y - _DL_FloorY) / max(_DL_CeilingY - _DL_FloorY, 0.01));
                b *= lerp(1.0, 1.0 - _DL_CeilingDarken, h * h);

                // 4) 화면 전체 깜빡임/숨쉬기
                b *= _DL_Brightness;

                // 5) 램프/모니터: 어둠을 무시하고 은은하게 빛남 (HDR → 블룸)
                half glow = (half)max(_DL_GlowBoost, 1.0);
                half glowFall = (half)lerp(1.0, lerp(_DL_MinBrightness, 1.0, fall), _DL_GlowFog);
                b = lerp(b, max(b, (half)_DL_Brightness * glow * glowFall), _SelfBrightness);

                // 어두운 그라데이션의 계단 무늬(밴딩) 방지용 아주 약한 노이즈
                float2 px = input.positionCS.xy;
                half dither = (half)(frac(52.9829189 * frac(dot(px, float2(0.06711056, 0.00583715)))) - 0.5) * (1.5h / 255.0h);
                return half4(max(col.rgb * b + dither, 0.0h), 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            Cull [_Cull]
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex vertShadow
            #pragma fragment fragShadow
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            ShadowVaryings vertShadow(Attributes input)
            {
                ShadowVaryings output = (ShadowVaryings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                    float3 lightDir = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDir = _LightDirection;
                #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDir));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                output.positionCS = positionCS;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 fragShadow(ShadowVaryings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                half a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a;
                clip(a - _Cutoff);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            Cull [_Cull]
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment fragDepth
            #pragma multi_compile_instancing

            half fragDepth(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                half a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a;
                clip(a - _Cutoff);
                return input.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            // SSAO(구석 그림자)가 이 재질의 면 방향을 알 수 있도록
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            Cull [_Cull]
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment fragDepthNormals
            #pragma multi_compile_instancing
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Packing.hlsl"

            half4 fragDepthNormals(Varyings input, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                half a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a;
                clip(a - _Cutoff);
                float3 n = normalize(input.normalWS);
                if (!isFrontFace) n = -n;
                #if defined(_GBUFFER_NORMALS_OCT)
                    float2 octNormalWS = PackNormalOctQuadEncode(n);
                    float2 remapped = saturate(octNormalWS * 0.5 + 0.5);
                    half3 packed = PackFloat2To888(remapped);
                    return half4(packed, 0.0);
                #else
                    return half4(n, 0.0);
                #endif
            }
            ENDHLSL
        }
    }

    FallBack Off
}
