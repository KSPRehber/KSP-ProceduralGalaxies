// The baked top-down galaxy image on the galaxy map (Core GalaxyImageBaker). Our own code, MIT.
// A textured quad in the disc plane, drawn additively. The texture holds sRGB values and KSP renders in gamma space, so
// they are used as they are. Fainter copies at a few heights give the disc some thickness when tilted (_PGFade per draw).
Shader "ProceduralGalaxies/MapImage"
{
    Properties
    {
        _MainTex ("Galaxy image", 2D) = "black" {}
        _PGFade ("Tier fade", Float) = 1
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
            float _PGFade;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.pos = PGNoFarClip(o.pos);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                return fixed4(tex2D(_MainTex, i.uv).rgb * _PGFade, 1);
            }
            ENDCG
        }
    }
}
