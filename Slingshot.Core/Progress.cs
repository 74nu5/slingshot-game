using System.Text.Json;
using System.Text.Json.Serialization;

namespace Slingshot.Core;

/// <summary>
/// Aides consommables. Chacune plafonne le niveau à l'étoile d'arrivée : elles font
/// avancer le joueur bloqué sans lui vendre les trois autres étoiles, qui restent
/// gagnables plus tard, sans aide, sur le même niveau.
/// </summary>
public enum Aid
{
    /// <summary>Montre la trajectoire entière au lieu des 1,5 s réglementaires.</summary>
    FullPreview,

    /// <summary>Révèle la position de la balise cachée.</summary>
    RevealHidden
}

/// <summary>
/// Le meilleur résultat obtenu sur un niveau. Pas le nombre de tentatives.
///
/// <paramref name="HiddenFound"/> est distinct de l'étoile cachée : celle-ci exige de
/// traverser la balise ET d'atteindre la porte dans le même tir. On peut donc l'avoir
/// trouvée sans avoir l'étoile, et c'est précisément le cas qu'il fallait mémoriser.
/// </summary>
public readonly record struct LevelProgress(Stars Earned, double BestTime, bool HiddenFound = false)
{
    public int StarCount =>
        (Earned.HasFlag(Stars.Arrival) ? 1 : 0) + (Earned.HasFlag(Stars.Speed) ? 1 : 0) +
        (Earned.HasFlag(Stars.Beacons) ? 1 : 0) + (Earned.HasFlag(Stars.Hidden) ? 1 : 0);
}

/// <summary>Réglages de confort. Sauvegardés, jamais gagnés, jamais achetés.</summary>
public sealed record Settings
{
    public bool Ghosts { get; init; } = true;
    public bool CameraFollow { get; init; } = true;
    public double Volume { get; init; } = 0.7;

    /// <summary>
    /// Panneau de confort déplié pendant le jeu. Sauvegardé, parce qu'il masque la porte
    /// d'arrivée : un joueur qui préfère l'écran nu ne doit pas avoir à le replier à
    /// chaque lancement.
    /// </summary>
    public bool SidePanel { get; init; } = true;
}

/// <summary>
/// La progression du joueur.
///
/// Ce qu'elle contient a été arbitré avant d'être écrit, parce que ce choix décide de
/// ce qu'on pourra changer ensuite sans casser les parties en cours :
///
/// <b>Dedans</b> — le meilleur résultat par niveau (quatre booléens et le meilleur temps
/// de vol), l'inventaire d'aides, les mondes déverrouillés, les cosmétiques, les
/// réglages, et la version de physique sous laquelle tout cela a été obtenu.
///
/// <b>Dehors</b> — le nombre de tentatives. Le jeu a établi qu'il ne devait rien noter :
/// le stocker inviterait à s'en servir un jour. L'instrumentation le mesure, mais dans
/// un journal séparé qui n'est pas la sauvegarde (voir <see cref="Telemetry"/>).
/// </summary>
public sealed class Progress
{
    public const int FormatVersion = 1;

    private readonly Dictionary<string, LevelProgress> levels = [];
    private readonly Dictionary<Aid, int> aids = [];

    public int PhysicsVersion { get; private set; } = PhysicsProfile.Current.Version;
    public int UnlockedWorlds { get; set; } = 1;
    public List<string> Cosmetics { get; } = [];
    public Settings Settings { get; set; } = new();

    /// <summary>Vrai dès qu'un écrit a eu lieu depuis la dernière sauvegarde.</summary>
    public bool Dirty { get; private set; }

    public IReadOnlyDictionary<string, LevelProgress> Levels => this.levels;

    public LevelProgress On(Level level) =>
        this.levels.TryGetValue(level.Id, out var p) ? p : new LevelProgress(Stars.None, 0);

    public int Count(Aid aid) => this.aids.GetValueOrDefault(aid);

    public bool Consume(Aid aid)
    {
        if (Count(aid) <= 0)
            return false;
        this.aids[aid] = this.aids[aid] - 1;
        Dirty = true;
        return true;
    }

    public void Grant(Aid aid, int quantity = 1)
    {
        this.aids[aid] = Count(aid) + quantity;
        Dirty = true;
    }

    public int TotalStars => this.levels.Values.Sum(p => p.StarCount);

    /// <summary>Le premier niveau non terminé — ce sur quoi « CONTINUER » retombe.</summary>
    public int FirstUnfinished(IReadOnlyList<Level> bank)
    {
        for (int i = 0; i < bank.Count; i++)
        {
            if (!On(bank[i]).Earned.HasFlag(Stars.Arrival))
                return i;
        }

        return 0;
    }

    /// <summary>
    /// Enregistre un résultat. N'écrase jamais vers le bas : les étoiles s'accumulent et
    /// le temps ne descend que s'il s'améliore. Rend vrai si quelque chose a progressé —
    /// c'est ce qui décide d'afficher « nouveau » sur l'écran de fin.
    /// </summary>
    public bool Record(Level level, Stars stars, double time, bool assisted = false, bool hiddenFound = false)
    {
        // Une aide plafonne le niveau à l'arrivée. Le tir a peut-être traversé les trois
        // balises, mais avec la trajectoire complète sous les yeux : ce n'est pas la même
        // épreuve, et la compter reviendrait à vendre l'étoile.
        if (assisted)
            stars &= Stars.Arrival;

        var before = On(level);
        var merged = before.Earned | stars;
        bool found = before.HiddenFound || hiddenFound || merged.HasFlag(Stars.Hidden);

        double best = before.BestTime;
        if (stars.HasFlag(Stars.Arrival) && (best <= 0 || time < best))
            best = time;

        if (merged == before.Earned && found == before.HiddenFound
            && Math.Abs(best - before.BestTime) < 1e-9)
        {
            return false;
        }

        this.levels[level.Id] = new LevelProgress(merged, best, found);
        Dirty = true;
        return true;
    }

    /// <summary>
    /// Migration après un changement de physique.
    ///
    /// Seule l'étoile de vitesse dépend du par, et le par bouge dès qu'une constante
    /// change. On la recalcule donc contre le nouveau par, à partir du meilleur temps
    /// conservé, et on garde les trois autres. C'est la seule règle qui ne dépossède
    /// personne : effacer serait injuste, tout conserver laisserait des étoiles de
    /// vitesse impossibles à réobtenir sur un par devenu plus sévère.
    /// </summary>
    public IReadOnlyList<string> MigrateTo(PhysicsProfile profile, IReadOnlyList<Level> bank)
    {
        var notes = new List<string>();
        if (PhysicsVersion == profile.Version)
            return notes;

        foreach (var level in bank)
        {
            if (!this.levels.TryGetValue(level.Id, out var p))
                continue;

            bool had = p.Earned.HasFlag(Stars.Speed);
            bool has = p.BestTime > 0 && p.BestTime <= level.Par * Level.SpeedMargin;
            if (had == has)
                continue;

            this.levels[level.Id] = p with { Earned = has ? p.Earned | Stars.Speed : p.Earned & ~Stars.Speed };
            notes.Add($"{level.Id} : étoile de vitesse {(has ? "accordée" : "retirée")} " +
                      $"(meilleur temps {p.BestTime:0.00} s, nouveau par {level.Par:0.00} s)");
        }

        PhysicsVersion = profile.Version;
        Dirty = true;
        return notes;
    }

    // ───────────────────────────── disque ─────────────────────────────

    /// <summary>Hors du dossier du jeu : une réinstallation ne doit pas effacer la partie.</summary>
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Slingshot", "progression.json");

    public string Serialize() => JsonSerializer.Serialize(new ProgressFile
    {
        FormatVersion = FormatVersion,
        PhysicsVersion = PhysicsVersion,
        UnlockedWorlds = UnlockedWorlds,
        Cosmetics = [.. Cosmetics],
        Settings = new SettingsDto
        {
            Ghosts = Settings.Ghosts,
            CameraFollow = Settings.CameraFollow,
            Volume = Math.Round(Settings.Volume, 3),
            SidePanel = Settings.SidePanel
        },
        Aids = this.aids.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
        Levels = this.levels.ToDictionary(
            kv => kv.Key,
            kv => new LevelProgressDto { Stars = (int)kv.Value.Earned, BestTime = Math.Round(kv.Value.BestTime, 4), HiddenFound = kv.Value.HiddenFound ? true : null })
    }, ProgressJsonContext.Default.ProgressFile);

    public static Progress Deserialize(string json)
    {
        var file = JsonSerializer.Deserialize(json, ProgressJsonContext.Default.ProgressFile)
                   ?? throw new InvalidDataException("sauvegarde illisible : racine JSON absente");

        var p = new Progress
        {
            PhysicsVersion = file.PhysicsVersion,
            UnlockedWorlds = Math.Max(1, file.UnlockedWorlds),
            // Les défauts sont appliqués ICI, pas laissés au sérialiseur : voir SettingsDto.
            Settings = new Settings
            {
                Ghosts = file.Settings.Ghosts ?? true,
                CameraFollow = file.Settings.CameraFollow ?? true,
                Volume = Math.Clamp(file.Settings.Volume ?? 0.7, 0, 1),
                SidePanel = file.Settings.SidePanel ?? true
            }
        };

        p.Cosmetics.AddRange(file.Cosmetics);

        foreach (var (key, value) in file.Aids)
        {
            if (Enum.TryParse<Aid>(key, out var aid))
                p.aids[aid] = value;
        }

        foreach (var (key, value) in file.Levels)
            p.levels[key] = new LevelProgress((Stars)value.Stars, value.BestTime, value.HiddenFound ?? false);

        p.Dirty = false;
        return p;
    }

    /// <summary>
    /// Relit la sauvegarde. Une partie corrompue ou illisible n'a jamais le droit
    /// d'empêcher le jeu de démarrer : on repart d'une progression vide en le disant.
    /// </summary>
    public static Progress Load(string? path = null, TextWriter? log = null)
    {
        path ??= DefaultPath;
        try
        {
            return File.Exists(path) ? Deserialize(File.ReadAllText(path)) : new Progress();
        }
        catch (Exception e)
        {
            log?.WriteLine($"sauvegarde ignorée ({e.Message}) — nouvelle partie");
            return new Progress();
        }
    }

    /// <summary>
    /// Écrit par fichier temporaire puis remplacement atomique. Une coupure de courant
    /// pendant l'écriture laisserait sinon un JSON tronqué, c'est-à-dire une partie
    /// perdue — pour économiser trois lignes.
    /// </summary>
    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var temporary = path + ".tmp";
        File.WriteAllText(temporary, Serialize());
        File.Move(temporary, path, overwrite: true);
        Dirty = false;
    }
}

// ───────────────────────── le format sur disque ─────────────────────────

public sealed record ProgressFile
{
    [JsonPropertyName("formatVersion")] public int FormatVersion { get; init; }
    [JsonPropertyName("physicsVersion")] public int PhysicsVersion { get; init; }
    [JsonPropertyName("unlockedWorlds")] public int UnlockedWorlds { get; init; } = 1;
    [JsonPropertyName("cosmetics")] public List<string> Cosmetics { get; init; } = [];
    [JsonPropertyName("settings")] public SettingsDto Settings { get; init; } = new();
    [JsonPropertyName("aids")] public Dictionary<string, int> Aids { get; init; } = [];

    /// <summary>Indexé par l'empreinte géométrique du niveau, jamais par son rang.</summary>
    [JsonPropertyName("levels")] public Dictionary<string, LevelProgressDto> Levels { get; init; } = [];
}

/// <summary>
/// Les réglages sur disque, en NULLABLE — et c'est la seule forme correcte.
///
/// Un initialiseur de propriété ne suffit pas : le désérialiseur généré à la
/// compilation écrase toutes les propriétés, y compris celles absentes du fichier,
/// avec <c>default</c>. Une sauvegarde écrite avant l'ajout d'un réglage voit donc son
/// booléen tomber à <c>false</c> — la fonctionnalité s'éteint silencieusement chez les
/// joueurs déjà installés, et jamais chez le développeur, qui part d'un fichier neuf.
///
/// En nullable, « absent » est représentable, et le défaut est appliqué à la lecture
/// par un <c>??</c> explicite plutôt que confié au sérialiseur.
/// </summary>
public sealed record SettingsDto
{
    [JsonPropertyName("ghosts")] public bool? Ghosts { get; init; }
    [JsonPropertyName("cameraFollow")] public bool? CameraFollow { get; init; }
    [JsonPropertyName("volume")] public double? Volume { get; init; }
    [JsonPropertyName("sidePanel")] public bool? SidePanel { get; init; }
}

public sealed record LevelProgressDto
{
    /// <summary>Masque de bits : 1 arrivée, 2 vitesse, 4 balises, 8 cachée.</summary>
    [JsonPropertyName("stars")] public int Stars { get; init; }

    [JsonPropertyName("bestTime")] public double BestTime { get; init; }

    /// <summary>Absent tant que la balise cachée n'a pas été traversée : voir SettingsDto.</summary>
    [JsonPropertyName("hiddenFound")] public bool? HiddenFound { get; init; }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(ProgressFile))]
internal sealed partial class ProgressJsonContext : JsonSerializerContext;
