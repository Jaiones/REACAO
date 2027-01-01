using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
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
        // Já passa: refazer o cálculo com outras seções (cada uma é a análise inteira) não responde nada. A pendência não some
        // trocando a seção: ela pede o que a nota diz.
        if (row.Situacao == "atende")
            return new HowToPassReport(source, row, [], $"A barra {barra} já atende (aproveitamento {row.Aproveitamento:0.###}): não há o que trocar. Repita a verificação que governa.");
        if (row.Situacao == AtendeComPendencia)
            return new HowToPassReport(source, row, [], $"A barra {barra} atende no que foi verificado, com pendência: trocar a seção não tira a pendência. Leia as notas ao usuário; elas dizem o que falta conferir ou gravar.");
        var member = document.Members[barra];
        if (ConcreteMemberDesigner.IsConcrete(member.Material)
            && System.Text.RegularExpressions.Regex.Match(member.Section.Name, @"^Ret (\d+)x(\d+)$") is { Success: true } ret)
            return ConcreteToPass(document, source, row, barra, int.Parse(ret.Groups[1].Value), int.Parse(ret.Groups[2].Value), opcoes);
        if (ConcreteMemberDesigner.IsConcrete(member.Material) || member.Material.Kind == Core.Model.MaterialKind.Timber)
            return new HowToPassReport(source, row, [], "Opções recalculadas só para barras de aço com família no catálogo e de concreto retangulares (Ret b x h). Nas outras, mude a seção ou a armadura (proposta armadura) e confira de novo com reacao_verificacoes.");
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

public static partial class AssistantReports
{
    /// <summary>
    /// Concreto retangular: a mesma largura com a altura subindo de 5 em 5 cm (até 40 cm a mais), cada uma conferida com o
    /// cálculo refeito, da mais baixa para a mais alta. Na viga a largura fica (segue a parede); no pilar cresce também a
    /// largura, um lado por vez, do menor acréscimo de área para o maior.
    /// A massa é a do concreto da barra (peso específico do material).
    /// </summary>
    /// <summary>Pilar pela função ou, sem ela, em pé.</summary>
    internal static bool IsColumn(Core.Model.Member member) => member.Design?.Role == Core.Model.MemberRole.Column
        || (member.Design?.Role is null or Core.Model.MemberRole.Generic && Math.Abs(member.End.Z - member.Start.Z) > 0.9 * Math.Sqrt(Math.Pow(member.End.X - member.Start.X, 2)
            + Math.Pow(member.End.Y - member.Start.Y, 2) + Math.Pow(member.End.Z - member.Start.Z, 2)));

    /// <summary>
    /// Seções retangulares a tentar, da menor área para a maior: a altura sobe de 5 em 5 cm até 40 cm a mais; no pilar
    /// cresce também a largura, um lado por vez.
    /// </summary>
    internal static IEnumerable<(int B, int H)> ConcreteSizes(Core.Model.Member member, int b, int h) =>
        Enumerable.Range(1, 8).Select(k => (b, h: h + 5 * k))
            .Concat(IsColumn(member) ? Enumerable.Range(1, 8).Select(k => (b: b + 5 * k, h)) : [])
            .OrderBy(x => x.b * x.h).ThenBy(x => x.b);

    private static HowToPassReport ConcreteToPass(ModelDocument document, string source, MemberCheckInfo row, int barra, int b, int h, int opcoes)
    {
        var member = document.Members[barra];
        var length = Math.Sqrt(Math.Pow(member.End.X - member.Start.X, 2) + Math.Pow(member.End.Y - member.Start.Y, 2) + Math.Pow(member.End.Z - member.Start.Z, 2));
        double Kg(double area) => area * member.Material.UnitWeight / 9.80665 * 1000;
        static double R(double v, int d = 3) => Math.Round(v, d);
        var current = Kg(member.Section.Area);
        var forces = new ResultDesignForces(Analyze(document));
        var options = new List<PassOption>();
        var tried = 0;
        var column = IsColumn(member);
        foreach (var (width, depth) in ConcreteSizes(member, b, h))
        {
            if (options.Count >= Math.Max(1, opcoes) || tried >= MaxRecalculations)
                break;
            var name = $"Ret {width}x{depth}";
            if (!ConcreteSections.TryParse(name, out var profile) || profile is null)
                continue;
            var doc = PropertyEdits.SetMembers([barra], new MemberChanges { Section = profile.ToCoreSection() }).Apply(document);
            // triagem com os esforços de agora, como no aço: só o que passa vai ao cálculo refeito
            if (Design(ModelBridge.ToModel(doc), forces, [barra]).Results.Single().Status != CheckStatus.Ok)
                continue;
            tried++;
            var r = Design(ModelBridge.ToModel(doc), new ResultDesignForces(AnalysisRunner.Run(doc, version: 0, Cancel.Value)), [barra]).Results.Single();
            if (r.Status != CheckStatus.Ok)
                continue;
            var kg = Kg(profile.ToCoreSection().Area);
            options.Add(new PassOption(name, R(kg, 1), R((kg - current) * length, 1), r.Checks.Count == 0 ? null : R(r.Utilization), Situation(r), r.Governing?.Title,
                $$"""{"tipo":"trocar_secao","barras":[{{barra}}],"secao":"{{name}}"}"""));
        }

        var note = options.Count == 0
            ? column
                ? $"Nenhum pilar até {b + 40} x {h} ou {b} x {h + 40} cm atende: pergunte ao usuário por outra seção, armadura ou mudança na estrutura."
                : $"Nenhuma altura até {h + 40} cm com largura {b} cm atende: pergunte ao usuário por outra largura, armadura ou mudança na estrutura."
            : column
                ? "Concreto, pilar: cresce um lado por vez, do menor acréscimo de área; confira com o usuário qual lado a arquitetura deixa crescer. A armadura é a automática da verificação."
                : "Concreto: a largura fica a de agora; só a altura sobe. A armadura é a automática da verificação.";
        return new HowToPassReport(source, row, options, note) { MassaAtualPorMetro = R(current, 1), Comprimento = R(length) };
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
