// DEAD LETTER - 창구 유리벽: 반투명, 주변 조명 세기에 따라 밝기가 바뀌고 비스듬히 볼수록 조금 더 보인다.
Shader "DeadLetter/Glass"
{
    Properties
    {
        _BaseColor ("Tint (RGB) / Opacity (A)", Color) = (0.55, 0.68, 0.72, 0.12)
        _EdgeOpacity ("Edge Opacity", Range(0, 1)) = 0.35
        _Shine ("Light Shine", Range(0, 2)) = 0.6
        _Streaks ("Reflection Streaks", Range(0, 1)) = 0.35
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "Glass"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _EdgeOpacity;
                half _Shine;
                half _Streaks;
            CBUFFER_END

            float _DL_Enabled;
            float _DL_Brightness;
            float _DL_MinBrightness;
            float _DL_Near;
            float _DL_Far;
            float _DL_Ambient;
            float _DL_LightScale;

            struct A { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct V
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
            };

            V vert(A i)
            {
                V o;
                VertexPositionInputs p = GetVertexPositionInputs(i.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                return o;
            }

            half Luma(half3 c) { return dot(c, half3(0.2126h, 0.7152h, 0.0722h)); }

            half4 frag(V i, bool front : SV_IsFrontFace) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                if (!front) n = -n;
                float3 viewDir = normalize(_WorldSpaceCameraPos.xyz - i.positionWS);
                half fres = pow(1.0h - saturate(abs(dot(n, viewDir))), 3.0h);

                // 주변 조명 세기 (색은 무시)
                half lit = _DL_Enabled > 0.5 ? (half)_DL_Ambient : 0.6h;
                half shine = 0;
                #if defined(_ADDITIONAL_LIGHTS)
                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.normalWS = n;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                uint count = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(count)
                    Light light = GetAdditionalLight(lightIndex, i.positionWS, half4(1, 1, 1, 1));
                    half e = Luma(light.color) * light.distanceAttenuation * (_DL_Enabled > 0.5 ? _DL_LightScale : 1.0);
                    lit += e * 0.5h;
                    // 등이 유리에 비치는 반짝임
                    half3 h = normalize(light.direction + viewDir);
                    shine += e * pow(saturate(abs(dot(n, h))), 64.0h);
                LIGHT_LOOP_END
                #endif
                lit = saturate(max(lit, 0.32h));   // 어두운 방에서도 유리가 검게 사라지지 않게

                if (_DL_Enabled > 0.5)
                {
                    float dist = distance(_WorldSpaceCameraPos.xyz, i.positionWS);
                    float fall = 1.0 - smoothstep(_DL_Near, max(_DL_Far, _DL_Near + 0.01), dist);
                    lit *= lerp(_DL_MinBrightness, 1.0, fall) * _DL_Brightness;
                    shine *= _DL_Brightness;
                }

                // 유리에 비친 듯한 비스듬한 빛줄기 (위치 기준이라 움직이면 자연스럽게 흐름)
                float diag = (i.positionWS.x + i.positionWS.z) * 0.9 + i.positionWS.y * 0.6;
                half band = (half)(smoothstep(0.82, 1.0, sin(diag * 2.1) * 0.5 + 0.5) * 0.8 + smoothstep(0.9, 1.0, sin(diag * 5.3 + 1.7) * 0.5 + 0.5) * 0.5);
                half streak = band * _Streaks;
                half3 col = _BaseColor.rgb * lit + shine * _Shine + streak * (0.25h + lit) * 0.5h;
                half a = saturate(_BaseColor.a + fres * _EdgeOpacity + saturate(shine) * 0.3h + streak * 0.25h);
                return half4(col, a);
            }
            ENDHLSL
        }
    }
}
