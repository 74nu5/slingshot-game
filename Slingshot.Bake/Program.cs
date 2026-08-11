using System.Diagnostics;

using Slingshot.Core;

// Slingshot.Bake — outil console, hors du jeu livré.
//
// Il tourne sur la machine du concepteur, produit la banque de niveaux, et c'est lui
// qui consomme tout le calcul du projet. Le jeu ne fait que lire du JSON. Cette
// séparation est ce qui rend le solveur gratuit à l'exécution, et elle n'est possible
// que parce que Slingshot.Core ne dépend pas de MonoGame.

var profile = PhysicsProfile.Current;
var solver = new Solver(profile);

Console.WriteLine($"Slingshot.Bake — profil de physique v{profile.Version}");
Console.WriteLine($"  G = {profile.G} · ε = {profile.Softening} px · dt = 1/{1 / profile.Dt:F0} s");
Console.WriteLine($"  vol max {profile.MaxFlightTime:F1} s · aire {profile.AreaScale}× l'écran · masse ∝ {profile.Mass}");
Console.WriteLine($"  grille {Solver.AngleSteps}×{Solver.PowerSteps} · bassin trouvable ≥ {Solver.FindableDegrees}°");
Console.WriteLine($"  {Solver.Bands.Length} bandes · balises limitées à {Solver.MaxBeaconReversals} demi-tours");
Console.WriteLine();

if (args.Contains("--verify"))
{
    Verify();
    return;
}

var at = Array.IndexOf(args, "--generate");

if (at >= 0)
{
    var attempts = at + 1 < args.Length && int.TryParse(args[at + 1], out var n) ? n : 200;
    Generate(attempts);
    return;
}

var reportAt = Array.IndexOf(args, "--report");

if (reportAt >= 0)
{
    Report(reportAt + 1 < args.Length && !args[reportAt + 1].StartsWith("--") ? args[reportAt + 1] : null);
    return;
}

Console.WriteLine("Utilisation :");
Console.WriteLine("  --verify           recuit les niveaux témoins et compare à la banque");
Console.WriteLine("  --generate <n>     tire n candidats et compose une campagne de 30 niveaux");
Console.WriteLine("  --report [journal] confronte la difficulté prédite aux tentatives réelles");
Console.WriteLine();
Console.WriteLine("TODO --rate <fichier>  recalcule la fiche d'un niveau fait main");
return;

// ─────────────────────────────────────────────────────────────────────────────

void Verify()
{
    // Deux niveaux de la banque, avec les valeurs qu'elle porte. Le solveur C# doit
    // les retrouver : c'est la seule preuve que le portage depuis le bac à sable est
    // fidèle, et donc que tout ce que le document affirme tient encore ici.
    (string nom, LevelDraft draft, int bande, double tol, double conc, double par, string fam)[] temoins =
    [
        ("niveau 01", Draft(113, [(339, 67, 35, 0.57)]), 1, 10.00, 0.75, 1.96, "DIRECTE+RASANTE"),
        ("niveau 15", Draft(324, [
            (350, 89, 23, 2.27), (314, 181, 20, 2.85),
            (656, 124, 63, 1.67), (165, 207, 25, 3.44),
        ]), 3, 4.83, 0.57, 1.77, "DOUBLE-FRONDE+RASANTE"),
        ("niveau 30", Draft(370, [
            (273, 261, 47, 1.62), (335, 168, 28, 3.26),
            (612, 349, 47, 2.86),
        ]), 6, 2.83, 0.07, 1.62, "DOUBLE-FRONDE+RASANTE"),
    ];

    Console.WriteLine("                     marge px      concentration        par s      famille");
    Console.WriteLine("                   cuite  ⟶  C#   cuite  ⟶  C#     cuite ⟶ C#");

    var chrono = Stopwatch.StartNew();

    foreach (var (nom, draft, bande, tol, conc, par, fam) in temoins)
    {
        var sweep = solver.Run(draft);
        var level = solver.Bake(draft, bande);
        var famC = level?.Difficulty.Family ?? "—";

        Console.WriteLine(
            $"{nom,-12} {tol,7:F2} {sweep.ToleranceInPixels,7:F2}   " +
            $"{conc,6:F2} {sweep.Concentration,7:F2}   " +
            $"{par,6:F2} {sweep.Par,6:F2}   {famC}");

        Console.WriteLine(
            $"             {sweep.Winners.Count} tirs gagnants sur {Solver.AngleSteps * Solver.PowerSteps} " +
            $"({100.0 * sweep.Winners.Count / (Solver.AngleSteps * Solver.PowerSteps):F2} %) · " +
            $"{sweep.IslandCount} îlots · {sweep.FindableBasins.Count()} trouvables");

        Console.WriteLine(
            $"             {string.Empty,7} {string.Empty,7}   {string.Empty,6} {string.Empty,7}   {string.Empty,6} {string.Empty,6}   " +
            $"attendu {fam}");

        if (level is not null)
        {
            var d = level.Difficulty;
            Console.WriteLine(
                $"             P{d.Precision} I{d.Intuition} L{d.Readability} → " +
                $"terminer {d.ToFinish:F2}/5 · compléter {d.ToComplete}/5 " +
                $"(Cb{d.BeaconRoute} Cc{d.HiddenRoute}) · " +
                $"{level.Visible.Count} balises" + (level.Hidden is null ? ", pas de cachée" : " + 1 cachée"));
        }
        else
        {
            Console.WriteLine("             REJETÉ — le niveau ne porte pas ses quatre étoiles");
        }

        Console.WriteLine();
    }

    chrono.Stop();
    Console.WriteLine($"{temoins.Length} niveaux recuits en {chrono.ElapsedMilliseconds} ms " +
                      $"({chrono.ElapsedMilliseconds / (double)temoins.Length:F0} ms par niveau).");
}

void Generate(int attempts)
{
    var generator = new Generator(profile, solver);
    var chrono = Stopwatch.StartNew();

    Console.WriteLine($"Tirage de {attempts} candidats sur {Environment.ProcessorCount} cœurs…");
    var pool = generator.DrawPool(attempts, 20260726);
    var poolMs = chrono.ElapsedMilliseconds;

    Console.WriteLine($"  {pool.Count} retenus sur {attempts} ({100.0 * pool.Count / attempts:F0} %) " +
                      $"en {poolMs} ms ({poolMs / (double)attempts:F0} ms par candidat)");

    Console.WriteLine();

    var campaign = generator.Compose(pool);
    chrono.Stop();

    if (campaign.Count == 0)
    {
        Console.WriteLine("Vivier trop maigre pour composer une campagne — augmente le tirage.");
        return;
    }

    Console.WriteLine("  n  bande  terminer  compléter   P I L   famille                        par");

    foreach (var (lvl, i) in campaign.Select(static (l, i) => (l, i)))
    {
        var d = lvl.Difficulty;
        Console.WriteLine(
            $" {i + 1,2}    {lvl.Band}      {d.ToFinish,5:F2}        {d.ToComplete}      " +
            $"{d.Precision} {d.Intuition} {d.Readability}   {d.Family,-30} {lvl.Par,5:F2}");
    }

    Console.WriteLine();

    foreach (var g in campaign.GroupBy(static l => l.Band).OrderBy(static g => g.Key))
    {
        Console.WriteLine(
            $"  bande {g.Key} → terminer {g.Average(static l => l.Difficulty.ToFinish),4:F1} · " +
            $"compléter {g.Average(static l => (double)l.Difficulty.ToComplete),4:F1} · " +
            $"{g.Count(static l => l.Hidden is not null)}/{g.Count()} avec balise cachée");
    }

    Console.WriteLine();
    foreach (var g in campaign.GroupBy(static l => l.Difficulty.Family).OrderByDescending(static g => g.Count()))
        Console.WriteLine($"  {g.Count(),2} × {g.Key}");

    Console.WriteLine();
    Console.WriteLine($"Campagne de {campaign.Count} niveaux composée en {chrono.ElapsedMilliseconds} ms.");

    // À la racine du dépôt : le projet du jeu la copie de là vers sa sortie.
    var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "banque.json"));
    LevelBank.Save(path, campaign, profile);
    var info = new FileInfo(path);
    Console.WriteLine($"Écrite dans {path} ({info.Length / 1024.0:F1} Ko).");

    // Relecture immédiate : une banque qu'on ne sait pas relire ne vaut rien.
    var (reread, compat) = LevelBank.Load(path, profile);
    Console.WriteLine($"Relue : {reread.Count} niveaux · {compat.Describe()}");
}

/// <summary>
/// Le verdict de la tranche verticale.
///
/// Tout l'appareil de difficulté du document est PRÉDICTIF : trois axes, note de
/// complétion, score de bizarrerie, placement des balises. Les seuils ont été calibrés
/// sur la distribution des niveaux générés, c'est-à-dire sur eux-mêmes — une cohérence
/// interne, pas une validation. Cette commande est le seul endroit du projet où le
/// modèle rencontre un joueur.
///
/// Si la corrélation est forte, la conception vaut quelque chose. Si elle est faible,
/// les métriques sont de la décoration et il faut recalibrer les seuils sur les données
/// réelles — ce qui est facile, puisque seuls les seuils changent. Ce qu'il ne faut
/// surtout pas, c'est concevoir soixante niveaux sur un modèle jamais vérifié.
/// </summary>
static void Report(string? path)
{
    path ??= Telemetry.DefaultPath;
    Console.WriteLine($"Journal : {path}");
    Console.WriteLine();

    var attempts = Telemetry.Read(path);

    if (attempts.Count == 0)
    {
        Console.WriteLine("Aucune tentative enregistrée — joue quelques niveaux d'abord.");
        return;
    }

    Console.Write(Telemetry.Describe(Telemetry.Analyse(attempts)));
}

static LevelDraft Draft(double targetY, (double x, double y, double r, double d)[] bodies)
    => new(
        bodies.Select(static b => new Body(new(b.x, b.y), b.r, b.d)).ToList(),
        new(44, 220),
        new(SlingshotBounds.Width - 30, targetY, 46));