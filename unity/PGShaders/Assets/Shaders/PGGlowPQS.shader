// Lava glow on a planet's terrain close up (docs/p5-plan.md step 9). Our own code, MIT.
// An extra material on each terrain quad (the EVE city-lights pattern), drawn additively over the stock terrain shader:
// the glow mask PGTerrainMod writes to UV4.x, times the lava colour, strongest at night (_PGStarDir: the world direction
// to the star, set by PGGlowMod each frame; Unity's own light direction is unreliable when the star is below the
// horizon), times the terrain's own fade (_PlanetOpacity, which KSP writes to this material too:
// it sits in the sphere's materialsForUpdates). KSP's value is a fade-out amount (0 on the ground, 1 high up, measured
// in step 9), so the plugin sets _PGInvert = 1.
Shader "ProceduralGalaxies/GlowPQS"
{
    Properties
    {
        _PGColor ("Lava colour", Color) = (1, 0.35, 0.08, 1)
        _PlanetOpacity ("Terrain fade (KSP)", Float) = 1
        _PGDay ("Day-side share", Float) = 0.15
        _PGInvert ("Fade runs the other way", Float) = 0
        _PGStarDir ("Direction to the star (world)", Vector) = (0, 1, 0, 0)
    }
    SubShader
    {
        Tags { "Queue" = "Geometry+10" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Blend One One
            ZWrite Off
            ZTest LEqual
            Offset -1, -1

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            fixed4 _PGColor;
            float _PlanetOpacity, _PGDay, _PGInvert;
            float4 _PGStarDir;

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float4 uv4 : TEXCOORD3; };
            struct v2f { float4 pos : SV_POSITION; float glow : TEXCOORD0; float3 normal : TEXCOORD1; };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.glow = v.uv4.x;
                o.normal = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float g = saturate(i.glow);
                if (g <= 0.002) discard;
                float ndl = dot(normalize(i.normal), normalize(_PGStarDir.xyz));
                float night = lerp(_PGDay, 1, smoothstep(0.15, -0.25, ndl));
                float fade = saturate(lerp(_PlanetOpacity, 1 - _PlanetOpacity, _PGInvert));
                float3 col = lerp(_PGColor.rgb, float3(1, 0.8, 0.45), g * g * 0.6) * g;
                return fixed4(col * night * fade, 1);
            }
            ENDCG
        }
    }
}
