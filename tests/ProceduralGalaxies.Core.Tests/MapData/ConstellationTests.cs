using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.MapData
{
    public class ConstellationTests
    {
        private const ulong Seed = 0xC0FFEE;
        private static readonly Lazy<VisibleStarList> SkyLazy = new Lazy<VisibleStarList>(() => SkyFrom(new SectorCoord(420, 0, 0)));

        private static VisibleStarList Sky => SkyLazy.Value;

        private static VisibleStarList SkyFrom(SectorCoord home)
        {
            var sectors = new List<SectorCoord>();
            for (int z = -2; z <= 2; z++)
            for (int y = -2; y <= 2; y++)
            for (int x = -2; x <= 2; x++)
                sectors.Add(new SectorCoord(home.X + x, home.Y + y, home.Z + z));
            var q = new VisibleStarQuery(new SectorGenerator(Seed, GalaxyParameters.Default));
            return q.Run(new VisibleStarRequest(GalaxyPosition.CentreOf(home, GalaxyParameters.Default), sectors, 6.0, 1500));
        }

        [Fact]
        public void SameSky_SameConstellations()
        {
            var a = ConstellationMap.Build(Sky, Seed);
            var b = ConstellationMap.Build(Sky, Seed);
            Assert.Equal(Describe(a), Describe(b));
        }

        [Fact]
        public void InputOrder_DoesNotMatter()
        {
            var shuffled = Sky.Stars.ToArray();
            var d = new Draw(99);
            for (int i = shuffled.Length - 1; i > 0; i--)
            {
                int j = d.Int(0, i);
                (shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
            }
            var other = new VisibleStarList(Sky.Origin, shuffled, 0, 0);
            Assert.Equal(Describe(ConstellationMap.Build(Sky, Seed)), Describe(ConstellationMap.Build(other, Seed)));
        }

        [Fact]
        public void CoversTheSkyWithWellSpacedAnchors()
        {
            var map = ConstellationMap.Build(Sky, Seed);
            Assert.InRange(map.Constellations.Count, 40, 140);
            double cos18 = Math.Cos(18 * Math.PI / 180);
            var anchors = map.Constellations.Select(k => k.Stars[0]).ToList();
            for (int i = 0; i < anchors.Count; i++)
                for (int j = i + 1; j < anchors.Count; j++)
                    Assert.True(Double3.Dot(anchors[i].Direction, anchors[j].Direction) <= cos18);
            // The brightest star of the sky anchors the first constellation.
            Assert.Equal(Sky.Stars.OrderBy(s => s.ApparentMagnitude).First().Id, anchors[0].Id);
        }

        [Fact]
        public void EveryStarBelongsToTheNearestAnchor()
        {
            var map = ConstellationMap.Build(Sky, Seed);
            foreach (var s in Sky.Stars)
            {
                var k = map.Of(s.Id);
                Assert.NotNull(k);
                Assert.Same(k, map.At(s.Direction));
            }
            foreach (var k in map.Constellations)
            {
                Assert.Same(k, map.At(k.Stars[0].Direction));
                foreach (var m in k.Stars) Assert.Same(k, map.Of(m.Id));
            }
        }

        [Fact]
        public void Figures_AreConnectedTreesOrOneLoop()
        {
            var map = ConstellationMap.Build(Sky, Seed);
            int loops = 0, figures = 0;
            foreach (var k in map.Constellations)
            {
                Assert.InRange(k.Stars.Count, 1, ConstellationOptions.Default.MaxStarsPerFigure);
                for (int i = 2; i < k.Stars.Count; i++) Assert.True(k.Stars[i - 1].ApparentMagnitude <= k.Stars[i].ApparentMagnitude);
                if (k.Stars.Count < ConstellationOptions.Default.MinStarsPerFigure)
                {
                    Assert.Empty(k.Lines);
                    continue;
                }
                figures++;
                int n = k.Stars.Count;
                Assert.InRange(k.Lines.Count, n - 1, n);
                if (k.Lines.Count == n) loops++;
                Assert.Equal(k.Lines.Count, k.Lines.Distinct().Count());
                var parent = Enumerable.Range(0, n).ToArray();
                int Find(int x) => parent[x] == x ? x : parent[x] = Find(parent[x]);
                foreach (var (a, b) in k.Lines)
                {
                    Assert.True(a >= 0 && a < b && b < n);
                    parent[Find(a)] = Find(b);
                }
                Assert.Single(Enumerable.Range(0, n).Select(Find).Distinct());
            }
            Assert.True(figures > map.Constellations.Count / 2);
            Assert.True(loops > 0);
        }

        [Fact]
        public void NamesAndDesignations_AreUniqueAndFollowTheSeed()
        {
            var map = ConstellationMap.Build(Sky, Seed);
            var names = map.Constellations.Select(k => k.Name).ToList();
            Assert.Equal(names.Count, names.Distinct().Count());
            foreach (var k in map.Constellations)
            {
                Assert.Equal("Alpha " + k.Name, k.Stars[0].Designation);
                if (k.Stars.Count > 1) Assert.Equal("Beta " + k.Name, k.Stars[1].Designation);
                Assert.StartsWith("the ", k.Figure);
                Assert.Equal(k.Name + " (" + k.Figure + ")", k.DisplayName);
            }
            var other = ConstellationMap.Build(Sky, Seed + 1);
            Assert.NotEqual(names, other.Constellations.Select(k => k.Name).ToList());
        }

        [Fact]
        public void EmptySky_HasNoConstellations()
        {
            var empty = new VisibleStarList(Sky.Origin, new VisibleStar[0], 0, 0);
            var map = ConstellationMap.Build(empty, Seed);
            Assert.Empty(map.Constellations);
            Assert.Null(map.At(Double3.UnitX));
        }

        [Fact]
        public void Options_AreValidated()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new ConstellationOptions(minAnchorSeparationDeg: 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new ConstellationOptions(minStarsPerFigure: 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new ConstellationOptions(maxStarsPerFigure: 2, minStarsPerFigure: 3));
            var wide = ConstellationMap.Build(Sky, Seed, new ConstellationOptions(minAnchorSeparationDeg: 30));
            Assert.True(wide.Constellations.Count < ConstellationMap.Build(Sky, Seed).Constellations.Count);
        }

        private static string Describe(ConstellationMap map) =>
            string.Join("\n", map.Constellations.Select(k =>
                k.DisplayName + ": " + string.Join(",", k.Stars.Select(s => s.Id.ToString())) + " | " +
                string.Join(",", k.Lines.Select(l => l.a + "-" + l.b))));
    }
}
