using System;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.Flight
{
    /// <summary>What <see cref="SoiFrame"/> reads of a body tree (the plugin adapts KSP's bodies to it).</summary>
    public interface ISoiTree<TBody> where TBody : class
    {
        /// <summary>The body's parent; null, or the body itself, at the top of the tree.</summary>
        TBody? Parent(TBody body);

        int ChildCount(TBody body);

        TBody? Child(TBody body, int index);

        /// <summary>The body's position relative to its parent, metres, in one frame shared by every body and the ship.</summary>
        Double3 OffsetFromParentM(TBody body);

        double SphereOfInfluenceM(TBody body);
    }

    /// <summary>
    /// The body a ship is in the sphere of influence of, decided the way stock KSP decides it (from the top of the tree down,
    /// into the first child whose sphere holds the ship, strictly inside), but from positions relative to the bodies instead of
    /// world positions (docs/multi-galaxy-plan.md MG12; STATUS R22). Stock compares world positions; with the root far from a
    /// system those carry the root's double step (65-262 km at 1.5e21 m), so an orbiter near the edge of a small sphere was
    /// seen outside it (or inside a moon's) and its orbit rewritten. Here the ship's place relative to each body on its way
    /// is the sum of the orbits' own relative positions, so the test is exact at any distance from the root; where world
    /// positions are fine it gives stock's answer.
    /// <para>Cost: the walk goes up the ship's chain once per level it descends (a few vector additions) and checks each
    /// visited body's children as stock does; no allocation.</para>
    /// </summary>
    public static class SoiFrame
    {
        /// <summary>Deeper trees than this are taken as broken (a loop) and left to the caller.</summary>
        public const int MaxDepth = 64;

        /// <summary>
        /// The body whose sphere holds a ship at <paramref name="positionM"/> relative to <paramref name="reference"/> (its
        /// orbit's body), searched from <paramref name="top"/> down. Null when <paramref name="reference"/> is not under
        /// <paramref name="top"/>: the caller falls back to its own test.
        /// </summary>
        public static TBody? MainBody<TBody, TTree>(TTree tree, TBody top, TBody reference, Double3 positionM)
            where TBody : class where TTree : ISoiTree<TBody>
        {
            if (tree == null) throw new ArgumentNullException(nameof(tree));
            if (top == null || reference == null) return null;
            int depth = DepthBelow(tree, top, reference);
            if (depth < 0) return null;

            TBody body = top;
            // k: where the body is on the ship's chain (0 the reference, depth the top), or -1 once the walk has left it.
            int k = depth;
            // The ship relative to the body, kept once the walk reaches the reference or leaves the chain.
            Double3 p = depth == 0 ? positionM : default;
            for (int guard = 0; guard <= MaxDepth; guard++)
            {
                TBody? along = null;
                Double3 pAlong = default;
                if (k >= 1)
                {
                    along = Ancestor(tree, reference, k - 1);
                    pAlong = RelativeTo(tree, reference, positionM, k - 1);
                }
                int n = tree.ChildCount(body);
                TBody? next = null;
                Double3 pNext = default;
                for (int i = 0; i < n; i++)
                {
                    TBody? c = tree.Child(body, i);
                    if (c == null) continue;
                    Double3 pc;
                    if (along == null) pc = p - tree.OffsetFromParentM(c);
                    else if (ReferenceEquals(c, along)) pc = pAlong;
                    // A sibling of the chain's body: their offset from each other first, so two far bodies about the same
                    // parent cancel before the ship's small offset is added.
                    else pc = (tree.OffsetFromParentM(along) - tree.OffsetFromParentM(c)) + pAlong;
                    double soi = tree.SphereOfInfluenceM(c);
                    if (pc.LengthSquared < soi * soi)
                    {
                        next = c;
                        pNext = pc;
                        break;
                    }
                }
                if (next == null) return body;
                k = along != null && ReferenceEquals(next, along) ? k - 1 : -1;
                body = next;
                p = pNext;
            }
            return null;
        }

        /// <summary>How many levels <paramref name="body"/> is below <paramref name="top"/>; -1 when it is not under it.</summary>
        public static int DepthBelow<TBody, TTree>(TTree tree, TBody top, TBody body)
            where TBody : class where TTree : ISoiTree<TBody>
        {
            TBody? b = body;
            for (int d = 0; b != null && d <= MaxDepth; d++)
            {
                if (ReferenceEquals(b, top)) return d;
                TBody? parent = tree.Parent(b);
                if (parent == null || ReferenceEquals(parent, b)) return -1;
                b = parent;
            }
            return -1;
        }

        private static TBody Ancestor<TBody, TTree>(TTree tree, TBody body, int levels)
            where TBody : class where TTree : ISoiTree<TBody>
        {
            TBody b = body;
            for (int i = 0; i < levels; i++) b = tree.Parent(b)!;
            return b;
        }

        /// <summary>The ship relative to the ancestor <paramref name="levels"/> up from its reference: its offset plus theirs.</summary>
        private static Double3 RelativeTo<TBody, TTree>(TTree tree, TBody reference, Double3 positionM, int levels)
            where TBody : class where TTree : ISoiTree<TBody>
        {
            Double3 p = positionM;
            TBody b = reference;
            for (int i = 0; i < levels; i++)
            {
                p = p + tree.OffsetFromParentM(b);
                b = tree.Parent(b)!;
            }
            return p;
        }
    }
}
