using Slingshot.Core;

namespace Slingshot.Core.Tests;

public class GeneratorTests
{
    private static Generator Make() =>
        new(PhysicsProfile.Current, new Solver(PhysicsProfile.Current));

    [Fact]
    public void DrawnBodiesStayClearOfLauncherGateAndEachOther()
    {
        var generator = Make();
        var rng = new Random(1234);

        for (int n = 0; n < 200; n++)
        {
            var draft = generator.Draw(rng);
            Assert.InRange(draft.Bodies.Count, 0, 4);

            foreach (var b in draft.Bodies)
            {
                Assert.True((b.Centre - draft.Launcher).Length > b.Radius,
                    "un astre collé au lanceur rendrait le niveau injouable");
                Assert.True(b.Centre.X + b.Radius < draft.Target.X,
                    "un astre débordant sur la porte n'a pas de sens");
            }

            for (int i = 0; i < draft.Bodies.Count; i++)
            {
                for (int j = i + 1; j < draft.Bodies.Count; j++)
            {
                var a = draft.Bodies[i];
                var b = draft.Bodies[j];
                Assert.True((a.Centre - b.Centre).Length >= a.Radius + b.Radius,
                    "deux astres ne doivent pas s'interpénétrer");
            }
            }
        }
    }

    /// <summary>
    /// Le filtre le plus important du générateur : un niveau gagné en visant la porte
    /// n'utilise pas la gravité. C'est le rejet qui écarte le plus de candidats après
    /// l'absence de second bassin.
    /// </summary>
    [Fact]
    public void ALevelWonByAimingStraightIsRejected()
    {
        // Rien sur le trajet : le tir direct passe forcément.
        var empty = new LevelDraft(
            [new Body(new Vec(300, 60), 20, 0.5)],
            new Vec(44, 220),
            new Gate(SlingshotBounds.Width - 30, 220, 46));

        var solver = new Solver(PhysicsProfile.Current);
        Assert.True(solver.DirectShotWins(empty));
        Assert.Null(Make().Evaluate(empty));
    }

    /// <summary>
    /// Le cœur de la demande : plus la campagne avance, plus la trajectoire à concevoir
    /// pour décrocher une étoile est tortueuse. On vérifie la tendance sur l'ensemble,
    /// pas bande à bande — un tirage aléatoire ne garantit pas la monotonie stricte.
    /// </summary>
    [Fact]
    public void CampaignGetsHarderToFinishAndToComplete()
    {
        var generator = Make();
        var pool = generator.DrawPool(attempts: 160, seed: 20260726);
        Assert.True(pool.Count >= 60, $"vivier trop maigre pour conclure : {pool.Count}");

        var campaign = generator.Compose(pool);
        Assert.Equal(Solver.Bands.Length * 5, campaign.Count);

        var first = campaign.Where(l => l.Band <= 2).ToList();
        var last = campaign.Where(l => l.Band >= 5).ToList();

        Assert.True(first.Average(l => l.Difficulty.ToFinish) < last.Average(l => l.Difficulty.ToFinish),
            "la difficulté pour terminer doit croître");
        Assert.True(first.Average(l => (double)l.Difficulty.ToComplete) < last.Average(l => (double)l.Difficulty.ToComplete),
            "la complexité des routes d'étoiles doit croître");
    }

    /// <summary>
    /// La variété ne vient pas d'un quota mais des formes autorisées par bande :
    /// les premières interdisent le tortueux, les dernières interdisent le simple.
    /// </summary>
    [Fact]
    public void EarlyBandsAvoidTheContortedAndLateBandsAvoidTheObvious()
    {
        var generator = Make();
        var campaign = generator.Compose(generator.DrawPool(attempts: 160, seed: 20260726));

        var early = campaign.Where(l => l.Band <= 2).Select(l => l.Difficulty.Family).ToList();
        var late = campaign.Where(l => l.Band == 6).Select(l => l.Difficulty.Family).ToList();

        Assert.DoesNotContain(early, f => f.StartsWith(Shapes.Backtrack));
        Assert.DoesNotContain(late, f => f.StartsWith(Shapes.Direct));

        Assert.True(campaign.Select(l => l.Difficulty.Family).Distinct().Count() >= 5,
            "une campagne d'une seule famille serait monotone");
    }

    /// <summary>Tout niveau composé doit porter ses trois balises et rester chargeable.</summary>
    [Fact]
    public void EveryComposedLevelIsSelfConsistent()
    {
        var generator = Make();
        var campaign = generator.Compose(generator.DrawPool(attempts: 120, seed: 7));

        Assert.NotEmpty(campaign);
        foreach (var level in campaign)
        {
            Assert.True(level.Accepts(PhysicsProfile.Current));
            Assert.Equal(3, level.Visible.Count);
            Assert.True(level.Par > 0);
            Assert.InRange(level.Band, 1, Solver.Bands.Length);
        }
    }
}
