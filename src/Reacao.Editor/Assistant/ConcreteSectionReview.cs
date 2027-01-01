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
public sealed record SectionReviewRow(int Member, bool Column, string Before, string After, double UtilizationBefore, double? UtilizationAfter,
    string? GoverningBefore, string? GoverningAfter, bool Ok, Core.Model.Section Section);

/// <summary>Resultado da conferência: as peças, quantas análises, as reprovadas antes e depois (com as trocas todas).</summary>
public sealed record SectionReviewResult(IReadOnlyList<SectionReviewRow> Rows, int Analyses, int FailingBefore, int FailingAfter);

/// <summary>
/// Rodada opcional depois de aprovar a proposta pela arquitetura: calcula, verifica as barras de concreto retangulares e,
/// nas que reprovam, sugere a menor seção das opções do "como faço passar" (<see cref="AssistantReports.ConcreteSizes"/>) que
/// atende com os esforços do cálculo; aplica as trocas juntas, calcula e verifica de novo (a rigidez muda os esforços) e repete
/// nas que ainda reprovam, até <see cref="MaxRounds"/>. A verificação é a mesma do memorial (NBR 6118). Nada entra no
/// documento: a troca volta para o usuário aceitar num passo de desfazer.
/// shortcut: só Ret b x h e só a seção (armadura, pendências de ancoragem por largura de viga e o que a seção não resolve
/// ficam como estão, com a situação na linha); sobe quando pedirem troca de armadura ou da viga vizinha.
/// </summary>
public static class ConcreteSectionReview
{
    /// <summary>Voltas de calcular, verificar e trocar.</summary>
    public const int MaxRounds = 3;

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
        for (var round = 0; round < MaxRounds; round++)
        {
            var failing = last.Values.Where(r => r.Status == CheckStatus.Fails).Select(r => r.MemberId).ToList();
            var changed = false;
            for (var k = 0; k < failing.Count; k++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report($"seção {k + 1} de {failing.Count}, volta {round + 1}");
                var member = current.Members[failing[k]];
                var m = Ret.Match(member.Section.Name);
                foreach (var (b, h) in AssistantReports.ConcreteSizes(member, int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)))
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

        var rows = ids.Where(id => before[id].Status == CheckStatus.Fails || current.Members[id].Section.Name != document.Members[id].Section.Name)
            .Select(id =>
            {
                var (was, now) = (before[id], last[id]);
                var member = current.Members[id];
                return new SectionReviewRow(id, AssistantReports.IsColumn(member), document.Members[id].Section.Name, member.Section.Name,
                    Math.Round(was.Utilization, 2), now.Checks.Count == 0 ? null : Math.Round(now.Utilization, 2), was.Governing?.Id, now.Governing?.Id,
                    now.Status == CheckStatus.Ok, member.Section);
            }).ToList();
        return new(rows, analyses, before.Values.Count(r => r.Status == CheckStatus.Fails), last.Values.Count(r => r.Status == CheckStatus.Fails));
    }

    /// <summary>As trocas escolhidas num passo de desfazer; nulo sem nenhuma.</summary>
    public static EditCommand? Accept(IReadOnlyCollection<SectionReviewRow> rows) =>
        rows.Where(r => r.Before != r.After).ToList() is { Count: > 0 } chosen
            ? new("edit.reviewSections", d =>
            {
                foreach (var r in chosen)
                    d = PropertyEdits.SetMembers([r.Member], new MemberChanges { Section = r.Section }).Apply(d);
                return d;
            }, chosen.Count)
            : null;
}
