// Near scatter (looks phase B5 step 6, docs/research/24-ground-detail.md §4.1). Our own code, MIT.
// Instanced clumps of small stones drawn around the camera: each instance's colour (_Tint) is the ground's palette
// colour under it, times the stone's own brightness (vertex colour r). Dithered away between _FadeStartM and _FadeEndM
// from the camera, so clumps never pop. Lambert, receives shadows; the plugin draws without casting them.
Shader "ProceduralGalaxies/Pebbles"
{
    Properties
    {
        _FadeStartM ("Fade start (m)", Float) = 45
        _FadeEndM ("Fade end (m)", Float) = 70
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        CGPROGRAM
        #pragma surface surf Lambert vertex:vert
        #pragma multi_compile_instancing
        #pragma target 3.5

        float _FadeStartM, _FadeEndM;

        UNITY_INSTANCING_BUFFER_START(Props)
            UNITY_DEFINE_INSTANCED_PROP(float4, _Tint)
        UNITY_INSTANCING_BUFFER_END(Props)

        struct Input
        {
            float4 color : COLOR;
            float4 screenPos;
            float3 worldPos;
        };

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.color = v.color;
        }

        float Bayer(float2 px)
        {
            float2 p = fmod(floor(px), 4.0);
            float2 a = fmod(p, 2.0), b = floor(p / 2.0);
            float v = 4.0 * fmod(a.x + 2.0 * a.y, 4.0) + fmod(b.x + 2.0 * b.y, 4.0);
            return (v + 0.5) / 16.0;
        }

        void surf(Input IN, inout SurfaceOutput o)
        {
            float dist = distance(IN.worldPos, _WorldSpaceCameraPos);
            float fade = saturate((dist - _FadeStartM) / max(_FadeEndM - _FadeStartM, 1));
            float2 px = IN.screenPos.xy / max(IN.screenPos.w, 1e-6) * _ScreenParams.xy;
            clip(Bayer(px) - fade - 0.001);
            float4 tint = UNITY_ACCESS_INSTANCED_PROP(Props, _Tint);
            o.Albedo = saturate(tint.rgb * IN.color.r * 1.275); // the plugin stores brightness × 200/255
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack Off
}
