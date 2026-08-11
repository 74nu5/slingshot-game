namespace Slingshot.Core;

/// <summary>Un candidat évalué : sa géométrie, sa carte des solutions, sa difficulté.</summary>
public sealed record Candidate(LevelDraft Draft, Sweep Sweep)
{
    /// <summary>
    /// Difficulté pour terminer. Elle ne dépend PAS de la bande — seules les routes
    /// d'étoiles en dépendent — d'où un seul balayage par candidat, réutilisé ensuite
    /// pour toutes les bandes.
    /// </summary>
    public double Difficulty { get; init; }
}

/// <summary>
/// Tire des niveaux au hasard et ne garde que les bons.
///
/// Le tri ne porte PAS sur la solvabilité — mesuré, zéro insolvable sur 30 tirages,
/// un lanceur d'un côté et une porte de l'autre laissent presque toujours passer un
/// tir. Ce qui manque à un niveau tiré au hasard, c'est une raison d'exister.
///
/// Le bornage des routes dépend de la BANDE : c'est lui qui fait monter la difficulté
/// des trajectoires au fil de la campagne — 86° de déviation en bande 1, 331° en
/// bande 6 — et c'est lui aussi qui produit la variété, en interdisant les formes
/// simples une fois la campagne lancée.
/// </summary>
public sealed class Generator(PhysicsProfile profile, Solver solver)
{
    private readonly PhysicsProfile p = profile;
    private readonly Solver solver = solver;

    /// <summary>
    /// Formes autorisées par bande. On n'introduit la complexité que progressivement,
    /// et on interdit les formes simples une fois la campagne lancée — c'est ce qui
    /// produit la variété, bien plus qu'un quota arbitraire.
    /// </summary>
    public static readonly string[][] AllowedShapes =
    [
        [Shapes.Direct, Shapes.Sling],
        [Shapes.Direct, Shapes.Sling],
        [Shapes.Sling, Shapes.DoubleSling, Shapes.Backtrack],
        [Shapes.Sling, Shapes.DoubleSling, Shapes.Backtrack],
        [Shapes.DoubleSling, Shapes.Backtrack, Shapes.Sling],
        [Shapes.Backtrack, Shapes.DoubleSling],
    ];

    // Gabarit du tirage. Les astres restent à l'écart du lanceur et de la porte,
    // sans quoi le niveau est soit trivial soit impossible.
    private const double BodyMinRadius = 14, BodyMaxRadius = 70;
    private const double BodyMinDensity = 0.4, BodyMaxDensity = 3.5;
    private const double ClearOfLauncher = 90, ClearOfGate = 70, BetweenBodies = 20;

    // ───────────────────────────── tirage ─────────────────────────────

    /// <summary>Un niveau au hasard, sans garantie qu'il vaille quoi que ce soit.</summary>
    public LevelDraft Draw(Random rng)
    {
        var launcher = new Vec(44, 220);
        var gate = new Gate(
            SlingshotBounds.Width - 30,
            Math.Round(60 + (rng.NextDouble() * 320)),
            46);

        int wanted = 1 + rng.Next(4);
        var bodies = new List<Body>(wanted);

        for (int guard = 0; bodies.Count < wanted && guard < 80; guard++)
        {
            var centre = new Vec(
                Math.Round(150 + (rng.NextDouble() * 630)),
                Math.Round(48 + (rng.NextDouble() * 344)));
            double radius = Math.Round(BodyMinRadius + (rng.NextDouble() * (BodyMaxRadius - BodyMinRadius)));
            double density = Math.Round(BodyMinDensity + (rng.NextDouble() * (BodyMaxDensity - BodyMinDensity)), 2);

            if ((centre - launcher).Length <= radius + ClearOfLauncher)
                continue;
            if ((centre - new Vec(gate.X, 220)).Length <= radius + ClearOfGate)
                continue;

            bool overlaps = false;
            foreach (var o in bodies)
            {
                if ((o.Centre - centre).Length < o.Radius + radius + BetweenBodies)
                {
                    overlaps = true;
                    break;
                }
            }

            if (overlaps)
                continue;

            bodies.Add(new Body(centre, radius, density));
        }

        return new LevelDraft(bodies, launcher, gate);
    }

    /// <summary>
    /// Évalue un candidat. Rend <c>null</c> pour les rejets : trop peu de solutions,
    /// le tir direct gagne, ou pas de second bassin trouvable — donc pas de 4ᵉ étoile.
    /// </summary>
    public Candidate? Evaluate(LevelDraft draft)
    {
        if (draft.Bodies.Count == 0)
            return null;

        var sweep = this.solver.Run(draft);
        if (sweep.Winners.Count < 8)
            return null;
        if (sweep.FindableBasins.Count() < 2)
            return null;
        if (this.solver.DirectShotWins(draft))
            return null;

        var probe = this.solver.ChooseRoutes(draft, sweep, bandIndex: 3);
        if (probe is null)
            return null;   // pas de place pour trois balises

        var rating = Solver.Rate(sweep, probe);
        return new Candidate(draft, sweep) { Difficulty = rating.ToFinish };
    }

    /// <summary>
    /// Tire et évalue un vivier. L'évaluation est massivement parallélisable — chaque
    /// candidat est indépendant — et c'est elle qui consomme tout le temps.
    /// </summary>
    public IReadOnlyList<Candidate> DrawPool(int attempts, int seed = 0, IProgress<int>? progress = null)
    {
        var rng = new Random(seed == 0 ? Environment.TickCount : seed);
        var drafts = new LevelDraft[attempts];
        for (int i = 0; i < attempts; i++)
            drafts[i] = Draw(rng);

        var kept = new System.Collections.Concurrent.ConcurrentBag<Candidate>();
        int done = 0;

        Parallel.For(0, attempts, i =>
        {
            var c = Evaluate(drafts[i]);
            if (c is not null)
                kept.Add(c);
            int n = Interlocked.Increment(ref done);
            if (n % 25 == 0)
                progress?.Report(n);
        });

        return kept.OrderBy(c => c.Difficulty).ToList();
    }

    // ───────────────────────────── sélection ─────────────────────────────

    /// <summary>
    /// Compose une campagne : le vivier est découpé en bandes de difficulté croissante,
    /// et chaque bande recuit ses candidats avec SON bornage, ce qui rend les
    /// trajectoires d'étoiles de plus en plus tortueuses à mesure qu'on avance.
    /// </summary>
    public IReadOnlyList<Level> Compose(IReadOnlyList<Candidate> pool, int perBand = 5)
    {
        int bands = Solver.Bands.Length;
        var campaign = new List<Level>(bands * perBand);
        if (pool.Count == 0)
            return campaign;

        int segment = (int)Math.Ceiling(pool.Count / (double)bands);

        for (int b = 0; b < bands; b++)
        {
            var slice = pool.Skip(b * segment).Take(segment).ToList();
            var baked = new List<(Level level, string shape)>();

            foreach (var c in slice)
            {
                var routes = this.solver.ChooseRoutes(c.Draft, c.Sweep, b + 1);
                if (routes is null)
                    continue;

                var rating = Solver.Rate(c.Sweep, routes);
                baked.Add((new Level(
                    PhysicsVersion: this.p.Version,
                    Band: b + 1,
                    Bodies: c.Draft.Bodies,
                    Launcher: c.Draft.Launcher,
                    Target: c.Draft.Target,
                    Visible: routes.Visible,
                    Hidden: routes.Hidden,
                    Par: c.Sweep.Par,
                    Difficulty: rating),
                    Solver.Shape(routes.BeaconRoute)));
            }

            campaign.AddRange(PickVaried(baked, b, perBand));
        }

        return campaign;
    }

    /// <summary>
    /// Retient <paramref name="count"/> niveaux dans une bande en imposant la variété :
    /// d'abord une famille complète jamais vue, puis au plus deux fois la même forme,
    /// et en dernier recours ce qui reste. Les formes hors bande sont écartées tant
    /// qu'il en reste assez sans elles.
    /// </summary>
    private static List<Level> PickVaried(List<(Level level, string shape)> baked, int band, int count)
    {
        var allowed = AllowedShapes[band];
        var conforming = baked.Where(x => allowed.Contains(x.shape)).ToList();
        var pool = conforming.Count >= count ? conforming : baked;

        var picked = new List<(Level level, string shape)>();
        var seenFamilies = new HashSet<string>();

        foreach (var x in pool.OrderBy(x => x.level.Difficulty.ToFinish))
        {
            if (picked.Count >= count)
                break;
            if (seenFamilies.Add(x.level.Difficulty.Family))
                picked.Add(x);
        }

        foreach (var x in pool.OrderBy(x => x.level.Difficulty.ToFinish))
        {
            if (picked.Count >= count)
                break;
            if (picked.Contains(x))
                continue;
            if (picked.Count(p => p.shape == x.shape) < 2)
                picked.Add(x);
        }

        foreach (var x in pool)
        {
            if (picked.Count >= count)
                break;
            if (!picked.Contains(x))
                picked.Add(x);
        }

        return picked.OrderBy(x => x.level.Difficulty.ToFinish).Select(x => x.level).ToList();
    }
}
