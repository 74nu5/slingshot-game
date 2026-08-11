using Slingshot.Core;

namespace Slingshot.Core.Tests;

public class TelemetryTests
{
    private static Attempt Shot(string level, Stars stars, double toFinish = 2.0, int index = 0) =>
        new(level, toFinish, 3, 0.4, 260, stars == Stars.None ? ShotOutcome.Lost : ShotOutcome.Won,
            4.2, stars, 10 + index);

    [Fact]
    public void AttemptsBeforeTheFirstWinAreCountedInOrder()
    {
        var report = Telemetry.Analyse([
            Shot("a", Stars.None), Shot("a", Stars.None),
            Shot("a", Stars.Arrival), Shot("a", Stars.Arrival | Stars.Beacons)
        ]).Single();

        Assert.Equal(4, report.Attempts);
        Assert.Equal(3, report.ToFirstWin);
        Assert.Equal(4, report.ToBeacons);
        Assert.False(report.Abandoned);
    }

    [Fact]
    public void ALevelNeverWonIsAnAbandon()
    {
        var report = Telemetry.Analyse([Shot("b", Stars.None), Shot("b", Stars.None)]).Single();

        Assert.True(report.Abandoned);
        Assert.Equal(0, report.ToFirstWin);
    }

    /// <summary>
    /// Les abandons sont exclus de la corrélation : leur « nombre de tentatives avant
    /// réussite » n'existe pas, et le remplacer par le total transformerait le niveau
    /// que personne n'a fini en niveau facile.
    /// </summary>
    [Fact]
    public void AbandonedLevelsAreExcludedFromTheCorrelation()
    {
        var reports = Telemetry.Analyse([
            Shot("a", Stars.Arrival, toFinish: 1.0),
            Shot("b", Stars.None, toFinish: 5.0), Shot("b", Stars.None, toFinish: 5.0),
            Shot("c", Stars.Arrival, toFinish: 3.0)
        ]);

        Assert.Equal(1.0 / 3, Telemetry.AbandonRate(reports), 3);
        Assert.Equal(2, Telemetry.FinishCorrelation(reports).Pairs);
    }

    /// <summary>
    /// La raison d'être des deux coefficients. Sur une progression volontairement non
    /// linéaire — celle qu'on attend d'un jeu de précision — un modèle qui CLASSE
    /// parfaitement les niveaux obtient Spearman 1, mais un Pearson médiocre. Écrire
    /// Pearson seul, ce qu'on écrit par réflexe, aurait fait jeter un modèle correct.
    /// </summary>
    [Fact]
    public void APerfectlyMonotoneModelScoresOneOnSpearmanButNotOnPearson()
    {
        var c = Telemetry.Correlate([(1.0, 2.0), (2.0, 5.0), (3.0, 9.0), (4.0, 40.0), (5.0, 41.0)]);

        Assert.Equal(1.0, c.Spearman, 3);
        Assert.Equal(0.920, c.Pearson, 3);
    }

    [Fact]
    public void AnInvertedModelScoresMinusOne()
        => Assert.Equal(-1.0, Telemetry.Correlate([(1.0, 9.0), (2.0, 5.0), (3.0, 1.0)]).Spearman, 3);

    [Fact]
    public void TiedPredictionsDoNotBreakTheRanking()
    {
        var c = Telemetry.Correlate([(2.0, 1.0), (2.0, 2.0), (2.0, 3.0)]);
        Assert.Equal(0.0, c.Spearman, 3);
    }

    /// <summary>
    /// Sous dix niveaux, un coefficient ne dit rien. Le rapport doit le dire lui-même :
    /// sans quoi on prendra le bruit d'une soirée de tests pour une validation.
    /// </summary>
    [Fact]
    public void ASmallSampleIsReportedAsInconclusive()
        => Assert.Contains("trop peu", new Correlation(4, 0.95, 0.95).Verdict);

    [Fact]
    public void AttemptsSurviveAWriteAndReadCycle()
    {
        var path = Path.Combine(Path.GetTempPath(), $"slingshot-{Guid.NewGuid():N}.jsonl");

        try
        {
            using (var t = new Telemetry(path))
            {
                t.Record(new Attempt("abc123", 3.4, 2, -0.55, 312.5, ShotOutcome.Crashed, 1.75, Stars.None, 42.1));
                t.Record(new Attempt("abc123", 3.4, 2, 0.25, 260.0, ShotOutcome.Won, 4.5,
                                     Stars.Arrival | Stars.Speed, 61.0));
            }

            var back = Telemetry.Read(path);
            Assert.Equal(2, back.Count);
            Assert.Equal("abc123", back[0].LevelId);
            Assert.Equal(-0.55, back[0].Angle, 4);
            Assert.Equal(312.5, back[0].Power, 3);
            Assert.Equal(ShotOutcome.Crashed, back[0].Outcome);
            Assert.Equal(Stars.Arrival | Stars.Speed, back[1].Stars);
            Assert.Equal(61.0, back[1].Elapsed, 1);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Une ligne tronquée par un plantage ne doit pas emporter le journal entier.</summary>
    [Fact]
    public void ATruncatedLineIsSkippedRatherThanFatal()
    {
        var path = Path.Combine(Path.GetTempPath(), $"slingshot-{Guid.NewGuid():N}.jsonl");

        try
        {
            using (var t = new Telemetry(path))
                t.Record(new Attempt("abc", 1.0, 1, 0.1, 200, ShotOutcome.Won, 3.0, Stars.Arrival, 5.0));

            File.AppendAllText(path, "{\"level\":\"abc\",\"tf\":1.0,\"tc\"" + Environment.NewLine);
            Assert.Single(Telemetry.Read(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TheReportNamesEveryLevelItSaw()
    {
        var text = Telemetry.Describe(Telemetry.Analyse([Shot("aaa", Stars.Arrival), Shot("bbb", Stars.None)]));

        Assert.Contains("aaa", text);
        Assert.Contains("bbb", text);
        Assert.Contains("TERMINER", text);
    }
}
