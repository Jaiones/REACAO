using System.Text.Json;

namespace Reacao.App.Views.Controls;

/// <summary>Contorno de um estado: anéis em (longitude, latitude), graus.</summary>
public sealed record BrazilState(string Uf, IReadOnlyList<(double Lon, double Lat)[]> Rings);

/// <summary>
/// Estados do Brasil para o mapa da tela de vento: Natural Earth 1:50 m (domínio público), simplificado. Só desenho e
/// localização do clique; nenhum dado de norma vem daqui.
/// </summary>
public static class BrazilMap
{
    private static readonly Lazy<IReadOnlyList<BrazilState>> Data = new(Load);

    public static IReadOnlyList<BrazilState> States => Data.Value;

    private static readonly Lazy<IReadOnlyList<IsoplethLine>> IsoplethData = new(LoadIsopleths);

    /// <summary>
    /// Isopletas da NBR 6123 digitalizadas pela frente Vento (Reacao.Codes, nbr6123-2023-isopletas.json), só para o
    /// desenho; vazia enquanto o arquivo não existir.
    /// </summary>
    public static IReadOnlyList<IsoplethLine> Isopleths => IsoplethData.Value;

    /// <summary>Sigla do estado que contém o ponto, ou nula fora do território.</summary>
    public static string? StateAt(double lon, double lat) =>
        States.FirstOrDefault(s => s.Rings.Count(r => Inside(r, lon, lat)) % 2 == 1)?.Uf;

    private static bool Inside((double Lon, double Lat)[] ring, double x, double y)
    {
        var inside = false;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
        {
            var (xi, yi) = ring[i];
            var (xj, yj) = ring[j];
            if (yi > y != yj > y && x < (xj - xi) * (y - yi) / (yj - yi) + xi)
                inside = !inside;
        }

        return inside;
    }

    private static IReadOnlyList<IsoplethLine> LoadIsopleths()
    {
        using var stream = typeof(Reacao.Codes.Nbr.Nbr6123).Assembly.GetManifestResourceStream("Reacao.Codes.Data.nbr6123-2023-isopletas.json");
        if (stream is null)
            return [];
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.GetProperty("isopletas").EnumerateArray()
            .Select(i => new IsoplethLine(i.GetProperty("v0").GetDouble(),
                i.GetProperty("pontos").EnumerateArray().Select(p => (p[0].GetDouble(), p[1].GetDouble())).ToList()))
            .ToList();
    }

    private static IReadOnlyList<BrazilState> Load()
    {
        using var stream = typeof(BrazilMap).Assembly.GetManifestResourceStream("Reacao.App.Assets.Mapas.brasil-estados.json")
            ?? throw new InvalidOperationException("Mapa do Brasil não embutido.");
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.GetProperty("estados").EnumerateArray()
            .Select(s => new BrazilState(s.GetProperty("uf").GetString()!,
                s.GetProperty("aneis").EnumerateArray()
                    .Select(r => r.EnumerateArray().Select(p => (p[0].GetDouble(), p[1].GetDouble())).ToArray()).ToList()))
            .ToList();
    }
}
