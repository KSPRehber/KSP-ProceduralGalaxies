// A planet's rings in scaled space (docs/p5-plan.md step 7, phase 2). Our own code, MIT.
// A flat annulus in the planet's equatorial plane, a child of its scaled body, drawn by KSP's scaled-space camera (flight,
// map view and the Tracking Station alike). _MainTex is the generated radial profile: u runs from the inner edge (0) to
// the outer edge (1); rgb is the ring's colour in sunlight, a its face-on opacity.
// - Both faces are drawn. The face the star shines on shows the profile's colour; the far face shows light diffusing
//   through the ring, brightest where the ring is half transparent. The star is the one KSP's light comes from
//   (_PGStarPos), so the ring and the planet agree.
// - Seen edge-on the light crosses more ring, so the opacity grows with 1 / |cos(view angle)|.
// - The planet's shadow: a ray from the ring toward the star that passes within the planet's radius is dark, with a soft
//   edge (_PGPlanetRadius, world units; the planet's centre is the object's origin).
// - Forward scattering: dust glows when seen against the star (_PGForward).
// - Near the camera the ring fades out (_PGFadeNear, world units), so flying through it does not show a solid sheet.
Shader "ProceduralGalaxies/Ring"
{
    Properties
    {
        _MainTex ("Radial profile", 2D) = "white" {}
        _PGStarPos ("Star position (world)", Vector) = (0, 0, 0, 0)
        _PGPlanetRadius ("Planet radius (world)", Float) = 1
        _PGForward ("Forward scattering", Float) = 0.3
        _PGFadeNear ("Fade near the camera (world)", Float) = 0
        _PGBrightness ("Brightness", Float) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Transparent+10" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _PGStarPos;
            float _PGPlanetRadius, _PGForward, _PGFadeNear, _PGBrightness;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 world : TEXCOORD1;
                float3 normal : TEXCOORD2;
                float3 centre : TEXCOORD3;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.world = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1)).xyz;
                o.pos = mul(UNITY_MATRIX_VP, float4(o.world, 1));
                o.uv = v.uv;
                o.normal = normalize(mul((float3x3)unity_ObjectToWorld, float3(0, 1, 0)));
                o.centre = mul(unity_ObjectToWorld, float4(0, 0, 0, 1)).xyz;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 prof = tex2D(_MainTex, float2(i.uv.x, 0.5));
                float3 n = normalize(i.normal);
                float3 toCam = _WorldSpaceCameraPos - i.world;
                float dist = length(toCam);
                float3 v = toCam / max(dist, 1e-6);
                float3 l = normalize(_PGStarPos.xyz - i.world);

                // Opacity along the line of sight: face-on a, so optical depth -ln(1 - a), times 1 / |cos|.
                float a = min(prof.a, 0.995);
                float mu = max(abs(dot(n, v)), 0.02);
                float alpha = 1 - pow(1 - a, 1 / mu);

                // The lit face, or light diffusing through to the far face (brightest at half opacity). KSP bodies have no
                // axial tilt, so the star is never far from the ring plane: the faces blend smoothly as it crosses, and a
                // low star dims the ring only a little (taste; a real ring lit at 1° is nearly dark).
                float nl = dot(n, l), nv = dot(n, v);
                float sunHeight = saturate(abs(nl) * 4);
                float litFace = 0.7 + 0.3 * sunHeight;
                float farFace = (0.25 + 1.6 * a * (1 - a)) * (0.6 + 0.4 * sunHeight);
                float light = lerp(farFace, litFace, smoothstep(-0.08, 0.08, nl * sign(nv)));

                // Seen against the star: forward scattering.
                float phase = saturate(dot(-v, l));
                light += _PGForward * 2.5 * pow(phase, 8);

                // The planet's shadow: the ray toward the star passes within the planet's radius.
                float3 toCentre = i.centre - i.world;
                float along = dot(toCentre, l);
                float miss = length(toCentre - along * l);
                float lit = along > 0 ? smoothstep(_PGPlanetRadius * 0.98, _PGPlanetRadius * 1.04, miss) : 1;

                float3 albedo = GammaToLinearSpace(prof.rgb);
                float3 lin = albedo * (0.02 + light * lit) * _PGBrightness;

                // Fade out close to the camera (none when _PGFadeNear is 0).
                alpha *= _PGFadeNear > 0 ? saturate((dist - _PGFadeNear) / (3 * _PGFadeNear)) : 1;
                return fixed4(LinearToGammaSpace(lin), alpha);
            }
            ENDCG
        }
    }
}
