using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Um item que um revisor apontaria no modelo, com os elementos, a tela onde se resolve e o que conferir. Só leitura:
/// a revisão não muda nada; a correção é do engenheiro ou de uma proposta que ele aprova.
/// </summary>
public sealed record ReviewFinding(string Achado, IReadOnlyList<int> Elementos, string Tela, string OQueConferir);

public static partial class AssistantReports
{
    /// <summary>
    /// O que um revisor olha antes de entrar nos números: apoio, peso próprio, vento, combinação, travamento lateral das
    /// vigas de aço e valor com cara de unidade trocada. Cada item diz a tela do Reação onde se confere. Os limites de
    /// unidade são os mesmos dos avisos das propostas (barra acima de 100 m, carga acima de 200 kN/m, 10.000 kN ou
    /// 100 kN/m², laje acima de 2 m).
    /// </summary>
    public static IReadOnlyList<ReviewFinding> Findings(ModelDocument document, StructuralModel model)
    {
        var list = new List<ReviewFinding>();
        if (document.Members.Count + document.Plates.Count == 0)
            return list;

        if (document.Supports.IsEmpty)
            list.Add(new("O modelo não tem nenhum apoio.", [], "Modelo > Apoio",
                "Ponha os apoios nos pés dos pilares (engaste ou rótula) antes de calcular."));

        if (document.LoadCases.Count > 0 && !document.LoadCases.Any(c => c.IncludeSelfWeight))
            list.Add(new("Nenhum caso de carga inclui o peso próprio das barras.", [], "Cargas > Casos de carga (coluna Peso próprio)",
                "Marque o peso próprio no caso permanente, a menos que ele já esteja lançado à mão."));

        var zs = document.Nodes.Values.Select(n => n.Z).DefaultIfEmpty(0).ToList();
        var height = zs.Max() - zs.Min();
        if (height >= 3 && document.LoadPanels.IsEmpty && !document.LoadCases.Any(c => c.Nature == LoadNature.Wind || c.WindOrigin is not null))
            list.Add(new($"Nenhum caso de vento numa estrutura de {height:0.##} m de altura.", [], "Cargas > Vento NBR 6123 (ou Cargas > Pano para gerar nos panos)",
                "Confirme que a estrutura não recebe vento ou gere os casos pela NBR 6123."));

        if (document.LoadCases.Count > 0 && document.Combinations.IsEmpty)
            list.Add(new("O modelo não tem combinações: as verificações de ELU e ELS não rodam.", [], "Cargas > Combinações",
                "Gere as combinações pela NBR 8681 ou lance as do projeto."));

        // Viga de aço sem travamento lateral informado: a norma usa L_b = vão inteiro, a favor da segurança, mas o revisor
        // pergunta se as terças ou a laje não travam (o perfil pode estar maior que o preciso).
        var unbraced = model.Members.Where(m => m.Material.Kind == MaterialKind.Steel && m.Behavior == MemberBehavior.Frame
                && Math.Abs(m.EndPoint.Z - m.StartPoint.Z) < 1e-6 && m.Length > 4 && model.EffectiveDesign(m).LateralBuckling is null)
            .Select(m => m.Id).Order().ToList();
        if (unbraced.Count > 0)
            list.Add(new($"{unbraced.Count} viga(s) de aço com mais de 4 m sem travamento lateral informado: a verificação usa L_b igual ao vão.",
                unbraced, "Modelo > Tipo de barra > Flambagem lateral", "Se terças, laje ou mãos-francesas travam a mesa comprimida, informe os pontos de travamento."));

        var longMembers = document.Members.Values.Where(m => m.Length > 100).Select(m => m.Id).ToList();
        if (longMembers.Count > 0)
            list.Add(new("Barra com mais de 100 m: unidade suspeita (cm?).", longMembers, "Modelo > Barra", "Confira as coordenadas dos nós dessas barras."));

        var thick = document.Plates.Values.Where(p => p.Thickness > 2).Select(p => p.Id).ToList();
        if (thick.Count > 0)
            list.Add(new("Laje ou parede com mais de 2 m de espessura: unidade suspeita (cm?).", thick, "Modelo > Laje", "Confira a espessura em metros."));

        foreach (var c in document.LoadCases)
        {
            var line = c.Loads.Select(l => l switch
            {
                MemberUniformLoad u when Math.Abs(u.Value) > 200 => u.Member.Id,
                MemberDistributedLoad d when Math.Max(Math.Abs(d.StartValue), Math.Abs(d.EndValue)) > 200 => d.Member.Id,
                _ => 0,
            }).Where(id => id != 0).Distinct().Order().ToList();
            if (line.Count > 0)
                list.Add(new($"Caso {c.Name}: carga acima de 200 kN/m nas barras, unidade suspeita (kgf/m ou N/m?).", line, "Cargas > Na barra", "Confira o valor em kN/m."));
            var point = c.Loads.Select(l => l switch
            {
                NodalLoad n when new[] { n.Fx, n.Fy, n.Fz }.Any(v => Math.Abs(v) > 10_000) => n.Node.Id,
                MemberPointLoad p when Math.Abs(p.Value) > 10_000 => -p.Member.Id,
                _ => 0,
            }).Where(id => id != 0).Distinct().ToList();
            if (point.Count > 0)
                list.Add(new($"Caso {c.Name}: força concentrada acima de 10.000 kN, unidade suspeita (kgf ou N?). Nós positivos, barras negativas.", point,
                    "Cargas > Nodal ou Cargas > Na barra", "Confira o valor em kN."));
            var area = c.Loads.OfType<PlatePressure>().Where(p => Math.Abs(p.Value) > 100).Select(p => p.Plate).Distinct().Order().ToList();
            if (area.Count > 0)
                list.Add(new($"Caso {c.Name}: carga acima de 100 kN/m² na laje, unidade suspeita (kgf/m²?).", area, "Cargas > Superfície", "Confira o valor em kN/m²."));
        }

        // Conferência das cargas (ADR 0297): laje ou pano deitado sem carga de uso, e carga da biblioteca com outro valor.
        var live = Editing.LoadAudit.Of(document, [.. Editing.LoadAudit.CasesOf(document, LoadNature.Variable).Select(c => c.Key)], missing: true);
        if (live.FirstOrDefault(r => r.Kind == Editing.LoadAuditKind.Missing) is { } bare)
            list.Add(new($"{bare.Count} laje(s) ou pano(s) sem carga variável (sobrecarga de uso ou de cobertura da NBR 6120). Lajes positivas, panos negativos.",
                [.. bare.Elements.Plates, .. bare.Elements.Panels.Select(id => -id)], "Cargas > Conferir cargas (natureza variável)",
                "Lance a sobrecarga do uso pela Cargas > Biblioteca, ou confirme que o elemento não recebe uso."));
        var changed = live.Concat(Editing.LoadAudit.Of(document, [.. Editing.LoadAudit.CasesOf(document, LoadNature.Permanent).Select(c => c.Key)], missing: false))
            .Where(r => r.Changed).ToList();
        foreach (var (what, ids) in new[]
        {
            ("barra(s)", changed.SelectMany(r => r.Elements.Members)),
            ("laje(s)", changed.SelectMany(r => r.Elements.Plates)),
            ("pano(s)", changed.SelectMany(r => r.Elements.Panels)),
        })
        {
            var found = ids.Distinct().Order().ToList();
            if (found.Count > 0)
                list.Add(new($"{found.Count} {what} com carga da biblioteca num valor diferente do da tabela.", found, "Cargas > Conferir cargas",
                    "Confira se o valor foi mudado de propósito; senão, lance de novo pela biblioteca."));
        }

        return list;
    }
}
