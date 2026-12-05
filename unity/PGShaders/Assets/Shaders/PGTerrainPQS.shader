// Close-up ground for pool slots (looks phase B5, docs/research/24-ground-detail.md §4.1). Our own code, MIT.
// Replaces the stock terrain shader in a slot's high and ultra quality materials; low and medium keep the stock donor.
// Inputs: vertex colour (our palette; alpha = height band 0-1), object normal (planet axes), uv2.y slope
// (1 - dot(up, normal), from KSP's planet-relative UV mod), uv4.yzw our wrapped planet coordinate (metres, wrapped
// to the body's period). Four ground families (low, mid, high band; steep slopes), each an albedo with height in alpha
// (mean 0.5: it multiplies the vertex colour around neutral) and a DXT5nm normal map. Biplanar projection in planet
// axes. Every layer has a fixed size in the world (owner review 2026-12-05: zooming out must only lose detail, never
// change the texture): each family at two tilings (about 2 m and 2.7 times that) under a weight that wanders with the
// large-scale texture, and that texture (_MacroTex: mottle in rgb, height in a, with its normal) at about 250 m,
// 700 m and 2 km, each on its own axis order so the three never line up (one layer alone repeated visibly from a few
// hundred metres up). Fine layers fade into their mean in the mips by themselves. Height blending between families; detail fading to
// neutral far away. KSP's fade-out value _PlanetOpacity dithers the terrain away as scaled space takes over.
// Aerial fog under AERIAL_ON, the keyword stock's terrain materials use and Scatterer switches off (research 24 §2.5):
// stock's inputs (PQSMod_AerialPerspectiveMaterial's globals, PQSMod_MaterialSetDirection's _sunLightDirection in
// planet axes, the material's _globalDensity and _fogColorRamp); the formula is our approximation, per vertex as stock.
Shader "ProceduralGalaxies/TerrainPQS"
{
    Properties
    {
        _LowTex ("Low band albedo+height", 2D) = "gray" {}
        _LowNrm ("Low band normal", 2D) = "bump" {}
        _MidTex ("Mid band albedo+height", 2D) = "gray" {}
        _MidNrm ("Mid band normal", 2D) = "bump" {}
        _HighTex ("High band albedo+height", 2D) = "gray" {}
        _HighNrm ("High band normal", 2D) = "bump" {}
        _SteepTex ("Steep albedo+height", 2D) = "gray" {}
        _SteepNrm ("Steep normal", 2D) = "bump" {}
        _TileM ("Finest tile (m)", Float) = 2
        _Tile2M ("Second tile (m)", Float) = 5.4
        _MacroTex ("Large-scale mottle+height", 2D) = "gray" {}
        _MacroNrm ("Large-scale normal", 2D) = "bump" {}
        _MacroTileM ("Large-scale near tile (m)", Float) = 256
        _MacroMidTileM ("Large-scale middle tile (m)", Float) = 683
        _MacroFarTileM ("Large-scale far tile (m)", Float) = 2048
        _MacroContrast ("Large-scale contrast", Float) = 0.45
        _MacroGrain ("Large-scale relief", Float) = 1
        _FadeStartM ("Detail fade start (m)", Float) = 2500
        _FadeEndM ("Detail fade end (m)", Float) = 9000
        _Contrast ("Albedo contrast", Float) = 1
        _Grain ("Normal strength", Float) = 1
        _Turns ("Quarter turns", Float) = 0
        _Mirror ("Mirror u", Float) = 0
        _BandLowEnd ("Low band ends at", Float) = 0.33
        _BandHighStart ("High band starts at", Float) = 0.66
        _BandBlend ("Band blend width", Float) = 0.08
        _SteepStart ("Steep starts (slope)", Float) = 0.12
        _SteepEnd ("Steep full (slope)", Float) = 0.3
        _HeightBlend ("Height blend depth", Float) = 0.25
        _PlanetOpacity ("KSP fade-out amount", Float) = 0
        _fogColorRamp ("Fog colour by sun angle", 2D) = "black" {}
        _globalDensity ("Fog density (negative, per metre)", Float) = -0.000005
        _FogStrength ("Fog strength (taste)", Float) = 0.4
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        CGPROGRAM
        #pragma surface surf Lambert vertex:vert finalcolor:fog addshadow fullforwardshadows
        #pragma target 4.0
        #pragma multi_compile AERIAL_OFF AERIAL_ON

        sampler2D _LowTex, _LowNrm, _MidTex, _MidNrm, _HighTex, _HighNrm, _SteepTex, _SteepNrm, _MacroTex, _MacroNrm;
        float _TileM, _Tile2M, _MacroTileM, _MacroMidTileM, _MacroFarTileM, _MacroContrast, _MacroGrain;
        float _FadeStartM, _FadeEndM, _Contrast, _Grain, _Turns, _Mirror;
        float _BandLowEnd, _BandHighStart, _BandBlend, _SteepStart, _SteepEnd, _HeightBlend, _PlanetOpacity;
        sampler2D _fogColorRamp;
        float _globalDensity, _FogStrength;
        // Globals KSP sets: PQSMod_AerialPerspectiveMaterial (air density at the camera), PQSMod_MaterialSetDirection.
        float _heightDensityAtViewer;
        float4 _sunLightDirection;

        struct Input
        {
            float4 color : COLOR;
            float3 coords;   // wrapped planet coordinate, metres
            float3 objN;     // geometry normal, planet axes
            float3 objT;     // the tangent the vertex stage built
            float slope;
            float4 screenPos;
            float3 worldPos;
            float4 fogMix;   // rgb fog colour, a amount
        };

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.color = v.color;
            o.coords = v.texcoord3.yzw;
            o.slope = v.texcoord1.y;
            float3 n = normalize(v.normal);
            // PQS meshes carry no tangents: build one in planet axes, so Unity's tangent space is defined.
            float3 axis = abs(n.y) < 0.95 ? float3(0, 1, 0) : float3(1, 0, 0);
            float3 t = normalize(cross(axis, n));
            v.tangent = float4(t, 1);
            o.objN = n;
            o.objT = t;
        #if defined(AERIAL_ON)
            // Fog grows with distance through air as dense as at the camera; its colour comes from the ramp by how far
            // the ground faces away from the sun (u = 0 lit, 1 night side). _sunLightDirection is the direction the
            // light travels (the sun's forward, in planet axes), so a lit surface has a negative dot with it.
            float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
            float dist = distance(wp, _WorldSpaceCameraPos);
            float density = max(_heightDensityAtViewer, 0);
            float amount = saturate(1 - exp(_globalDensity * dist * density)) * _FogStrength;
            float sun = dot(n, normalize(_sunLightDirection.xyz));
            float3 colour = tex2Dlod(_fogColorRamp, float4(saturate(0.5 + 0.5 * sun), 0.5, 0, 0)).rgb;
            o.fogMix = float4(colour, saturate(amount));
        #else
            o.fogMix = 0;
        #endif
        }

        // After lighting, in the base pass only: the fog colour is added, scattered light without extinction. Measured
        // against stock's fog on the donor material (2026-12-05, looks B5 step 4): stock's added light follows the ramp
        // colour and does not dim the ground, where a blend toward the fog colour greyed it.
        void fog(Input IN, SurfaceOutput o, inout fixed4 color)
        {
        #if defined(AERIAL_ON) && !defined(UNITY_PASS_FORWARDADD)
            color.rgb += IN.fogMix.rgb * IN.fogMix.a;
        #endif
        }

        float Bayer(float2 px)
        {
            float2 p = fmod(floor(px), 4.0);
            float2 a = fmod(p, 2.0), b = floor(p / 2.0);
            float v = 4.0 * fmod(a.x + 2.0 * a.y, 4.0) + fmod(b.x + 2.0 * b.y, 4.0);
            return (v + 0.5) / 16.0;
        }

        // The body's quarter turns and mirror, on a projection plane's uv.
        float2 Orient(float2 uv)
        {
            if (_Mirror > 0.5) uv.x = -uv.x;
            float k = fmod(_Turns, 4.0);
            if (k > 2.5) return float2(uv.y, -uv.x);
            if (k > 1.5) return -uv;
            if (k > 0.5) return float2(-uv.y, uv.x);
            return uv;
        }

        // A normal map's (u, v) slope back from the turned and mirrored plane into the plane's own axes (Orient's inverse).
        float2 OrientBack(float2 nn)
        {
            float k = fmod(_Turns, 4.0);
            if (k > 2.5) nn = float2(-nn.y, nn.x);
            else if (k > 1.5) nn = -nn;
            else if (k > 0.5) nn = float2(nn.y, -nn.x);
            if (_Mirror > 0.5) nn.x = -nn.x;
            return nn;
        }

        // One family at one tiling: albedo-height (rgb, a) and the normal in planet axes, biplanar over the two
        // projection planes the geometry normal faces most.
        void Family(sampler2D tex, sampler2D nrm, float3 p, float3 n, float tile, out float4 ah, out float3 nOut)
        {
            float3 an = abs(n);
            // The two largest axes of the normal choose the planes; weights sharpen toward the dominant one.
            float3 w = pow(an, 4.0);
            w /= max(w.x + w.y + w.z, 1e-5);
            float2 uvX = Orient(p.zy / tile), uvY = Orient(p.xz / tile), uvZ = Orient(p.xy / tile);
            float4 cx = tex2D(tex, uvX), cy = tex2D(tex, uvY), cz = tex2D(tex, uvZ);
            ah = cx * w.x + cy * w.y + cz * w.z;
            // DXT5nm: x in alpha, y in green.
            float2 nx = OrientBack(tex2D(nrm, uvX).ag * 2 - 1);
            float2 ny = OrientBack(tex2D(nrm, uvY).ag * 2 - 1);
            float2 nz = OrientBack(tex2D(nrm, uvZ).ag * 2 - 1);
            // Each plane's slope as an offset in planet axes, added to the geometry normal (whiteout-style).
            float3 dx = float3(0, nx.y, nx.x);  // plane x: u = z, v = y
            float3 dy = float3(ny.x, 0, ny.y);  // plane y: u = x, v = z
            float3 dz = float3(nz.x, nz.y, 0);  // plane z: u = x, v = y
            nOut = dx * w.x + dy * w.y + dz * w.z;
        }

        // A large-scale layer's albedo-height alone (no normal), biplanar like Family.
        float4 MacroAlbedo(float3 p, float3 n, float tile)
        {
            float3 w = pow(abs(n), 4.0);
            w /= max(w.x + w.y + w.z, 1e-5);
            return tex2D(_MacroTex, Orient(p.zy / tile)) * w.x + tex2D(_MacroTex, Orient(p.xz / tile)) * w.y + tex2D(_MacroTex, Orient(p.xy / tile)) * w.z;
        }

        void surf(Input IN, inout SurfaceOutput o)
        {
            float2 px = IN.screenPos.xy / max(IN.screenPos.w, 1e-6) * _ScreenParams.xy;
            clip(Bayer(px) - _PlanetOpacity);

            float3 n = normalize(IN.objN);
            float dist = distance(IN.worldPos, _WorldSpaceCameraPos);
            float detail = 1 - saturate((dist - _FadeStartM) / max(_FadeEndM - _FadeStartM, 1));

            // Large-scale layers, fixed in the world: near (patches of tens of metres, with relief), middle and far, the
            // last two on permuted axes (coordinates and normal alike: the period is the same on every axis, so the seams
            // stay hidden) so no two patterns line up.
            float4 mNear;
            float3 mnNear;
            Family(_MacroTex, _MacroNrm, IN.coords, n, _MacroTileM, mNear, mnNear);
            float4 mMid = MacroAlbedo(IN.coords.zxy, n.zxy, _MacroMidTileM);
            float4 mFar = MacroAlbedo(IN.coords.yzx, n.yzx, _MacroFarTileM);
            // The weight between the two detail tilings wanders with the near layer's height (0.5 where the texture is
            // missing), so stretches of ground differ in grain instead of one pattern repeating every couple of metres.
            float kf = saturate(0.5 + (mNear.a - 0.5) * 2.5);
            float t0 = _TileM, t1 = _Tile2M;

            // Band and slope weights from the vertex height band and the slope.
            float band = IN.color.a;
            float wLow = 1 - smoothstep(_BandLowEnd - _BandBlend, _BandLowEnd + _BandBlend, band);
            float wHigh = smoothstep(_BandHighStart - _BandBlend, _BandHighStart + _BandBlend, band);
            float wMid = saturate(1 - wLow - wHigh);
            float wSteep = smoothstep(_SteepStart, _SteepEnd, IN.slope);
            float4 w = float4(wLow, wMid, wHigh, 0) * (1 - wSteep);
            w.w = wSteep;

            float4 ah[4];
            float3 nd[4];
            [unroll] for (int i = 0; i < 4; i++) { ah[i] = float4(0.5, 0.5, 0.5, 0.5); nd[i] = 0; }
            float4 a0, a1;
            float3 n0, n1;
            if (w.x > 0.001) { Family(_LowTex, _LowNrm, IN.coords, n, t0, a0, n0); Family(_LowTex, _LowNrm, IN.coords, n, t1, a1, n1); ah[0] = lerp(a0, a1, kf); nd[0] = lerp(n0, n1, kf); }
            if (w.y > 0.001) { Family(_MidTex, _MidNrm, IN.coords, n, t0, a0, n0); Family(_MidTex, _MidNrm, IN.coords, n, t1, a1, n1); ah[1] = lerp(a0, a1, kf); nd[1] = lerp(n0, n1, kf); }
            if (w.z > 0.001) { Family(_HighTex, _HighNrm, IN.coords, n, t0, a0, n0); Family(_HighTex, _HighNrm, IN.coords, n, t1, a1, n1); ah[2] = lerp(a0, a1, kf); nd[2] = lerp(n0, n1, kf); }
            if (w.w > 0.001) { Family(_SteepTex, _SteepNrm, IN.coords, n, t0, a0, n0); Family(_SteepTex, _SteepNrm, IN.coords, n, t1, a1, n1); ah[3] = lerp(a0, a1, kf); nd[3] = lerp(n0, n1, kf); }

            // Height blending: each family's height lifts its weight; the highest wins near the borders.
            float4 hb = w + float4(ah[0].a, ah[1].a, ah[2].a, ah[3].a) * _HeightBlend;
            float top = max(max(hb.x, hb.y), max(hb.z, hb.w)) - _HeightBlend;
            float4 hw = max(hb - top, 0) * step(0.001, w);
            hw /= max(hw.x + hw.y + hw.z + hw.w, 1e-5);

            float3 albedo = ah[0].rgb * hw.x + ah[1].rgb * hw.y + ah[2].rgb * hw.z + ah[3].rgb * hw.w;
            float3 offset = nd[0] * hw.x + nd[1] * hw.y + nd[2] * hw.z + nd[3] * hw.w;

            // Albedo around neutral 0.5 multiplies the palette; contrast scales the departure; fades out far away. The
            // large-scale layers (each mean 0.5) multiply it in turn.
            float3 mult = 1 + (albedo / 0.5 - 1) * _Contrast * detail;
            float3 macro = 1 + ((mNear.rgb - 0.5) * 0.85 + (mMid.rgb - 0.5) * 0.8 + (mFar.rgb - 0.5) * 0.6) * 2 * _MacroContrast * detail;
            o.Albedo = saturate(IN.color.rgb * mult * macro);

            // Normal: perturb the planet-axes normal, then express it in the tangent frame the vertex stage built.
            float3 pn = normalize(n + (offset * _Grain + mnNear * _MacroGrain) * detail);
            float3 t = normalize(IN.objT - n * dot(IN.objT, n));
            float3 b = cross(n, t);
            o.Normal = normalize(float3(dot(pn, t), dot(pn, b), dot(pn, n)));
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
