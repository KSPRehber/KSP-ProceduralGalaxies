// Dev probe for the texture plan's step 0 (docs/texture-plan.md §5): can our bundles sample 2D texture arrays, with one
// array read through another's sampler (the ground map needs both: the terrain shader is near the sampler limit)?
// Drawn by Dev/TextureProbe.cs into a 16 x 1 render texture: pixel i reads array A (i < 8) or array B with A's sampler
// (i >= 8), slice (i / 2) % 4, at uv (0.25, 0.25) for even i and (0.75, 0.75) for odd i. Our own code, MIT.
Shader "ProceduralGalaxies/ArrayProbe"
{
    Properties
    {
        _ArrA ("Array A", 2DArray) = "" {}
        _ArrB ("Array B", 2DArray) = "" {}
    }
    SubShader
    {
        Pass
        {
            ZTest Always Cull Off ZWrite Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.0
            #include "UnityCG.cginc"

            UNITY_DECLARE_TEX2DARRAY(_ArrA);
            UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_ArrB);

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata_img v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float px = floor(i.uv.x * 16);
                float slice = fmod(floor(px / 2), 4);
                float2 uv = fmod(px, 2) < 0.5 ? float2(0.25, 0.25) : float2(0.75, 0.75);
                float3 c = float3(uv, slice);
                return px < 7.5 ? UNITY_SAMPLE_TEX2DARRAY(_ArrA, c) : UNITY_SAMPLE_TEX2DARRAY_SAMPLER(_ArrB, _ArrA, c);
            }
            ENDCG
        }
    }
}
