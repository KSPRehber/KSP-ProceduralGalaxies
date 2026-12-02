// The far tier of the sky (docs/p5-plan.md decision 4; Core FarSkyBaker). Our own code, MIT.
// Drawn on an inside-facing mesh under the stock sky cube, in the cube's local axes, so the direction to sample is the
// vertex's own object-space position: no per-frame matrices, no face orientation to match. The cubemap holds sRGB-encoded
// colour (KSP renders in gamma space), so it is output as it is, times the stock cube's fade.
Shader "ProceduralGalaxies/SkyFar"
{
    Properties
    {
        _PGFarSky ("Far sky", Cube) = "black" {}
        _PGSkyFade ("Fade (copied from the stock sky cube)", Color) = (1, 1, 1, 1)
        _PGRadius ("Sky radius in object units", Float) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "IgnoreProjector" = "True" "PreviewType" = "Skybox" }
        Pass
        {
            ZWrite Off
            ZTest Always
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            samplerCUBE _PGFarSky;
            fixed4 _PGSkyFade;
            float _PGRadius;

            struct appdata
            {
                float4 vertex : POSITION;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 dir : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(float4(v.vertex.xyz * _PGRadius, 1));
                o.dir = v.vertex.xyz;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed3 c = texCUBE(_PGFarSky, normalize(i.dir)).rgb;
                return fixed4(c * _PGSkyFade.rgb, 1);
            }
            ENDCG
        }
    }
}
