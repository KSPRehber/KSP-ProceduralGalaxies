// A planet's globe on the galaxy map (docs/p5-plan.md step 6c). Our own code, MIT.
// A unit sphere scaled to the body's radius by the draw's matrix, textured with the body's own colour map (stock's scaled
// texture, or the one the mod generates), lit from its star (_PGLight, world direction to the star), with a thin
// atmosphere rim in the sky colour (_PGRim.rgb, strength in .a). Stars use the emissive mode (_PGEmissive = 1).
// Back-facing pixels are discarded here (culling is off, so the winding under the map's own camera matrix does not
// matter); the map draws the globes far to near, so no depth buffer is needed.
Shader "ProceduralGalaxies/MapPlanet"
{
    Properties
    {
        _MainTex ("Colour map", 2D) = "white" {}
        _Color ("Tint (no texture)", Color) = (1, 1, 1, 1)
        _PGLight ("Direction to the star (world)", Vector) = (0, 0, 1, 0)
        _PGRim ("Atmosphere rim (rgb, strength)", Color) = (0, 0, 0, 0)
        _PGEmissive ("Emissive (stars)", Float) = 0
        _PGFade ("Tier fade", Float) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Opaque" "IgnoreProjector" = "True" }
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
            fixed4 _Color, _PGRim;
            float4 _PGLight;
            float _PGEmissive, _PGFade;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 n : TEXCOORD1;
                float3 view : TEXCOORD2;
            };

            v2f vert(appdata v)
            {
                v2f o;
                float3 world = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1)).xyz;
                o.pos = mul(UNITY_MATRIX_VP, float4(world, 1));
                o.pos = PGNoFarClip(o.pos);
                o.uv = v.uv;
                o.n = normalize(mul((float3x3)unity_ObjectToWorld, v.normal));
                o.view = normalize(-world); // the camera is at the world origin
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 n = normalize(i.n);
                if (dot(n, normalize(i.view)) < 0) discard;
                float3 albedo = GammaToLinearSpace(tex2D(_MainTex, i.uv).rgb * _Color.rgb);
                float3 lin;
                if (_PGEmissive > 0.5) lin = albedo * 1.2;
                else
                {
                    float3 l = normalize(_PGLight.xyz);
                    float lambert = saturate(dot(n, l));
                    lin = albedo * (0.025 + 0.975 * lambert);
                    float rim = pow(1.0 - saturate(dot(n, normalize(i.view))), 3.0);
                    lin += GammaToLinearSpace(_PGRim.rgb) * (_PGRim.a * rim * saturate(dot(n, l) + 0.35));
                }
                return fixed4(LinearToGammaSpace(lin), _PGFade);
            }
            ENDCG
        }
    }
}
