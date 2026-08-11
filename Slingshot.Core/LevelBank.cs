using System.Text.Json;

namespace Slingshot.Core;

/// <summary>Ce qu'on apprend en confrontant une banque au profil de physique courant.</summary>
public sealed record BankCompatibility(bool Matches, int FileVersion, int RuntimeVersion, IReadOnlyList<string> Differences)
{
    public string Describe() => Matches
        ? $"banque v{FileVersion} — compatible"
        : $"banque v{FileVersion} contre moteur v{RuntimeVersion} :{Environment.NewLine}  "
          + string.Join(Environment.NewLine + "  ", Differences);
}

/// <summary>
/// Lecture et écriture de la banque de niveaux.
///
/// Le jeu LIT ce fichier, il ne recalcule rien : une grille plus grossière élirait une
/// autre route et donnerait un autre par, ce qui ferait bouger les étoiles déjà gagnées
/// par les joueurs. Le solveur ne tourne que dans Bake.
/// </summary>
public static class LevelBank
{
    private const int PositionDecimals = 2;   // 0,01 px sur un anneau de 15 px : sans effet
    private const int ParDecimals = 4;

    public static string Serialize(IReadOnlyList<Level> levels, PhysicsProfile profile, DateTimeOffset bakedAt)
    {
        var file = new BankFile
        {
            PhysicsVersion = profile.Version,
            BakedAt = bakedAt.ToString("O"),
            Profile = new ProfileDto
            {
                G = profile.G,
                Softening = profile.Softening,
                Dt = profile.Dt,
                MaxSteps = profile.MaxSteps,
                OutOfBoundsMargin = profile.OutOfBoundsMargin,
                AreaScale = profile.AreaScale,
                Mass = profile.Mass.ToString(),
                Grid = [Solver.AngleSteps, Solver.PowerSteps]
            },
            Levels = levels.Select(ToDto).ToList()
        };

        return JsonSerializer.Serialize(file, BankJsonContext.Default.BankFile);
    }

    public static BankFile Deserialize(string json)
        => JsonSerializer.Deserialize(json, BankJsonContext.Default.BankFile)
           ?? throw new InvalidDataException("banque illisible : racine JSON absente");

    public static void Save(string path, IReadOnlyList<Level> levels, PhysicsProfile profile)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(path, Serialize(levels, profile, DateTimeOffset.Now));
    }

    /// <summary>
    /// Relit une banque. Ne rejette PAS sur divergence de version : elle rend la banque
    /// et la comparaison, à l'appelant de décider s'il recuit ou s'il conserve. Ce qu'il
    /// ne faut pas, c'est découvrir l'écart par un rapport de joueur.
    /// </summary>
    public static (IReadOnlyList<Level> Levels, BankCompatibility Compatibility) Load(
        string path, PhysicsProfile profile)
    {
        var file = Deserialize(File.ReadAllText(path));
        return (file.Levels.Select(d => ToLevel(d, file.PhysicsVersion)).ToList(), Compare(file, profile));
    }

    /// <summary>Dit ce qui a changé, plutôt que de refuser sans expliquer.</summary>
    public static BankCompatibility Compare(BankFile file, PhysicsProfile profile)
    {
        var diffs = new List<string>();
        void Check(string name, object inFile, object inRuntime)
        {
            if (!Equals(inFile, inRuntime))
                diffs.Add($"{name} : {inFile} dans la banque, {inRuntime} dans le moteur");
        }

        Check("G", file.Profile.G, profile.G);
        Check("adoucissement", file.Profile.Softening, profile.Softening);
        Check("pas de temps", file.Profile.Dt, profile.Dt);
        Check("plafond de pas", file.Profile.MaxSteps, profile.MaxSteps);
        Check("marge de sortie", file.Profile.OutOfBoundsMargin, profile.OutOfBoundsMargin);
        Check("aire de jeu", file.Profile.AreaScale, profile.AreaScale);
        Check("modèle de masse", file.Profile.Mass, profile.Mass.ToString());

        if (file.Profile.Grid.Length == 2 &&
            (file.Profile.Grid[0] != Solver.AngleSteps || file.Profile.Grid[1] != Solver.PowerSteps))
        {
            diffs.Add($"grille de cuisson : {file.Profile.Grid[0]}×{file.Profile.Grid[1]} dans la banque, " +
                      $"{Solver.AngleSteps}×{Solver.PowerSteps} dans le moteur");
        }

        return new BankCompatibility(
            Matches: file.PhysicsVersion == profile.Version && diffs.Count == 0,
            FileVersion: file.PhysicsVersion,
            RuntimeVersion: profile.Version,
            Differences: diffs);
    }

    // ───────────────────────────── conversions ─────────────────────────────

    private static double R(double v, int decimals) => Math.Round(v, decimals);

    private static LevelDto ToDto(Level l) => new()
    {
        Band = l.Band,
        Launcher = [R(l.Launcher.X, PositionDecimals), R(l.Launcher.Y, PositionDecimals)],
        Target = [R(l.Target.X, PositionDecimals), R(l.Target.Y, PositionDecimals), R(l.Target.HalfHeight, PositionDecimals)],
        Bodies = l.Bodies.Select(b => new[]
        {
            R(b.Centre.X, PositionDecimals), R(b.Centre.Y, PositionDecimals),
            R(b.Radius, PositionDecimals), R(b.Density, PositionDecimals)
        }).ToArray(),
        Visible = l.Visible.Select(b => new[] { R(b.Centre.X, PositionDecimals), R(b.Centre.Y, PositionDecimals) }).ToArray(),
        Hidden = l.Hidden is { } h ? [R(h.Centre.X, PositionDecimals), R(h.Centre.Y, PositionDecimals)] : null,
        Par = R(l.Par, ParDecimals),
        Rating = new RatingDto
        {
            Precision = l.Difficulty.Precision,
            Intuition = l.Difficulty.Intuition,
            Readability = l.Difficulty.Readability,
            BeaconRoute = l.Difficulty.BeaconRoute,
            HiddenRoute = l.Difficulty.HiddenRoute,
            Family = l.Difficulty.Family,
            ToFinish = l.Difficulty.ToFinish,
            ToComplete = l.Difficulty.ToComplete
        }
    };

    /// <summary>La version vient de la racine du fichier : elle vaut pour toute la banque.</summary>
    private static Level ToLevel(LevelDto d, int physicsVersion)
    {
        // Le rayon des balises n'est pas stocké : il est global et vaut pour toute la
        // banque. Le changer est un réglage d'équilibrage — mesuré, l'étoile des
        // balises a une tolérance quasi constante de ~2 px sur tous les niveaux, et
        // ce rayon est le seul levier qui la desserre partout à la fois.
        static Beacon Read(double[] xy) => new(new Vec(xy[0], xy[1]));

        return new Level(
            PhysicsVersion: physicsVersion,
            Band: d.Band,
            Bodies: d.Bodies.Select(b => new Body(new Vec(b[0], b[1]), b[2], b[3])).ToList(),
            Launcher: new Vec(d.Launcher[0], d.Launcher[1]),
            Target: new Gate(d.Target[0], d.Target[1], d.Target[2]),
            Visible: d.Visible.Select(Read).ToList(),
            Hidden: d.Hidden is null ? null : Read(d.Hidden),
            Par: d.Par,
            Difficulty: new Rating(
                d.Rating.Precision, d.Rating.Intuition, d.Rating.Readability,
                d.Rating.BeaconRoute, d.Rating.HiddenRoute, d.Rating.Family));
    }
}
