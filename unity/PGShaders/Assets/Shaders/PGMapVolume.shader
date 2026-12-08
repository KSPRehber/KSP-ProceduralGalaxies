// The volumetric galaxy on the galaxy map (docs/deep-sky-plan.md step 5). Our own code, MIT.
// Pass 0 marches each ray through the disc's slab and the bulge (Core GalaxyVolumeRenderer.Trace is the CPU reference) and
// writes linear light into a half-resolution ARGBHalf target. Pass 1 upsamples it onto the camera target, tone-maps it like
// the galaxy image (Core GalaxyVolumeRenderer.ToneMap) and adds it. Both draw a full-screen triangle whose vertices are
// already in clip space. Distances are light-years, galactocentric, galactic axes (+Z north), as the map's world space.
// Also probe D0.4: a loop with a dynamic bound and a 3D texture read inside it, on every graphics API we ship.
Shader "ProceduralGalaxies/MapVolume"
{
    Properties
    {
        _PGVolDisc ("Disc light and lane fraction", 2D) = "black" {}
        _PGVolYoung ("Young light and diffuse dust", 2D) = "black" {}
        _PGNoise ("3D dust noise", 3D) = "gray" {}
        // _PGVolRT (the march result) is deliberately not a property: it is a global the command buffer sets from its
        // temporary target, and a material property of the same name would hide it.
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

        CGINCLUDE
        #include "UnityCG.cginc"

        struct appdata
        {
            float4 vertex : POSITION;
        };

        struct v2f
        {
            float4 pos : SV_POSITION;
            float2 ndc : TEXCOORD0;
        };

        // Pass 0 draws into our own target: clip position = screen position (ndc), no flip.
        v2f vert(appdata v)
        {
            v2f o;
            o.pos = float4(v.vertex.xy, 0.5, 1);
            o.ndc = v.vertex.xy;
            return o;
        }

        // Pass 1 draws into the camera's target, which Unity may render flipped (Direct3D into a texture): the same flip as
        // every other draw (_ProjectionParams.x = -1 then), so ndc stays the logical screen position (+y the top).
        v2f vertScreen(appdata v)
        {
            v2f o;
            o.pos = float4(v.vertex.x, v.vertex.y * _ProjectionParams.x, 0.5, 1);
            o.ndc = v.vertex.xy;
            return o;
        }
        ENDCG

        // Pass 0: the march, into the half-resolution target.
        Pass
        {
            ZWrite Off
            ZTest Always
            Cull Off
            Blend Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5

            sampler2D _PGVolDisc;
            sampler2D _PGVolYoung;
            sampler3D _PGNoise;
            float4 _PGEye;     // xyz: camera, galactocentric ly
            float4 _PGRight;   // xyz: right × tan(half horizontal fov)
            float4 _PGUp;      // xyz: up × tan(half vertical fov)
            float4 _PGFwd;     // xyz: forward
            float4 _PGShape;   // x: half width (galaxy radius), y: disc scale height, z: young scale height, w: dust scale height
            float4 _PGBulge;   // x: bulge radius, y: bulge half-height, z: bulge share at the centre, w: slab half height
            float4 _PGLook;    // x: steps, y: lane dust, z: diffuse dust, w: noise amount
            float4 _PGLook2;   // x: noise tile ly, y: near ly, z: texel size ly (mip 0), w: top mip
            float4 _PGHole;    // xyz: hole centre (galactocentric ly), w: radius (0: none)
            float4 _PGRedden;  // rgb: lane absorption per channel

            float HoleWeight(float3 p)
            {
                if (_PGHole.w <= 0) return 1;
                float d = length(p - _PGHole.xyz);
                return smoothstep(0.7 * _PGHole.w, _PGHole.w, d);
            }

            // Lane optical depth per ly at z = 0: the column's −ln(1 − k·d) over 2·h_d.
            float3 LaneKappa(float d)
            {
                float3 t = max(1 - _PGRedden.rgb * d, 1e-4);
                return -log(t) / (2 * _PGShape.w);
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 o = _PGEye.xyz;
                float3 d = normalize(_PGFwd.xyz + i.ndc.x * _PGRight.xyz + i.ndc.y * _PGUp.xyz);

                // The slab |z| <= zMax and the cylinder R <= rMax, beyond the near distance.
                float t0 = max(0, _PGLook2.y), t1 = 1e30;
                float zMax = _PGBulge.w;
                if (abs(d.z) < 1e-7)
                {
                    if (abs(o.z) > zMax) return 0;
                }
                else
                {
                    float ta = (-zMax - o.z) / d.z, tb = (zMax - o.z) / d.z;
                    t0 = max(t0, min(ta, tb));
                    t1 = min(t1, max(ta, tb));
                }
                float rMax = _PGShape.x;
                float a = dot(d.xy, d.xy), bq = 2 * dot(o.xy, d.xy), c = dot(o.xy, o.xy) - rMax * rMax;
                if (a < 1e-12)
                {
                    if (c > 0) return 0;
                }
                else
                {
                    float disc = bq * bq - 4 * a * c;
                    if (disc <= 0) return 0;
                    float s = sqrt(disc);
                    t0 = max(t0, (-bq - s) / (2 * a));
                    t1 = min(t1, (-bq + s) / (2 * a));
                }
                if (t1 <= t0) return 0;

                int n = (int)_PGLook.x;
                float dt = (t1 - t0) / n;
                // Interleaved gradient noise: a per-pixel start offset hides the steps' banding.
                float jitter = frac(52.9829189 * frac(dot(i.pos.xy, float2(0.06711056, 0.00583715))));
                // Mip from the step's footprint on the plane, so long steps read a blurred layer instead of aliasing.
                float lod = clamp(log2(max(dt * length(d.xy) / _PGLook2.z, 1)), 0, _PGLook2.w);
                float invTwoR = 0.5 / rMax;

                float3 L = 0, T = 1;
                [loop]
                for (int k = 0; k < n; k++)
                {
                    float t = t0 + (k + jitter) * dt;
                    float3 p = o + d * t;
                    float az = abs(p.z), rr = length(p.xy);
                    float4 uv = float4(p.xy * invTwoR + 0.5, 0, lod);
                    float4 discL = tex2Dlod(_PGVolDisc, uv);
                    float4 youngL = tex2Dlod(_PGVolYoung, uv);

                    float q = rr / _PGBulge.x, qz = p.z / _PGBulge.y;
                    float f = _PGBulge.z * exp(-q * q);
                    float ez = (1 - f) * exp(-az / _PGShape.y) / (2 * _PGShape.y) + f * exp(-qz * qz) / (1.7724539 * _PGBulge.y);
                    float ey = exp(-az / _PGShape.z) / (2 * _PGShape.z);
                    float ed = exp(-az / _PGShape.w);
                    float3 j = (discL.rgb * ez + youngL.rgb * ey) * HoleWeight(p);

                    float nf = 1;
                    if (_PGLook.w > 0)
                        nf = 1 + _PGLook.w * (2 * tex3Dlod(_PGNoise, float4(p / _PGLook2.x, 0)).r - 1);
                    float3 kappa = (youngL.a * ed * _PGLook.z * _PGRedden.rgb + LaneKappa(discL.a) * ed * _PGLook.y) * nf;

                    float3 tau = kappa * dt;
                    float3 absorbed = tau > 1e-6 ? (1 - exp(-tau)) / max(kappa, 1e-30) : dt;
                    L += T * j * absorbed;
                    T *= exp(-tau);
                }
                return float4(L, 1);
            }
            ENDCG
        }

        // Pass 1: upsample, tone-map like the galaxy image, add.
        Pass
        {
            Blend One One
            ZWrite Off
            ZTest Always
            Cull Off
            ColorMask RGB

            CGPROGRAM
            #pragma vertex vertScreen
            #pragma fragment frag
            #pragma target 3.0

            sampler2D _PGVolRT;
            float _PGFade;
            float _PGExposure; // light scale before the tone map: 1 for whole-galaxy views, lower from inside the disc
            float4 _PGTone; // x: 1 / softening, y: 1 / asinh(saturation / softening), z: knee, w: colour saturation

            float Asinh(float x) { return log(x + sqrt(x * x + 1)); }

            float Encode(float x)
            {
                x = saturate(x);
                return x <= 0.0031308 ? 12.92 * x : 1.055 * pow(x, 1 / 2.4) - 0.055;
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 uv = i.ndc * 0.5 + 0.5;
            #if UNITY_UV_STARTS_AT_TOP
                uv.y = 1 - uv.y;
            #endif
                float3 c = tex2D(_PGVolRT, uv).rgb * _PGExposure;
                float mx = max(c.r, max(c.g, c.b));
                if (!(mx > 0)) return 0;
                float v = Asinh(mx * _PGTone.x) * _PGTone.y;
                float knee = _PGTone.z, white = 0;
                if (v > knee)
                {
                    float t = (v - knee) / (1 - knee);
                    white = 0.85 * t * t / (1 + t * t);
                    float e2 = exp(2 * t);
                    v = knee + (1 - knee) * (e2 - 1) / (e2 + 1);
                }
                float3 e = float3(Encode(c.r / mx), Encode(c.g / mx), Encode(c.b / mx));
                e = max(0, 1 - _PGTone.w * (1 - e));
                float sum = e.r + e.g + e.b;
                if (!(sum > 0)) return 0;
                e *= v * 3 / sum;
                float top = max(e.r, max(e.g, e.b));
                if (top > 1)
                {
                    float spill = 1 - 1 / top;
                    e = e / top + (1 - e / top) * spill;
                }
                e += (1 - e) * white;
                return float4(e * _PGFade, 1);
            }
            ENDCG
        }
    }
}
