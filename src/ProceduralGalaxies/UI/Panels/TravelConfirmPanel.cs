using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Travel;
using ProceduralGalaxies.Swap;
using UnityEngine;

namespace ProceduralGalaxies.UI
{
    /// <summary>
    /// The confirm window (docs/ui/ui-design.md §6.5 "Confirm travel", docs/p4-plan.md step 5): the destination, travel time
    /// and arrival; "What happens" from the trip (<see cref="TripConfirm.WhatHappens"/>); the warnings
    /// (<see cref="TripConfirm.Warnings(TripPlan, TripRoute, TripWarningCounts, string)"/>: contracts that fail, alarms that go
    /// off, vessels to park, revert); "Engage jump" or "Engage cruise" and "Cancel". The trip is checked again every half
    /// second while the window is open, and Engage is disabled with the reason when it can no longer start.
    /// <para>The window's title is fixed ("Confirm travel"): <see cref="FloatWindow"/> keys its remembered position by it; the
    /// first line says "Confirm jump" or "Confirm cruise".</para>
    /// </summary>
    internal sealed class TravelConfirmPanel : WindowPanel
    {
        internal static TravelConfirmPanel Current { get; private set; }

        private const float CheckIntervalS = 0.5f;

        private Vbid destination;
        private TravelMode mode;
        private ArrivalTarget target;
        private TripCheck check;
        private float nextCheck;
        private string builtShape;
        private Btn engage;
        private Lbl problem;

        public TravelConfirmPanel()
        {
            Current = this;
        }

        public override string Title => "Confirm travel";

        private static TravelTransaction Tx => TravelTransaction.Instance;

        internal bool IsOpen => Window != null && Window.IsOpen;

        /// <summary>Opens the window for a trip to <paramref name="star"/> in <paramref name="travelMode"/>.</summary>
        internal void Open(Vbid star, TravelMode travelMode, ArrivalTarget arriveAt = null)
        {
            destination = star;
            mode = travelMode;
            target = arriveAt;
            check = Evaluate();
            nextCheck = Time.unscaledTime + CheckIntervalS;
            ClearStatus();
            Window?.Show();
            MarkDirty();
        }

        private TripCheck Evaluate()
        {
            if (Tx == null || destination == null || !HighLogic.LoadedSceneIsFlight || Tx.Busy) return null;
            try
            {
                return Tx.Check(destination, mode, target);
            }
            catch (Exception e)
            {
                Log.Warn("Confirm travel: the trip check failed: " + e.Message);
                return null;
            }
        }

        protected override void Poll()
        {
            if (!HighLogic.LoadedSceneIsFlight)
            {
                CloseWindow();
                return;
            }
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + CheckIntervalS;
            if (Tx != null && Tx.Busy) return;
            check = Evaluate();
            if (Shape() != builtShape) MarkDirty();
            else UpdateEngage();
        }

        /// <summary>The window is rebuilt only when what it lists changes; the clock moving on does not count.</summary>
        private string Shape()
        {
            if (check == null || check.Plan == null) return "none";
            TripWarningCounts w = TripWarnings.Count(check);
            return mode + "|" + check.Route?.Kind + "|" + check.CanStart + "|" + w.ContractsFailing + "|" + w.AlarmsInSkip + "|" + w.VesselsToPark + "|" +
                   w.SuborbitalVesselsToPark + "|" + string.Join(",", new List<string>(w.SuborbitalNames).ToArray()) + "|" + TripWarnings.ToRestore(check) + "|" + TripWarnings.Reloads(check) + "|" +
                   TravelFormat.Duration(check.Plan.DurationS);
        }

        protected override void Rebuild()
        {
            engage = null;
            problem = null;
            builtShape = Shape();
            UIF.ScrollView(Host, out El col, null).Flex(1f, 1f);
            if (check == null || check.Plan == null || check.Route == null)
            {
                UIF.Notice(col, "This trip cannot be reviewed now.", check == null ? "Trips start in flight." : string.Join(" ", check.Reasons.ToArray()));
                Buttons(Host, false);
                return;
            }
            TripPlan p = check.Plan;
            UIF.Label(col, TripConfirm.Title(mode), Theme.FontBase).Bold();
            var to = UIF.Selection(col, "To", check.DestinationName ?? destination.ToString());
            UIF.Label(to, TravelFormat.LightYears(p.DistanceLy), Theme.FontXs, Theme.MutedForeground);

            var grid = UIF.Box(col, "Fields").Row(Theme.Space4).ChildAlign(TextAnchor.UpperLeft);
            Cell(grid, "Travel time", TravelFormat.Duration(p.DurationS));
            Cell(grid, "Arrival", TravelFormat.Date(p.ArrivalUt));

            UIF.Muted(col, "WHAT HAPPENS");
            IReadOnlyList<string> steps = TripConfirm.WhatHappens(p, check.Route, check.Vessel != null ? check.Vessel.vesselName : null,
                check.DestinationName, check.ReplacedName, check.ToPark.Count, TripWarnings.ToRestore(check), TripWarnings.Reloads(check));
            for (int i = 0; i < steps.Count; i++)
            {
                var row = UIF.Box(col, "Step").Row(Theme.Space2).ChildAlign(TextAnchor.UpperLeft);
                UIF.Label(row, (i + 1) + ".", Theme.FontSm, Theme.MutedForeground).E.W(18);
                UIF.Label(row, steps[i], Theme.FontSm).Body().E.PrefW(0).Flex(1f);
            }

            IReadOnlyList<string> warnings = TripConfirm.Warnings(p, check.Route, TripWarnings.Count(check), check.ReplacedName);
            if (warnings.Count > 0)
            {
                UIF.Muted(col, "BEFORE YOU ENGAGE");
                foreach (string w in warnings)
                {
                    bool revert = w == TripConfirm.RevertWarning;
                    UIF.Label(col, w, Theme.FontXs, revert ? Theme.MutedForeground : Theme.Status("warning")).Body();
                }
            }
            Buttons(Host, true);
            UpdateEngage();
        }

        private static void Cell(El row, string label, string value)
        {
            var cell = UIF.Box(row, "Field").Column(1).PrefW(0).Flex(1f);
            UIF.Muted(cell, label.ToUpperInvariant()).Ellipsis();
            UIF.Label(cell, value, Theme.FontSm).Body();
        }

        private void Buttons(El host, bool offerEngage)
        {
            problem = UIF.Label(host, "", Theme.FontXs, Theme.Destructive).Body();
            if (!string.IsNullOrEmpty(Status)) problem.Set(Status);
            var buttons = UIF.Box(host, "Buttons").Row(Theme.Space2).H(28);
            if (offerEngage)
                engage = UIF.Button(buttons, TravelGate.ConfirmLabel(mode), () => Engage(), BtnStyle.Primary, 28);
            if (engage != null) engage.E.PrefW(0).Flex(1f);
            UIF.Button(buttons, "Cancel", CloseWindow, BtnStyle.Ghost, 28).E.PrefW(0).Flex(1f);
        }

        private void UpdateEngage()
        {
            if (engage == null) return;
            bool can = check != null && check.CanStart && Tx != null && !Tx.Busy;
            engage.Interactable(can);
            string why = can ? Status : check == null ? "Trips start in flight." : "The trip cannot start now: " + string.Join(" ", check.Reasons.ToArray());
            if (problem != null && problem.Text != (why ?? "")) problem.Set(why ?? "");
        }

        /// <summary>Starts the trip; the reason when it cannot (dev routes call this too). Null once it ran.</summary>
        internal string Engage()
        {
            if (Tx == null) return Report("Travel is not available.");
            check = Evaluate();
            if (check == null || !check.CanStart)
                return Report(check == null ? "Trips start in flight." : string.Join(" ", check.Reasons.ToArray()));
            Owner?.Toast(mode == TravelMode.Cruise ? "Cruise engaged" : "Jump engaged", "To " + (check.DestinationName ?? "the destination") + ".");
            Vbid star = destination;
            TravelMode m = mode;
            ArrivalTarget t = target;
            CloseWindow();
            if (!Tx.TryStart(star, m, t, out string reason, out bool pending))
            {
                Owner?.Toast("Trip not started", pending ? "The destination is still being prepared. Try again in a moment." : reason);
                return reason ?? "Not started.";
            }
            return null;
        }

        private string Report(string why)
        {
            var done = BeginAction();
            done(false, why);
            return why;
        }

        /// <summary>What the window shows now, for the dev routes.</summary>
        internal Dictionary<string, object> Describe()
        {
            var d = new Dictionary<string, object> { { "open", IsOpen }, { "mode", mode.ToString() }, { "destination", destination?.ToString() } };
            if (check != null && check.Plan != null && check.Route != null)
            {
                d["title"] = TripConfirm.Title(mode);
                d["steps"] = new List<string>(TripConfirm.WhatHappens(check.Plan, check.Route, check.Vessel != null ? check.Vessel.vesselName : null,
                    check.DestinationName, check.ReplacedName, check.ToPark.Count, TripWarnings.ToRestore(check), TripWarnings.Reloads(check)));
                d["warnings"] = new List<string>(TripConfirm.Warnings(check.Plan, check.Route, TripWarnings.Count(check), check.ReplacedName));
                d["travelTime"] = TravelFormat.Duration(check.Plan.DurationS);
                d["arrival"] = TravelFormat.Date(check.Plan.ArrivalUt);
            }
            d["engage"] = engage != null ? engage.Label.Text : null;
            d["engageEnabled"] = engage != null && engage.Button.interactable;
            d["problem"] = problem != null ? problem.Text : null;
            return d;
        }
    }
}
