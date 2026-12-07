// Rock fields (looks phase B5 step 7). Our own code, MIT.
// Instanced rocks drawn around the camera by PGRockMod, from fist-sized cobbles to 3 m boulders.
// Per instance: _Tint (rgb the rock's colour: the ground palette under it times its own brightness; a that brightness,
// so rgb / a is the ground colour) and _Fade (x, y: the distances in metres over which the rock dithers out; z its size in
// metres; w a random number per rock). Per draw: _PGCamPos, the main camera's world position (the shadow passes need
// it: there _WorldSpaceCameraPos is not the main camera's).
// Surface detail: the slot's ground textures, the same albedo-height (mean 0.5, multiplying the colour around neutral)
// and DXT5nm normal maps as ProceduralGalaxies/TerrainPQS. _RockTex/_RockNrm (a rock family) are sampled triplanar in
// object space, tiled at _RockTileM × sqrt(size) metres, so a 3 m boulder and a 20 cm cobble both carry rock-sized
// detail and every rock is offset into the texture by its own random number. _DustTex (the ground's family) covers the
// upward faces and the last few centimetres above the ground, so rocks sit in the ground instead of on it.
// The mesh's vertex colour r is a baked brightness (darker low down and in hollows), stored × 200/255.
// Lambert, casts and receives shadows; the plugin decides per class whether a draw casts.
Shader "ProceduralGalaxies/Rocks"
{
    Properties
    {
        _RockTex ("Rock albedo+height", 2D) = "gray" {}
        _RockNrm ("Rock normal (DXT5nm)", 2D) = "bump" {}
        _DustTex ("Ground albedo+height", 2D) = "gray" {}
        _RockTileM ("Rock detail tile at 1 m size (m)", Float) = 1.2
        _GroundTileM ("Ground detail tile (m)", Float) = 2
        _Contrast ("Albedo contrast", Float) = 1
        _Grain ("Normal strength", Float) = 1
        _DustCover ("Dust on upward faces (0-1)", Float) = 0.55
        _BaseBlendM ("Ground blend above the base (m)", Float) = 0.05
        _PGCamPos ("Main camera position (world)", Vector) = (0, 0, 0, 0)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        CGPROGRAM
        #pragma surface surf Lambert vertex:vert addshadow fullforwardshadows
        #pragma multi_compile_instancing
        #pragma target 4.0

        sampler2D _RockTex, _RockNrm, _DustTex;
        float _RockTileM, _GroundTileM, _Contrast, _Grain, _DustCover, _BaseBlendM;
        float4 _PGCamPos;

        UNITY_INSTANCING_BUFFER_START(Props)
            UNITY_DEFINE_INSTANCED_PROP(float4, _Tint)
            UNITY_DEFINE_INSTANCED_PROP(float4, _Fade)
        UNITY_INSTANCING_BUFFER_END(Props)

        struct Input
        {
            float4 color : COLOR;
            float4 rockP;    // xyz rock texture coordinate (object space, scaled and offset per rock); w metres above the ground
            float3 objN;     // geometry normal, object space
            float3 objT;     // the tangent the vertex stage built
            float2 groundUV; // ground texture coordinate (metres over the ground tile)
            float4 screenPos;
            float3 worldPos;
        };

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.color = v.color;
            // M1-VERIFY: the generated vertex stage sets up the instance ID before calling this, so the instanced _Fade and
            // unity_ObjectToWorld are this rock's (if not, every rock gets the first one's size and texture offset).
            float4 fade = UNITY_ACCESS_INSTANCED_PROP(Props, _Fade);
            float size = max(fade.z, 0.02);
            float3 n = normalize(v.normal);
            // Rock meshes carry no tangents. This field (the pull-back of a plane's x axis through a stereographic
            // projection from the bottom pole) is smooth everywhere except straight down, which is buried: a cross product
            // with a fixed axis would turn over on the visible tops.
            float3 t = float3((1 + n.y) - n.x * n.x, -n.x * (1 + n.y), -n.x * n.z);
            t = dot(t, t) > 1e-8 ? normalize(t) : float3(1, 0, 0);
            v.tangent = float4(t, 1);
            o.objN = n;
            o.objT = t;
            // Metres in the rock's frame are the object position times the scale; the rock tile grows as sqrt(size).
            float3 seed = frac(fade.w * float3(1.0, 7.13, 3.71)) * 16;
            o.rockP.xyz = v.vertex.xyz * (sqrt(size) / max(_RockTileM, 0.01)) + seed;
            float up = length(float3(unity_ObjectToWorld._m01, unity_ObjectToWorld._m11, unity_ObjectToWorld._m21));
            o.rockP.w = v.vertex.y * up;
            o.groundUV = v.vertex.xz * (size / max(_GroundTileM, 0.01)) + seed.xy;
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
            // Dithered out between the rock's fade distances, from the main camera (so its shadow goes with it).
            float4 fade = UNITY_ACCESS_INSTANCED_PROP(Props, _Fade);
            float dist = distance(IN.worldPos, _PGCamPos.xyz);
            float gone = saturate((dist - fade.x) / max(fade.y - fade.x, 0.5));
            float2 px = IN.screenPos.xy / max(IN.screenPos.w, 1e-6) * _ScreenParams.xy;
            clip(Bayer(px) - gone - 0.001);

            float4 tint = UNITY_ACCESS_INSTANCED_PROP(Props, _Tint);
            float3 n = normalize(IN.objN);

            // Rock faces: triplanar in object space, weights sharpened toward the dominant axis.
            float3 w = pow(abs(n), 4.0);
            w /= max(w.x + w.y + w.z, 1e-5);
            float3 p = IN.rockP.xyz;
            float4 ah = tex2D(_RockTex, p.zy) * w.x + tex2D(_RockTex, p.xz) * w.y + tex2D(_RockTex, p.xy) * w.z;
            // DXT5nm: x in alpha, y in green. Each plane's slope as an offset in object axes (as TerrainPQS does); the
            // offset does not depend on which side of the axis the face looks.
            float2 nx = tex2D(_RockNrm, p.zy).ag * 2 - 1;
            float2 ny = tex2D(_RockNrm, p.xz).ag * 2 - 1;
            float2 nz = tex2D(_RockNrm, p.xy).ag * 2 - 1;
            float3 offset = float3(0, nx.y, nx.x) * w.x + float3(ny.x, 0, ny.y) * w.y + float3(nz.x, nz.y, 0) * w.z;

            // Ground dust on upward faces and at the foot, settling first into the texture's low spots.
            float top = saturate((n.y - 0.55) * 3.0) * _DustCover;
            float foot = 1 - saturate(IN.rockP.w / max(_BaseBlendM, 0.001));
            float dust = saturate(max(top, foot));
            dust = saturate(dust * (1.0 + (0.5 - ah.a) * 1.2));

            float shade = saturate(IN.color.r * 1.275); // the plugin stores brightness × 200/255
            float3 rock = tint.rgb * (1 + (ah.rgb / 0.5 - 1) * _Contrast) * shade;
            float3 ground = tint.rgb / max(tint.a, 0.05);
            float3 dustMult = 1 + (tex2D(_DustTex, IN.groundUV).rgb / 0.5 - 1) * _Contrast;
            o.Albedo = saturate(lerp(rock, ground * dustMult, dust));

            // Normal: perturb the object normal (less under dust), then express it in the tangent frame the vertex stage built.
            float3 pn = normalize(n + offset * _Grain * (1 - 0.6 * dust));
            float3 tt = IN.objT - n * dot(IN.objT, n);
            float3 t = dot(tt, tt) > 1e-8 ? normalize(tt) : float3(1, 0, 0);
            float3 b = cross(n, t);
            o.Normal = normalize(float3(dot(pn, t), dot(pn, b), dot(pn, n)));
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack Off
}
