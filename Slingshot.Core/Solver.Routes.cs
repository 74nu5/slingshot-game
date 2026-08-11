namespace Slingshot.Core;

/// <summary>Les deux routes que le solveur retient, et les balises qu'il y pose.</summary>
public sealed record Routes(
    WinningShot Fastest,
    WinningShot BeaconRoute,
    WinningShot? HiddenRoute,
    IReadOnlyList<Beacon> Visible,
    Beacon? Hidden);

public sealed partial class Solver
{
    /// <summary>Le bornage des routes d'étoiles, desserré à mesure que la campagne avance.</summary>
    public readonly record struct Band(
        int Index,
        double BeaconTimeRatio,
        double BeaconTurns,
        double HiddenTimeRatio,
        double HiddenTurns);

    public static readonly Band[] Bands =
    [
        new(1, 2.0, 0.5,  3.0, 0.8),
        new(2, 2.5, 0.7,  4.0, 1.1),
        new(3, 3.0, 1.0,  5.0, 1.5),
        new(4, 4.0, 1.4,  6.5, 2.0),
        new(5, 5.5, 1.8,  8.0, 2.6),
        new(6, 7.0, 2.5, 10.0, 3.2),
    ];

    /// <summary>Au-delà, le zigzag n'est plus reproductible — et cette étoile est obligatoire.</summary>
    public const int MaxBeaconReversals = 3;

    private const double BeaconRadius = 15.0;
    private const double BeaconSpacing = 95.0;   // entre deux balises
    private const double BeaconClearance = 24.0; // autour d'un astre

    /// <summary>
    /// Choisit un tir sous contrainte, en desserrant par paliers plutôt qu'en
    /// échouant. Sans bornage, maximiser la déviation sélectionne des monstres :
    /// mesuré jusqu'à 39 s de vol et 5,4 tours d'orbite, impossibles à concevoir
    /// avec 1,5 s de prévisualisation.
    /// </summary>
    private static WinningShot? Bounded(
        IReadOnlyList<WinningShot> pool,
        double par,
        double timeRatio,
        double turns,
        Func<WinningShot, double> score,
        Func<WinningShot, bool>? filter = null)
    {
        var basePool = filter is null ? pool : pool.Where(filter).ToList();
        if (basePool.Count == 0)
            return null;

        foreach (var (r, t) in new[] { (timeRatio, turns), (timeRatio * 1.6, turns * 1.6), (1e9, 1e9) })
        {
            WinningShot? best = null;
            double bestScore = double.MinValue;
            foreach (var s in basePool)
            {
                if (s.Time > par * r || s.Winding > t)
                    continue;
                double v = score(s);
                if (v > bestScore)
                {
                    bestScore = v;
                    best = s;
                }
            }
            if (best is not null)
                return best;
        }
        return null;
    }

    /// <summary>
    /// Détermine les deux routes et pose les quatre balises. Rend <c>null</c> si le
    /// niveau ne peut pas porter ses quatre étoiles — pas de second bassin trouvable,
    /// ou pas de place pour trois anneaux.
    /// </summary>
    public Routes? ChooseRoutes(LevelDraft draft, Sweep sweep, int bandIndex)
    {
        if (!sweep.Solvable)
            return null;

        var band = Bands[Math.Clamp(bandIndex, 1, Bands.Length) - 1];
        var fastest = sweep.Winners.MinBy(w => w.Time);

        // Les balises visibles doivent être sur une route TROUVABLE. Sans ce filtre,
        // la route la plus déviée est souvent une écharde de 1 à 3°, ce qui rendait
        // la 3ᵉ étoile plus dure que la 4ᵉ, l'inverse de l'intention.
        var findable = sweep.Winners.Where(w => sweep.WidthOf(w) >= FindableDegrees).ToList();
        if (findable.Count == 0)
            return null;

        var beaconRoute = Bounded(
            findable, sweep.Par, band.BeaconTimeRatio, band.BeaconTurns,
            s => s.Deviation, s => s.Reversals <= MaxBeaconReversals);
        if (beaconRoute is null)
            return null;

        int beaconBasin = sweep.BasinOf(beaconRoute.Value);
        var others = findable.Where(w => sweep.BasinOf(w) != beaconBasin).ToList();

        // La cachée a le droit d'être biscornue, pas absurde.
        var hiddenRoute = others.Count > 0
            ? Bounded(others, sweep.Par, band.HiddenTimeRatio, band.HiddenTurns, s => s.Quirk)
            : null;

        var beaconPath = new List<Vec>();
        this.integrator.Fire(draft.Bodies, draft.Launcher, draft.Target,
            beaconRoute.Value.Angle, beaconRoute.Value.Power, beaconPath);

        var visible = SampleByArcLength(beaconPath, draft, [0.25, 0.50, 0.75], []);
        if (visible.Count < 3)
            return null;

        Beacon? hidden = null;
        if (hiddenRoute is not null)
        {
            var hiddenPath = new List<Vec>();
            this.integrator.Fire(draft.Bodies, draft.Launcher, draft.Target,
                hiddenRoute.Value.Angle, hiddenRoute.Value.Power, hiddenPath);
            var one = SampleByArcLength(hiddenPath, draft, [0.50], visible);
            if (one.Count == 1)
                hidden = one[0];
        }

        return new Routes(fastest, beaconRoute.Value, hiddenRoute, visible, hidden);
    }

    /// <summary>
    /// Pose des balises le long d'une trajectoire, en LONGUEUR D'ARC et non en nombre
    /// de pas : un satellite passe le plus clair de son temps dans l'arc lent et
    /// lointain, et traverse en un éclair la portion rapide près des astres — celle
    /// qui est justement intéressante. Un échantillonnage temporel entassait donc
    /// deux balises sur trois dans la partie molle du parcours.
    ///
    /// Chaque point retenu doit être dans l'aire, à l'écart des astres, loin de la
    /// porte, et espacé des balises déjà posées. Si le point idéal ne convient pas,
    /// on cherche de proche en proche autour de lui.
    /// </summary>
    private List<Beacon> SampleByArcLength(
        List<Vec> path,
        LevelDraft draft,
        double[] fractions,
        IReadOnlyList<Beacon> avoid)
    {
        var result = new List<Beacon>();
        int n = path.Count;
        if (n < 40)
            return result;

        var cumulative = new double[n];
        for (int i = 1; i < n; i++)
            cumulative[i] = cumulative[i - 1] + (path[i] - path[i - 1]).Length;

        double total = cumulative[^1];
        if (total < 120)
            return result;

        double marginX = SlingshotBounds.HalfWidth(this.p);
        double marginY = SlingshotBounds.HalfHeight(this.p);
        var taken = new List<Beacon>(avoid);

        Beacon? Candidate(int k)
        {
            if (k < n * 0.08 || k > n * 0.94)
                return null;
            var p = path[k];

            if (p.X < 70 - marginX || p.X > SlingshotBounds.Width - 20 + marginX ||
                p.Y < 28 - marginY || p.Y > SlingshotBounds.Height - 28 + marginY)
            {
                return null;
            }

            if (p.X > draft.Target.X - 70 &&
                Math.Abs(p.Y - draft.Target.Y) < draft.Target.HalfHeight + 40)
            {
                return null;
            }

            foreach (var b in draft.Bodies)
            {
                if ((b.Centre - p).Length < b.Radius + BeaconClearance)
                    return null;
            }

            foreach (var o in taken)
            {
                if ((o.Centre - p).Length < BeaconSpacing)
                    return null;
            }

            return new Beacon(p, BeaconRadius);
        }

        foreach (var f in fractions)
        {
            double target = total * f;
            int k0 = 1;
            while (k0 < n - 1 && cumulative[k0] < target)
                k0++;

            Beacon? found = null;
            for (int d = 0; d < n && found is null; d++)
                found = Candidate(k0 + d) ?? Candidate(k0 - d);

            if (found is not null)
            {
                result.Add(found.Value);
                taken.Add(found.Value);
            }
        }

        return result;
    }
}
