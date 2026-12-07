// Orbit lines on the galaxy map in KSP's style (docs/p5-plan.md step 6c). Our own code, MIT.
// Each segment is a quad: the vertex holds its endpoint, uv0.xyz the segment's other endpoint and uv0.w the side (−1 or 1),
// uv1.x where the vertex sits along the orbit (eccentric anomaly / 2π from periapsis). The quad is widened in screen pixels.
// Brightness along the line follows stock's: the gradient texture of KSP's own orbit-line material (_MainTex) read at
// frac(t − phase), the body's place on the orbit, mixed in by the player's fade strength; direction per their setting.
Shader "ProceduralGalaxies/MapOrbit"
{
    Properties
    {
        _MainTex ("Gradient (KSP's orbit-line texture)", 2D) = "white" {}
        _Color ("Colour", Color) = (1, 1, 1, 1)
        _PGPhase ("Body's place on the orbit (0-1)", Float) = 0
        _PGFadeStrength ("Fade strength (0-1)", Float) = 1
        _PGFadeDirection ("Fade direction (1 or -1)", Float) = 1
        _PGWidth ("Width (px)", Float) = 3
        _PGFade ("Tier fade", Float) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            // No far-plane clipping (step 6c): the map draws without depth and keeps the camera's far plane modest, so
            // anything beyond it is pulled just inside; the near plane still clips as usual.
            float4 PGNoFarClip(float4 p)
            {
            #if defined(UNITY_REVERSED_Z)
                p.z = max(p.z, p.w * 1e-6);
            #else
                p.z = min(p.z, p.w * 0.999999);
            #endif
                return p;
            }

            sampler2D _MainTex;
            fixed4 _Color;
            float _PGPhase, _PGFadeStrength, _PGFadeDirection, _PGWidth, _PGFade;

            struct appdata
            {
                float4 vertex : POSITION;
                float4 uv : TEXCOORD0;
                float2 t : TEXCOORD1;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float u : TEXCOORD0;
                float across : TEXCOORD1;
            };

            v2f vert(appdata v)
            {
                v2f o;
                float4 a = UnityObjectToClipPos(float4(v.vertex.xyz, 1));
                float4 b = UnityObjectToClipPos(float4(v.uv.xyz, 1));
                // A segment that runs behind the camera (an orbit passing the viewer, close to a body) is cut at the near
                // plane first; widening an end behind the camera gave a screen-wide wedge.
                float nw = _ProjectionParams.y * 1.001;
                if (a.w < nw && b.w < nw)
                {
                    o.pos = float4(0, 0, -2, 1);
                    o.u = 0;
                    o.across = 0;
                    return o;
                }
                if (a.w < nw) a = lerp(a, b, (nw - a.w) / (b.w - a.w));
                if (b.w < nw) b = lerp(b, a, (nw - b.w) / (a.w - b.w));
                // Screen-space direction of the segment (both ends are in front of the camera now).
                float2 sa = a.xy / a.w * _ScreenParams.xy;
                float2 sb = b.xy / b.w * _ScreenParams.xy;
                float2 d = sb - sa;
                float len = max(length(d), 1e-4);
                float2 n = float2(-d.y, d.x) / len;
                a.xy += n * v.uv.w * (_PGWidth * 0.5) * (2.0 / _ScreenParams.xy) * a.w;
                a = PGNoFarClip(a);
                o.pos = a;
                float u = frac(v.t.x - _PGPhase);
                o.u = _PGFadeDirection > 0 ? u : 1.0 - u;
                o.across = v.uv.w;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float g = tex2D(_MainTex, float2(i.u, 0.5)).a;
                float along = lerp(1.0, g, saturate(_PGFadeStrength));
                float edge = saturate(1.5 - abs(i.across) * 1.5) * 0.6 + 0.4;
                return fixed4(_Color.rgb, _Color.a * along * edge * _PGFade);
            }
            ENDCG
        }
    }
}
