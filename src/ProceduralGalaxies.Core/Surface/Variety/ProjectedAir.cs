using System;
using ProceduralGalaxies.Core.Surface.State;

namespace ProceduralGalaxies.Core.Surface.Variety
{
    /// <summary>
    /// The cloud and haze look a body's planet state implies (surface features W8, the wave-0 projection for the owner's
    /// review): research 30 Table A (§5.1) read row by row into the L3-v5 air components (cloud species and form class) plus
    /// the haze aerosol and its depth, and whether the ground would be hidden. A projection of what wave 3 (CloudLook 3,
    /// <c>AtmosphereLook.Rules</c> 3) is meant to show, not what any surface version shows today: today's clouds are
    /// <see cref="CloudLook"/>'s five kinds. Measurement only: nothing in generation reads this.
    /// <para>Readings (taste, from the table's words): a row's cover is the middle of its stated range (A5's "under 1-10 %"
    /// spans a decade, so its geometric middle, 3 %: Titan's clouds usually cover under 1 %); a species counts from
    /// <see cref="LookKeyV5.CloudMinCover"/>, so A2's "rare thin wisps", A15's and A5's methane clouds read clear; wet rows
    /// (A7, A8) take their form from circulation (§5.1 modifiers: a substellar dome when star-locked, streaks on
    /// superrotating slow rotators, many bands from three jets per hemisphere, otherwise belts); tholin depth is the
    /// state's <see cref="PlanetState.HazeOpticalDepth"/> (Titan's inputs give about 4) and a tholin haze counts from
    /// <see cref="LookKeyV5.HazeMinOpticalDepth"/> (under it the next aerosol, if any, is the visible haze); the state
    /// holds no depth for the other aerosols, which are read as thin and visible; the ground is hidden under a cover of
    /// <see cref="HiddenCover"/> or more or a haze of depth <see cref="ThickHaze"/> or more. Two readings sit close to a
    /// threshold and go to the owner: A10's "70-100 %" overcast is read at 85 %, under <see cref="HiddenCover"/>, so hot
    /// wet worlds show their ground through gaps; A5's clouds are read under the cloud threshold.</para>
    /// </summary>
    public readonly struct ProjectedAir
    {
        /// <summary>Cover from which the ground is hidden (the 100 % decks of A11 and A12; A10's 70-100 % overcast shows gaps).</summary>
        public const double HiddenCover = 0.9;
        /// <summary>A haze at least this deep hides the ground (Titan, about 4); from <see cref="ModerateHaze"/> it tints it.</summary>
        public const double ThickHaze = 2;
        /// <summary>Haze depth from which a haze is "moderate".</summary>
        public const double ModerateHaze = 0.5;

        /// <summary>A10's overcast (70-100 %), read at the middle of its range.</summary>
        public const double HotWetCover = 0.85;
        /// <summary>A5's methane clouds ("under 1-10 %"), read at the geometric middle of the decade: under <see cref="LookKeyV5.CloudMinCover"/>.</summary>
        public const double TitanCloudCover = 0.03;

        private ProjectedAir(AirRow row, string species, string form, double cover, string haze, string hazeDepth, double hazeTau, bool hidden)
        {
            Row = row;
            CloudSpecies = species;
            CloudForm = form;
            Cover = cover;
            Haze = haze;
            HazeDepth = hazeDepth;
            HazeOpticalDepth = hazeTau;
            Hidden = hidden;
        }

        public AirRow Row { get; }
        /// <summary>The visible cloud species (empty when the row has none, or its cover is under <see cref="LookKeyV5.CloudMinCover"/>).</summary>
        public string CloudSpecies { get; }
        /// <summary>The cloud form class (empty without a visible species).</summary>
        public string CloudForm { get; }
        /// <summary>The row's projected cover, 0 to 1 (0 without clouds).</summary>
        public double Cover { get; }
        /// <summary>The dominant haze aerosol (Tholin, Sulfate, S8, Dust) or empty.</summary>
        public string Haze { get; }
        /// <summary>"thin", "moderate" or "thick" (empty without a haze).</summary>
        public string HazeDepth { get; }
        /// <summary>The tholin haze's optical depth (0 for the other aerosols, whose depth the state does not hold, and without a haze).</summary>
        public double HazeOpticalDepth { get; }
        /// <summary>The ground is hidden from orbit.</summary>
        public bool Hidden { get; }

        /// <summary>Clouds or a haze show.</summary>
        public bool Visible => CloudSpecies.Length > 0 || Haze.Length > 0;

        /// <summary>The projected cloud and haze look ("cs=H2O cf=Belts", "hz=Tholin:thick"), or "clear".</summary>
        public string Key
        {
            get
            {
                if (!Visible) return "clear";
                string k = CloudSpecies.Length > 0 ? "cs=" + CloudSpecies + " cf=" + CloudForm : "";
                if (Haze.Length > 0) k += (k.Length > 0 ? " " : "") + "hz=" + Haze + ":" + HazeDepth;
                return k;
            }
        }

        /// <summary>The projection for <paramref name="s"/> (solid bodies; giants project clear).</summary>
        public static ProjectedAir Of(PlanetState s)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            string species = "", form = "";
            double cover = 0;
            switch (s.AirRow)
            {
                case AirRow.A14: species = "Silicate"; form = "Night"; cover = 0.15; break;      // night-side and terminator "snow" clouds
                case AirRow.A4: species = "N2"; form = "Low"; cover = 0.1; break;               // low N2-ice clouds
                case AirRow.A6: species = "CO2"; form = "Low"; cover = 0.2; break;              // CO2-ice clouds, CO2 snow
                case AirRow.A2: species = "N2"; form = "Wisps"; cover = 0.02; break;            // rare thin N2-ice wisps
                case AirRow.A5: species = "CH4"; form = "Cells"; cover = TitanCloudCover; break; // CH4 convective clouds, under 1-10 %
                case AirRow.A3: species = "H2O"; form = "Wisps"; cover = 0.1; break;            // CO2 wisps, a water-ice belt, hoods; at most 20 %
                case AirRow.A11: species = "H2O"; form = "Deck"; cover = 1; break;              // steam deck, 100 %
                case AirRow.A12: species = "H2SO4"; form = "Deck"; cover = 1; break;            // acid deck, 100 %
                case AirRow.A10: species = "H2O"; form = "Overcast"; cover = HotWetCover; break; // high overcast, 70-100 %
                case AirRow.A8: species = "H2O"; form = WetForm(s); cover = 0.55; break;        // 40-70 %
                case AirRow.A7: species = "H2O"; form = WetForm(s); cover = 0.35; break;        // ice clouds and cirrus, 20-50 %
                case AirRow.A9: species = "H2O"; form = "Wisps"; cover = 0.1; break;            // thin water or ice clouds, 0-20 %
                // A1 airless, A15 cold clear N2, A16 cold dry, A17 warm dry thick, A13 hot moderate: no clouds (hazes below).
            }
            if (cover < LookKeyV5.CloudMinCover)
            {
                species = "";
                form = "";
            }

            // The dominant visible aerosol: tholin from its visibility floor, then sulfate, S8 and dust (read as thin).
            string haze = "", depth = "";
            double tau = 0;
            Aerosols a = s.Aerosols;
            if ((a & Aerosols.Tholin) != 0 && s.HazeOpticalDepth >= LookKeyV5.HazeMinOpticalDepth)
            {
                haze = "Tholin";
                tau = s.HazeOpticalDepth;
                depth = tau >= ThickHaze ? "thick" : tau >= ModerateHaze ? "moderate" : "thin";
            }
            else if ((a & Aerosols.Sulfate) != 0) { haze = "Sulfate"; depth = "thin"; }
            else if ((a & Aerosols.S8) != 0) { haze = "S8"; depth = "thin"; }
            else if ((a & Aerosols.Dust) != 0) { haze = "Dust"; depth = "thin"; }
            bool hidden = cover >= HiddenCover || tau >= ThickHaze;
            return new ProjectedAir(s.AirRow, species, form, species.Length > 0 ? cover : 0, haze, depth, tau, hidden);
        }

        private static string WetForm(PlanetState s)
        {
            if (s.Lock == LockKind.Star) return "Dome";
            if (s.Superrotating) return "Streaks";
            return s.JetNumber >= 3 ? "Bands" : "Belts";
        }

        public override string ToString() => Row + " " + Key + (Hidden ? " (hidden)" : "");
    }
}
