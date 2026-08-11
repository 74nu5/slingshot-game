using Slingshot.Core;

namespace Slingshot.Core.Tests;

public class LevelBankTests
{
    private static Level Sample() => new(
        PhysicsVersion: PhysicsProfile.Current.Version,
        Band: 4,
        Bodies: [new Body(new Vec(460, 220), 50, 1.25), new Body(new Vec(300, 90), 22, 3.4)],
        Launcher: new Vec(44, 220),
        Target: new Gate(890, 137, 46),
        Visible: [new Beacon(new Vec(210.5, 300.25)), new Beacon(new Vec(480, 120)), new Beacon(new Vec(700.75, 260))],
        Hidden: new Beacon(new Vec(390, 410)),
        Par: 1.8417,
        Difficulty: new Rating(3, 4, 2, 3, 5, "DOUBLE-FRONDE+RASANTE"));

    [Fact]
    public void RoundTripPreservesEverythingTheGameNeeds()
    {
        var original = Sample();
        var json = LevelBank.Serialize([original], PhysicsProfile.Current, DateTimeOffset.UnixEpoch);

        var path = Path.Combine(Path.GetTempPath(), $"banque-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        try
        {
            var (levels, compat) = LevelBank.Load(path, PhysicsProfile.Current);

            Assert.True(compat.Matches, compat.Describe());
            var back = Assert.Single(levels);

            Assert.Equal(original.Band, back.Band);
            Assert.Equal(original.Par, back.Par, 4);
            Assert.Equal(original.Launcher, back.Launcher);
            Assert.Equal(original.Target, back.Target);
            Assert.Equal(original.Difficulty, back.Difficulty);

            Assert.Equal(original.Bodies.Count, back.Bodies.Count);
            for (int i = 0; i < original.Bodies.Count; i++)
            {
                Assert.Equal(original.Bodies[i].Centre, back.Bodies[i].Centre);
                Assert.Equal(original.Bodies[i].Radius, back.Bodies[i].Radius);
                Assert.Equal(original.Bodies[i].Density, back.Bodies[i].Density);
            }

            Assert.Equal(3, back.Visible.Count);
            for (int i = 0; i < 3; i++)
                Assert.Equal(original.Visible[i].Centre, back.Visible[i].Centre);

            Assert.NotNull(back.Hidden);
            Assert.Equal(original.Hidden!.Value.Centre, back.Hidden!.Value.Centre);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ALevelWithoutHiddenBeaconOmitsTheField()
    {
        var level = Sample() with { Hidden = null };
        var json = LevelBank.Serialize([level], PhysicsProfile.Current, DateTimeOffset.UnixEpoch);

        Assert.DoesNotContain("\"hidden\"", json);
        Assert.Null(LevelBank.Deserialize(json).Levels[0].Hidden);
    }

    /// <summary>
    /// Le point que le document martèle : changer une constante de physique invalide
    /// les pars et l'emplacement des balises. La banque doit le DIRE, pas s'ouvrir
    /// en silence ni refuser sans expliquer.
    /// </summary>
    [Fact]
    public void AChangedConstantIsReportedRatherThanIgnored()
    {
        var json = LevelBank.Serialize([Sample()], PhysicsProfile.Current, DateTimeOffset.UnixEpoch);
        var file = LevelBank.Deserialize(json);

        var moved = PhysicsProfile.Current with { Version = 2, G = 900 };
        var compat = LevelBank.Compare(file, moved);

        Assert.False(compat.Matches);
        Assert.Equal(1, compat.FileVersion);
        Assert.Equal(2, compat.RuntimeVersion);
        Assert.Contains(compat.Differences, d => d.Contains("G"));
        Assert.Contains("800", compat.Describe());
        Assert.Contains("900", compat.Describe());
    }

    [Fact]
    public void ChangingTheBakingGridIsAlsoADivergence()
    {
        var json = LevelBank.Serialize([Sample()], PhysicsProfile.Current, DateTimeOffset.UnixEpoch);
        var file = LevelBank.Deserialize(json) with
        {
            Profile = LevelBank.Deserialize(json).Profile with { Grid = [80, 26] }
        };

        var compat = LevelBank.Compare(file, PhysicsProfile.Current);
        Assert.False(compat.Matches);
        Assert.Contains(compat.Differences, d => d.Contains("grille"));
    }

    /// <summary>Les tableaux de nombres tiennent sur une ligne : le fichier reste lisible.</summary>
    [Fact]
    public void NumberArraysStayOnOneLine()
    {
        var json = LevelBank.Serialize([Sample()], PhysicsProfile.Current, DateTimeOffset.UnixEpoch);

        Assert.Contains("\"launcher\": [44, 220]", json);
        Assert.Contains("\"bodies\": [[460, 220, 50, 1.25], [300, 90, 22, 3.4]]", json);
        Assert.Contains("\"hidden\": [390, 410]", json);
    }
}
