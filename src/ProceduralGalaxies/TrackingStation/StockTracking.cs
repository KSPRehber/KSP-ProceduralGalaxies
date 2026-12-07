using System;
using System.Collections.Generic;
using HarmonyLib;
using KSP.UI.Screens;
using UnityEngine;
using UnityEngine.UI;

namespace ProceduralGalaxies.TrackingStation
{
    /// <summary>
    /// The private parts of stock's Tracking Station (<c>KSP.UI.Screens.SpaceTracking</c>, KSP 1.12.5 decompile) that our
    /// vessel list needs, found once by name. When any is missing (another KSP build), <see cref="Ready"/> is false and the
    /// list stays off: stock's own list shows, untouched.
    /// </summary>
    internal static class StockTracking
    {
        private static bool searched;
        private static AccessTools.FieldRef<SpaceTracking, ScrollRect> sideBar;
        private static AccessTools.FieldRef<SpaceTracking, Dictionary<Vessel, MapObject>> scaledTargets;
        private static Action<SpaceTracking> buildVesselsList, lockUI, onDialogDismiss;
        private static Action<SpaceTracking, Vessel> flyVessel;
        private static AccessTools.FieldRef<VesselIconSprite, Sprite[]> typeIcons;
        private static AccessTools.FieldRef<VesselIconSprite, Image> iconImage;

        /// <summary>True when every member below was found.</summary>
        internal static bool Ready
        {
            get
            {
                Search();
                return sideBar != null && scaledTargets != null && buildVesselsList != null && lockUI != null && onDialogDismiss != null &&
                       flyVessel != null;
            }
        }

        private static void Search()
        {
            if (searched) return;
            searched = true;
            var missing = new List<string>();
            sideBar = Field<SpaceTracking, ScrollRect>("sideBarScrollRect", missing);
            scaledTargets = Field<SpaceTracking, Dictionary<Vessel, MapObject>>("scaledTargets", missing);
            buildVesselsList = Method<Action<SpaceTracking>>("buildVesselsList", missing);
            lockUI = Method<Action<SpaceTracking>>("lockUI", missing);
            onDialogDismiss = Method<Action<SpaceTracking>>("OnDialogDismiss", missing);
            flyVessel = Method<Action<SpaceTracking, Vessel>>("FlyVessel", missing, typeof(Vessel));
            typeIcons = Field<VesselIconSprite, Sprite[]>("vesselTypeIcons", null);
            iconImage = Field<VesselIconSprite, Image>("image", null);
            if (missing.Count > 0)
                Log.Error("Tracking Station: stock's " + string.Join(", ", missing.ToArray()) + " not found; KSP's own vessel list stays.");
        }

        private static AccessTools.FieldRef<T, F> Field<T, F>(string name, List<string> missing)
        {
            try
            {
                if (AccessTools.Field(typeof(T), name)?.FieldType == typeof(F)) return AccessTools.FieldRefAccess<T, F>(name);
            }
            catch (Exception e)
            {
                Log.Warn("Tracking Station: " + typeof(T).Name + "." + name + ": " + e.Message);
            }
            missing?.Add(typeof(T).Name + "." + name);
            return null;
        }

        private static D Method<D>(string name, List<string> missing, params Type[] args) where D : Delegate
        {
            try
            {
                var m = AccessTools.Method(typeof(SpaceTracking), name, args);
                if (m != null) return AccessTools.MethodDelegate<D>(m);
            }
            catch (Exception e)
            {
                Log.Warn("Tracking Station: SpaceTracking." + name + ": " + e.Message);
            }
            missing.Add("SpaceTracking." + name + "()");
            return null;
        }

        /// <summary>The scroll view that holds stock's vessel list (its rect is where ours draws).</summary>
        internal static ScrollRect SideBar(SpaceTracking st) => Ready && st != null ? sideBar(st) : null;

        /// <summary>
        /// Whether stock's Tracking Station knows <paramref name="v"/>: its <c>SetVessel</c> reads <c>scaledTargets[v]</c> and
        /// throws for a vessel restored after the scene started (a system loaded here restores vessels without the
        /// <c>onNewVesselCreated</c> that would rebuild stock's list).
        /// </summary>
        internal static bool Knows(SpaceTracking st, Vessel v)
        {
            if (!Ready || st == null || v == null) return false;
            Dictionary<Vessel, MapObject> targets = scaledTargets(st);
            return targets != null && targets.ContainsKey(v);
        }

        /// <summary>True when some live vessel is unknown to stock (see <see cref="Knows"/>).</summary>
        internal static bool MissesAny(SpaceTracking st)
        {
            if (!Ready || st == null || FlightGlobals.Vessels == null) return false;
            Dictionary<Vessel, MapObject> targets = scaledTargets(st);
            if (targets == null) return false;
            foreach (Vessel v in FlightGlobals.Vessels)
                if (v != null && !targets.ContainsKey(v)) return true;
            return false;
        }

        /// <summary>
        /// Stock's own <c>buildVesselsList</c>: registers every live vessel (map target, icon click) and rebuilds its list.
        /// It calls <c>SetVessel</c> on the current selection, which takes that frame's one selection change
        /// (<c>lastSetVesselFrame</c>): select anything else on a later frame.
        /// </summary>
        internal static void Rebuild(SpaceTracking st)
        {
            if (Ready && st != null) buildVesselsList(st);
        }

        /// <summary>Stock's <c>FlyVessel</c>: saves <c>persistent</c> and starts flight on the vessel (or says it is not ours).</summary>
        internal static void Fly(SpaceTracking st, Vessel v)
        {
            if (Ready && st != null && v != null) flyVessel(st, v);
        }

        /// <summary>Stock's <c>lockUI</c>, as its buttons call before a dialog.</summary>
        internal static void LockUI(SpaceTracking st)
        {
            if (Ready && st != null) lockUI(st);
        }

        /// <summary>Stock's <c>OnDialogDismiss</c>: unlocks its buttons for the selection (our <c>unlockUI</c> postfix then sets them for a parked one).</summary>
        internal static void DialogDismiss(SpaceTracking st)
        {
            if (Ready && st != null) onDialogDismiss(st);
        }

        /// <summary>Stock's vessel-type icons, indexed by <c>VesselType</c>, from its list row prefab; null when not found.</summary>
        internal static Sprite[] TypeIcons(VesselIconSprite icon)
        {
            Search();
            return icon != null && typeIcons != null ? typeIcons(icon) : null;
        }

        /// <summary>The Image a <see cref="VesselIconSprite"/> draws into (for its colour); null when not found.</summary>
        internal static Image IconImage(VesselIconSprite icon)
        {
            Search();
            return icon != null && iconImage != null ? iconImage(icon) : null;
        }
    }
}
