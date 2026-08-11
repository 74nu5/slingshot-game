using Slingshot.Core;

namespace Slingshot.Core.Tests;

public class ProgressTests
{
    private static Level Baked(double bodyX = 460) =>
        new Solver(PhysicsProfile.Current).Bake(new LevelDraft(
            [new Body(new Vec(bodyX, 220), 50, 1.0)],
            new Vec(44, 220),
            new Gate(SlingshotBounds.Width - 30, 220, 46)), band: 3)
        ?? throw new InvalidOperationException("le niveau témoin doit être cuisinable");

    /// <summary>
    /// La clé de sauvegarde vient de la géométrie, pas du rang. Insérer un niveau dans
    /// la banque ne doit pas attribuer les étoiles du voisin.
    /// </summary>
    [Fact]
    public void LevelIdentityFollowsGeometryNotPosition()
    {
        var a = Baked();
        var b = Baked();
        var other = Baked(bodyX: 470);

        Assert.Equal(a.Id, b.Id);
        Assert.NotEqual(a.Id, other.Id);
        Assert.Equal(16, a.Id.Length);
    }

    [Fact]
    public void StarsAccumulateAcrossDifferentShots()
    {
        var level = Baked();
        var p = new Progress();

        p.Record(level, Stars.Arrival | Stars.Speed, 2.0);
        p.Record(level, Stars.Arrival | Stars.Beacons, 6.0);

        Assert.Equal(Stars.Arrival | Stars.Speed | Stars.Beacons, p.On(level).Earned);
        Assert.Equal(3, p.On(level).StarCount);
    }

    [Fact]
    public void TheBestTimeOnlyEverImproves()
    {
        var level = Baked();
        var p = new Progress();

        p.Record(level, Stars.Arrival, 4.0);
        p.Record(level, Stars.Arrival, 9.0);
        Assert.Equal(4.0, p.On(level).BestTime);

        p.Record(level, Stars.Arrival, 1.5);
        Assert.Equal(1.5, p.On(level).BestTime);
    }

    /// <summary>
    /// Une aide plafonne le niveau à l'arrivée : le tir a peut-être traversé les trois
    /// balises, mais avec la trajectoire complète sous les yeux, ce n'est pas la même
    /// épreuve. Les trois autres étoiles restent gagnables plus tard, sans aide.
    /// </summary>
    [Fact]
    public void AnAssistedShotOnlyEverEarnsTheArrivalStar()
    {
        var level = Baked();
        var p = new Progress();

        p.Record(level, Stars.Arrival | Stars.Beacons | Stars.Hidden, 3.0, assisted: true);
        Assert.Equal(Stars.Arrival, p.On(level).Earned);

        p.Record(level, Stars.Arrival | Stars.Beacons, 3.0);
        Assert.Equal(Stars.Arrival | Stars.Beacons, p.On(level).Earned);
    }

    /// <summary>
    /// Le cas qui motive toute la règle : l'étoile cachée exige de traverser la balise
    /// ET d'atteindre la porte dans le même tir. On peut donc l'avoir trouvée sur un tir
    /// qui s'écrase ensuite — et cette découverte doit être mémorisée séparément, sans
    /// quoi le joueur devrait re-chercher une balise qu'il a déjà trouvée.
    /// </summary>
    [Fact]
    public void TheHiddenBeaconCanBeFoundWithoutEarningItsStar()
    {
        var level = Baked();
        var p = new Progress();

        Assert.True(p.Record(level, Stars.None, 0, hiddenFound: true));
        Assert.True(p.On(level).HiddenFound);
        Assert.False(p.On(level).Earned.HasFlag(Stars.Hidden));
    }

    [Fact]
    public void EarningTheHiddenStarImpliesHavingFoundTheBeacon()
    {
        var level = Baked();
        var p = new Progress();
        p.Record(level, Stars.Arrival | Stars.Hidden, 4.0);

        Assert.True(p.On(level).HiddenFound);
    }

    [Fact]
    public void ADiscoveryIsNeverForgotten()
    {
        var level = Baked();
        var p = new Progress();
        p.Record(level, Stars.None, 0, hiddenFound: true);
        p.Record(level, Stars.Arrival, 3.0);

        Assert.True(p.On(level).HiddenFound);
        Assert.True(Progress.Deserialize(p.Serialize()).On(level).HiddenFound);
    }

    [Fact]
    public void RecordingNothingNewReportsNoProgress()
    {
        var level = Baked();
        var p = new Progress();

        Assert.True(p.Record(level, Stars.Arrival, 5.0));
        Assert.False(p.Record(level, Stars.Arrival, 5.0));
        Assert.False(p.Record(level, Stars.None, 12.0));
    }

    [Fact]
    public void AidsAreConsumedOneAtATimeAndCannotGoNegative()
    {
        var p = new Progress();
        p.Grant(Aid.FullPreview, 2);

        Assert.True(p.Consume(Aid.FullPreview));
        Assert.True(p.Consume(Aid.FullPreview));
        Assert.False(p.Consume(Aid.FullPreview));
        Assert.Equal(0, p.Count(Aid.FullPreview));
    }

    /// <summary>
    /// La règle de migration, mot pour mot : seule l'étoile de vitesse dépend du par,
    /// on la recalcule contre le nouveau, on garde les trois autres.
    /// </summary>
    [Fact]
    public void MigrationRecomputesOnlyTheSpeedStar()
    {
        var level = Baked();
        var p = new Progress();
        p.Record(level, Stars.Arrival | Stars.Speed | Stars.Beacons, level.Par * 10);

        // Un par devenu bien plus sévère : la vitesse n'est plus méritée, le reste l'est.
        var harsher = level with { Par = level.Par / 100 };
        var notes = p.MigrateTo(PhysicsProfile.Current with { Version = 2 }, [harsher]);

        var after = p.On(harsher).Earned;
        Assert.False(after.HasFlag(Stars.Speed));
        Assert.True(after.HasFlag(Stars.Arrival));
        Assert.True(after.HasFlag(Stars.Beacons));
        Assert.Single(notes);
        Assert.Equal(2, p.PhysicsVersion);
    }

    [Fact]
    public void MigrationGrantsTheSpeedStarWhenTheNewParIsGenerous()
    {
        var level = Baked();
        var p = new Progress();
        p.Record(level, Stars.Arrival, 3.0);

        var generous = level with { Par = 100.0 };
        p.MigrateTo(PhysicsProfile.Current with { Version = 3 }, [generous]);

        Assert.True(p.On(generous).Earned.HasFlag(Stars.Speed));
    }

    [Fact]
    public void ARoundTripThroughJsonPreservesEverything()
    {
        var level = Baked();
        var p = new Progress { UnlockedWorlds = 2 };
        p.Settings = p.Settings with { Ghosts = false, Volume = 0.35 };
        p.Cosmetics.Add("trainee-doree");
        p.Grant(Aid.RevealHidden, 4);
        p.Record(level, Stars.Arrival | Stars.Hidden, 7.25);

        var back = Progress.Deserialize(p.Serialize());

        Assert.Equal(2, back.UnlockedWorlds);
        Assert.False(back.Settings.Ghosts);
        Assert.Equal(0.35, back.Settings.Volume);
        Assert.Equal(["trainee-doree"], back.Cosmetics);
        Assert.Equal(4, back.Count(Aid.RevealHidden));
        Assert.Equal(Stars.Arrival | Stars.Hidden, back.On(level).Earned);
        Assert.Equal(7.25, back.On(level).BestTime);
        Assert.False(back.Dirty);
    }

    /// <summary>
    /// Une sauvegarde illisible ne doit jamais empêcher le jeu de démarrer — c'est la
    /// seule chose pire que de perdre sa partie.
    /// </summary>
    [Fact]
    public void ACorruptSaveStartsAFreshGameInsteadOfThrowing()
    {
        var path = Path.Combine(Path.GetTempPath(), $"slingshot-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{ ceci n'est pas du JSON");

        try
        {
            var p = Progress.Load(path);
            Assert.Equal(0, p.TotalStars);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SavingThenLoadingFromDiskKeepsTheStars()
    {
        var level = Baked();
        var path = Path.Combine(Path.GetTempPath(), $"slingshot-{Guid.NewGuid():N}.json");

        try
        {
            var p = new Progress();
            p.Record(level, Stars.Arrival | Stars.Speed, 2.5);
            p.Save(path);
            Assert.False(p.Dirty);

            Assert.Equal(2, Progress.Load(path).On(level).StarCount);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ContinueLandsOnTheFirstUnfinishedLevel()
    {
        Level[] bank = [Baked(440), Baked(460), Baked(480)];
        var p = new Progress();

        Assert.Equal(0, p.FirstUnfinished(bank));
        p.Record(bank[0], Stars.Arrival, 3.0);
        Assert.Equal(1, p.FirstUnfinished(bank));
    }
}
