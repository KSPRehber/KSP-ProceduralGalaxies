// Close-up ground for pool slots (looks phase B5, docs/research/24-ground-detail.md §4.1). Our own code, MIT.
// Replaces the stock terrain shader in a slot's high and ultra quality materials; low and medium keep the stock donor.
// Inputs: vertex colour (our palette; alpha = height band 0-1), object normal (planet axes), uv2.y slope
// (1 - dot(up, normal), from KSP's planet-relative UV mod), uv4.yzw our wrapped planet coordinate (metres, wrapped
// to the body's period). Four ground families (low, mid, high band; steep slopes), each an albedo with height in alpha
// (mean 0.5: it multiplies the vertex colour around neutral) and a DXT5nm normal map. Biplanar projection in planet
// axes. Every layer has a fixed size in the world (owner review 2026-12-05: zooming out must only lose detail, never
// change the texture): each family at two tilings (about 2 m and 2.7 times that) under a weight that wanders with the
// large-scale texture, each texture-bombed (random offsets on a lattice of tiles, blended) so it never repeats, and that
// texture (_MacroTex: mottle in rgb, height in a, with its normal) at about 250 m,
// 700 m and 2 km, each on its own axis order so the three never line up (one layer alone repeated visibly from a few
// hundred metres up). Fine layers fade into their mean in the mips by themselves. Height blending between families; the fine
// families fade to neutral far away. Since the texture plan's step 1 (docs/texture-plan.md, 2026-12-06) the large-scale
// layers no longer fade by distance but each by its own size on screen (gone once a tile spans only a few pixels, where
// its mottle would be pixel noise), and two far layers (about 5 and 14 km, on KSP's planet-relative coordinate in uv and
// uv2.x) vary the tone over tens of kilometres. Step 3: where the ground map (Pool/GroundMapDriver.cs) is ready, its
// colour and normal per pixel replace the vertex colour and normal. Step 4: its material weights move rock to the steep
// family and fines, crust and frost to the band slots the body's look names, and mesa walls take their bed colours from
// the body's strata table. KSP's fade-out value _PlanetOpacity dithers the terrain away as scaled space takes over.
// Step 5: the body's scaled-space colour and normal maps (Pool/ScaledLooks.cs, the textures the scaled body shows) give
// the colour far away where vertices are coarser than their texels and the ground map does not reach, and through the
// fade the ground turns into exactly what those maps show (colour, normal, no detail layers), and it draws our cloud
// layer (Pool/CloudLayerScaled.cs, a shell in scaled space only) as the scaled body shows it, so PQS and scaled space
// meet on one look.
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
        _PeriodM ("Wrap period (m)", Float) = 2048
        _MacroTex ("Large-scale mottle+height", 2D) = "gray" {}
        _MacroNrm ("Large-scale normal", 2D) = "bump" {}
        _MacroTileM ("Large-scale near tile (m)", Float) = 256
        _MacroMidTileM ("Large-scale middle tile (m)", Float) = 683
        _MacroFarTileM ("Large-scale far tile (m)", Float) = 2048
        _MacroContrast ("Large-scale contrast", Float) = 0.25
        _MacroGrain ("Large-scale relief", Float) = 1
        _FadeStartM ("Detail fade start (m)", Float) = 2500
        _FadeEndM ("Detail fade end (m)", Float) = 9000
        _MacroFade ("Large-scale layers fade with the detail (0 no, 1 as before step 1)", Float) = 0
        _FarTileM ("Far layer tile (m)", Float) = 5300
        _Far2TileM ("Second far layer tile (m)", Float) = 13900
        _FarContrast ("Far layers' contrast", Float) = 0.15
        _LayerFadeStartPx ("A large-scale layer fades out below this many pixels per tile", Float) = 48
        _LayerFadeEndPx ("... and is whole above this many", Float) = 192
        _PGMapOn ("Ground map on (GroundMapDriver sets it)", Float) = 0
        _PGMapBlend ("Texels over which a ground map level gives way to the next coarser one", Float) = 24
        _PGMapPixelFactor ("A ground map level is used once its texel is at least this share of a pixel", Float) = 0.5
        _FinesSlot ("Band slot of the map's fines (one-hot)", Vector) = (0, 0, 0, 0)
        _CrustSlot ("Band slot of the map's crust (one-hot)", Vector) = (0, 0, 0, 0)
        _FrostSlot ("Band slot of the map's frost (one-hot)", Vector) = (0, 0, 0, 0)
        _MaterialStrength ("How far the map's materials override the height bands", Float) = 1
        _StrataStrength ("How much of a wall's colour the strata table gives", Float) = 0.85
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
        _PGFarColour ("The scaled body's colour map (GroundMaterials sets it)", 2D) = "gray" {}
        _PGFarNormal ("The scaled body's normal map (GroundMaterials sets it)", 2D) = "bump" {}
        _PGFarOn ("Scaled maps set (GroundMaterials sets it)", Float) = 0
        _PGFarSize ("Colour map rows, normal map rows, half the circumference (m)", Vector) = (1, 1, 1, 0)
        _PGFarFromTexels ("Vertex colour gives way to the scaled colour from a pixel this share of its texel...", Float) = 0.08
        _PGFarFullTexels ("... and is gone at this share", Float) = 0.16
        _PGHandStart ("The ground starts turning into the scaled look at this fade-out amount...", Float) = 0
        _PGHandEnd ("... and has turned by this one", Float) = 0.5
        _PGDitherStart ("The dither starts at this fade-out amount (once the ground has turned into the scaled look)...", Float) = 0.5
        _PGDitherEnd ("... and has removed every pixel by this one", Float) = 1
        _PGFadeOverride ("Dev: the dither's amount 0-1 instead of KSP's fade (negative: KSP's)", Float) = -1
        _PGCloudTex ("Our cloud layer's map (GroundMaterials sets it)", 2D) = "black" {}
        _PGCloudOn ("Cloud layer set", Float) = 0
        _PGCloudColour ("Cloud colour, alpha = opacity", Color) = (1, 1, 1, 0)
        _PGCloudParams ("Deck shading depth, drift, fade, night-side brightness", Vector) = (0, 0, 0, 0.02)
        _PGCloudShell ("Shell height above the radius (m), map rows", Vector) = (0, 1, 0, 0)
        _PGCloudStrength ("How much of the cloud layer the ground draws (1: as scaled space)", Float) = 1
        _PGRim ("The scaled body's rim light: colour x blend, power in alpha (GroundMaterials sets it)", Vector) = (0, 0, 0, 1)
        _PGRimStrength ("How much of the rim light the ground draws in the hand-over (matched to scaled space in game)", Float) = 1.15
        _PGScaledFade ("How far the scaled body has faded in (its _Opacity; GroundMaterials sets it)", Float) = 0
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
        float _TileM, _Tile2M, _PeriodM, _MacroTileM, _MacroMidTileM, _MacroFarTileM, _MacroContrast, _MacroGrain;
        float _FadeStartM, _FadeEndM, _Contrast, _Grain, _Turns, _Mirror;
        float _MacroFade, _FarTileM, _Far2TileM, _FarContrast, _LayerFadeStartPx, _LayerFadeEndPx;
        float _PGMapOn, _PGMapBlend, _PGMapPixelFactor;
        float4 _FinesSlot, _CrustSlot, _FrostSlot;
        float _MaterialStrength, _StrataStrength;
        // The body's strata table (texture plan step 4): bed colours from the plain (u 0) to its highest mesa top (u 1).
        UNITY_DECLARE_TEX2D_NOSAMPLER(_PGStrataTex);
        float _PGStrataTop, _PGMapStrataScale;

        // The ground map (texture plan step 3, Pool/GroundMapDriver.cs): colour (strata height in alpha), normal (face-local
        // x in alpha, y in green) and material weights baked from the terrain field around the vessel, one array slice per
        // level, texel (i, j) of a level at (i mod size, j mod size). Globals, set every frame by the driver. One inline
        // bilinear, repeating sampler serves all three (the shader is near its sampler limit; a texture's own sampler would
        // vanish from passes that drop that texture, as the colour in passes that only need the normal).
        UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_PGMapColour);
        UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_PGMapNormal);
        UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_PGMapWeights);
        #if defined(SHADER_API_D3D11) || defined(SHADER_API_XBOXONE) || defined(UNITY_COMPILER_HLSLCC) || defined(SHADER_API_PSSL) || (defined(SHADER_TARGET_SURFACE_ANALYSIS) && !defined(SHADER_TARGET_SURFACE_ANALYSIS_MOJOSHADER))
        SamplerState sampler_linear_repeat;
        #endif
        float4 _PGMapFaceN, _PGMapFaceU, _PGMapFaceV;
        float4 _PGMapRect[8];   // per level: the texels it holds and may show, [x, z) x [y, w)
        float4 _PGMapLevel[8];  // per level: x texel size in face units, y fade-in 0-1
        float _PGMapSize, _PGMapLevels, _PGMapTexelM0;

        // Texture plan step 5: the body's scaled maps (GroundMaterials sets them from ScaledLooks), equirectangular as the
        // scaled mesh's UVs: u = atan2(x, z) / 2pi, v = 0.5 + asin(y) / pi; colour (gloss in alpha) and the normal packed
        // (255, y, y, x) in a frame of east and north. Read through the ground map's shared sampler (no new sampler).
        UNITY_DECLARE_TEX2D_NOSAMPLER(_PGFarColour);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_PGFarNormal);
        float _PGFarOn, _PGFarFromTexels, _PGFarFullTexels, _PGHandStart, _PGHandEnd, _PGDitherStart, _PGDitherEnd, _PGFadeOverride;
        float4 _PGFarSize;
        // Our cloud layer (step 5), as CloudLayerScaled's shell draws it: the map in the scaled layout (cover, or a deck's
        // shading), colour, x deck shading depth, y drift, z the fade it shows with, w night-side brightness.
        UNITY_DECLARE_TEX2D_NOSAMPLER(_PGCloudTex);
        float _PGCloudOn, _PGCloudStrength;
        float4 _PGCloudColour, _PGCloudParams, _PGCloudShell;
        // The scaled body's rim light (stock's RimAerial shader on the scaled body): colour x blend, power in w (step 5).
        float4 _PGRim;
        float _PGRimStrength, _PGScaledFade;

        // One scaled map at (u, v) for a pixel spanning `texels` of its texels: the shared sampler is bilinear on the nearest mip,
        // so the two mips around the wanted one are blended here (trilinear by hand, only where a pixel spans more than a texel).
        // v keeps half a texel of its mip off the poles: the sampler repeats, and v must not wrap to the other pole.
        #define PG_FAR_MIP(tex, u, v, rows, level) UNITY_SAMPLE_TEX2D_SAMPLER_LOD(tex, _linear_repeat, float2(u, clamp(v, exp2(level) * 0.5 / rows, 1 - exp2(level) * 0.5 / rows)), level)
        #define PG_FAR_SAMPLE(result, tex, u, v, rows, texels) \
            { \
                float lod_ = max(0, log2(max(texels, 1e-6))), l0_ = floor(lod_), t_ = lod_ - l0_; \
                result = PG_FAR_MIP(tex, u, v, rows, l0_); \
                [branch] if (t_ > 0.01) result = lerp(result, PG_FAR_MIP(tex, u, v, rows, l0_ + 1), t_); \
            }

        // The scaled maps at planet position p where a pixel covers fp metres: colour and normal (planet axes).
        void FarAt(float3 p, float fp, out float3 col, out float3 nrm)
        {
            float3 d = normalize(p);
            float u = atan2(d.x, d.z) * 0.15915494, v = 0.5 + asin(clamp(d.y, -1, 1)) * 0.31830989;
            float4 c, s;
            PG_FAR_SAMPLE(c, _PGFarColour, u, v, _PGFarSize.x, fp * _PGFarSize.x / _PGFarSize.z);
            PG_FAR_SAMPLE(s, _PGFarNormal, u, v, _PGFarSize.y, fp * _PGFarSize.y / _PGFarSize.z);
            col = c.rgb;
            // x along east (u), y along north (v), as Core's SurfaceTextures builds them.
            float2 xy = s.ag * 2 - 1;
            float3 east = float3(d.z, 0, -d.x);
            east = dot(east, east) > 1e-10 ? normalize(east) : float3(1, 0, 0);
            float3 north = cross(d, east);
            nrm = normalize(east * xy.x + north * xy.y + d * sqrt(saturate(1 - dot(xy, xy))));
        }

        // The ground map at planet position p (metres, planet axes) where a pixel covers fp metres: its colour, normal (planet
        // axes) and weights, from the finest level whose texel is not much smaller than the pixel (the arrays have no mips),
        // each level giving way to the next coarser one near its window's edge. Returns the map's share, 0 where no level is
        // ready (the vertex look stays there).
        float GroundMapAt(float3 p, float fp, out float4 col, out float3 nrm, out float4 wts)
        {
            col = 0;
            nrm = 0;
            wts = 0;
            float facing = dot(p, _PGMapFaceN.xyz);
            if (_PGMapOn < 0.5 || facing <= 0) return 0;
            float2 fuv = float2(dot(p, _PGMapFaceU.xyz), dot(p, _PGMapFaceV.xyz)) / facing;
            float kmin = max(0, ceil(log2(max(fp * _PGMapPixelFactor / _PGMapTexelM0, 1e-6))));
            float share = 0, left = 1;
            float3 nl = 0;
            [loop] for (int k = 0; k < 8; k++)
            {
                if (k >= _PGMapLevels || left <= 0.001) break;
                float4 lv = _PGMapLevel[k];
                if (k < kmin || lv.y <= 0) continue;
                float2 tc = fuv / lv.x;
                float4 r = _PGMapRect[k];
                // Texels inside the held rectangle, one kept free for the bilinear neighbour.
                float edge = min(min(tc.x - r.x, r.z - tc.x), min(tc.y - r.y, r.w - tc.y)) - 1;
                if (edge <= 0) continue;
                float e = saturate(edge / _PGMapBlend) * lv.y * left;
                float3 uvw = float3(tc / _PGMapSize, k);
                col += UNITY_SAMPLE_TEX2DARRAY_SAMPLER_LOD(_PGMapColour, _linear_repeat, uvw, 0) * e;
                float4 sn = UNITY_SAMPLE_TEX2DARRAY_SAMPLER_LOD(_PGMapNormal, _linear_repeat, uvw, 0);
                float2 xy = sn.ag * 2 - 1;
                nl += float3(xy, sqrt(saturate(1 - dot(xy, xy)))) * e;
                wts += UNITY_SAMPLE_TEX2DARRAY_SAMPLER_LOD(_PGMapWeights, _linear_repeat, uvw, 0) * e;
                share += e;
                left -= e;
            }
            if (share <= 0) return 0;
            col /= share;
            wts /= share;
            // Back to planet axes: the face's U made perpendicular to up, and up x that (as Core's GroundMap bakes it).
            float3 d = normalize(p);
            float3 tu = normalize(_PGMapFaceU.xyz - d * dot(_PGMapFaceU.xyz, d));
            float3 tv = cross(d, tu);
            nrm = normalize(tu * nl.x + tv * nl.y + d * nl.z);
            return share;
        }

        // How much of a large-scale layer of the given tile shows where a pixel covers fp metres: whole while a tile spans
        // many pixels, gone once it shrinks to a few (then its mottle is only pixel noise). Losing detail with distance,
        // never changing the pattern (the B5 rule); 0 and a tiny end give every layer always.
        float Keep(float tile, float fp)
        {
            return smoothstep(_LayerFadeStartPx, _LayerFadeEndPx, tile / fp);
        }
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
            float4 planet;   // xyz planet-relative position (metres, float, not wrapped), w slope
            float4 screenPos;
            float3 worldPos;
            float4 fogMix;   // rgb fog colour, a amount
        };

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.color = v.color;
            o.coords = v.texcoord3.yzw;
            // KSP's planet-relative UV mod: uv = (x, y), uv2 = (z, slope), the vertex's planet position as float.
            o.planet = float4(v.texcoord.xy, v.texcoord1.x, v.texcoord1.y);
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

        // A lattice point's random offset into the texture (0-1 tiles). The point (i, j) sits at u = i + j / 2, v = j * h;
        // it is wrapped to the period first (j by the rows per period, which moves u by rows / 2 whole cells, then i by
        // the cells per period), so two quads that see the same point by different whole periods agree and the seams
        // stay hidden.
        float2 LatticeOffset(float2 c, float cells, float rows, float salt)
        {
            float wraps = floor(c.y / rows);
            c.y -= rows * wraps;
            c.x += 0.5 * rows * wraps;
            c.x -= cells * floor(c.x / cells);
            float3 p3 = frac(float3(c.xyx) * float3(0.1031, 0.1030, 0.0973) + salt * 0.1371);
            p3 += dot(p3, p3.yzx + 33.33);
            return frac((p3.xx + p3.yz) * p3.zy);
        }

        // One projection plane's albedo-height and normal slope, texture-bombed (owner, 2026-12-05: the fine detail
        // repeated every few metres). The plane (g, in tiles) is covered by a lattice of near-equilateral triangles whose
        // rows are an even number per period (so the lattice repeats exactly once a period); each lattice point takes the
        // texture at its own random offset, and the three corners around a point blend by squared barycentric weights
        // with the variance kept (the albedo is centred on 0.5, the slopes on 0), so the pattern never repeats and keeps
        // its contrast. A square lattice left a faint diamond grid (TerrainPreview --ground-zoom). Explicit gradients:
        // offsets jump between triangles, so implicit mip selection would draw seams, and the caller branches.
        void Bombed(sampler2D tex, sampler2D nrm, float2 g, float2 gx, float2 gy, float cells, float salt, out float4 ah, out float2 sl)
        {
            float rows = 2 * round(cells * 0.57735027), h = cells / rows;
            float lv = g.y / h;
            float2 l = float2(g.x - 0.5 * lv, lv);
            float2 c = floor(l), f = l - c;
            float2 c1 = c + (f.y > f.x ? float2(0, 1) : float2(1, 0));
            float3 b = float3(1 - max(f.x, f.y), abs(f.x - f.y), min(f.x, f.y));
            b *= b;
            b /= max(b.x + b.y + b.z, 1e-5);
            float norm = rsqrt(max(dot(b, b), 1e-4));
            float2 u0 = Orient(g + LatticeOffset(c, cells, rows, salt));
            float2 u1 = Orient(g + LatticeOffset(c1, cells, rows, salt));
            float2 u2 = Orient(g + LatticeOffset(c + 1, cells, rows, salt));
            float2 dx = Orient(gx), dy = Orient(gy);
            ah = 0.5 + ((tex2Dgrad(tex, u0, dx, dy) - 0.5) * b.x + (tex2Dgrad(tex, u1, dx, dy) - 0.5) * b.y + (tex2Dgrad(tex, u2, dx, dy) - 0.5) * b.z) * norm;
            // DXT5nm: x in alpha, y in green.
            float2 s = (tex2Dgrad(nrm, u0, dx, dy).ag * 2 - 1) * b.x + (tex2Dgrad(nrm, u1, dx, dy).ag * 2 - 1) * b.y + (tex2Dgrad(nrm, u2, dx, dy).ag * 2 - 1) * b.z;
            sl = OrientBack(s * norm);
        }

        // Bombed's albedo-height alone, for the large-scale texture's middle layer.
        float4 BombedAlbedo(float2 g, float2 gx, float2 gy, float cells, float salt)
        {
            float rows = 2 * round(cells * 0.57735027), h = cells / rows;
            float lv = g.y / h;
            float2 l = float2(g.x - 0.5 * lv, lv);
            float2 c = floor(l), f = l - c;
            float2 c1 = c + (f.y > f.x ? float2(0, 1) : float2(1, 0));
            float3 b = float3(1 - max(f.x, f.y), abs(f.x - f.y), min(f.x, f.y));
            b *= b;
            b /= max(b.x + b.y + b.z, 1e-5);
            float norm = rsqrt(max(dot(b, b), 1e-4));
            float2 dx = Orient(gx), dy = Orient(gy);
            return 0.5 + ((tex2Dgrad(_MacroTex, Orient(g + LatticeOffset(c, cells, rows, salt)), dx, dy) - 0.5) * b.x +
                          (tex2Dgrad(_MacroTex, Orient(g + LatticeOffset(c1, cells, rows, salt)), dx, dy) - 0.5) * b.y +
                          (tex2Dgrad(_MacroTex, Orient(g + LatticeOffset(c + 1, cells, rows, salt)), dx, dy) - 0.5) * b.z) * norm;
        }

        // One family at one tiling: albedo-height (rgb, a) and the normal offset in planet axes, over the projection
        // planes the geometry normal faces (weights sharpen toward the dominant one; planes it hardly faces are skipped).
        // dpx, dpy: the planet coordinate's screen derivatives, taken by the caller outside any branch.
        void Family(sampler2D tex, sampler2D nrm, float3 p, float3 n, float tile, float cells, float salt, float3 dpx, float3 dpy,
                    out float4 ah, out float3 nOut)
        {
            float3 w = saturate(pow(abs(n), 4.0) - 0.02);
            w /= max(w.x + w.y + w.z, 1e-5);
            ah = 0;
            nOut = 0;
            float4 a;
            float2 sl;
            float inv = 1 / tile;
            // Each plane's slope as an offset in planet axes, added to the geometry normal (whiteout-style).
            [branch] if (w.x > 0)
            {
                Bombed(tex, nrm, p.zy * inv, dpx.zy * inv, dpy.zy * inv, cells, salt, a, sl);
                ah += a * w.x;
                nOut += float3(0, sl.y, sl.x) * w.x;   // plane x: u = z, v = y
            }
            [branch] if (w.y > 0)
            {
                Bombed(tex, nrm, p.xz * inv, dpx.xz * inv, dpy.xz * inv, cells, salt + 1, a, sl);
                ah += a * w.y;
                nOut += float3(sl.x, 0, sl.y) * w.y;   // plane y: u = x, v = z
            }
            [branch] if (w.z > 0)
            {
                Bombed(tex, nrm, p.xy * inv, dpx.xy * inv, dpy.xy * inv, cells, salt + 2, a, sl);
                ah += a * w.z;
                nOut += float3(sl.x, sl.y, 0) * w.z;   // plane z: u = x, v = y
            }
        }

        // A large-scale layer's albedo-height alone (no normal), over the planes the normal faces like Family; bombed when
        // the layer has more than one cell per period.
        float4 MacroAlbedo(float3 p, float3 n, float tile, float3 dpx, float3 dpy)
        {
            float3 w = saturate(pow(abs(n), 4.0) - 0.02);
            w /= max(w.x + w.y + w.z, 1e-5);
            float inv = 1 / tile, cells = round(_PeriodM / tile);
            float4 a = 0;
            [branch] if (w.x > 0) a += (cells > 1.5 ? BombedAlbedo(p.zy * inv, dpx.zy * inv, dpy.zy * inv, cells, 11) : tex2Dgrad(_MacroTex, Orient(p.zy * inv), Orient(dpx.zy * inv), Orient(dpy.zy * inv))) * w.x;
            [branch] if (w.y > 0) a += (cells > 1.5 ? BombedAlbedo(p.xz * inv, dpx.xz * inv, dpy.xz * inv, cells, 12) : tex2Dgrad(_MacroTex, Orient(p.xz * inv), Orient(dpx.xz * inv), Orient(dpy.xz * inv))) * w.y;
            [branch] if (w.z > 0) a += (cells > 1.5 ? BombedAlbedo(p.xy * inv, dpx.xy * inv, dpy.xy * inv, cells, 13) : tex2Dgrad(_MacroTex, Orient(p.xy * inv), Orient(dpx.xy * inv), Orient(dpy.xy * inv))) * w.z;
            return a;
        }

        // A far layer (texture plan step 1): the large-scale texture's albedo at kilometres per tile, on the planet-relative
        // coordinate. That coordinate is not wrapped (a tile this size cannot divide the period), and its float steps of
        // 6-25 cm do not show at this size; it is continuous across quads, so there are no seams. Over the planes the
        // normal faces, like the other layers; mips do the filtering.
        float3 FarAlbedo(float3 p, float3 n, float tile, float3 dpx, float3 dpy)
        {
            float3 w = saturate(pow(abs(n), 4.0) - 0.02);
            w /= max(w.x + w.y + w.z, 1e-5);
            float inv = 1 / tile;
            float3 a = 0;
            [branch] if (w.x > 0) a += tex2Dgrad(_MacroTex, p.zy * inv, dpx.zy * inv, dpy.zy * inv).rgb * w.x;
            [branch] if (w.y > 0) a += tex2Dgrad(_MacroTex, p.xz * inv, dpx.xz * inv, dpy.xz * inv).rgb * w.y;
            [branch] if (w.z > 0) a += tex2Dgrad(_MacroTex, p.xy * inv, dpx.xy * inv, dpy.xy * inv).rgb * w.z;
            return a;
        }

        void surf(Input IN, inout SurfaceOutput o)
        {
            float2 px = IN.screenPos.xy / max(IN.screenPos.w, 1e-6) * _ScreenParams.xy;
            // KSP's fade-out amount (0 near the ground, 1 once scaled space has taken over). Step 5 splits that range: over its
            // first half the ground, still opaque, turns into the scaled look (hand, below); over the second it dithers away
            // between two pictures that are the same, so the dither cannot show. Before step 5 the dither ran over all of it.
            // The dev override sets the dither alone, so a shot of the ground alone (0) or of scaled space alone (1) still
            // shows the ground's hand-over at that height.
            // Without the scaled maps (not built yet, or switched off) the ground cannot turn, and dithers over the whole range.
            float fadeOut = _PlanetOpacity;
            float d0 = _PGFarOn > 0.5 ? _PGDitherStart : 0, d1 = _PGFarOn > 0.5 ? _PGDitherEnd : 1;
            clip(Bayer(px) - (_PGFadeOverride >= 0 ? _PGFadeOverride : saturate((fadeOut - d0) / max(d1 - d0, 1e-4))));

            float3 n = normalize(IN.objN);
            // Screen derivatives of the planet coordinate, here in uniform control flow (the samplers below branch).
            float3 dpx = ddx(IN.coords), dpy = ddy(IN.coords);
            float3 ppx = ddx(IN.planet.xyz), ppy = ddy(IN.planet.xyz);
            float dist = distance(IN.worldPos, _WorldSpaceCameraPos);
            float detail = 1 - saturate((dist - _FadeStartM) / max(_FadeEndM - _FadeStartM, 1));
            // Texture plan step 1: only the fine families fade (their mips are near neutral by then anyway); the large-scale
            // layers stay at every distance, so the ground keeps its tone variation from 10 to 50 km. _MacroFade 1 gives
            // back the fade of before.
            float macroFade = lerp(1, detail, saturate(_MacroFade));
            float fp = max(max(length(ppx), length(ppy)), 1e-3); // metres per pixel on the ground

            // Texture plan step 3: the ground map's colour and normal replace the vertex ones where it is ready; the geometry
            // normal stays only for the tangent frame.
            float4 mapCol;
            float3 mapN;
            float4 mapW;
            float mapShare = GroundMapAt(IN.planet.xyz, fp, mapCol, mapN, mapW);

            // Step 5: the scaled maps. foot: where the vertices are coarser than the colour map's texels (a pixel at least
            // _PGFarFromTexels of a texel; vertices are 6-17 pixels apart), its filtered colour replaces their point-sampled
            // one; the ground map, where it is ready, still wins. hand: through KSP's fade the ground becomes the scaled look.
            float foot = 0, hand = 0;
            float3 farCol = 0, farN = n;
            [branch] if (_PGFarOn > 0.5)
            {
                // Where the ground map covers the pixel the vertex colour does not show, so foot needs no fetch there.
                foot = smoothstep(_PGFarFromTexels, _PGFarFullTexels, fp * _PGFarSize.x / _PGFarSize.z) * step(mapShare, 0.999);
                hand = smoothstep(_PGHandStart, max(_PGHandEnd, _PGHandStart + 1e-4), fadeOut);
                [branch] if (foot + hand > 0) FarAt(IN.planet.xyz, fp, farCol, farN);
            }
            float3 baseCol = lerp(lerp(IN.color.rgb, farCol, foot), mapCol.rgb, mapShare);
            float3 geo = n;
            n = normalize(lerp(n, mapN, mapShare));
            float steep = lerp(IN.planet.w, 1 - dot(normalize(IN.planet.xyz), n), mapShare);

            // Large-scale layers, fixed in the world: near (patches of tens of metres, with relief), middle and far, the
            // last two on permuted axes (coordinates and normal alike: the period is the same on every axis, so the seams
            // stay hidden) so no two patterns line up.
            float4 mNear;
            float3 mnNear;
            Family(_MacroTex, _MacroNrm, IN.coords, n, _MacroTileM, round(_PeriodM / _MacroTileM), 7, dpx, dpy, mNear, mnNear);
            float4 mMid = MacroAlbedo(IN.coords.zxy, n.zxy, _MacroMidTileM, dpx.zxy, dpy.zxy);
            float4 mFar = MacroAlbedo(IN.coords.yzx, n.yzx, _MacroFarTileM, dpx.yzx, dpy.yzx);
            // The weight between the two detail tilings wanders with the near layer's height (0.5 where the texture is
            // missing), so stretches of ground differ in grain instead of one pattern repeating every couple of metres.
            float kf = saturate(0.5 + (mNear.a - 0.5) * 2.5);
            float t0 = _TileM, t1 = _Tile2M;
            float c0 = round(_PeriodM / t0), c1 = round(_PeriodM / t1);

            // Band and slope weights from the vertex height band and the slope.
            float band = IN.color.a;
            float wLow = 1 - smoothstep(_BandLowEnd - _BandBlend, _BandLowEnd + _BandBlend, band);
            float wHigh = smoothstep(_BandHighStart - _BandBlend, _BandHighStart + _BandBlend, band);
            float wMid = saturate(1 - wLow - wHigh);
            // Texture plan step 4: the map's materials move their share to their families: rock to the steep family,
            // fines, crust and frost to the band slots the body's look names, whatever the height band says.
            float4 mw = mapW * mapShare;
            float wSteep = max(smoothstep(_SteepStart, _SteepEnd, steep), mw.x * _MaterialStrength);
            float4 bandW = float4(wLow, wMid, wHigh, 0);
            float4 matW = _FinesSlot * mw.y + _CrustSlot * mw.z + _FrostSlot * mw.w;
            float matSum = matW.x + matW.y + matW.z;
            bandW = lerp(bandW, matW / max(matSum, 1e-4), saturate(matSum) * _MaterialStrength);
            float4 w = bandW * (1 - wSteep);
            w.w = wSteep;

            // Strata (step 4): on the walls the bed colour comes from the body's table by the map's strata height, so the
            // beds stay crisp lines at every distance (owner, 2026-12-06). The table's mip follows how many metres of height
            // a pixel spans (about a pixel's width on a wall).
            [branch] if (_PGStrataTop > 0 && mw.x > 0.01)
            {
                float strataM = mapCol.a * _PGMapStrataScale;
                float lod = log2(max(fp * 256 / _PGStrataTop, 1));
                float2 suv = float2(clamp(strataM / _PGStrataTop, 0.5 / 256, 1 - 0.5 / 256), 0.5);
                float3 bed = UNITY_SAMPLE_TEX2D_SAMPLER_LOD(_PGStrataTex, _linear_repeat, suv, lod).rgb;
                // Only inside mesa fields (strata height 0 elsewhere: canyon walls and slopes keep their own colour).
                baseCol = lerp(baseCol, bed, saturate(mw.x * 1.5) * saturate(strataM * 0.2) * _StrataStrength);
            }
            // The hand-over (step 5): toward the scaled colour and normal, the detail and large-scale layers fading with it.
            baseCol = lerp(baseCol, farCol, hand);
            n = normalize(lerp(n, farN, hand));
            float keep = 1 - hand;

            float4 ah[4];
            float3 nd[4];
            [unroll] for (int i = 0; i < 4; i++) { ah[i] = float4(0.5, 0.5, 0.5, 0.5); nd[i] = 0; }
            float4 a0, a1;
            float3 n0, n1;
            if (w.x > 0.001) { Family(_LowTex, _LowNrm, IN.coords, n, t0, c0, 0, dpx, dpy, a0, n0); Family(_LowTex, _LowNrm, IN.coords, n, t1, c1, 3, dpx, dpy, a1, n1); ah[0] = lerp(a0, a1, kf); nd[0] = lerp(n0, n1, kf); }
            if (w.y > 0.001) { Family(_MidTex, _MidNrm, IN.coords, n, t0, c0, 0, dpx, dpy, a0, n0); Family(_MidTex, _MidNrm, IN.coords, n, t1, c1, 3, dpx, dpy, a1, n1); ah[1] = lerp(a0, a1, kf); nd[1] = lerp(n0, n1, kf); }
            if (w.z > 0.001) { Family(_HighTex, _HighNrm, IN.coords, n, t0, c0, 0, dpx, dpy, a0, n0); Family(_HighTex, _HighNrm, IN.coords, n, t1, c1, 3, dpx, dpy, a1, n1); ah[2] = lerp(a0, a1, kf); nd[2] = lerp(n0, n1, kf); }
            if (w.w > 0.001) { Family(_SteepTex, _SteepNrm, IN.coords, n, t0, c0, 0, dpx, dpy, a0, n0); Family(_SteepTex, _SteepNrm, IN.coords, n, t1, c1, 3, dpx, dpy, a1, n1); ah[3] = lerp(a0, a1, kf); nd[3] = lerp(n0, n1, kf); }

            // Height blending: each family's height lifts its weight; the highest wins near the borders.
            float4 hb = w + float4(ah[0].a, ah[1].a, ah[2].a, ah[3].a) * _HeightBlend;
            float top = max(max(hb.x, hb.y), max(hb.z, hb.w)) - _HeightBlend;
            float4 hw = max(hb - top, 0) * step(0.001, w);
            hw /= max(hw.x + hw.y + hw.z + hw.w, 1e-5);

            // Step 5: our cloud layer over the ground, as scaled space draws it (alpha-blended, lit by itself), where the view
            // ray meets its shell; it comes in with the scaled body's own fade, so it never pops in through the dither.
            float cloudA = 0;
            float3 cloudCol = 0;
            [branch] if (_PGCloudOn > 0.5 && _PGCloudParams.z * _PGCloudStrength > 0.001)
            {
                float3 p = IN.planet.xyz;
                float3 dir = normalize(mul((float3x3)unity_WorldToObject, _WorldSpaceCameraPos - IN.worldPos));
                float rs = _PGFarSize.z * 0.31830989 + _PGCloudShell.x;
                float b = dot(p, dir), c = dot(p, p) - rs * rs;
                float3 d = normalize(p + dir * max(-c / max(b + sqrt(max(b * b - c, 0)), 1e-3), 0));
                float u = atan2(d.x, d.z) * 0.15915494 + _PGCloudParams.y, v = 0.5 + asin(clamp(d.y, -1, 1)) * 0.31830989;
                float4 cs;
                PG_FAR_SAMPLE(cs, _PGCloudTex, u, v, _PGCloudShell.y, fp * _PGCloudShell.y / _PGFarSize.z);
                float3 upW = normalize(mul((float3x3)unity_ObjectToWorld, d));
                float lit = saturate((dot(upW, normalize(_WorldSpaceLightPos0.xyz)) + 0.12) / 1.12);
                cloudCol = _PGCloudColour.rgb * (1 - _PGCloudParams.x * (1 - cs.r)) * (_PGCloudParams.w + (1 - _PGCloudParams.w) * lit);
                float limb = 1 + 0.35 * pow(1 - saturate(dot(upW, normalize(_WorldSpaceCameraPos - IN.worldPos))), 3);
                cloudA = (_PGCloudParams.x > 0 ? 1 : saturate(cs.r * limb)) * _PGCloudColour.a * saturate(_PGCloudParams.z) * _PGCloudStrength;
            }

            float3 albedo = ah[0].rgb * hw.x + ah[1].rgb * hw.y + ah[2].rgb * hw.z + ah[3].rgb * hw.w;
            float3 offset = nd[0] * hw.x + nd[1] * hw.y + nd[2] * hw.z + nd[3] * hw.w;

            // Albedo around neutral 0.5 multiplies the palette; contrast scales the departure; fades out far away. The
            // large-scale layers (each mean 0.5) multiply it in turn.
            float3 mult = 1 + (albedo / 0.5 - 1) * _Contrast * detail * keep;
            float kNear = Keep(_MacroTileM, fp);
            float3 macro = 1 + ((mNear.rgb - 0.5) * 0.65 * kNear + (mMid.rgb - 0.5) * 0.9 * Keep(_MacroMidTileM, fp) +
                                (mFar.rgb - 0.5) * 0.6 * Keep(_MacroFarTileM, fp)) * 2 * _MacroContrast * macroFade * keep;
            // Two far layers (about 5 and 14 km, axes permuted, neither a multiple of the other) vary the tone over tens of
            // kilometres, where the wrapped layers would repeat every period.
            float3 far = (FarAlbedo(IN.planet.xyz, n, _FarTileM, ppx, ppy) - 0.5) * 0.7 * Keep(_FarTileM, fp) +
                         (FarAlbedo(IN.planet.yzx, n.yzx, _Far2TileM, ppx.yzx, ppy.yzx) - 0.5) * 0.9 * Keep(_Far2TileM, fp);
            macro *= 1 + far * 2 * _FarContrast * keep;
            o.Albedo = saturate(baseCol * mult * macro) * (1 - cloudA);
            o.Emission = cloudCol * cloudA;
            // The scaled body's rim light over the ground as it turns into the scaled look (step 5): stronger toward the limb,
            // by the material's power and blend in the sky colour, fading past the terminator as our ramp does (sky colour at
            // u = 0 to black at 0.6, read here by the sun's angle), with the scaled body's own fade, under the clouds. The
            // stock shader's exact rim is not known (compiled only); this form and the strength were matched to it in game on
            // the desert mesa world near noon (texture plan step 5; the night side is not checked).
            [branch] if (hand * _PGRimStrength * _PGScaledFade > 0.001 && _PGRim.w > 0)
            {
                float3 nW = normalize(mul((float3x3)unity_ObjectToWorld, n));
                float rimX = 1 - saturate(dot(nW, normalize(_WorldSpaceCameraPos - IN.worldPos)));
                float ramp = saturate(1 - (0.5 - 0.5 * dot(nW, normalize(_WorldSpaceLightPos0.xyz))) / 0.6);
                o.Emission += _PGRim.rgb * ramp * pow(rimX, _PGRim.w) * hand * _PGRimStrength * saturate(_PGScaledFade) * (1 - cloudA);
            }

            // Normal: perturb the planet-axes normal, then express it in the tangent frame the vertex stage built.
            float3 pn = normalize(n + (offset * _Grain * detail + mnNear * _MacroGrain * macroFade * kNear) * keep);
            float3 t = normalize(IN.objT - geo * dot(IN.objT, geo));
            float3 b = cross(geo, t);
            o.Normal = normalize(float3(dot(pn, t), dot(pn, b), dot(pn, geo)));
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
