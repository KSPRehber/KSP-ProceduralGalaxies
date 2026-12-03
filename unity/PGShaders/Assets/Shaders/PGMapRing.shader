// A planet's rings on the galaxy map (docs/p5-plan.md step 7). Our own code, MIT.
// The galaxy map draws without a depth buffer, globes far to near, the camera at the world origin (positions are
// eye-relative). The ring is drawn right after its planet: the near half over the globe, and the far half is hidden where
// the planet stands in front of it, worked out per pixel against the sphere (the object's origin, radius = the object's
// scale). The mesh is a unit annulus in the local XY plane (the planet's equator; local Z is its pole): u = 0 at the inner
// edge, 1 at the outer, so x, y give the direction and the shader sets the radius (_PGInner, _PGOuter, in planet radii).
// Lighting as the scaled-space ring shader (PGRing), from _PGLight (world direction to the star).
Shader "ProceduralGalaxies/MapRing"
{
    Properties
    {
        _MainTex ("Radial profile", 2D) = "white" {}
        _PGInner ("Inner edge (planet radii)", Float) = 1.5
        _PGOuter ("Outer edge (planet radii)", Float) = 2.5
        _PGLight ("Direction to the star (world)", Vector) = (0, 0, 1, 0)
        _PGForward ("Forward scattering", Float) = 0.3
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
            float4 _PGLight;
            float _PGInner, _PGOuter, _PGForward, _PGFade;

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
                float radius : TEXCOORD4;
            };

            v2f vert(appdata v)
            {
                v2f o;
                float r = lerp(_PGInner, _PGOuter, v.uv.x);
                o.world = mul(unity_ObjectToWorld, float4(v.vertex.xy * r, 0, 1)).xyz;
                o.pos = PGNoFarClip(mul(UNITY_MATRIX_VP, float4(o.world, 1)));
                o.uv = v.uv;
                o.normal = normalize(mul((float3x3)unity_ObjectToWorld, float3(0, 0, 1)));
                o.centre = mul(unity_ObjectToWorld, float4(0, 0, 0, 1)).xyz;
                o.radius = length(mul((float3x3)unity_ObjectToWorld, float3(1, 0, 0)));
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // Hidden behind the planet: the ray from the camera (origin) enters the sphere before reaching this point.
                float dist = length(i.world);
                float3 ray = i.world / max(dist, 1e-30);
                float along = dot(i.centre, ray);
                float3 off = i.centre - along * ray;
                float miss2 = dot(off, off), r2 = i.radius * i.radius;
                if (miss2 < r2 && along - sqrt(r2 - miss2) < dist) discard;

                fixed4 prof = tex2D(_MainTex, float2(i.uv.x, 0.5));
                float3 n = normalize(i.normal);
                float3 v = -ray;
                float3 l = normalize(_PGLight.xyz);
                float a = min(prof.a, 0.995);
                float mu = max(abs(dot(n, v)), 0.02);
                float alpha = 1 - pow(1 - a, 1 / mu);

                float nl = dot(n, l), nv = dot(n, v);
                float sunHeight = saturate(abs(nl) * 4);
                float litFace = 0.7 + 0.3 * sunHeight;
                float farFace = (0.25 + 1.6 * a * (1 - a)) * (0.6 + 0.4 * sunHeight);
                float light = lerp(farFace, litFace, smoothstep(-0.08, 0.08, nl * sign(nv)));
                light += _PGForward * 2.5 * pow(saturate(dot(-v, l)), 8);

                // The planet's shadow.
                float3 toCentre = i.centre - i.world;
                float t = dot(toCentre, l);
                float shadowMiss = length(toCentre - t * l);
                float lit = t > 0 ? smoothstep(i.radius * 0.98, i.radius * 1.04, shadowMiss) : 1;

                float3 lin = GammaToLinearSpace(prof.rgb) * (0.02 + light * lit);
                return fixed4(LinearToGammaSpace(lin), alpha * _PGFade);
            }
            ENDCG
        }
    }
}
