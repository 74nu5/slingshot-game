using System.Globalization;
using System.Text;

namespace Slingshot.Core;

/// <summary>Une tentative, telle qu'elle part au journal.</summary>
public readonly record struct Attempt(
    string LevelId,
    double ToFinish,        // difficulté PRÉDITE, recopiée pour que le journal se suffise
    int ToComplete,
    double Angle,           // radians
    double Power,
    ShotOutcome Outcome,
    double Time,            // durée du vol simulé, en secondes
    Stars Stars,
    double Elapsed);        // secondes écoulées depuis l'ouverture du niveau

/// <summary>Ce qu'un niveau a coûté au joueur.</summary>
public sealed record LevelReport(
    string LevelId,
    double ToFinish,
    int ToComplete,
    int Attempts,
    int ToFirstWin,         // 0 = jamais gagné
    int ToBeacons,
    int ToHidden,
    bool Abandoned,
    double Seconds);

/// <summary>
/// Le verdict que la tranche verticale devait produire. Deux corrélations, et de quoi
/// juger si elles veulent dire quelque chose.
/// </summary>
public sealed record Correlation(int Pairs, double Pearson, double Spearman)
{
    /// <summary>
    /// En dessous de dix paires, un coefficient ne dit rien — il faut le dire aussi,
    /// sans quoi on prendra le bruit d'une soirée de tests pour une validation.
    /// </summary>
    public string Verdict => Pairs < 10
        ? $"{Pairs} niveaux : trop peu pour conclure"
        : Math.Abs(Spearman) >= 0.7 ? "forte — le modèle prédit"
        : Math.Abs(Spearman) >= 0.4 ? "modérée — le modèle capte une tendance"
        : "faible — les seuils sont à recalibrer sur les données réelles";
}

/// <summary>
/// Le journal des tentatives.
///
/// Il existe pour une seule raison, écrite noir sur blanc en conception : tout
/// l'appareil de difficulté — trois axes, note de complétion, score de bizarrerie,
/// placement des balises — est PRÉDICTIF, et n'a jamais rencontré un joueur. Les seuils
/// ont été calibrés sur la distribution des niveaux générés, c'est-à-dire sur eux-mêmes.
/// C'est une cohérence interne, pas une validation.
///
/// Le journal mesure donc la seule chose qui tranche : combien de tentatives avant la
/// première réussite, avant chaque étoile, et combien de niveaux abandonnés. Puis on
/// corrèle avec la difficulté prédite. Si la corrélation est forte, la conception vaut
/// quelque chose. Si elle est faible, les métriques sont de la décoration et il faut
/// recalibrer — ce qui est facile, puisque seuls les seuils changent.
///
/// Format JSONL, une tentative par ligne, ouvert en ajout : un plantage ne coûte que la
/// dernière ligne, et <c>tail</c> suffit à le lire pendant qu'on joue.
/// </summary>
public sealed class Telemetry : IDisposable
{
    private readonly StreamWriter? writer;

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Slingshot", "tentatives.jsonl");

    public Telemetry(string? path = null, bool enabled = true)
    {
        if (!enabled)
            return;

        path ??= DefaultPath;
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            this.writer = new StreamWriter(path, append: true) { AutoFlush = true };
        }
        catch (IOException)
        {
            // Le jeu ne s'arrête pas parce que la mesure ne peut pas s'écrire.
            this.writer = null;
        }
    }

    public void Record(in Attempt a)
    {
        if (this.writer is null)
            return;

        var c = CultureInfo.InvariantCulture;
        this.writer.WriteLine(string.Create(c,
            $$"""{"level":"{{a.LevelId}}","tf":{{a.ToFinish}},"tc":{{a.ToComplete}},"angle":{{Math.Round(a.Angle, 5)}},"power":{{Math.Round(a.Power, 3)}},"outcome":"{{a.Outcome}}","time":{{Math.Round(a.Time, 3)}},"stars":{{(int)a.Stars}},"elapsed":{{Math.Round(a.Elapsed, 1)}}}"""));
    }

    public void Dispose() => this.writer?.Dispose();

    // ───────────────────────────── relecture ─────────────────────────────

    public static IReadOnlyList<Attempt> Read(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path))
            return [];

        var attempts = new List<Attempt>();
        foreach (var line in File.ReadLines(path))
        {
            if (line.Length < 2 || line[0] != '{')
                continue;
            try
            {
                attempts.Add(Parse(line));
            }
            catch (FormatException) { /* une ligne tronquée par un plantage ne casse rien */ }
        }
        return attempts;
    }

    private static Attempt Parse(string line)
    {
        string Text(string key)
        {
            int at = line.IndexOf($"\"{key}\":", StringComparison.Ordinal);
            if (at < 0)
                throw new FormatException(key);
            at += key.Length + 3;
            bool quoted = line[at] == '"';
            if (quoted)
                at++;
            int end = at;
            while (end < line.Length && line[end] != (quoted ? '"' : ',') && line[end] != '}')
                end++;
            return line[at..end];
        }

        double Number(string key) => double.Parse(Text(key), CultureInfo.InvariantCulture);

        return new Attempt(
            Text("level"), Number("tf"), (int)Number("tc"),
            Number("angle"), Number("power"),
            Enum.Parse<ShotOutcome>(Text("outcome")),
            Number("time"), (Stars)(int)Number("stars"), Number("elapsed"));
    }

    // ───────────────────────────── analyse ─────────────────────────────

    /// <summary>
    /// Regroupe par niveau, dans l'ordre de jeu. « Avant la première réussite » compte
    /// les tentatives cumulées sur le niveau, toutes visites confondues : c'est ce que
    /// le joueur a réellement dépensé, et non ce qu'une session isolée laisse croire.
    /// </summary>
    public static IReadOnlyList<LevelReport> Analyse(IEnumerable<Attempt> attempts)
    {
        var reports = new List<LevelReport>();
        var order = new Dictionary<string, int>();

        foreach (var group in attempts.GroupBy(a => a.LevelId))
        {
            var list = group.ToList();
            int win = 0, beacons = 0, hidden = 0;

            for (int i = 0; i < list.Count; i++)
            {
                if (win == 0 && list[i].Stars.HasFlag(Stars.Arrival))
                    win = i + 1;
                if (beacons == 0 && list[i].Stars.HasFlag(Stars.Beacons))
                    beacons = i + 1;
                if (hidden == 0 && list[i].Stars.HasFlag(Stars.Hidden))
                    hidden = i + 1;
            }

            order[group.Key] = reports.Count;
            reports.Add(new LevelReport(
                group.Key, list[0].ToFinish, list[0].ToComplete,
                list.Count, win, beacons, hidden,
                Abandoned: win == 0,
                Seconds: list.Max(a => a.Elapsed)));
        }

        return reports;
    }

    /// <summary>
    /// Difficulté prédite contre tentatives réelles. Les niveaux jamais gagnés sont
    /// exclus : leur « nombre de tentatives avant réussite » n'existe pas, et le
    /// remplacer par le total transformerait un abandon en niveau facile.
    /// </summary>
    public static Correlation FinishCorrelation(IReadOnlyList<LevelReport> reports)
        => Correlate([.. reports.Where(r => r.ToFirstWin > 0).Select(r => (r.ToFinish, (double)r.ToFirstWin))]);

    public static Correlation CompleteCorrelation(IReadOnlyList<LevelReport> reports)
        => Correlate([.. reports.Where(r => r.ToBeacons > 0).Select(r => ((double)r.ToComplete, (double)r.ToBeacons))]);

    /// <summary>Taux d'abandon : niveaux tentés au moins une fois et jamais réussis.</summary>
    public static double AbandonRate(IReadOnlyList<LevelReport> reports)
        => reports.Count == 0 ? 0 : (double)reports.Count(r => r.Abandoned) / reports.Count;

    /// <summary>
    /// Pearson et Spearman ensemble, à dessein. Pearson suppose une relation linéaire,
    /// or rien ne dit que la difficulté prédite soit linéaire en tentatives — elle est
    /// plus vraisemblablement exponentielle. Spearman ne suppose que la monotonie,
    /// c'est-à-dire exactement ce que le modèle prétend : classer les niveaux.
    /// </summary>
    public static Correlation Correlate(IReadOnlyList<(double X, double Y)> pairs)
    {
        if (pairs.Count < 3)
            return new Correlation(pairs.Count, 0, 0);

        double pearson = Pearson([.. pairs.Select(p => p.X)], [.. pairs.Select(p => p.Y)]);
        double spearman = Pearson(Ranks([.. pairs.Select(p => p.X)]), Ranks([.. pairs.Select(p => p.Y)]));
        return new Correlation(pairs.Count, Math.Round(pearson, 3), Math.Round(spearman, 3));
    }

    private static double Pearson(double[] x, double[] y)
    {
        double mx = x.Average(), my = y.Average();
        double sxy = 0, sxx = 0, syy = 0;

        for (int i = 0; i < x.Length; i++)
        {
            double dx = x[i] - mx, dy = y[i] - my;
            sxy += dx * dy;
            sxx += dx * dx;
            syy += dy * dy;
        }

        double d = Math.Sqrt(sxx * syy);
        return d < 1e-12 ? 0 : sxy / d;
    }

    /// <summary>Rangs avec moyenne sur les ex æquo — sans quoi Spearman est faussé.</summary>
    private static double[] Ranks(double[] values)
    {
        var order = Enumerable.Range(0, values.Length).OrderBy(i => values[i]).ToArray();
        var ranks = new double[values.Length];

        for (int i = 0; i < order.Length;)
        {
            int j = i;
            while (j + 1 < order.Length && values[order[j + 1]] == values[order[i]])
                j++;
            double shared = ((i + j) / 2.0) + 1;
            for (int k = i; k <= j; k++)
                ranks[order[k]] = shared;
            i = j + 1;
        }
        return ranks;
    }

    /// <summary>Le rapport, tel qu'il s'imprime en console.</summary>
    public static string Describe(IReadOnlyList<LevelReport> reports)
    {
        if (reports.Count == 0)
            return "aucune tentative enregistrée.";

        var finish = FinishCorrelation(reports);
        var complete = CompleteCorrelation(reports);
        var text = new StringBuilder();

        text.AppendLine($"{reports.Sum(r => r.Attempts)} tentatives sur {reports.Count} niveaux, "
                      + $"{TimeSpan.FromSeconds(reports.Sum(r => r.Seconds)):hh\\:mm\\:ss} de jeu");
        text.AppendLine($"abandon : {AbandonRate(reports):P0}");
        text.AppendLine();
        text.AppendLine("  prédit  tentatives  balises  abandon  niveau");

        foreach (var r in reports.OrderBy(r => r.ToFinish))
        {
            text.AppendLine($"  {r.ToFinish,6:0.0}  {r.ToFirstWin,10}  {r.ToBeacons,7}  "
                          + $"{(r.Abandoned ? "oui" : "   "),7}  {r.LevelId}");
        }

        text.AppendLine();
        text.AppendLine($"TERMINER  — Pearson {finish.Pearson,6:0.000}  Spearman {finish.Spearman,6:0.000}  ({finish.Verdict})");
        text.AppendLine($"COMPLÉTER — Pearson {complete.Pearson,6:0.000}  Spearman {complete.Spearman,6:0.000}  ({complete.Verdict})");
        return text.ToString();
    }
}
