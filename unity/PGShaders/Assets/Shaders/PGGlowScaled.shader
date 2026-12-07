// Lava glow on a planet's scaled body (docs/p5-plan.md step 9). Our own code, MIT.
// A child of the scaled body drawing the same mesh, scaled a hair larger, additive: the glow mask (_MainTex, R8, the
// scaled UV layout) times the lava colour, strongest on the night side (lit ground drowns most of it in daylight,
// _PGDay keeps a little), times the scaled body's own fade (_PGOpacity, copied each frame from its ScaledSpaceFader).
// Values stay at or under 1, so it reads without HDR; under TUFX's HDR it may bloom.
Shader "ProceduralGalaxies/GlowScaled"
{
    Properties
    {
        _MainTex ("Glow mask (R)", 2D) = "black" {}
        _PGColor ("Lava colour", Color) = (1, 0.35, 0.08, 1)
        _PGStarPos ("Star position (world)", Vector) = (0, 0, 0, 0)
        _PGOpacity ("Fade", Float) = 1
        _PGDay ("Day-side share", Float) = 0.15
    }
    SubShader
    {
        Tags { "Queue" = "Transparent-10" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Blend One One
            ZWrite Off
            Cull Back
            Offset -1, -1

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            fixed4 _PGColor;
            float4 _PGStarPos;
            float _PGOpacity, _PGDay;

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float3 world : TEXCOORD1; float3 normal : TEXCOORD2; };

            v2f vert(appdata v)
            {
                v2f o;
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.normal = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float g = tex2D(_MainTex, i.uv).r;
                float ndl = dot(normalize(i.normal), normalize(_PGStarPos.xyz - i.world));
                float night = lerp(_PGDay, 1, smoothstep(0.15, -0.25, ndl));
                // Hot cores run yellower.
                float3 col = lerp(_PGColor.rgb, float3(1, 0.8, 0.45), g * g * 0.6) * g;
                return fixed4(col * night * saturate(_PGOpacity), 1);
            }
            ENDCG
        }
    }
}
