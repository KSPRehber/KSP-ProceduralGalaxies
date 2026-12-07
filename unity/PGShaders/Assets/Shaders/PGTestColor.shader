// Smoke test for the shader bundles (docs/p5-plan.md step 3, probe G11): a flat colour. Our own code, MIT.
Shader "ProceduralGalaxies/TestColor"
{
    Properties
    {
        _Color ("Colour", Color) = (1, 0, 1, 1)
    }
    SubShader
    {
        Tags { "Queue" = "Geometry" "RenderType" = "Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Color;

            float4 vert(float4 vertex : POSITION) : SV_POSITION
            {
                return UnityObjectToClipPos(vertex);
            }

            fixed4 frag() : SV_Target
            {
                return _Color;
            }
            ENDCG
        }
    }
}
