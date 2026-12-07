// Resolved stars on the galaxy map (docs/p5-plan.md decision 7; Core MapStarChunk). Our own code, MIT.
// One quad per star. The vertex holds the star's position relative to its chunk; the draw's matrix moves the chunk so
// the camera sits at the world origin (computed in double on the CPU each frame). uv0 = (corner x, corner y, absolute V
// magnitude, 0), colour = linear RGB. Apparent magnitude comes from the distance to the camera, and is mapped to size and
// alpha, so nothing is recomputed on the CPU when the camera moves. Stars brighter than _PGLimit - _PGRange are drawn
// fully and grow toward _PGMaxPx; fainter ones keep the smallest size and fade by their flux ratio, so a dense field of
// faint stars adds up to a glow instead of flooding the screen. Point mode (_PGPointMode = 1, the cloud tier's stand-in
// points): alpha = uv0.w (the cell's intensity) x _PGPointGain, no magnitudes.
// _PGHole = (centre relative to the camera, radius): where the real stars are. Mode 1 (stand-ins) fades points out inside
// it, mode 2 (real stars) fades stars out beyond it, both over its outer 15 %, so the two meet without a seam or a gap.
Shader "ProceduralGalaxies/MapStars"
{
    Properties
    {
        _PGLimit ("Limiting magnitude", Float) = 6.5
        _PGFadeMags ("Magnitudes over which stars fade in", Float) = 1.5
        _PGRange ("Magnitudes above the limit drawn at full alpha", Float) = 5
        _PGPointMode ("Point mode (0 or 1)", Float) = 0
        _PGPointGain ("Point gain", Float) = 0.25
        _PGHole ("Real-star sphere: centre (camera-relative), radius", Vector) = (0, 0, 0, 0)
        _PGHoleMode ("Hole: 0 none, 1 hide inside, 2 hide outside", Float) = 0
        _PGHide ("Hide stars within (camera-relative centre, radius): the star whose system is drawn", Vector) = (0, 0, 0, 0)
        _PGSatMags ("Magnitudes from the fade to full size", Float) = 6.5
        _PGMinPx ("Smallest sprite (px)", Float) = 1
        _PGMaxPx ("Largest sprite (px)", Float) = 4
        _PGFade ("Tier fade", Float) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Plane" }
        Pass
        {
            Blend One One
            ZWrite Off
            ZTest Always
            Cull Off
            ColorMask RGB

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

            float _PGLimit, _PGFadeMags, _PGRange, _PGSatMags, _PGMinPx, _PGMaxPx, _PGFade, _PGPointMode, _PGPointGain, _PGHoleMode;
            float4 _PGHole, _PGHide;

            struct appdata
            {
                float4 vertex : POSITION;
                float4 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 corner : TEXCOORD0;
                fixed4 color : COLOR;
            };

            v2f vert(appdata v)
            {
                v2f o;
                float3 world = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1)).xyz;
                // Apparent magnitude: M + 5 log10(d / 10 pc), d in ly (10 pc = 32.6156 ly).
                float alpha, t;
                if (_PGPointMode > 0.5)
                {
                    alpha = saturate(v.uv.w * _PGPointGain);
                    t = 0;
                }
                else
                {
                    float d = max(length(world), 1e-6);
                    float m = v.uv.z + 5.0 * log10(d / 32.6156);
                    float bright = _PGLimit - _PGRange;
                    // Flux ratio 10^(-0.4 (m - bright)), capped at 1, times the fade-in at the limit.
                    alpha = saturate((_PGLimit - m) / _PGFadeMags) * min(1.0, exp2(-1.3287712 * (m - bright)));
                    t = saturate((bright - m) / _PGSatMags);
                }
                if (_PGHole.w > 0 && _PGHoleMode > 0.5)
                {
                    float edge = smoothstep(_PGHole.w * 0.85, _PGHole.w, length(world - _PGHole.xyz));
                    alpha *= _PGHoleMode < 1.5 ? edge : 1.0 - edge;
                }
                if (_PGHide.w > 0 && length(world - _PGHide.xyz) < _PGHide.w) alpha = 0;
                float size = lerp(_PGMinPx, _PGMaxPx, t) + 1.0;
                float4 clip = mul(UNITY_MATRIX_VP, float4(world, 1));
                clip.xy += v.uv.xy * (size * 0.5) * (2.0 / _ScreenParams.xy) * clip.w;
                // Invisible stars collapse to a degenerate quad, so they cost no fill.
                if (alpha <= 0) clip = float4(0, 0, -2, 1);
                clip = PGNoFarClip(clip);
                o.pos = clip;
                o.corner = v.uv.xy;
                o.color = fixed4(v.color.rgb, alpha * _PGFade);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float falloff = saturate(1.0 - dot(i.corner, i.corner));
                float3 lin = i.color.rgb * (i.color.a * falloff);
                return fixed4(LinearToGammaSpace(lin), 1);
            }
            ENDCG
        }
    }
}
