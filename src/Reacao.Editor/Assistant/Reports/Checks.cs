using System.Runtime.CompilerServices;
using Reacao.Codes.Concrete;
using Reacao.Connections.Design;
using Reacao.Codes.Design;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Verificações por barra para o assistente (roteiro 4.1d): o solver calcula o modelo, e a fachada de normas
/// (<see cref="SteelMemberDesigner"/>, roteiro 4.1a; madeira pelo TimberMemberDesigner, ADR 0202) verifica cada barra com os mesmos esforços da aba de verificações
/// (<see cref="ResultDesignForces"/>). Só leitura: a IA lê o aproveitamento e a trilha, nunca os produz.
/// </summary>
public static partial class AssistantReports
{
    /// <param name="limite">Quantas barras listar, das mais solicitadas para as menos; as demais entram só na contagem do
    /// <see cref="ChecksSummary"/>. Num prédio de mil barras a lista inteira passa de 600 kB, grande demais para a conversa.</param>
    /// <param name="funcao">Só as barras desta função (pilar, viga, diagonal, terca, tirante); a genérica vertical conta como
    /// pilar e a genérica horizontal como viga, porque os geradores nem sempre gravam a função.</param>
    public static ChecksReport Checks(ModelDocument document, string source, int? barra = null, int limite = 40, string? funcao = null)
    {
        using var profileScope = Catalog.ProfileScope.For(document);
        var result = Analyze(document);
        if (result.Model is null)
            return new ChecksReport(source, [], Messages(result), "O modelo não foi calculado: veja as mensagens.");
        // Barras do documento: a barra dividida no cálculo é verificada inteira (os esforços são lidos pelo número dela).
        var model = ModelOf(document);
        if (barra is { } id && model.Members.All(m => m.Id != id))
            throw new ProposalException($"A barra {id} não existe no modelo.");

        var forces = new ResultDesignForces(result);
        if (!forces.Combinations.Any(c => c.Ultimate))
            return new ChecksReport(source, [], Messages(result), NoUltimate(document, result));

        var (results, codes) = Design(model, forces, barra is { } one ? [one] : RoleFilter(model, funcao));
        var members = model.Members.ToDictionary(m => m.Id);
        var rows = results.OrderByDescending(r => r.Status == CheckStatus.NotChecked ? -1 : r.Utilization)
            .Select(r => Row(r, members[r.MemberId].Section.Name, detailed: barra is not null, codes.GetValueOrDefault(r.MemberId)))
            .ToList();
        var summary = new ChecksSummary(rows.Count, rows.Count(r => r.Situacao == "atende"), rows.Count(r => r.Situacao == "não atende"),
            rows.Count(r => r.Situacao == "não verificada"), Math.Max(0, rows.Count - Math.Max(1, limite)),
            rows.Count(r => r.Situacao == AtendeComPendencia));
        return new ChecksReport(source, rows.Take(Math.Max(1, limite)).ToList(), Messages(result), Resumo: summary,
            Fora: [.. DesignCoverage.Outside(model), .. TubeJointPendencies(model, forces)]);
    }

    /// <summary>
    /// Nós soldados de tubo que não fecham, com a regra da janela de verificações (MemberChecksViewModel): os nós em vários
    /// planos fora das tabelas da EN 1993-1-8 ficam pendentes (#1331) e os demais reprovam ou saem do domínio. As barras
    /// podem atender e o nó não montar: sem esta linha o assistente diria que a treliça de tubos atende.
    /// </summary>
    internal static List<string> TubeJointPendencies(Core.Model.StructuralModel model, ResultDesignForces forces)
    {
        if (model.Members.Count(m => !ConcreteMemberDesigner.IsConcrete(m.Material) && Catalog.ProfileFamilies.Of(m.Section)?.Current.Shape
                is Catalogs.Profiles.ProfileShape.CircularTube or Catalogs.Profiles.ProfileShape.RectangularTube) < 2)
            return [];
        static string Nodes(List<int> n) => string.Join(", ", n.Take(12)) + (n.Count > 12 ? "…" : "");
        var open = TubeJoints.Check(model, forces, remedies: false).Where(j => j.Utilization > 1).ToList();
        var planes = open.Where(j => j.Trail.All().Any(x => x.Id == BracingDesign.MultiplanarId)).Select(j => j.Node).Distinct().Order().ToList();
        var fails = open.Select(j => j.Node).Distinct().Except(planes).Order().ToList();
        var lines = new List<string>();
        if (planes.Count > 0)
            lines.Add($"{planes.Count} nó(s) de tubo em vários planos fora das tabelas 7.9/7.20 da EN 1993-1-8 ficam pendentes, não verificados (nós {Nodes(planes)}): nunca diga que atendem; na tela: Análise > Ligações.");
        if (fails.Count > 0)
            lines.Add($"{fails.Count} nó(s) soldado(s) de tubo não fecham (reprovam ou ficam fora do domínio da verificação): nós {Nodes(fails)}; na tela: Análise > Ligações.");
        return lines;
    }

    private static List<int>? RoleFilter(Core.Model.StructuralModel model, string? funcao)
    {
        if (string.IsNullOrWhiteSpace(funcao))
            return null;
        var want = MemberFilter.RoleOf(funcao) ?? throw new ProposalException($"Função \"{funcao}\" desconhecida: use pilar, viga, diagonal, terca ou tirante.");
        return model.Members.Where(m => MemberFilter.HasRole(model, m, want)).Select(m => m.Id).ToList();
    }

    /// <summary>
    /// Por que não há combinação última nos resultados: o modelo não tem (falta gerar) ou tem e elas não calcularam
    /// (mecanismo, barra solta, apoio faltando: as mensagens dizem onde).
    /// </summary>
    /// <summary>
    /// Por que não há verificação. Quando a geração da NBR 8681 passou do limite, o cálculo traz a mensagem
    /// <see cref="CombinationsMissingCode"/> (a mesma regra da tela e do memorial): vale o texto dela, dizendo que nada foi
    /// verificado, nunca que atende.
    /// </summary>
    // shortcut: o código do AnalysisRunner (Interface B, COMBINACOES_NAO_GERADAS) escrito aqui; trocar pela constante quando ela entrar no main.
    internal const string CombinationsMissingCode = "COMBINACOES_NAO_GERADAS";

    internal static string NoUltimate(ModelDocument document, ResultSet? result = null) =>
        result?.Messages.FirstOrDefault(m => m.Code == CombinationsMissingCode) is { } missing
            ? $"Nada foi verificado: {missing.Text}"
            : document.Combinations.Any(c => c.Kind is Core.Model.CombinationKind.UltimateNormal or Core.Model.CombinationKind.UltimateSpecial
            or Core.Model.CombinationKind.UltimateExceptional || (c.Kind == Core.Model.CombinationKind.User && !c.Name.StartsWith("ELS", StringComparison.OrdinalIgnoreCase)))
            ? "As combinações últimas do modelo não calcularam: veja as mensagens (mecanismo, barra solta ou apoio faltando)."
            : "O modelo não tem combinação última: proponha gerar_combinacoes (NBR 8681, pela natureza dos casos) ou crie as combinações na tela.";

    /// <summary>
    /// Cada barra pela norma do material, como o memorial da tela: aço pela fachada (NBR 8800 ou NBR 14762), concreto
    /// pela NBR 6118 e madeira pela NBR 7190 (ADR 0202). Devolve também o nome da norma das barras que não são de aço.
    /// </summary>
    internal static (List<MemberCheckResult> Results, Dictionary<int, string> Codes) Design(
        Core.Model.StructuralModel model, ResultDesignForces forces, IReadOnlyCollection<int>? ids)
    {
        // Verificações, revisão e origem do esforço leem em seguida o mesmo cálculo: a verificação de todas as barras fica
        // guardada enquanto modelo e cálculo forem os mesmos objetos (no galpão da v1.0 eram 23 s a cada leitura).
        (List<MemberCheckResult> Results, Dictionary<int, string> Codes) all;
        lock (LastDesign)
        {
            if (!LastDesign.TryGetValue(forces.Set, out var last) || !ReferenceEquals(last.Item1, model))
            {
                if (ids is not null)
                    return DesignNow(model, forces, ids);
                last = Tuple.Create(model, DesignNow(model, forces, null));
                LastDesign.Clear();
                LastDesign.Add(forces.Set, last);
            }

            all = last.Item2;
        }

        return ids is null
            ? ([.. all.Results], new Dictionary<int, string>(all.Codes))
            : ([.. all.Results.Where(r => ids.Contains(r.MemberId))], all.Codes.Where(c => ids.Contains(c.Key)).ToDictionary());
    }

    private static readonly ConditionalWeakTable<ResultSet, Tuple<Core.Model.StructuralModel, (List<MemberCheckResult> Results, Dictionary<int, string> Codes)>> LastDesign = [];

    private static (List<MemberCheckResult> Results, Dictionary<int, string> Codes) DesignNow(
        Core.Model.StructuralModel model, ResultDesignForces forces, IReadOnlyCollection<int>? ids)
    {
        var chosen = model.Members.Where(m => ids is null || ids.Contains(m.Id)).ToList();
        var concrete = chosen.Where(m => ConcreteMemberDesigner.IsConcrete(m.Material)).Select(m => m.Id).ToList();
        var timber = chosen.Where(m => m.Material.Kind == Core.Model.MaterialKind.Timber).Select(m => m.Id).ToList();
        var steel = chosen.Select(m => m.Id).Except(concrete).Except(timber).ToList();
        var results = new List<MemberCheckResult>();
        var codes = new Dictionary<int, string>();
        if (steel.Count > 0)
            results.AddRange(new SteelMemberDesigner(new ConnectionNetSections(model)).Check(model, forces, steel));
        if (concrete.Count > 0)
        {
            // Espaçamento livre (18.3.2.2) como pendência da viga, como no memorial.
            results.AddRange(ConcreteMemberDesigner.WithDetailing(new ConcreteMemberDesigner().Check(model, forces, concrete), model, forces, ConcreteMemberDesigner.SpacingIssues(model, forces)));
            concrete.ForEach(id => codes[id] = "NBR 6118");
        }

        if (timber.Count > 0)
        {
            results.AddRange(new Reacao.Codes.Timber.TimberMemberDesigner().Check(model, forces, timber));
            timber.ForEach(id => codes[id] = "NBR 7190");
        }

        return (results, codes);
    }

    /// <summary>Situação de barra ou fundação, com a regra da tela e do memorial: sem verificação ou com nota de erro é "não verificada", nunca "atende".</summary>
    internal static string Situation(MemberCheckResult r) => r.Status switch
    {
        CheckStatus.Ok when r.Pending().Count > 0 => AtendeComPendencia, // PendingChecks
        CheckStatus.Ok => "atende",
        CheckStatus.Fails => "não atende",
        _ => "não verificada",
    };

    private static MemberCheckInfo Row(MemberCheckResult r, string section, bool detailed, string? code) => new(
        r.MemberId,
        section,
        r.Code is { } c ? CodeName(c) : r.Checks.Count > 0 ? code : null,
        r.Checks.Count == 0 ? null : r.Utilization,
        Situation(r),
        r.Governing is { } g ? Check(g, trail: false) : null,
        r.Checks.Count == 0 && r.Notes.Count == 0
            ? ["Sem esforço nas combinações últimas: nada a verificar (por exemplo, barra só de tração desligada na compressão)."]
            : r.Notes.Select(n => n.Reference is null ? n.Message : $"{n.Message} ({n.Reference})").ToList(),
        detailed ? r.Checks.Select(c => Check(c, trail: true)).ToList() : null);

    /// <summary>Atende no que foi verificado, mas uma parte da verificação ficou por fazer: a nota da barra diz qual.</summary>
    internal const string AtendeComPendencia = "atende com pendência";

    private static CheckInfo Check(MemberCheck c, bool trail) =>
        new(c.Title, c.Reference.ToString(), c.Combination, c.X, c.Utilization, trail ? c.Trail.ToText(1) : null);

    private static string CodeName(SteelDesignCode code) => code switch
    {
        SteelDesignCode.Nbr8800 => "NBR 8800",
        _ => "NBR 14762",
    };
}


/// <summary>Verificações das barras: de que arquivo vieram, uma linha por barra e as mensagens do cálculo.</summary>
/// <param name="Fora">O que o modelo tem e estas verificações não cobrem (lajes, paredes, fundações, ligações).</param>
public sealed record ChecksReport(string Arquivo, IReadOnlyList<MemberCheckInfo> Barras, IReadOnlyList<MessageInfo> Mensagens,
    string? Aviso = null, ChecksSummary? Resumo = null, IReadOnlyList<string>? Fora = null);

/// <summary>
/// Contagem de todas as barras verificadas; <c>Omitidas</c> são as que ficaram fora da lista pelo limite. <c>Atendem</c>
/// não conta as que atendem com pendência (<c>ComPendencia</c>).
/// </summary>
public sealed record ChecksSummary(int Barras, int Atendem, int NaoAtendem, int NaoVerificadas, int Omitidas, int ComPendencia = 0);

/// <summary>
/// Uma barra: norma, maior aproveitamento (nulo quando não verificada), situação (atende, atende com pendência, não atende
/// ou não verificada), verificação que governa, notas da norma
/// e, quando se pede uma barra, todas as verificações.
/// </summary>
public sealed record MemberCheckInfo(int No, string Secao, string? Norma, double? Aproveitamento, string Situacao, CheckInfo? Governa,
    IReadOnlyList<string> Notas, IReadOnlyList<CheckInfo>? Verificacoes = null);

/// <summary>Uma verificação: título, item da norma, combinação, seção (m do nó inicial), aproveitamento e a trilha.</summary>
public sealed record CheckInfo(string Titulo, string Item, string Combinacao, double X, double Aproveitamento, string? Trilha = null);
