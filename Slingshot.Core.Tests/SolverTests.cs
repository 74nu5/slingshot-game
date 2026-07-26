using Slingshot.Core;

namespace Slingshot.Core.Tests;

/// <summary>
/// Le solveur C# doit retrouver ce que le bac à sable a mesuré pendant la conception.
/// Ces niveaux viennent de la banque cuite, avec les valeurs qu'elle porte.
/// </summary>
public class SolverTests
{
    private static readonly Vec Launcher = new(44, 220);
    private static readonly Gate Target = new(SlingshotBounds.Width - 30, 0, 46);

    private static LevelDraft Draft(double targetY, params (double x, double y, double r, double d)[] bodies)
        => new(
            bodies.Select(b => new Body(new Vec(b.x, b.y), b.r, b.d)).ToList(),
            Launcher,
            Target with { Y = targetY });

    /// <summary>Niveau 1 de la banque : DIRECTE+RASANTE, 10 px de marge, 75 % de concentration.</summary>
    private static LevelDraft Level01() => Draft(113, (339, 67, 35, 0.57));

    /// <summary>Niveau 30 : le plus fragmenté, 2,83 px de marge et 7 % de concentration.</summary>
    private static LevelDraft Level30() => Draft(370, (273, 261, 47, 1.62), (335, 168, 28, 3.26), (612, 349, 47, 2.86));

    [Fact]
    public void SweepFindsSolutionsOnAKnownLevel()
    {
        var sweep = new Solver(PhysicsProfile.Current).Run(Level01());

        Assert.True(sweep.Solvable);
        Assert.InRange(sweep.Par, 1.5, 2.5);
        Assert.InRange(sweep.ToleranceInPixels, 8.0, 12.0);      // banque : 10 px
        Assert.InRange(sweep.Concentration, 0.60, 0.90);         // banque : 0,75
        Assert.InRange(sweep.IntuitionDegrees, 0.0, 4.0);        // banque : 1,3°
    }

    [Fact]
    public void FragmentedLevelHasLowConcentrationAndTightMargin()
    {
        var sweep = new Solver(PhysicsProfile.Current).Run(Level30());

        Assert.True(sweep.Solvable);
        Assert.True(sweep.Concentration < 0.30,
            $"le niveau 30 est le plus éclaté de la banque (7 % en cuisson), mesuré {sweep.Concentration:P0}");
        Assert.True(sweep.ToleranceInPixels < 5.0,
            $"marge attendue sous 5 px, mesuré {sweep.ToleranceInPixels:F2}");
    }

    /// <summary>
    /// La marge en pixels de souris doit être stable quand le maillage change — c'est
    /// exactement ce que les deux métriques précédentes ne faisaient pas. Le nombre de
    /// cellules d'un bassin variait d'un facteur 60, son étendue angulaire d'un facteur 4.
    /// </summary>
    [Fact]
    public void PrecisionIsStableAcrossPhysicsNeighbourhood()
    {
        var draft = Level01();
        var a = new Solver(PhysicsProfile.Current).Run(draft).ToleranceInPixels;
        var b = new Solver(PhysicsProfile.Current with { Dt = 1.0 / 150.0, MaxSteps = 3000 }).Run(draft).ToleranceInPixels;

        Assert.InRange(Math.Abs(a - b) / a, 0.0, 0.15);
    }

    [Fact]
    public void BakeProducesFourStarsWorthOfContent()
    {
        var level = new Solver(PhysicsProfile.Current).Bake(Level30(), band: 6);

        Assert.NotNull(level);
        Assert.Equal(PhysicsProfile.Current.Version, level.PhysicsVersion);
        Assert.Equal(3, level.Visible.Count);
        Assert.True(level.Par > 0);

        // Les balises sont posées sur une trajectoire connue : elle doit les traverser.
        var routes = new Solver(PhysicsProfile.Current);
        var sweep = routes.Run(Level30());
        var chosen = routes.ChooseRoutes(Level30(), sweep, 6);
        Assert.NotNull(chosen);

        var shot = new Integrator(PhysicsProfile.Current).Fire(
            level, chosen.BeaconRoute.Angle, chosen.BeaconRoute.Power,
            path: null, beacons: level.Visible);

        Assert.True(shot.Won, "la route des balises doit franchir la porte");
        Assert.All(shot.BeaconsHit, hit => Assert.True(hit,
            "une balise posée sur cette trajectoire doit être traversée par elle"));
    }

    /// <summary>
    /// Le bornage n'est pas décoratif : sans lui, maximiser la déviation choisissait
    /// des routes de 36 s et 3,5 tours d'orbite. La bande 1 doit rester bien plus sage
    /// que la bande 6.
    /// </summary>
    [Fact]
    public void EarlyBandsGetTamerBeaconRoutes()
    {
        var solver = new Solver(PhysicsProfile.Current);
        var draft = Level30();
        var sweep = solver.Run(draft);

        var early = solver.ChooseRoutes(draft, sweep, 1);
        var late = solver.ChooseRoutes(draft, sweep, 6);

        Assert.NotNull(early);
        Assert.NotNull(late);
        Assert.True(early.BeaconRoute.Time <= late.BeaconRoute.Time + 1e-9,
            $"bande 1 : {early.BeaconRoute.Time:F2} s · bande 6 : {late.BeaconRoute.Time:F2} s");
        Assert.True(early.BeaconRoute.Reversals <= Solver.MaxBeaconReversals);
        Assert.True(late.BeaconRoute.Reversals <= Solver.MaxBeaconReversals);
    }

    [Theory]
    [InlineData(90, 0, 0, Shapes.Direct)]
    [InlineData(180, 0, 0, Shapes.Sling)]
    [InlineData(400, 0, 0, Shapes.DoubleSling)]
    [InlineData(400, 0, 200, Shapes.Backtrack)]   // le recul l'emporte sur la déviation
    public void FamilyReadsTheBeaconRoute(double deviation, double grazing, double backtrack, string expected)
    {
        var shot = new WinningShot(0, 0, 0, 0, 1, deviation, 0, 0, backtrack, grazing);
        Assert.StartsWith(expected, Solver.Family(shot));
    }

    [Fact]
    public void GrazingAddsAModifierRatherThanReplacingTheShape()
    {
        var shot = new WinningShot(0, 0, 0, 0, 1, Deviation: 180, Winding: 0,
            Reversals: 0, Backtrack: 0, Grazing: 10);
        Assert.Equal($"{Shapes.Sling}+{Shapes.Grazing}", Solver.Family(shot));
    }
}
