// Lines on the galaxy map: constellation figures, markers, the destination line. Our own code, MIT.
// Positions relative to the batch (the draw's matrix places it), vertex colour in gamma space, times _Color and the tier
// fade. Additive, no depth.
Shader "ProceduralGalaxies/MapLines"
{
    Properties
    {
        _Color ("Colour", Color) = (1, 1, 1, 1)
        _PGFade ("Tier fade", Float) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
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
            float _PGFade;

            struct appdata
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                fixed4 color : COLOR;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color * _Color;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                return fixed4(i.color.rgb * i.color.a * _PGFade, 1);
            }
            ENDCG
        }
    }
}
