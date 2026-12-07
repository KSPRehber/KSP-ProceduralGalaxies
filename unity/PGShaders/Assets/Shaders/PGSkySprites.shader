// Nebula and cluster sprites in the sky (docs/p5-plan.md decision 4; Core SkySpriteMesh). Our own code, MIT.
// One billboard per sprite on the plane tangent to the sky sphere at its centre c:
//   p = c + tan θ · (corner.x · e1 + corner.y · e2), up = |c.y| < 0.999 ? (0, 1, 0) : (1, 0, 0),
//   e1 = normalize(cross(up, c)), e2 = cross(c, e1)
// uv0 = (corner x, corner y, angular radius θ, mean linear intensity), colour = linear RGB.
// This pass draws the additive (emitting) submesh; dark nebulae are baked into the far tier instead (step 4).
Shader "ProceduralGalaxies/SkySprites"
{
    Properties
    {
        _PGSkyFade ("Fade (copied from the stock sky cube)", Color) = (1, 1, 1, 1)
        _PGRadius ("Sky radius in object units", Float) = 1
        _PGGain ("Brightness gain (taste)", Float) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Transparent-10" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Plane" }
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
            float _PGGain;

            struct appdata
            {
                float4 vertex : POSITION;
                float4 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 corner : TEXCOORD0; // x, y, angular radius
                float intensity : TEXCOORD1;
                fixed4 color : COLOR;
            };

            v2f vert(appdata v)
            {
                v2f o;
                float3 c = normalize(v.vertex.xyz);
                float3 up = abs(c.y) < 0.999 ? float3(0, 1, 0) : float3(1, 0, 0);
                float3 e1 = normalize(cross(up, c));
                float3 e2 = cross(c, e1);
                float t = tan(v.uv.z);
                float3 p = c + t * (v.uv.x * e1 + v.uv.y * e2);
                o.pos = UnityObjectToClipPos(float4(p * _PGRadius, 1));
                o.corner = float3(v.uv.xy, v.uv.z);
                o.intensity = v.uv.w;
                o.color = v.color;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // Core's SkySpriteProfile: r = atan(|corner| tan θ) / θ, shape (1 − r²)², mean 1/3.
                float theta = max(i.corner.z, 1e-6);
                float r = atan(length(i.corner.xy) * tan(theta)) / theta;
                float s = saturate(1.0 - r * r);
                float3 lin = i.color.rgb * (i.intensity * 3.0 * s * s * _PGGain) * _PGSkyFade.rgb;
                return fixed4(LinearToGammaSpace(lin), 1);
            }
            ENDCG
        }
    }
}
