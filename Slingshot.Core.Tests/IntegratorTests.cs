using Slingshot.Core;

namespace Slingshot.Core.Tests;

public class IntegratorTests
{
    /// <summary>
    /// Le test que le document réclame : une orbite circulaire doit rester circulaire
    /// sur 100 tours à 0,1 % près. C'est le seul endroit du projet où un bug est à la
    /// fois invisible et dévastateur — une dérive lente fausserait tous les pars sans
    /// que rien ne le signale.
    ///
    /// On travaille ici sur un champ central pur, sans adoucissement : l'orbite exacte
    /// est alors connue analytiquement et sert de référence.
    /// </summary>
    [Fact]
    public void CircularOrbitStaysCircularOverHundredTurns()
    {
        var profile = PhysicsProfile.Current with { Softening = 0.0, MaxSteps = int.MaxValue };
        var integrator = new Integrator(profile);

        var centre = new Vec(0, 0);
        const double radius = 200.0;

        // Un astre dont on choisit la densité pour obtenir le GM voulu.
        var body = new Body(centre, Radius: 10.0, Density: 1.0);
        double gm = profile.G * body.MassFor(profile);
        double speed = Math.Sqrt(gm / radius);
        double period = 2 * Math.PI * radius / speed;

        IReadOnlyList<Body> bodies = [body];
        var pos = new Vec(radius, 0);
        var vel = new Vec(0, speed);
        var acc = integrator.Acceleration(bodies, pos);

        double dt = profile.Dt;
        int steps = (int)(100 * period / dt);
        double minR = double.MaxValue, maxR = double.MinValue;

        for (int i = 0; i < steps; i++)
        {
            var next = pos + vel * dt + acc * (0.5 * dt * dt);
            var nextAcc = integrator.Acceleration(bodies, next);
            vel += (acc + nextAcc) * (0.5 * dt);
            pos = next;
            acc = nextAcc;

            double r = pos.Length;
            minR = Math.Min(minR, r);
            maxR = Math.Max(maxR, r);
        }

        double drift = (maxR - minR) / radius;
        Assert.True(drift < 0.001,
            $"Dérive du rayon orbital de {drift:P4} sur 100 tours — au-delà de 0,1 %, " +
            $"les pars calculés ne seraient plus atteignables. min={minR:F3} max={maxR:F3}");
    }

    /// <summary>
    /// La porte se franchit dans les deux sens : une trajectoire qui boucle et revient
    /// par la droite compte. Mesuré sur le niveau Corridor, 8 solutions sur 180 à
    /// l'échelle 1 et 24 à l'échelle 3 arrivaient par derrière et étaient rejetées.
    /// </summary>
    [Theory]
    [InlineData(880.0, 900.0, true)]   // gauche → droite
    [InlineData(900.0, 880.0, true)]   // droite → gauche
    [InlineData(880.0, 889.0, false)]  // n'atteint pas le plan
    [InlineData(895.0, 910.0, false)]  // déjà au-delà : aucune traversée
    public void GateIsCrossedInBothDirections(double x0, double x1, bool expected)
    {
        var gate = new Gate(X: 890.0, Y: 220.0, HalfHeight: 46.0);
        var a = new Vec(x0, 220.0);
        var b = new Vec(x1, 220.0);
        Assert.Equal(expected, Geometry.SegmentCrossesGate(a, b, gate));
    }

    /// <summary>
    /// Un passage rapide ne doit pas traverser une balise sans la déclencher : on teste
    /// le segment parcouru, pas la position au pas. Ici le satellite saute par-dessus
    /// l'anneau en un seul pas.
    /// </summary>
    [Fact]
    public void FastPassStillHitsTheBeacon()
    {
        var beacon = new Beacon(new Vec(500, 220));
        var before = new Vec(480, 220);
        var after = new Vec(520, 220);   // 40 px en un pas, l'anneau en fait 15

        Assert.False(
            (before - beacon.Centre).Length <= beacon.Radius ||
            (after - beacon.Centre).Length <= beacon.Radius,
            "les deux extrémités sont hors de l'anneau : un test ponctuel raterait");

        Assert.True(Geometry.SegmentHitsCircle(before, after, beacon.Centre, beacon.Radius));
    }
}
