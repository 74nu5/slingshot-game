using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Slingshot.Core;

/// <summary>
/// Écrit les petits tableaux de nombres sur une seule ligne, alors que le reste du
/// document reste indenté. Sans cela, un astre — quatre nombres — occupe six lignes
/// et un niveau en fait quarante : le fichier devient illisible pour un humain, ce
/// qui est pourtant sa raison d'être face à un format binaire.
/// </summary>
public sealed class CompactNumbersConverter : JsonConverter<double[]>
{
    public override double[] Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        => JsonSerializer.Deserialize<double[]>(ref reader, JsonSerializerOptions.Default) ?? [];

    public override void Write(Utf8JsonWriter writer, double[] value, JsonSerializerOptions options)
        => writer.WriteRawValue(Inline(value), skipInputValidation: true);

    internal static string Inline(double[] value)
    {
        var sb = new StringBuilder((value.Length * 8) + 2).Append('[');
        for (int i = 0; i < value.Length; i++)
        {
            if (i > 0)
                sb.Append(", ");
            sb.Append(value[i].ToString("R", CultureInfo.InvariantCulture));
        }
        return sb.Append(']').ToString();
    }
}

/// <summary>Même chose pour une liste de tableaux : un élément par ligne, compact.</summary>
public sealed class CompactNumberRowsConverter : JsonConverter<double[][]>
{
    public override double[][] Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        => JsonSerializer.Deserialize<double[][]>(ref reader, JsonSerializerOptions.Default) ?? [];

    public override void Write(Utf8JsonWriter writer, double[][] value, JsonSerializerOptions options)
    {
        var sb = new StringBuilder("[");
        for (int i = 0; i < value.Length; i++)
        {
            if (i > 0)
                sb.Append(", ");
            sb.Append(CompactNumbersConverter.Inline(value[i]));
        }
        writer.WriteRawValue(sb.Append(']').ToString(), skipInputValidation: true);
    }
}
