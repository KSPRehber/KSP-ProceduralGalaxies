// Soft world-space billboards on the galaxy map: cloud cells, nebulae, clusters (Core MapSpriteMesh). Our own code, MIT.
// The vertex holds the sprite centre relative to its batch; uv0 = (corner x, corner y, radius in ly, intensity); colour =
// linear RGB. The quad faces the camera (the view matrix's right and up rows). Light sprites add (Blend One One);
// absorbing ones darken what is behind (set _SrcBlend = Zero, _DstBlend = OneMinusSrcAlpha, _PGAbsorb = 1).
// A sprite fades out as the camera gets inside it, so zooming into a cloud does not fill the screen.
Shader "ProceduralGalaxies/MapSprites"
{
    Properties
    {
        _PGGain ("Gain", Float) = 1
        _PGFade ("Tier fade", Float) = 1
        _PGAbsorb ("Absorbing (0 or 1)", Float) = 0
        _PGNearFade ("Fade out inside this many radii", Float) = 2
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Source blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Destination blend", Float) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Plane" }
        Pass
        {
            Blend [_SrcBlend] [_DstBlend]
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

            float _PGGain, _PGFade, _PGAbsorb, _PGNearFade;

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
                float3 centre = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1)).xyz;
                float radius = v.uv.z;
                // The map's view matrix carries a uniform scale (camera space in units of the viewing distance): normalize.
                float3 right = normalize(UNITY_MATRIX_V[0].xyz);
                float3 up = normalize(UNITY_MATRIX_V[1].xyz);
                float3 world = centre + (right * v.uv.x + up * v.uv.y) * radius;
                float d = length(centre);
                float near = saturate((d / max(radius, 1e-6) - 1.0) / max(_PGNearFade - 1.0, 1e-3));
                o.pos = mul(UNITY_MATRIX_VP, float4(world, 1));
                o.pos = PGNoFarClip(o.pos);
                o.corner = v.uv.xy;
                o.color = fixed4(v.color.rgb, v.uv.w * near * _PGFade);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float s = saturate(1.0 - dot(i.corner, i.corner));
                s *= s;
                float a = saturate(i.color.a * s);
                if (_PGAbsorb > 0.5) return fixed4(0, 0, 0, a);
                float3 lin = i.color.rgb * (i.color.a * s * _PGGain);
                return fixed4(LinearToGammaSpace(lin), 1);
            }
            ENDCG
        }
    }
}
