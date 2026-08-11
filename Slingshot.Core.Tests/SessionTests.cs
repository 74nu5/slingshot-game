using Slingshot.Core;

namespace Slingshot.Core.Tests;

public class SessionTests
{
    private static Level BakedLevel()
    {
        var draft = new LevelDraft(
            [new Body(new Vec(460, 220), 50, 1.0)],
            new Vec(44, 220),
            new Gate(SlingshotBounds.Width - 30, 220, 46));

        return new Solver(PhysicsProfile.Current).Bake(draft, band: 3)
               ?? throw new InvalidOperationException("le niveau témoin doit être cuisinable");
    }

    private static Session Fresh() => new(BakedLevel(), PhysicsProfile.Current);

    /// <summary>
    /// La prévisualisation et le tir doivent emprunter le même chemin — c'est la
    /// condition pour que le par soit atteignable. On vérifie que les premiers points
    /// coïncident exactement.
    /// </summary>
    [Fact]
    public void PreviewIsThePrefixOfTheRealShot()
    {
        var s = Fresh();
        s.Aim(0.3, 250);

        var preview = s.Preview();
        s.Fire();

        Assert.NotEmpty(preview);
        Assert.True(preview.Count <= s.Path.Count);
        for (int i = 0; i < preview.Count; i++)
            Assert.Equal(preview[i], s.Path[i]);
    }

    /// <summary>
    /// Le tir gagnant est le fantôme le plus précieux : c'est la référence depuis
    /// laquelle le joueur ira chercher les balises manquantes, puisque les quatre
    /// étoiles se gagnent sur des tirs différents. Le traiter comme les autres le ferait
    /// disparaître six essais plus tard, exactement quand il sert le plus.
    /// </summary>
    [Fact]
    public void AWinningGhostSurvivesABufferFullOfLaterFailures()
    {
        var level = BakedLevel();
        var s = new Session(level, PhysicsProfile.Current);

        var winner = new Solver(PhysicsProfile.Current)
            .Run(new LevelDraft(level.Bodies, level.Launcher, level.Target))
            .Winners[0];

        s.Aim(winner.Angle, winner.Power);
        s.Fire();
        while (!s.Advance(4000))
        {
        }
        Assert.True(s.LastResult!.Value.Won, "le tir de référence doit gagner");

        // Bien plus d'échecs que la mémoire n'en contient.
        for (int i = 0; i < Session.MaxGhosts + 4; i++)
        {
            s.Aim(-1.4 + (i * 0.01), Solver.PowerMax);
            s.Fire();
            while (!s.Advance(4000))
            {
            }
        }

        Assert.Equal(Session.MaxGhosts, s.Ghosts.Count);
        Assert.Contains(s.Ghosts, g => g.Outcome == ShotOutcome.Won);
    }

    [Fact]
    public void OnceEveryGhostHasWonTheOldestIsStillTheOneDropped()
    {
        var level = BakedLevel();
        var s = new Session(level, PhysicsProfile.Current);

        var winners = new Solver(PhysicsProfile.Current)
            .Run(new LevelDraft(level.Bodies, level.Launcher, level.Target))
            .Winners;

        for (int i = 0; i <= Session.MaxGhosts; i++)
        {
            var w = winners[i % winners.Count];
            s.Aim(w.Angle, w.Power);
            s.Fire();
            while (!s.Advance(4000))
            {
            }
        }

        Assert.Equal(Session.MaxGhosts, s.Ghosts.Count);
        Assert.All(s.Ghosts, g => Assert.Equal(ShotOutcome.Won, g.Outcome));
    }

    /// <summary>
    /// La visée du dernier tir survit à la visée en cours. C'est ce qui permet au joueur
    /// de lire « je viens de tirer à -17,6° et 189, j'essaie 10 de moins » plutôt que de
    /// retâtonner à l'œil — les fantômes montrent la forme d'un essai, jamais l'entrée
    /// qui l'a produite.
    /// </summary>
    [Fact]
    public void TheLastShotKeepsItsOwnAngleAndPowerWhileAimingAgain()
    {
        var s = Fresh();
        s.Aim(0.25, 260);
        s.Fire();

        s.Aim(-0.10, 310);

        Assert.Equal(0.25, s.LastAngle, 6);
        Assert.Equal(260, s.LastPower, 6);
        Assert.Equal(-0.10, s.AimAngle, 6);
        Assert.Equal(310, s.AimPower, 6);
    }

    [Fact]
    public void BeforeTheFirstShotThereIsNoLastShot()
    {
        var s = Fresh();
        s.Aim(0.4, 300);

        Assert.Equal(0, s.Attempts);
        Assert.Equal(0, s.LastPower);
    }

    [Fact]
    public void PreviewShowsOnlyTheAgreedSliceOfFlight()
    {
        var s = Fresh();
        s.Aim(0.1, 300);
        int expected = (int)(Session.PreviewSeconds / PhysicsProfile.Current.Dt);
        Assert.True(s.Preview().Count <= expected);
    }

    [Fact]
    public void AimingFromAPointDerivesAngleAndPower()
    {
        var s = Fresh();
        s.AimAt(s.Level.Launcher + new Vec(100, 0));

        Assert.Equal(0.0, s.AimAngle, 6);
        Assert.Equal(100 * Solver.DragToPower, s.AimPower, 6);
    }

    [Fact]
    public void PowerIsClampedToWhatTheSolverExplored()
    {
        var s = Fresh();
        s.AimAt(s.Level.Launcher + new Vec(5000, 0));
        Assert.Equal(Solver.PowerMax, s.AimPower, 6);

        s.AimAt(s.Level.Launcher + new Vec(1, 0));
        Assert.Equal(Solver.PowerMin, s.AimPower, 6);
    }

    /// <summary>Le fil rouge du confort : rien ne doit obliger à attendre la fin d'un vol raté.</summary>
    [Fact]
    public void RetryIsAvailableMidFlightAndCostsNothing()
    {
        var s = Fresh();
        s.Aim(-0.6, 430);
        s.Fire();
        s.Advance(5);

        Assert.True(s.InFlight);
        s.Retry();

        Assert.False(s.InFlight);
        Assert.Equal(0, s.FlightIndex);
        Assert.Empty(s.Path);
        Assert.Single(s.Ghosts);      // la tentative avortée reste visible
    }

    [Fact]
    public void GhostsAccumulateThenForgetTheOldest()
    {
        var s = Fresh();
        for (int i = 0; i < Session.MaxGhosts + 3; i++)
        {
            s.Aim(-0.5 + (i * 0.05), 300);
            s.Fire();
            while (!s.Advance(500))
            {
            }
        }

        Assert.Equal(Session.MaxGhosts, s.Ghosts.Count);
        Assert.Equal(Session.MaxGhosts + 3, s.Attempts);
    }

    [Fact]
    public void ClearingGhostsKeepsTheStarsAlreadyWon()
    {
        var s = Fresh();
        s.Aim(0.2, 250);
        s.Fire();
        while (!s.Advance(500))
        {
        }

        var before = s.Earned;
        s.ClearGhosts();

        Assert.Empty(s.Ghosts);
        Assert.Equal(before, s.Earned);
    }

    /// <summary>
    /// Les quatre étoiles sont indépendantes et se cumulent sur des tirs différents :
    /// exiger qu'un même tir soit à la fois le plus rapide et le plus élégant serait
    /// contradictoire, c'est le point que la mesure avait tranché en conception.
    /// </summary>
    [Fact]
    public void StarsAccumulateAcrossAttempts()
    {
        var s = Fresh();
        var solver = new Solver(PhysicsProfile.Current);
        var draft = new LevelDraft(s.Level.Bodies, s.Level.Launcher, s.Level.Target);
        var sweep = solver.Run(draft);
        var routes = solver.ChooseRoutes(draft, sweep, 3)!;

        // Le tir du par donne l'étoile de vitesse.
        s.Aim(routes.Fastest.Angle, routes.Fastest.Power);
        s.Fire();
        while (!s.Advance(500))
        {
        }
        Assert.True(s.Earned.HasFlag(Stars.Arrival));
        Assert.True(s.Earned.HasFlag(Stars.Speed));

        // La route des balises donne celle d'élégance, sur un AUTRE tir.
        s.Aim(routes.BeaconRoute.Angle, routes.BeaconRoute.Power);
        s.Fire();
        while (!s.Advance(500))
        {
        }

        Assert.True(s.LastStars.HasFlag(Stars.Beacons),
            "les balises sont posées sur cette trajectoire : elle doit les traverser");
        Assert.True(s.Earned.HasFlag(Stars.Speed),
            "l'étoile de vitesse acquise plus tôt ne doit pas se perdre");
        Assert.True(s.Earned.HasFlag(Stars.Beacons));
    }

    /// <summary>Une balise s'allume au passage, pas au bilan : sinon le joueur ne peut pas corriger.</summary>
    [Fact]
    public void BeaconsLightUpProgressivelyDuringFlight()
    {
        var s = Fresh();
        var solver = new Solver(PhysicsProfile.Current);
        var draft = new LevelDraft(s.Level.Bodies, s.Level.Launcher, s.Level.Target);
        var routes = solver.ChooseRoutes(draft, solver.Run(draft), 3)!;

        s.Aim(routes.BeaconRoute.Angle, routes.BeaconRoute.Power);
        s.Fire();

        Assert.All(s.BeaconsLit, lit => Assert.False(lit));

        int litCount = 0, previous = 0;
        while (!s.Advance(1))
        {
            int now = s.BeaconsLit.Count(b => b);
            Assert.True(now >= previous, "une balise allumée ne doit pas s'éteindre");
            previous = now;
        }
        litCount = s.BeaconsLit.Take(s.Level.Visible.Count).Count(b => b);
        Assert.Equal(s.Level.Visible.Count, litCount);
    }

    [Fact]
    public void FiringWhileInFlightArchivesTheAbandonedAttempt()
    {
        var s = Fresh();
        s.Aim(0.2, 250);
        s.Fire();
        s.Advance(4);
        s.Aim(-0.2, 300);
        s.Fire();

        Assert.Single(s.Ghosts);
        Assert.True(s.InFlight);
        Assert.Equal(2, s.Attempts);
    }
}
