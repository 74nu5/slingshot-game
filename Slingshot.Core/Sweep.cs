namespace Slingshot.Core;

/// <summary>Un niveau avant analyse : la géométrie seule, sans rien de ce que le solveur calcule.</summary>
public sealed record LevelDraft(IReadOnlyList<Body> Bodies, Vec Launcher, Gate Target);

/// <summary>Un tir gagnant et tout ce qu'on sait de lui.</summary>
public readonly record struct WinningShot(
    int AngleIndex,
    int PowerIndex,
    double Angle,
    double Power,
    double Time,
    double Deviation,
    double Winding,
    int Reversals,
    double Backtrack,
    double Grazing)
{
    /// <summary>Score de bizarrerie : boucles et demi-tours. Sert à choisir la route cachée.</summary>
    public double Quirk => Deviation + (120.0 * Reversals);
}

/// <summary>
/// Le résultat du balayage : la carte des tirs gagnants, ses bassins, et les trois
/// axes de difficulté. Tout ce qui suit dans la cuisson s'appuie là-dessus.
/// </summary>
public sealed class Sweep
{
    public required IReadOnlyList<WinningShot> Winners { get; init; }

    /// <summary>Indice de bassin par cellule, 0 si perdante.</summary>
    public required int[] Basin { get; init; }

    /// <summary>Nombre de cellules par bassin, indexé par numéro de bassin.</summary>
    public required IReadOnlyDictionary<int, int> BasinSize { get; init; }

    /// <summary>Largeur angulaire par bassin, en degrés. C'est elle qui dit si une route est visable.</summary>
    public required IReadOnlyDictionary<int, double> BasinWidth { get; init; }

    public required int IslandCount { get; init; }

    /// <summary>Meilleur temps de vol trouvé, en secondes.</summary>
    public required double Par { get; init; }

    /// <summary>Marge de visée, en pixels de souris.</summary>
    public required double ToleranceInPixels { get; init; }

    /// <summary>Écart angulaire entre le tir direct vers la porte et la solution la plus proche.</summary>
    public required double IntuitionDegrees { get; init; }

    /// <summary>Part des solutions rassemblées dans une seule route.</summary>
    public required double Concentration { get; init; }

    public bool Solvable => Winners.Count > 0;

    /// <summary>Bassins assez larges pour qu'un joueur puisse les viser.</summary>
    public IEnumerable<int> FindableBasins
        => BasinWidth.Where(kv => kv.Value >= Solver.FindableDegrees).Select(kv => kv.Key);

    public double WidthOf(WinningShot s) => BasinWidth[Basin[(s.PowerIndex * Solver.AngleSteps) + s.AngleIndex]];
    public int BasinOf(WinningShot s) => Basin[(s.PowerIndex * Solver.AngleSteps) + s.AngleIndex];
}
