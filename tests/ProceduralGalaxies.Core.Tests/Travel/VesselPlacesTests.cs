using System.Collections.Generic;
using ProceduralGalaxies.Core.Travel;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Travel
{
    /// <summary>P4 step 4: a vessel is in exactly one place (the flight state or one parked system, once).</summary>
    public class VesselPlacesTests
    {
        private const string A = "0123456789abcdef0123456789abcdef";
        private const string B = "fedcba9876543210fedcba9876543210";

        private static KeyValuePair<string?, string?> P(string? pid, string place) => new KeyValuePair<string?, string?>(pid, place);

        [Fact]
        public void EachPidOnce_NoDuplicates()
        {
            Assert.Empty(VesselPlaces.Duplicates(new[] { P(A, "flight state"), P(B, "parked in S1") }));
            Assert.Empty(VesselPlaces.Duplicates(null));
        }

        [Fact]
        public void FlightAndParked_IsADuplicate()
        {
            var d = Assert.Single(VesselPlaces.Duplicates(new[] { P(A, "flight state"), P(B, "flight state"), P(A, "parked in S1") }));
            Assert.Equal(A, d.Pid);
            Assert.Equal(new[] { "flight state", "parked in S1" }, d.Places);
        }

        [Fact]
        public void ParkedTwiceInOneSystem_IsADuplicate()
        {
            var d = Assert.Single(VesselPlaces.Duplicates(new[] { P(B, "parked in S1"), P(B, "parked in S1") }));
            Assert.Equal(new[] { "parked in S1", "parked in S1" }, d.Places);
            Assert.Equal(B + " in parked in S1, parked in S1", d.ToString());
        }

        [Fact]
        public void PidsCompareAcrossFormats_AndEmptyPidsAreSkipped()
        {
            string dashed = "01234567-89AB-CDEF-0123-456789ABCDEF";
            var d = Assert.Single(VesselPlaces.Duplicates(new[] { P(A, "flight state"), P(dashed, "parked in S2"), P("", "x"), P(null, "y"), P(" ", "z") }));
            Assert.Equal(A, d.Pid);
            Assert.Equal(A, VesselPlaces.Normalize("{" + dashed + "}"));
            Assert.Null(VesselPlaces.Normalize("  "));
        }

        [Fact]
        public void DuplicatesInFirstSeenOrder()
        {
            var d = VesselPlaces.Duplicates(new[] { P(B, "flight state"), P(A, "flight state"), P(A, "parked in S1"), P(B, "parked in S2") });
            Assert.Equal(new[] { B, A }, new[] { d[0].Pid, d[1].Pid });
        }
    }
}
