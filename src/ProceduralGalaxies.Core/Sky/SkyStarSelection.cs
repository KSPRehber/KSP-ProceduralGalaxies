using System;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.Sky
{
    /// <summary>A star picked in the sky: its place in the packed mesh, its VBID and how far the click was from it.</summary>
    public readonly struct SkyStarPick
    {
        public SkyStarPick(int star, Vbid? id, double angleRad)
        {
            Star = star;
            Id = id;
            AngleRad = angleRad;
        }

        /// <summary>Packed star index in <see cref="SkyStarMesh"/>; −1 when nothing was picked.</summary>
        public int Star { get; }
        public Vbid? Id { get; }
        public double AngleRad { get; }
        public bool Found => Star >= 0;

        public static SkyStarPick None => new SkyStarPick(-1, null, double.PositiveInfinity);
    }

    /// <summary>
    /// Sky picking (docs/p5-plan.md decision 5, research 18 §4.4): from a pick on the packed stars back to the star's VBID.
    /// Pure functions; the pickers they read are immutable, so any thread may call them.
    /// </summary>
    public static class SkyStarSelection
    {
        /// <summary>
        /// The VBID of a pick made with <see cref="SkyStarMesh.CreatePicker"/> (its indices are packed stars); null when
        /// nothing was within the threshold.
        /// </summary>
        public static Vbid? IdOf(SkyStarMesh stars, PickResult pick)
        {
            if (stars == null) throw new ArgumentNullException(nameof(stars));
            return pick.Found && pick.Index < stars.StarCount ? stars.Ids[pick.Index] : null;
        }

        /// <summary>
        /// The VBID of a pick made with <c>AngularPicker.Build(list.Stars)</c> on the list the mesh was packed from (its
        /// indices are list positions). Null when nothing was picked or the star is not drawn (too faint, or hidden by
        /// dust), so a click never selects what the player cannot see.
        /// </summary>
        public static Vbid? IdOfListPick(SkyStarMesh stars, PickResult pick)
        {
            if (stars == null) throw new ArgumentNullException(nameof(stars));
            if (!pick.Found) return null;
            int k = PackedIndexOf(stars, pick.Index);
            return k >= 0 ? stars.Ids[k] : null;
        }

        /// <summary>The packed index of the star at <paramref name="sourceIndex"/> in the visible-star list, or −1 if it is not drawn.</summary>
        public static int PackedIndexOf(SkyStarMesh stars, int sourceIndex)
        {
            if (stars == null) throw new ArgumentNullException(nameof(stars));
            int k = Array.BinarySearch(stars.SourceIndices, sourceIndex);
            return k >= 0 ? k : -1;
        }

        /// <summary>
        /// Picks the brightest drawn star within <paramref name="thresholdPx"/> pixels of a click ray given in the sky
        /// object's local (cube) axes: <c>Inverse(sky.rotation) · ray.direction</c>.
        /// </summary>
        public static SkyStarPick Pick(SkyStarMesh stars, AngularPicker picker, Double3 cubeRay, double verticalFovRad,
            int screenHeightPx, double thresholdPx = 8)
        {
            if (stars == null) throw new ArgumentNullException(nameof(stars));
            if (picker == null) throw new ArgumentNullException(nameof(picker));
            if (picker.Count != stars.StarCount) throw new ArgumentException("The picker was not built from these stars.", nameof(picker));
            PickResult r = picker.Pick(cubeRay, verticalFovRad, screenHeightPx, thresholdPx);
            return r.Found ? new SkyStarPick(r.Index, stars.Ids[r.Index], r.AngleRad) : SkyStarPick.None;
        }

        /// <summary>A galactic direction in the cube's local axes (what the meshes store).</summary>
        public static Double3 GalacticToCube(Double3 galactic, SkyRotation rotation) => SkyFrame.ToCube(rotation.Apply(galactic));

        /// <summary>A cube-local direction (a click ray) back in galactic axes, for <c>AngularPicker</c>s built from galactic lists.</summary>
        public static Double3 CubeToGalactic(Double3 cube, SkyRotation rotation) =>
            SkyFrame.SystemToGalactic(SkyFrame.ToCube(cube), rotation); // the swizzle is its own inverse
    }
}
