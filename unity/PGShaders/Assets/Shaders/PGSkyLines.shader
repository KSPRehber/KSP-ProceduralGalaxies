// Constellation lines in the sky (docs/p5-plan.md step 4; Core SkyConstellationLines). Our own code, MIT.
// Line segments between unit directions in the sky cube's local axes, one colour, additive, faded with the sky.
Shader "ProceduralGalaxies/SkyLines"
{
    Properties
    {
        _Color ("Line colour", Color) = (0.22, 0.32, 0.55, 1)
        _PGSkyFade ("Fade (copied from the stock sky cube)", Color) = (1, 1, 1, 1)
        _PGRadius ("Sky radius in object units", Float) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Transparent-5" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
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
            #include "UnityCG.cginc"

            fixed4 _Color;
            fixed4 _PGSkyFade;
            float _PGRadius;

            float4 vert(float4 vertex : POSITION) : SV_POSITION
            {
                return UnityObjectToClipPos(float4(normalize(vertex.xyz) * _PGRadius, 1));
            }

            fixed4 frag() : SV_Target
            {
                return fixed4(_Color.rgb * _PGSkyFade.rgb, 1);
            }
            ENDCG
        }
    }
}
