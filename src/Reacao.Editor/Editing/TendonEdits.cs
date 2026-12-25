using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>
/// Lançamento de cabos de pós-tração numa laje horizontal pela tela (formato 35, ADR 0259): cabos retos em planta, a cada
/// <c>spacing</c> metros na laje inteira, na direção X, Y ou nas duas. Em cada vão entre apoios o traçado vertical é a
/// parábola pelas três cotas dadas: excentricidade nula na ancoragem, <c>supportEccentricity</c> para cima sobre os pilares
/// e <c>spanEccentricity</c> para baixo no meio do vão (método das cargas equivalentes; Lin e Burns, Design of Prestressed
/// Concrete Structures, 3ª ed., cap. 10). Os apoios são as linhas dos pilares que chegam à laje, projetadas na direção do cabo.
/// </summary>
public static class TendonEdits
{
    private const double Tolerance = 1e-3;

    /// <summary>
    /// Cabos da laje <paramref name="plateId"/>, com as perdas, a força e o caso de <paramref name="template"/> (o nome, o
    /// traçado e as excentricidades do modelo são trocados). <paramref name="step"/> é a distância máxima entre os pontos
    /// do traçado ao longo do vão (a malha passa por eles). Laje inclinada ou excentricidade fora da espessura é recusada.
    /// </summary>
    public static IReadOnlyList<SlabTendon> Lay(ModelDocument doc, int plateId, bool alongX, bool alongY, double spacing,
        double supportEccentricity, double spanEccentricity, double step, SlabTendon template)
    {
        var plate = doc.Plates[plateId];
        var o = plate.Outline;
        if (o.Any(p => Math.Abs(p.Z - o[0].Z) > Tolerance))
            throw new ArgumentException("Os cabos só são lançados pela tela em laje horizontal.");
        if (!(spacing > 0) || !(step > 0) || !(supportEccentricity >= 0) || !(spanEccentricity >= 0))
            throw new ArgumentException("Espaçamento, passo e excentricidades precisam ser números positivos.");
        if (Math.Max(supportEccentricity, spanEccentricity) >= plate.Thickness / 2)
            throw new ArgumentException("A excentricidade passa da meia espessura da laje.");

        // Normal da placa pelo sentido do contorno: cima (+Z) no anti-horário; a excentricidade é positiva para o lado dela.
        var area = 0.0;
        for (var i = 0; i < o.Count; i++)
            area += o[i].X * o[(i + 1) % o.Count].Y - o[(i + 1) % o.Count].X * o[i].Y;
        var up = area > 0 ? 1.0 : -1.0;
        var z = o[0].Z;
        var (xMin, xMax, yMin, yMax) = (o.Min(p => p.X), o.Max(p => p.X), o.Min(p => p.Y), o.Max(p => p.Y));
        var columns = doc.Members.Values
            .Where(m => Math.Abs(m.Start.X - m.End.X) < Tolerance && Math.Abs(m.Start.Y - m.End.Y) < Tolerance
                && (Math.Abs(m.Start.Z - z) < Tolerance || Math.Abs(m.End.Z - z) < Tolerance))
            .Select(m => (m.Start.X, m.Start.Y))
            .Where(c => c.X > xMin - Tolerance && c.X < xMax + Tolerance && c.Y > yMin - Tolerance && c.Y < yMax + Tolerance)
            .ToList();

        var tendons = new List<SlabTendon>();
        foreach (var (x, prefix) in new[] { (true, "X"), (false, "Y") })
        {
            if (x ? !alongX : !alongY)
                continue;
            var (lo, hi) = x ? (yMin, yMax) : (xMin, xMax);
            var n = 0;
            for (var c = lo + spacing / 2; c < hi - Tolerance; c += spacing)
            {
                // shortcut: o cabo vai da primeira à última borda que cruza; laje côncava ou com abertura no caminho pede o assistente.
                var cuts = Crossings(o, c, x);
                if (cuts.Count < 2)
                    continue;
                var (a, b) = (cuts.Min(), cuts.Max());
                var stations = columns.Select(p => x ? p.X : p.Y).Where(s => s > a + Tolerance && s < b - Tolerance)
                    .Select(s => Math.Round(s, 3)).Distinct().Order().Prepend(a).Append(b).ToList();
                var path = new List<Vector3>();
                var ecc = new List<double>();
                for (var i = 0; i + 1 < stations.Count; i++)
                {
                    var (s0, s1) = (stations[i], stations[i + 1]);
                    var e0 = i == 0 ? 0 : supportEccentricity;
                    var e1 = i + 2 == stations.Count ? 0 : supportEccentricity;
                    var parts = Math.Max(2, (int)Math.Ceiling((s1 - s0) / step - 1e-9));
                    parts += parts % 2; // número par: um ponto cai no meio do vão
                    for (var k = i == 0 ? 0 : 1; k <= parts; k++)
                    {
                        var t = (double)k / parts;
                        var e = e0 * (2 * t - 1) * (t - 1) - spanEccentricity * 4 * t * (1 - t) + e1 * t * (2 * t - 1);
                        var s = s0 + t * (s1 - s0);
                        path.Add(x ? new Vector3(s, c, z) : new Vector3(c, s, z));
                        ecc.Add(up * e);
                    }
                }

                tendons.Add(template with { Name = $"{prefix}{++n}", Path = path, Eccentricities = ecc });
            }
        }

        return tendons;
    }

    /// <summary>Troca os cabos da laje (vazio apaga) e cria o caso dos cabos, permanente, quando ainda não existe; um passo de desfazer.</summary>
    public static EditCommand Set(int plateId, IReadOnlyList<SlabTendon> tendons) =>
        new("edit.layTendons", d =>
        {
            if (tendons.Select(t => t.LoadCase).Distinct().FirstOrDefault(n => d.LoadCases.All(c => c.Name != n)) is { } name)
                d = PropertyEdits.AddLoadCase(name, LoadNature.Permanent).Apply(d);
            return d with { Plates = d.Plates.SetItem(plateId, d.Plates[plateId] with { Tendons = tendons.Count == 0 ? null : tendons }) };
        }, tendons.Count);

    private static List<double> Crossings(IReadOnlyList<Vector3> outline, double c, bool alongX)
    {
        var cuts = new List<double>();
        for (var i = 0; i < outline.Count; i++)
        {
            var (p, q) = (outline[i], outline[(i + 1) % outline.Count]);
            var (pc, qc, ps, qs) = alongX ? (p.Y, q.Y, p.X, q.X) : (p.X, q.X, p.Y, q.Y);
            if ((pc <= c && qc > c) || (qc <= c && pc > c))
                cuts.Add(ps + (c - pc) / (qc - pc) * (qs - ps));
        }

        return cuts;
    }
}
