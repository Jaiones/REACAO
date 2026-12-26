using Reacao.Catalogs;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;

namespace Reacao.Editor.Assistant;

public static partial class AssistantReports
{
    /// <summary>
    /// "Por que esta barra não passa e como faço passar?": a verificação da barra com a trilha (a de
    /// <see cref="Checks"/>) e os perfis da mesma família do catálogo que atendem, os mais leves primeiro. Cada opção é
    /// conferida duas vezes: primeiro com os esforços de agora, como a troca de perfil da tela, e depois com o cálculo
    /// refeito com o perfil novo (a rigidez muda os esforços). Traz a massa a mais da barra e a operação pronta para
    /// propor. Só aço com família no catálogo; a IA repete os números, nunca os estima.
    /// </summary>
    /// <summary>Teto de cálculos refeitos por pedido: cada um é a análise inteira do modelo.</summary>
    private const int MaxRecalculations = 8;

    public static HowToPassReport HowToPass(ModelDocument document, string source, int barra, int opcoes = 3)
    {
        using var profileScope = ProfileScope.For(document);
        var why = Checks(document, source, barra, 1);
        var row = why.Barras.FirstOrDefault();
        if (row is null)
            return new HowToPassReport(source, null, [], why.Aviso ?? "A barra não foi verificada: veja as mensagens.");
        var member = document.Members[barra];
        if (ConcreteMemberDesigner.IsConcrete(member.Material) || member.Material.Kind == Core.Model.MaterialKind.Timber)
            return new HowToPassReport(source, row, [], "Opções recalculadas só para barras de aço com família no catálogo. No concreto, mude a seção ou a armadura (proposta armadura) e confira de novo com reacao_verificacoes.");
        if (member.Section.Profile is { Arrangement: not null })
            return new HowToPassReport(source, row, [], "Seção composta: troque o perfil da disposição pela tela (Troca de perfil) ou proponha outra composta.");
        if (ProfileFamilies.Of(member.Section) is not { } family)
            return new HowToPassReport(source, row, [], $"A seção {member.Section.Name} não tem família no catálogo: não há perfis para comparar.");

        var result = Analyze(document);
        var forces = new ResultDesignForces(result);
        var length = Math.Sqrt(Math.Pow(member.End.X - member.Start.X, 2) + Math.Pow(member.End.Y - member.Start.Y, 2) + Math.Pow(member.End.Z - member.Start.Z, 2));
        var currentMass = family.Current.MassPerMeter;

        MemberCheckResult Check(ModelDocument doc, ResultDesignForces f) =>
            Design(ModelBridge.ToModel(doc), f, [barra]).Results.Single();

        // Triagem com os esforços de agora, como a tela; as que atendem vão, da mais leve para a mais pesada, ao cálculo
        // refeito, que decide: o perfil mais rígido puxa mais esforço num pórtico hiperestático.
        static double R(double v, int d = 3) => Math.Round(v, d);
        var options = new List<PassOption>();
        var dropped = 0;
        foreach (var p in family.Profiles.Where(p => p != family.Current).OrderBy(p => p.MassPerMeter))
        {
            if (options.Count >= Math.Max(1, opcoes) || dropped + options.Count >= MaxRecalculations)
                break;
            var doc = PropertyEdits.SetMembers([barra], new MemberChanges { Section = p.ToCoreSection(family.Axis) }).Apply(document);
            if (Check(doc, forces).Status != CheckStatus.Ok)
                continue;
            var r = Check(doc, new ResultDesignForces(AnalysisRunner.Run(doc, version: 0, Cancel.Value)));
            if (r.Status != CheckStatus.Ok)
            {
                dropped++;
                continue;
            }

            options.Add(new PassOption(p.Designation, R(p.MassPerMeter, 1), R((p.MassPerMeter - currentMass) * length, 1),
                r.Checks.Count == 0 ? null : R(r.Utilization), Situation(r), r.Governing?.Title,
                $$"""{"tipo":"trocar_secao","barras":[{{barra}}],"secao":"{{p.Designation}}"}"""));
        }

        var note = options.Count == 0
            ? "Nenhum perfil da família atende: mude a família, o travamento (critérios) ou a estrutura."
            : dropped > 0 ? $"{dropped} perfil(is) mais leve(s) atendia(m) com os esforços de agora e deixou(aram) de atender com o cálculo refeito: o perfil mais rígido puxa mais esforço." : null;
        return new HowToPassReport(source, row, options, note) { MassaAtualPorMetro = R(currentMass, 1), Comprimento = R(length) };
    }
}

/// <summary>Barra que não passa: a verificação de agora (com a trilha) e as opções da família recalculadas.</summary>
public sealed record HowToPassReport(string Arquivo, MemberCheckInfo? Agora, IReadOnlyList<PassOption> Opcoes, string? Aviso)
{
    public double? MassaAtualPorMetro { get; init; }

    public double? Comprimento { get; init; }
}

/// <summary>Uma opção: perfil, kg/m, kg a mais na barra, aproveitamento e situação pelo cálculo refeito e a operação pronta.</summary>
public sealed record PassOption(string Perfil, double MassaPorMetro, double MassaAMais, double? Aproveitamento, string Situacao, string? Governa, string Proposta);
