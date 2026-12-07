// Looks B5 step 0 probe (docs/research/24-ground-detail.md §5.1, P2-P4): a pool slot's terrain drawn with our own
// surface shader instead of the stock one. Our own code, MIT.
// Albedo = vertex colour (our palette) × a 3D checker of _PGTile metres, read either from KSP's planet-relative float
// coordinates (uv.xy, uv2.x: _PGMode 0) or from our wrapped planet coordinate (uv4.yzw: _PGMode 1), to see the float
// staircase. _PGFade 1 dithers the terrain out with KSP's fade-out value _PlanetOpacity (0 on the ground, 1 handed to
// scaled space); 0 ignores it. Lambert lighting, shadows cast and received, forward and deferred through the surface
// shader.
Shader "ProceduralGalaxies/TerrainProbe"
{
    Properties
    {
        _PGMode ("Coordinates: 0 KSP float, 1 wrapped; debug (unlit): 2 wrapped, 3 KSP float, 4 normal, 5 vertex colour", Float) = 1
        _PGTile ("Checker size (m)", Float) = 1
        _PGFade ("Fade: 0 off, 1 dither", Float) = 1
        _PlanetOpacity ("KSP fade-out amount", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        CGPROGRAM
        #pragma surface surf Lambert vertex:vert addshadow fullforwardshadows
        #pragma target 4.0 // SM3 allows 10 interpolators; ForwardBase with ours needs more

        float _PGMode, _PGTile, _PGFade, _PlanetOpacity;

        struct Input
        {
            float4 color : COLOR;
            float3 coords; // KSP's float planet coordinates or our wrapped ones, chosen per vertex by _PGMode
            float4 screenPos;
            float3 objNormal;
        };

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.color = v.color;
            float3 planet = float3(v.texcoord.x, v.texcoord.y, v.texcoord1.x);
            bool useKsp = _PGMode < 0.5 || (_PGMode > 2.5 && _PGMode < 3.5);
            o.coords = useKsp ? planet : v.texcoord3.yzw;
            o.objNormal = v.normal;
        }

        // 4x4 ordered dither, 0..1, from bit interleaving (no arrays).
        float Bayer(float2 px)
        {
            float2 p = fmod(floor(px), 4.0);
            float2 a = fmod(p, 2.0), b = floor(p / 2.0);
            float v = 4.0 * fmod(a.x + 2.0 * a.y, 4.0) + fmod(b.x + 2.0 * b.y, 4.0);
            return (v + 0.5) / 16.0;
        }

        void surf(Input IN, inout SurfaceOutput o)
        {
            if (_PGFade > 0.5)
            {
                float2 px = IN.screenPos.xy / max(IN.screenPos.w, 1e-6) * _ScreenParams.xy;
                clip(Bayer(px) - _PlanetOpacity);
            }
            if (_PGMode > 1.5)
            {
                // Debug views, unlit: the inputs themselves.
                float3 d = _PGMode < 3.5 ? frac(IN.coords / (_PGTile * 8))
                         : _PGMode < 4.5 ? IN.objNormal * 0.5 + 0.5 : IN.color.rgb;
                o.Albedo = 0;
                o.Emission = d;
                o.Alpha = 1;
                return;
            }
            float3 p = IN.coords;
            float3 c = floor(p / max(_PGTile, 1e-3));
            float k = fmod(abs(c.x + c.y + c.z), 2.0);
            o.Albedo = IN.color.rgb * lerp(0.55, 1.0, k);
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
