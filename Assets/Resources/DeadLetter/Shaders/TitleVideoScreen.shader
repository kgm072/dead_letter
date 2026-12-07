// DEAD LETTER - 타이틀 영상을 맵 배경 위에 '스크린' 합성 (영상의 검은 바탕은 투명처럼, 로고·편지만 보임)
// _HideRect: 영상 속 예전 START/OPTIONS/EXIT 글씨 자리 (UV, xMin yMin xMax yMax) → 검게 = 안 보이게
Shader "DeadLetter/UI/TitleVideoScreen"
{
    Properties
    {
        [PerRendererData] _MainTex ("Video", 2D) = "black" {}
        _HideRect ("Hide Rect (UV)", Vector) = (0, 0, 0, 0)
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "IgnoreProjector" = "True" "RenderType" = "Transparent" "PreviewType" = "Plane" }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend OneMinusDstColor One

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            float4 _HideRect;

            struct appdata { float4 vertex : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.color = v.color;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                fixed3 c = tex2D(_MainTex, i.uv).rgb * i.color.rgb * i.color.a;
                float inside = step(_HideRect.x, i.uv.x) * step(i.uv.x, _HideRect.z) * step(_HideRect.y, i.uv.y) * step(i.uv.y, _HideRect.w);
                c *= 1.0 - inside;
                return fixed4(c, 1);
            }
            ENDCG
        }
    }
}
