using System.Text.RegularExpressions;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;

namespace Reacao.Editor.Assistant;

/// <summary>Uma peça da conferência: a seção de agora, a sugerida e o aproveitamento antes e depois.</summary>
/// <param name="Section">Seção sugerida (a de agora quando nenhuma atende).</param>
/// <param name="Torsion">Fração da rigidez à torção sugerida (torção de compatibilidade desprezada); nulo = como está.</param>
/// <param name="Equilibrium">A torção que reprova é de equilíbrio: não pode ser desprezada.</param>
public sealed record SectionReviewRow(int Member, bool Column, string Before, string After, double UtilizationBefore, double? UtilizationAfter,
    string? GoverningBefore, string? GoverningAfter, bool Ok, Core.Model.Section Section, double? Torsion = null, bool Equilibrium = false);

/// <summary>Resultado da conferência: as peças, quantas análises, as reprovadas antes e depois (com as trocas todas).</summary>
public sealed record SectionReviewResult(IReadOnlyList<SectionReviewRow> Rows, int Analyses, int FailingBefore, int FailingAfter);

/// <summary>
/// Rodada opcional depois de aprovar a proposta pela arquitetura: calcula, verifica as barras de concreto retangulares e,
/// nas que reprovam, sugere a saída mais construtiva que atende com os esforços do cálculo; aplica as trocas juntas, calcula e
/// verifica de novo (a rigidez muda os esforços) e repete nas que ainda reprovam, até <see cref="MaxRounds"/>. A verificação é
/// a mesma do memorial (NBR 6118). Nada entra no documento: a troca volta para o usuário aceitar num passo de desfazer.
/// <list type="bullet">
/// <item>Viga que reprova à torção: antes de crescer, a torção é testada com a rigidez da viga a <see cref="NeglectedTorsion"/>
/// (NBR 6118:2023, 17.5.1.2, torção de compatibilidade desprezada, com os outros esforços calculados sem ela). Se a torção
/// cai (é de compatibilidade: a viga gira junto com o que apoia nela), a viga passa e VSd ≤ 0,7·VRd2, a saída é essa. Se a
/// torção continua (de equilíbrio: balanço pendurado nela), não pode ser desprezada e a reprovação fica, dita assim.</item>
/// <item>Seções: as do "como faço passar" (<see cref="AssistantReports.ConcreteSizes"/>); na viga também mais larga (até
/// 15 cm a mais), da menor área para a maior e, na mesma área, a mais larga; altura até <see cref="MaxDepthRatio"/> vezes a
/// largura e <see cref="MaxDepth"/>. Acima disso não sugere: a linha diz que nada razoável resolve.</item>
/// </list>
/// shortcut: a condição VSd ≤ 0,7·VRd2 vale na norma para trecho de até 2h; aqui em toda a viga, a favor da segurança. Só a
/// seção e a torção (armadura e vizinhas ficam como estão).
/// </summary>
public static class ConcreteSectionReview
{
    /// <summary>Voltas de calcular, verificar e trocar.</summary>
    public const int MaxRounds = 3;

    /// <summary>Fração da rigidez à torção da viga com a torção de compatibilidade desprezada (não zero: o nó ainda fecha).</summary>
    public const double NeglectedTorsion = 0.01;

    /// <summary>Altura sugerida até este múltiplo da largura (viga).</summary>
    public const double MaxDepthRatio = 5;

    /// <summary>Altura sugerida até esta (m).</summary>
    public const double MaxDepth = 1.0;

    private static readonly Regex Ret = new(@"^Ret (\d+)x(\d+)$", RegexOptions.CultureInvariant);

    public static SectionReviewResult Run(ModelDocument document, Func<ModelDocument, ResultDesignForces>? analyze = null,
        IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        using var profileScope = ProfileScope.For(document);
        var analyses = 0;
        ResultDesignForces Analyze(ModelDocument d)
        {
            cancellationToken.ThrowIfCancellationRequested();
            analyses++;
            progress?.Report($"cálculo {analyses}");
            return analyze?.Invoke(d) ?? new ResultDesignForces(AnalysisRunner.Run(d, version: 0, cancellationToken));
        }

        var ids = document.Members.Values.Where(m => ConcreteMemberDesigner.IsConcrete(m.Material) && Ret.IsMatch(m.Section.Name)).Select(m => m.Id).ToList();
        if (ids.Count == 0)
            return new([], 0, 0, 0);
        List<MemberCheckResult> Verify(ModelDocument d, ResultDesignForces f, IReadOnlyCollection<int> which) =>
            AssistantReports.Design(ModelBridge.ToModel(d), f, which).Results;

        var current = document;
        var forces = Analyze(current);
        var before = Verify(current, forces, ids).ToDictionary(r => r.MemberId);
        var last = before;
        var equilibrium = new HashSet<int>();
        for (var round = 0; round < MaxRounds; round++)
        {
            var failing = last.Values.Where(r => r.Status == CheckStatus.Fails).Select(r => r.MemberId).ToList();
            var changed = false;

            // torção: compatibilidade (desprezar) ou equilíbrio (fica), numa análise só com todas as vigas em teste
            var twisted = failing.Where(id => !AssistantReports.IsColumn(current.Members[id]) && !equilibrium.Contains(id)
                && (current.Members[id].Modifiers?.Torsion ?? 1) > NeglectedTorsion && Fails(last[id], "TORCAO")).ToList();
            if (twisted.Count > 0)
            {
                progress?.Report($"torção de {twisted.Count} viga(s), volta {round + 1}");
                var trial = WithTorsion(current, twisted, NeglectedTorsion);
                var trialForces = Analyze(trial);
                var accepted = new List<int>();
                if (trialForces.Set.HasResults)
                    foreach (var r in Verify(trial, trialForces, twisted))
                    {
                        var (was, now) = (Symbol(last[r.MemberId], "TORCAO", "TSd"), Symbol(r, "TORCAO", "TSd") ?? 0);
                        if (was is { } t0 && now > 0.5 * t0)
                            equilibrium.Add(r.MemberId); // a torção não caiu com a rigidez: é de equilíbrio
                        else if (r.Status == CheckStatus.Ok && Symbol(r, "CORTANTE", "VSd") is { } vsd && Symbol(r, "CORTANTE", "VRd2") is { } vrd2 && vsd <= 0.7 * vrd2)
                            accepted.Add(r.MemberId);
                    }
                else
                    equilibrium.UnionWith(twisted); // sem a rigidez à torção o modelo não fecha: ela é necessária ao equilíbrio

                if (accepted.Count > 0)
                {
                    current = WithTorsion(current, accepted, NeglectedTorsion);
                    forces = accepted.Count == twisted.Count ? trialForces : Analyze(current);
                    changed = true;
                    failing = [.. failing.Except(accepted)];
                }
            }

            for (var k = 0; k < failing.Count; k++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report($"seção {k + 1} de {failing.Count}, volta {round + 1}");
                var member = current.Members[failing[k]];
                var m = Ret.Match(member.Section.Name);
                foreach (var (b, h) in Sizes(member, int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)))
                {
                    if (!ConcreteSections.TryParse($"Ret {b}x{h}", out var profile) || profile is null)
                        continue;
                    var trial = PropertyEdits.SetMembers([member.Id], new MemberChanges { Section = profile.ToCoreSection() }).Apply(current);
                    // triagem com os esforços desta volta, como o "como faço passar": primeiro sem o detalhamento (uns 0,1 s),
                    // depois com ele (refaz o detalhamento do modelo, uns 6 s no Duplex) só na que passou
                    var model = ModelBridge.ToModel(trial);
                    if (new ConcreteMemberDesigner().Check(model, forces, [member.Id], cancellationToken).Single().Status != CheckStatus.Ok
                        || AssistantReports.Design(model, forces, [member.Id]).Results.Single().Status != CheckStatus.Ok)
                        continue;
                    current = trial;
                    changed = true;
                    break;
                }
            }

            if (!changed)
                break;
            forces = Analyze(current);
            last = Verify(current, forces, ids).ToDictionary(r => r.MemberId);
        }

        var rows = ids.Where(id => before[id].Status == CheckStatus.Fails || current.Members[id].Section.Name != document.Members[id].Section.Name
                || Torsion(current, id) != Torsion(document, id))
            .Select(id =>
            {
                var (was, now) = (before[id], last[id]);
                var member = current.Members[id];
                return new SectionReviewRow(id, AssistantReports.IsColumn(member), document.Members[id].Section.Name, member.Section.Name,
                    Math.Round(was.Utilization, 2), now.Checks.Count == 0 ? null : Math.Round(now.Utilization, 2), was.Governing?.Id, now.Governing?.Id,
                    now.Status == CheckStatus.Ok, member.Section, Torsion(current, id) != Torsion(document, id) ? Torsion(current, id) : null,
                    now.Status != CheckStatus.Ok && equilibrium.Contains(id));
            }).ToList();
        return new(rows, analyses, before.Values.Count(r => r.Status == CheckStatus.Fails), last.Values.Count(r => r.Status == CheckStatus.Fails));
    }

    /// <summary>
    /// Seções a tentar: as do "como faço passar" e, na viga, também até 15 cm mais larga; da menor área para a maior e, na
    /// mesma área, a mais larga; viga com altura até <see cref="MaxDepthRatio"/>·b e <see cref="MaxDepth"/>.
    /// </summary>
    internal static IEnumerable<(int B, int H)> Sizes(Core.Model.Member member, int b, int h)
    {
        if (AssistantReports.IsColumn(member))
            return AssistantReports.ConcreteSizes(member, b, h);
        return Enumerable.Range(0, 4).SelectMany(i => Enumerable.Range(0, 9).Select(j => (B: b + 5 * i, H: h + 5 * j)))
            .Where(x => x != (b, h) && x.H <= MaxDepthRatio * x.B + 1e-9 && x.H <= MaxDepth * 100 + 1e-9)
            .OrderBy(x => x.B * x.H).ThenByDescending(x => x.B);
    }

    private static bool Fails(MemberCheckResult r, string id) => r.Checks.Any(c => c.Id == id && !(c.Utilization <= 1 + 1e-9));

    private static double? Symbol(MemberCheckResult r, string check, string name) =>
        r.Checks.FirstOrDefault(c => c.Id == check)?.Trail.Symbols.FirstOrDefault(s => s.Name == name)?.Value is { } v && double.IsFinite(v) ? Math.Abs(v) : null;

    private static double Torsion(ModelDocument d, int id) => d.Members[id].Modifiers?.Torsion ?? 1;

    private static ModelDocument WithTorsion(ModelDocument d, IEnumerable<int> ids, double factor)
    {
        var members = d.Members;
        foreach (var id in ids)
            members = members.SetItem(id, members[id].WithModifiers((members[id].Modifiers ?? new Core.Model.StiffnessModifiers()) with { Torsion = factor }));
        return d with { Members = members };
    }

    /// <summary>As trocas escolhidas num passo de desfazer; nulo sem nenhuma.</summary>
    public static EditCommand? Accept(IReadOnlyCollection<SectionReviewRow> rows) =>
        rows.Where(r => r.Before != r.After || r.Torsion is not null).ToList() is { Count: > 0 } chosen
            ? new("edit.reviewSections", d =>
            {
                foreach (var r in chosen)
                {
                    if (r.Before != r.After)
                        d = PropertyEdits.SetMembers([r.Member], new MemberChanges { Section = r.Section }).Apply(d);
                    if (r.Torsion is { } t)
                        d = WithTorsion(d, [r.Member], t);
                }

                return d;
            }, chosen.Count)
            : null;
}
