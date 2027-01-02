using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Editor.Results;

/// <summary>
/// Borda de laje que para antes da face de uma viga paralela (BORDA_DA_LAJE_SOLTA): a laje não entrega carga a ela, a viga sai leve e a
/// borda, sem apoio, e nada no desenho mostra. Até a face, o cálculo liga as duas por trecho rígido (<see cref="AnalysisModel"/>).
/// </summary>
internal static class LooseSlabEdge
{
    // Da face da viga à borda: mais que isto é vão deixado de propósito (shaft, escada), e não erro de lançamento.
    private const double MostGap = 0.30;
    private const double Snap = 0.01;

    public static IEnumerable<ResultMessage> Check(StructuralModel model)
    {
        var slabs = model.Plates.Where(p => p.Kind == PlateKind.Slab && p.Outline.Count >= 3).ToList();
        if (slabs.Count == 0)
            return [];
        var beams = model.Members.Where(m => m.Behavior == MemberBehavior.Frame && m.Section.Bounds is not null).ToList();
        var found = new List<(int Slab, int Beam, double Gap)>();
        foreach (var slab in slabs)
        {
            var normal = PlaneGeometry.Normal(slab.Outline);
            var near = beams.Where(m => new[] { m.StartPoint, m.EndPoint }.All(p => Math.Abs(Vector3.Dot(p - slab.Outline[0], normal)) <= Snap)).ToList();
            var others = model.Plates.Where(p => p != slab && p.Outline.Count >= 3).ToList();
            for (var i = 0; i < slab.Outline.Count; i++)
            {
                var (a, b) = (slab.Outline[i], slab.Outline[(i + 1) % slab.Outline.Count]);
                var along = (b - a).Normalized();
                var outside = Vector3.Cross(along, normal); // o contorno corre em sentido anti-horário em volta da normal
                var beside = near.Select(m => Beside(m, a, b, along, outside)).Where(x => x is not null).Select(x => x!.Value).ToList();
                foreach (var x in beside.Where(x => x.Gap > Snap && x.Gap <= MostGap))
                {
                    // Outra viga sob a borda ou outra laje encostada nela já a seguram.
                    var middle = a + along * ((x.From + x.To) / 2);
                    if (!beside.Any(o => o.Gap <= Snap && o.From < (x.From + x.To) / 2 && o.To > (x.From + x.To) / 2) && !others.Any(p => Touches(p, middle)))
                        found.Add((slab.Id, x.Beam, x.Gap));
                }
            }
        }

        if (found.Count == 0)
            return [];
        var text = string.Join("; ", found.Take(10).Select(f => string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), $"laje L{f.Slab} a {f.Gap * 100:0.#} cm da face da viga {f.Beam}")))
            + (found.Count > 10 ? $" e mais {found.Count - 10}" : "");
        return [new ResultMessage(MessageSeverity.Warning, "BORDA_DA_LAJE_SOLTA",
            $"Borda de laje que para antes da viga ao lado: {text}. Contra a segurança: a laje não descarrega nessa viga. Leve a borda até o eixo ou a face dela; se o vão entre as duas é de propósito, ignore.",
            [.. found.SelectMany(f => new[] { new EntityRef(EntityKind.Plate, f.Slab), new EntityRef(EntityKind.Member, f.Beam) }).Distinct()])];
    }

    // Viga quase paralela à borda (até 3°), por fora dela, com ao menos 50 cm ao lado: trecho e folga da face à borda.
    private static (int Beam, double From, double To, double Gap)? Beside(Member m, Vector3 a, Vector3 b, Vector3 along, Vector3 outside)
    {
        var axis = (m.EndPoint - m.StartPoint).Normalized();
        if (Math.Abs(Vector3.Dot(axis, outside)) > 0.0523)
            return null;
        var (s, e) = (Vector3.Dot(m.StartPoint - a, along), Vector3.Dot(m.EndPoint - a, along));
        var (from, to) = (Math.Max(0, Math.Min(s, e)), Math.Min((b - a).Length, Math.Max(s, e)));
        if (to - from < 0.5)
            return null;
        var off = (Vector3.Dot(m.StartPoint - a, outside) + Vector3.Dot(m.EndPoint - a, outside)) / 2;
        var half = AnalysisModel.HalfWidth(m, outside);
        return off < -half ? null : (m.Id, from, to, off - half);
    }

    // O ponto cai na borda de outra placa (laje vizinha ou parede).
    private static bool Touches(Plate plate, Vector3 p) => Enumerable.Range(0, plate.Outline.Count).Any(i =>
    {
        var (a, b) = (plate.Outline[i], plate.Outline[(i + 1) % plate.Outline.Count]);
        var t = Math.Clamp(Vector3.Dot(p - a, b - a) / Math.Max(Vector3.Dot(b - a, b - a), 1e-12), 0, 1);
        return (p - a - (b - a) * t).Length <= 0.02;
    });
}
