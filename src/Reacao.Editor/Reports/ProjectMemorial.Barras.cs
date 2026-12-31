using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes;
using Reacao.Core.Model;

namespace Reacao.Editor.Reports;

// Vigas e pilares de concreto numa tabela só por tipo: esforço de cálculo, As calculada e As adotada de todas as peças.
public static partial class ProjectMemorial
{
    /// <summary>
    /// Uma linha por viga e por lance de pilar, com o detalhamento que vai para a tela e para o Revit (armadura gravada ou, sem ela, a
    /// automática). <paramref name="results"/>: as verificações das barras, de onde sai a situação.
    /// </summary>
    internal static MemorialChapter? MemberSteel(StructuralModel model, IDesignForces forces, IEnumerable<MemberCheckResult> results)
    {
        var status = results.ToDictionary(r => r.MemberId, r => (CheckStatus?)r.Status);
        string Situation(int id) => status.GetValueOrDefault(id) switch
        {
            CheckStatus.Ok => "atende",
            CheckStatus.Fails => "NÃO ATENDE",
            _ => "não verificada",
        };
        static string Cm(double m) => N(m * 100, "0.#");
        static string Cm2(double cm2) => double.IsFinite(cm2) ? N(cm2, "0.00") : "—";
        static string Stirrups(AdoptedStirrups s) => $"φ {N(s.Diameter * 1000, "0.#")} c/ {Cm(s.Spacing)}{(s.Legs > 2 ? $" ({s.Legs} ramos)" : "")}";
        MemorialTable Table(string title, IReadOnlyList<string> header, List<(int Id, IReadOnlyList<string> Cells)> rows) => new(title, header, [.. rows.Select(r => (IReadOnlyList<string>)[.. r.Cells, Situation(r.Id)])])
        {
            Failing = rows.Index().Where(r => status.GetValueOrDefault(r.Item.Id) == CheckStatus.Fails).Select(r => r.Index).ToHashSet(),
        };

        var concrete = model.Members.Where(m => ConcreteMemberDesigner.IsConcrete(m.Material)).OrderBy(m => m.Id).ToList();
        var beams = concrete.Where(m => model.EffectiveDesign(m).Role != MemberRole.Column).AsParallel().AsOrdered().Select(m =>
        {
            if (ConcreteMemberDesigner.SavedBeamDetail(model, m.Id, forces) is not { } d)
                return (m.Id, (IReadOnlyList<string>)[m.Id.ToString(PtBr), m.Section.Name, "—", "—", "—", "—", "—", "—", "—", "—", "—", "—"]);
            // As calculada: a que o detalhamento cobra, já com a mínima, a de compressão e a parte da torção.
            string Need(string id) => d.Result.Checks.FirstOrDefault(c => c.Id == id) is { } c ? Cm2(c.Required) : "0,00";
            return (m.Id, [m.Id.ToString(PtBr), $"{Cm(d.Width)} × {Cm(d.Height)}",
                N(d.Envelope.Max(p => p.MPositive)), Need("AS_INFERIOR"), Cm2(d.Bottom.Area * 1e4), d.Bottom.ToString(),
                N(-d.Envelope.Min(p => p.MNegative)), Need("AS_SUPERIOR"), Cm2((d.Top?.Area ?? 0) * 1e4), d.Top?.ToString() ?? "—",
                N(d.Envelope.Max(p => p.V)), Stirrups(d.Stirrups)]);
        }).ToList();
        // Por prumada, de baixo para cima, como na tela.
        var columns = ConcreteMemberDesigner.ConcreteStacks(model).SelectMany(s => s).AsParallel().AsOrdered().Select(model.GetMember).Select(m =>
        {
            var levels = $"{N(Math.Min(m.Start.Z, m.End.Z))} a {N(Math.Max(m.Start.Z, m.End.Z))}";
            if (ConcreteMemberDesigner.SavedColumnDetail(model, m.Id, forces) is not { } d)
                return (m.Id, (IReadOnlyList<string>)[m.Id.ToString(PtBr), levels, m.Section.Name, "—", "—", "—", "—", "—", "—"]);
            var worst = ConcreteMemberDesigner.InteractionOf(model, m.Id, d, worstOnly: true)?.Points.FirstOrDefault();
            return (m.Id, [m.Id.ToString(PtBr), levels, d.Circle ? $"Ø {Cm(d.Width)}" : $"{Cm(d.Width)} × {Cm(d.Height)}",
                worst is null ? "—" : N(worst.Nd), worst is null || double.IsNaN(worst.My) ? "—" : $"{N(worst.My)} / {N(worst.Mz)}",
                Cm2(d.RequiredArea * 1e4), Cm2(d.Bars.Area * 1e4), d.Bars.ToString(), Stirrups(d.Stirrups)]);
        }).ToList();
        if (beams.Count + columns.Count == 0)
            return null;

        var tables = new List<MemorialTable>();
        if (beams.Count > 0)
            tables.Add(Table("Vigas: momentos e cortante de cálculo, As calculada e As adotada",
                ["Viga", "b × h (cm)", "Md+ (kN·m)", "As inf. calc. (cm²)", "As inf. adot. (cm²)", "Barras inf.", "Md− (kN·m)", "As sup. calc. (cm²)", "As sup. adot. (cm²)", "Barras sup.", "Vd (kN)", "Estribos (cm)", "Situação"], beams));
        if (columns.Count > 0)
            tables.Add(Table("Pilares: esforços de cálculo que governam, As calculada e As adotada, lance a lance",
                ["Pilar", "Cotas (m)", "Seção (cm)", "Nd (kN)", "Md,y / Md,z (kN·m)", "As calc. (cm²)", "As adot. (cm²)", "Barras", "Estribos (cm)", "Situação"], columns));
        return new MemorialChapter("Armadura das vigas e dos pilares",
            ["Uma linha por barra do modelo, com o número dela. Vigas: maiores valores da envoltória do ELU no vão; a As calculada já traz a mínima (17.3.5.2), a de compressão e a parte da torção. Pilares: combinação de maior aproveitamento contra a envoltória resistente, com os efeitos de 2ª ordem, e compressão positiva. A armadura é a gravada no arquivo ou, sem ela, a do detalhamento automático. A situação conta todas as verificações da peça, e não só a da armadura."],
            tables)
        {
            Norms = [new NormReference("ABNT NBR 6118", "2023", "17.2.2, 17.2.5 e 17.3.5")],
        };
    }
}
