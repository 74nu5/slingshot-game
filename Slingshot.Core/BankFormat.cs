using System.Text.Json.Serialization;

namespace Slingshot.Core;

// Le format sur disque, délibérément distinct des types du domaine. Les tableaux
// compacts — [x, y, r, d] pour un astre — gardent le fichier lisible à l'œil et
// court : une banque de 500 niveaux tient en quelques centaines de kilo-octets.
//
// La séparation a un second mérite : le jour où le format changera, seule cette
// couche bougera, et on pourra lire l'ancien pour écrire le nouveau.

/// <summary>Racine du fichier de banque.</summary>
public sealed record BankFile
{
    [JsonPropertyName("physicsVersion")] public int PhysicsVersion { get; init; }

    /// <summary>
    /// Le profil complet, et pas seulement son numéro. Quand les versions divergent,
    /// on peut alors DIRE ce qui a changé plutôt que de refuser sans expliquer.
    /// </summary>
    [JsonPropertyName("profile")] public ProfileDto Profile { get; init; } = new();

    [JsonPropertyName("bakedAt")] public string BakedAt { get; init; } = "";
    [JsonPropertyName("levels")] public List<LevelDto> Levels { get; init; } = [];
}

public sealed record ProfileDto
{
    [JsonPropertyName("g")] public double G { get; init; }
    [JsonPropertyName("softening")] public double Softening { get; init; }
    [JsonPropertyName("dt")] public double Dt { get; init; }
    [JsonPropertyName("maxSteps")] public int MaxSteps { get; init; }
    [JsonPropertyName("outOfBoundsMargin")] public double OutOfBoundsMargin { get; init; }
    [JsonPropertyName("areaScale")] public double AreaScale { get; init; }
    [JsonPropertyName("mass")] public string Mass { get; init; } = "";

    /// <summary>Résolution de cuisson : elle influence les bassins, donc la fiche.</summary>
    [JsonPropertyName("grid")] public int[] Grid { get; init; } = [];
}

public sealed record LevelDto
{
    [JsonPropertyName("band")] public int Band { get; init; }

    /// <summary>[x, y]</summary>
    [JsonConverter(typeof(CompactNumbersConverter))]
    [JsonPropertyName("launcher")] public double[] Launcher { get; init; } = [];

    /// <summary>[x, y, demi-hauteur]</summary>
    [JsonConverter(typeof(CompactNumbersConverter))]
    [JsonPropertyName("target")] public double[] Target { get; init; } = [];

    /// <summary>[[x, y, rayon, densité], …]</summary>
    [JsonConverter(typeof(CompactNumberRowsConverter))]
    [JsonPropertyName("bodies")] public double[][] Bodies { get; init; } = [];

    /// <summary>[[x, y], [x, y], [x, y]] — toujours trois.</summary>
    [JsonConverter(typeof(CompactNumberRowsConverter))]
    [JsonPropertyName("visible")] public double[][] Visible { get; init; } = [];

    /// <summary>[x, y], absent si le niveau ne porte pas de quatrième étoile.</summary>
    [JsonConverter(typeof(CompactNumbersConverter))]
    [JsonPropertyName("hidden")] public double[]? Hidden { get; init; }

    [JsonPropertyName("par")] public double Par { get; init; }
    [JsonPropertyName("rating")] public RatingDto Rating { get; init; } = new();
}

public sealed record RatingDto
{
    [JsonPropertyName("p")] public int Precision { get; init; }
    [JsonPropertyName("i")] public int Intuition { get; init; }
    [JsonPropertyName("l")] public int Readability { get; init; }
    [JsonPropertyName("cb")] public int BeaconRoute { get; init; }
    [JsonPropertyName("cc")] public int HiddenRoute { get; init; }
    [JsonPropertyName("family")] public string Family { get; init; } = "";

    /// <summary>
    /// Recopiées pour qu'un humain puisse lire le fichier sans refaire le calcul.
    /// Elles se déduisent des cinq notes ci-dessus et ne font pas autorité.
    /// </summary>
    [JsonPropertyName("toFinish")] public double ToFinish { get; init; }
    [JsonPropertyName("toComplete")] public int ToComplete { get; init; }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BankFile))]
internal sealed partial class BankJsonContext : JsonSerializerContext;

