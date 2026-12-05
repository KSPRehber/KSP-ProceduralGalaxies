// The mod's own cloud layer on a planet's scaled body (docs/looks-plan.md B4). Our own code, MIT.
// A smooth shell a little above the scaled body, alpha-blended: the cover map (_MainTex, R8, the scaled UV layout)
// times the layer's opacity (_PGColor.a) and the scaled body's own fade (_PGOpacity, copied each frame from its
// ScaledSpaceFader), lit by the system's star with a soft terminator. _PGDrift turns the clouds slowly eastward.
// _PGShade > 0 draws a full-cover deck instead: opaque (alpha = opacity), the map darkening it by up to _PGShade.
Shader "ProceduralGalaxies/CloudScaled"
{
    Properties
    {
        _MainTex ("Cover (R)", 2D) = "black" {}
        _PGColor ("Cloud colour, alpha = opacity", Color) = (0.96, 0.96, 0.95, 0.9)
        _PGStarPos ("Star position (world)", Vector) = (0, 0, 0, 0)
        _PGOpacity ("Fade", Float) = 1
        _PGDrift ("Drift (U offset)", Float) = 0
        _PGNight ("Night-side brightness", Float) = 0.02
        _PGShade ("Deck shading depth (0 = cover map)", Float) = 0
    }
    SubShader
    {
        Tags { "Queue" = "Transparent-5" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            fixed4 _PGColor;
            float4 _PGStarPos;
            float _PGOpacity, _PGDrift, _PGNight, _PGShade;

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
                float cover = tex2D(_MainTex, float2(i.uv.x + _PGDrift, i.uv.y)).r;
                float3 n = normalize(i.normal);
                float ndl = dot(n, normalize(_PGStarPos.xyz - i.world));
                // Clouds scatter light past the hard terminator a little.
                float lit = saturate((ndl + 0.12) / 1.12);
                // A deck is shaded by the map instead of holed by it.
                float shade = 1 - _PGShade * (1 - cover);
                float3 col = _PGColor.rgb * shade * (_PGNight + (1 - _PGNight) * lit);
                // Thin clouds toward the limb read slightly denser (longer path), as seen from orbit.
                float3 view = normalize(_WorldSpaceCameraPos - i.world);
                float limb = 1 + 0.35 * pow(1 - saturate(dot(n, view)), 3);
                float a = _PGShade > 0 ? 1 : saturate(cover * limb);
                return fixed4(col, a * _PGColor.a * saturate(_PGOpacity));
            }
            ENDCG
        }
    }
}
