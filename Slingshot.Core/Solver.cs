namespace Slingshot.Core;

/// <summary>
/// Balaie l'espace des tirs et en déduit tout ce qu'un niveau doit porter : le par,
/// les bassins, les trois axes de difficulté, l'emplacement des balises.
///
/// Écrit AVANT tout rendu : sans lui, ni les étoiles ni les niveaux générés ne sont
/// équilibrables. C'est la pièce la plus rentable du projet.
/// </summary>
public sealed partial class Solver(PhysicsProfile profile)
{
    private readonly PhysicsProfile p = profile;
    private readonly Integrator integrator = new(profile);

    // Résolution de cuisson. Elle fait partie du contrat au même titre que G :
    // la lisibilité mesurée d'un même niveau passe de 33 % à 58 % selon la finesse
    // du maillage, parce qu'un échantillonnage plus fin fait fusionner les îlots.
    public const int AngleSteps = 160;
    public const int PowerSteps = 44;
    public const double AngleMin = -80.0, AngleMax = 80.0;
    public const double PowerMin = 60.0, PowerMax = 430.0;

    /// <summary>Un bassin n'est une route que s'il est assez large pour être visé.</summary>
    public const double FindableDegrees = 4.0;

    /// <summary>Le glisser à la souris est multiplié par ce facteur pour donner la puissance.</summary>
    public const double DragToPower = 2.1;

    private const double DegreesPerCell = (AngleMax - AngleMin) / (AngleSteps - 1);

    public static double AngleAt(int i) => (AngleMin + (i * DegreesPerCell)) * Math.PI / 180.0;
    public static double AngleDegreesAt(int i) => AngleMin + (i * DegreesPerCell);
    public static double PowerAt(int j) => PowerMin + (j * (PowerMax - PowerMin) / (PowerSteps - 1));

    // ───────────────────────────── balayage ─────────────────────────────

    /// <summary>
    /// Joue tout l'espace angle × puissance et en tire la carte des solutions.
    /// C'est l'opération coûteuse — quelques milliers de tirs — et la seule.
    /// </summary>
    public Sweep Run(LevelDraft draft)
    {
        var winners = new List<WinningShot>();
        var win = new bool[AngleSteps * PowerSteps];

        for (int j = 0; j < PowerSteps; j++)
        {
            double power = PowerAt(j);
            for (int i = 0; i < AngleSteps; i++)
            {
                double angle = AngleAt(i);
                var r = this.integrator.Fire(draft.Bodies, draft.Launcher, draft.Target, angle, power);
                if (!r.Won)
                    continue;

                win[(j * AngleSteps) + i] = true;
                winners.Add(new WinningShot(
                    i, j, angle, power,
                    r.Time, r.Deviation, r.Winding, r.Reversals, r.Backtrack, r.Grazing));
            }
        }

        var (basin, sizes, widths, islands) = LabelBasins(win);

        double par = winners.Count > 0 ? winners.Min(w => w.Time) : 0.0;
        double concentration = winners.Count > 0 ? sizes.Values.Max() / (double)winners.Count : 0.0;

        double directDeg = Math.Atan2(
            draft.Target.Y - draft.Launcher.Y,
            draft.Target.X - draft.Launcher.X) * 180.0 / Math.PI;
        double intuition = winners.Count > 0
            ? winners.Min(w => Math.Abs(AngleDegreesAt(w.AngleIndex) - directDeg))
            : 0.0;

        return new Sweep
        {
            Winners = winners,
            Basin = basin,
            BasinSize = sizes,
            BasinWidth = widths,
            IslandCount = islands,
            Par = par,
            ToleranceInPixels = winners.Count > 0 ? LargestInscribedDisc(win) : 0.0,
            IntuitionDegrees = intuition,
            Concentration = concentration
        };
    }

    /// <summary>Composantes connexes de la carte des solutions, en 4-connexité.</summary>
    private static (int[] basin, Dictionary<int, int> sizes, Dictionary<int, double> widths, int count)
        LabelBasins(bool[] win)
    {
        var basin = new int[win.Length];
        var sizes = new Dictionary<int, int>();
        var minI = new Dictionary<int, int>();
        var maxI = new Dictionary<int, int>();
        var stack = new Stack<(int i, int j)>();
        int label = 0;

        for (int j0 = 0; j0 < PowerSteps; j0++)
        {
            for (int i0 = 0; i0 < AngleSteps; i0++)
            {
                int k0 = (j0 * AngleSteps) + i0;
                if (!win[k0] || basin[k0] != 0)
                    continue;

                label++;
                stack.Push((i0, j0));
                basin[k0] = label;
                sizes[label] = 0;
                minI[label] = i0;
                maxI[label] = i0;

                while (stack.Count > 0)
                {
                    var (i, j) = stack.Pop();
                    sizes[label]++;
                    minI[label] = Math.Min(minI[label], i);
                    maxI[label] = Math.Max(maxI[label], i);

                    ReadOnlySpan<(int di, int dj)> neighbours = [(1, 0), (-1, 0), (0, 1), (0, -1)];
                    foreach (var (di, dj) in neighbours)
                    {
                        int ni = i + di, nj = j + dj;
                        if (ni < 0 || nj < 0 || ni >= AngleSteps || nj >= PowerSteps)
                            continue;
                        int nk = (nj * AngleSteps) + ni;
                        if (!win[nk] || basin[nk] != 0)
                            continue;
                        basin[nk] = label;
                        stack.Push((ni, nj));
                    }
                }
            }
        }

        var widths = new Dictionary<int, double>();
        foreach (var l in sizes.Keys)
            widths[l] = (maxI[l] - minI[l] + 1) * DegreesPerCell;

        return (basin, sizes, widths, label);
    }

    // ─────────────────────── précision, en pixels de souris ───────────────────────

    /// <summary>
    /// Rayon du plus grand disque entièrement gagnant qu'on puisse inscrire dans
    /// l'espace du GESTE — car le joueur ne choisit pas un angle puis une puissance,
    /// il fait un seul glisser à la souris.
    ///
    /// Deux métriques ont été essayées avant celle-ci et rejetées : le nombre de
    /// cellules d'un bassin, qui dépend du maillage — un même bassin passe de 3 à
    /// 194 cellules selon la finesse — puis son étendue angulaire, qui ne mesure pas
    /// une tolérance : un bassin en forme de serpent couvre 40° sans jamais offrir
    /// plus de 1° de marge en un point donné.
    /// </summary>
    private static double LargestInscribedDisc(bool[] win)
    {
        const double Cell = 2.0;                       // pas de rastérisation, en pixels
        double rMin = PowerMin / DragToPower;
        double rMax = PowerMax / DragToPower;
        int side = (int)Math.Ceiling(2 * rMax / Cell) + 2;

        // Distance au perdant le plus proche. L'extérieur de l'anneau de tir compte
        // comme perdant : c'est ce qui borne le disque sur les puissances extrêmes.
        var dist = new double[side * side];
        const double Far = 1e9;

        for (int b = 0; b < side; b++)
        {
            for (int a = 0; a < side; a++)
            {
                double gx = (a - (side / 2.0)) * Cell;
                double gy = (b - (side / 2.0)) * Cell;
                double len = Math.Sqrt((gx * gx) + (gy * gy));
                bool inside = false;

                if (len >= rMin && len <= rMax)
                {
                    double deg = Math.Atan2(gy, gx) * 180.0 / Math.PI;
                    if (deg >= AngleMin && deg <= AngleMax)
                    {
                        // Arrondi au plus proche, moitiés vers le haut. Math.Round arrondit
                        // au pair en C# : sur une grille, ce demi-pas de biais déplace la
                        // frontière du domaine gagnant et fausse la marge d'un quantum.
                        int i = (int)Math.Floor(((deg - AngleMin) / (AngleMax - AngleMin) * (AngleSteps - 1)) + 0.5);
                        int j = (int)Math.Floor((((len * DragToPower) - PowerMin) / (PowerMax - PowerMin) * (PowerSteps - 1)) + 0.5);
                        if (i >= 0 && i < AngleSteps && j >= 0 && j < PowerSteps)
                            inside = win[(j * AngleSteps) + i];
                    }
                }
                dist[(b * side) + a] = inside ? Far : 0.0;
            }
        }

        const double Diag = 1.41421356 * Cell;

        for (int b = 1; b < side; b++)
        {
            for (int a = 1; a < side - 1; a++)
            {
                int k = (b * side) + a;
                if (dist[k] == 0)
                    continue;
                dist[k] = Math.Min(dist[k], Math.Min(
                    Math.Min(dist[k - 1] + Cell, dist[k - side] + Cell),
                    Math.Min(dist[k - side - 1] + Diag, dist[k - side + 1] + Diag)));
            }
        }

        for (int b = side - 2; b >= 0; b--)
        {
            for (int a = side - 2; a > 0; a--)
            {
                int k = (b * side) + a;
                if (dist[k] == 0)
                    continue;
                dist[k] = Math.Min(dist[k], Math.Min(
                    Math.Min(dist[k + 1] + Cell, dist[k + side] + Cell),
                    Math.Min(dist[k + side + 1] + Diag, dist[k + side - 1] + Diag)));
            }
        }

        double best = 0;
        foreach (var d in dist)
        {
            if (d < Far / 2 && d > best)
                best = d;
        }

        return best;
    }
}
