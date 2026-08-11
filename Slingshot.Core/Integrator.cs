namespace Slingshot.Core;

/// <summary>Comment un tir s'est terminé.</summary>
public enum ShotOutcome { Won, Crashed, Lost, TimedOut }

/// <summary>Ce qu'on sait d'un tir une fois qu'il est joué.</summary>
public readonly record struct ShotResult(
    ShotOutcome Outcome,
    int Steps,
    double Time,
    double Deviation,     // somme non signée des changements de cap, en degrés
    double Winding,       // enroulement signé maximal, en tours
    int Reversals,        // changements de signe de la vitesse en x
    double Backtrack,     // recul RÉEL en x, en pixels
    double Grazing,       // distance minimale à une surface, en pixels
    bool[] BeaconsHit)
{
    public bool Won => Outcome == ShotOutcome.Won;
}

/// <summary>
/// Velocity Verlet, d'ordre 2 et symplectique.
///
/// Correction d'une erreur de la première version de la note : Euler semi-implicite
/// ne fait PAS spiraler les orbites, il les fait précesser — c'est Euler explicite
/// qui spirale. Verlet reste le bon choix, mais pour l'autre raison : sa fidélité
/// à pas de temps égal garantit que la trajectoire prévisualisée et le tir réel
/// coïncident, donc que le par calculé à la cuisson est réellement atteignable.
/// </summary>
public sealed class Integrator(PhysicsProfile profile)
{
    private readonly PhysicsProfile p = profile;

    /// <summary>
    /// Un astre réduit à ce dont la boucle d'intégration a besoin. La masse et le
    /// produit G·m sont précalculés : les recalculer à chaque pas coûtait un facteur
    /// sept sur la cuisson, pour un résultat identique.
    /// </summary>
    private readonly record struct Attractor(double X, double Y, double Gm, double Radius2, double Radius);

    private Attractor[] Prepare(IReadOnlyList<Body> bodies)
    {
        var a = new Attractor[bodies.Count];
        for (int i = 0; i < bodies.Count; i++)
        {
            var b = bodies[i];
            var p = b.PositionAt(0);
            a[i] = new Attractor(p.X, p.Y, this.p.G * b.MassFor(this.p), b.Radius * b.Radius, b.Radius);
        }
        return a;
    }

    /// <summary>Accélération subie en un point, tous astres confondus.</summary>
    public Vec Acceleration(IReadOnlyList<Body> bodies, Vec at, double time = 0.0)
        => Acceleration(Prepare(bodies), at);

    private Vec Acceleration(Attractor[] attractors, Vec at)
    {
        double ax = 0, ay = 0;
        double soft2 = this.p.Softening2;

        for (int i = 0; i < attractors.Length; i++)
        {
            ref readonly var a = ref attractors[i];
            double dx = a.X - at.X, dy = a.Y - at.Y;
            double r2 = (dx * dx) + (dy * dy) + soft2;
            double inv = a.Gm / (r2 * Math.Sqrt(r2));
            ax += dx * inv;
            ay += dy * inv;
        }
        return new Vec(ax, ay);
    }

    /// <summary>
    /// Joue un tir jusqu'à son terme. <paramref name="path"/> reçoit la trajectoire
    /// si on la veut — la prévisualisation et le tir réel appellent cette méthode,
    /// ce qui rend la prédiction exacte plutôt qu'approchée.
    /// </summary>
    public ShotResult Fire(
        Level level,
        double angle,
        double power,
        List<Vec>? path = null,
        IReadOnlyList<Beacon>? beacons = null)
        => Fire(level.Bodies, level.Launcher, level.Target, angle, power, path, beacons);

    /// <inheritdoc cref="Fire(Level, double, double, List{Vec}?, IReadOnlyList{Beacon}?)"/>
    public ShotResult Fire(
        IReadOnlyList<Body> bodies,
        Vec launcher,
        Gate target,
        double angle,
        double power,
        List<Vec>? path = null,
        IReadOnlyList<Beacon>? beacons = null)
    {
        var attractors = Prepare(bodies);
        var pos = launcher;
        var vel = new Vec(Math.Cos(angle) * power, Math.Sin(angle) * power);
        var acc = Acceleration(attractors, pos);

        double dt = this.p.Dt;
        double deviation = 0, signed = 0, winding = 0, grazing = double.MaxValue;
        double xMax = pos.X, backtrack = 0;
        int reversals = 0;
        var prevVel = vel;
        var hit = new bool[beacons?.Count ?? 0];

        // Bornes de l'aire de jeu. L'aire déborde l'écran et c'est le zoom qui la
        // rend lisible : la vraie objection n'était pas que le satellite sorte,
        // mais que le joueur le perde de vue.
        double bx = SlingshotBounds.HalfWidth(this.p);
        double by = SlingshotBounds.HalfHeight(this.p);

        int maxSteps = this.p.EffectiveMaxSteps;

        for (int step = 0; step < maxSteps; step++)
        {
            var next = pos + (vel * dt) + (acc * (0.5 * dt * dt));
            var nextAcc = Acceleration(attractors, next);
            double oldVx = vel.X;
            vel += (acc + nextAcc) * (0.5 * dt);

            double da = Math.Atan2(vel.Y, vel.X) - Math.Atan2(prevVel.Y, prevVel.X);
            while (da > Math.PI)
                da -= 2 * Math.PI;
            while (da < -Math.PI)
                da += 2 * Math.PI;
            deviation += Math.Abs(da);
            signed += da;
            winding = Math.Max(winding, Math.Abs(signed));
            prevVel = vel;

            if (oldVx * vel.X < 0)
                reversals++;
            if (next.X > xMax)
                xMax = next.X;
            else
                backtrack = Math.Max(backtrack, xMax - next.X);

            for (int i = 0; i < attractors.Length; i++)
            {
                ref readonly var a = ref attractors[i];
                double gx = next.X - a.X, gy = next.Y - a.Y;
                grazing = Math.Min(grazing, Math.Sqrt((gx * gx) + (gy * gy)) - a.Radius);
            }

            if (beacons is not null)
            {
                for (int i = 0; i < beacons.Count; i++)
                {
                    if (Geometry.SegmentHitsCircle(pos, next, beacons[i].Centre, beacons[i].Radius))
                        hit[i] = true;
                }
            }

            if (Geometry.SegmentCrossesGate(pos, next, target))
            {
                path?.Add(next);
                return Finish(ShotOutcome.Won, step);
            }

            for (int i = 0; i < attractors.Length; i++)
            {
                ref readonly var a = ref attractors[i];
                if (Geometry.SegmentPointDistance2(pos, next, new Vec(a.X, a.Y)) <= a.Radius2)
                {
                    path?.Add(next);
                    return Finish(ShotOutcome.Crashed, step);
                }
            }

            pos = next;
            acc = nextAcc;
            path?.Add(pos);

            if (pos.X < -bx || pos.X > SlingshotBounds.Width + bx ||
                pos.Y < -by || pos.Y > SlingshotBounds.Height + by)
            {
                return Finish(ShotOutcome.Lost, step);
            }
        }

        return Finish(ShotOutcome.TimedOut, maxSteps);

        ShotResult Finish(ShotOutcome outcome, int steps) => new(
            outcome, steps, steps * dt,
            deviation * 180.0 / Math.PI,
            winding / (2 * Math.PI),
            reversals, backtrack,
            grazing == double.MaxValue ? 0 : grazing,
            hit);
    }
}

/// <summary>
/// Le cadre de référence. La toile virtuelle est fixée une fois pour toutes ;
/// l'aire de jeu la déborde d'un facteur donné par le profil de physique.
/// </summary>
public static class SlingshotBounds
{
    public const double Width = 920.0;
    public const double Height = 440.0;

    public static double HalfWidth(PhysicsProfile p)
        => (Width * (p.AreaScale - 1) / 2) + p.OutOfBoundsMargin;

    public static double HalfHeight(PhysicsProfile p)
        => (Height * (p.AreaScale - 1) / 2) + p.OutOfBoundsMargin;
}
