// Resolved stars in the sky (docs/p5-plan.md decisions 1 and 4; Core SkyStarMesh). Our own code, MIT.
// One quad per star, expanded in screen pixels: the vertex holds the star's unit direction in the sky cube's local axes,
// uv0 = (corner x, corner y, sprite diameter in px, apparent magnitude), colour = linear RGB and the sprite alpha.
// Drawn by KSP's galaxy camera (layer 18) under the stock sky cube: additive, no depth, both windings.
Shader "ProceduralGalaxies/SkyStars"
{
    Properties
    {
        _PGSkyFade ("Fade (copied from the stock sky cube)", Color) = (1, 1, 1, 1)
        _PGRadius ("Sky radius in object units", Float) = 1
        _PGSizeScale ("Size scale (UI scale, taste)", Float) = 1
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

            fixed4 _PGSkyFade;
            float _PGRadius;
            float _PGSizeScale;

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
                float4 clip = UnityObjectToClipPos(float4(v.vertex.xyz * _PGRadius, 1));
                // The quad spans the sprite's diameter plus one pixel, so its round edge is not cut.
                float size = max(v.uv.z * _PGSizeScale, 1.0) + 1.0;
                clip.xy += v.uv.xy * (size * 0.5) * (2.0 / _ScreenParams.xy) * clip.w;
                o.pos = clip;
                o.corner = v.uv.xy;
                o.color = v.color;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float r2 = dot(i.corner, i.corner);
                float falloff = saturate(1.0 - r2);
                float3 lin = i.color.rgb * (i.color.a * falloff) * _PGSkyFade.rgb;
                // KSP renders in gamma space: encode once, at the end.
                return fixed4(LinearToGammaSpace(lin), 1);
            }
            ENDCG
        }
    }
}
