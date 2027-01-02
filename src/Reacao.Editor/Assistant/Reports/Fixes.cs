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
    /// <summary>Seções tentadas por grupo: cada uma é uma verificação das barras do grupo com os esforços de agora.</summary>
    private const int MaxFixTries = 16;

    /// <summary>
    /// "Revise esta casa e diga o que corrigir": as barras que não atendem juntas pela causa (a verificação que governa, o item
    /// da norma e a seção de agora) e, em cada grupo, a menor seção que faz todas atenderem com os esforços de agora, com a
    /// operação trocar_secao do grupo inteiro. As operações vão juntas numa proposta, e o cartão deixa aceitar uma por uma.
    /// Quando a mesma verificação reprova em três seções maiores seguidas (como a ancoragem no apoio), o grupo sai sem
    /// troca: a saída é do detalhamento ou da estrutura. Os números são da verificação; a rigidez nova muda os esforços,
    /// por isso a proposta é conferida com reacao_analisar_proposta antes de aprovar.
    /// </summary>
    public static FixesReport Fixes(ModelDocument document, string source, int grupos = 12)
    {
        using var profileScope = ProfileScope.For(document);
        var checks = Checks(document, source, limite: int.MaxValue);
        if (checks.Resumo is not { } summary)
            return new FixesReport(source, [], null, checks.Aviso ?? "Nada foi verificado: veja as mensagens.");
        var failing = checks.Barras.Where(r => r.Situacao == "não atende" && r.Governa is not null).ToList();
        var (footings, footingGroups) = FoundationFixes(document, Math.Max(1, grupos));
        if (failing.Count == 0 && footingGroups == 0)
            return new FixesReport(source, [], null, $"Nenhuma barra reprova ({summary.Atendem} atendem, {summary.ComPendencia} com pendência, {summary.NaoVerificadas} não verificadas)."
                + (summary.ComPendencia + summary.NaoVerificadas > 0 ? " As pendências e as não verificadas não se resolvem trocando a seção: leia as notas em reacao_verificacoes." : ""));

        var forces = new ResultDesignForces(Analyze(document));
        var groups = failing.GroupBy(r => (r.Governa!.Titulo, r.Governa.Item, r.Secao))
            .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Max(r => r.Aproveitamento ?? 0)).ToList();
        var fixes = groups.Take(Math.Max(1, grupos)).AsParallel().AsOrdered().WithCancellation(Cancel.Value)
            .Select(g => FixGroup(document, forces, g.Key.Titulo, g.Key.Item, g.Key.Secao, [.. g])).ToList();
        fixes = [.. fixes.Select(f => f with { Posicoes = [.. f.Barras.Select(id => Where(document.Members[id]))] })];
        fixes.AddRange(footings);
        var operations = fixes.Where(f => f.Proposta is not null).Select(f => f.Proposta!).ToList();
        var outside = groups.Count - Math.Min(groups.Count, Math.Max(1, grupos)) + footingGroups - footings.Count;
        var note = $"{failing.Count} barra(s) reprovam em {groups.Count} grupo(s) por causa e seção"
            + (footingGroups > 0 ? $"; fundações em {footingGroups} grupo(s)." : ".")
            + (outside > 0 ? $" {outside} grupo(s) ficaram fora da lista (GruposFora); peça mais pelo parâmetro grupos." : "")
            + " As trocas foram conferidas com os esforços de agora: antes de aprovar, rode reacao_analisar_proposta com a proposta, porque a seção nova muda a rigidez e os esforços."
            + (summary.ComPendencia + summary.NaoVerificadas > 0 ? $" Fora daqui: {summary.ComPendencia} com pendência e {summary.NaoVerificadas} não verificada(s), que trocar a seção não resolve." : "")
            + " Ligações não entram: reacao_ligacoes.";
        return new FixesReport(source, fixes, operations.Count == 0 ? null : $"[{string.Join(",", operations)}]", note) { GruposFora = outside };
    }

    private static FixInfo FixGroup(ModelDocument document, ResultDesignForces forces, string cause, string item, string section, List<MemberCheckInfo> rows)
    {
        var ids = rows.Select(r => r.No).ToList();
        var worst = rows.MaxBy(r => r.Aproveitamento ?? 0)!;
        var member = document.Members[worst.No];
        FixInfo Info(string? to, string? proposal, string? note) =>
            new(cause, item, section, ids, Math.Round(worst.Aproveitamento ?? 0, 3), to, proposal, note);

        var concrete = ConcreteMemberDesigner.IsConcrete(member.Material);
        // A conta rápida do concreto (só as barras do grupo) não tem o que vem do detalhamento do modelo, como a ancoragem no
        // apoio de viga: quando ela não reproduz a reprovação de agora, cada seção vai à verificação inteira (DesignNow).
        var quick = !concrete || new ConcreteMemberDesigner().Check(ModelOf(document), forces, ids).Any(r => r.Status == CheckStatus.Fails && r.Governing?.Title == cause);
        List<MemberCheckResult> Verify(Core.Model.StructuralModel model, ResultDesignForces f) =>
            !concrete ? DesignNow(model, f, ids).Results
            : quick ? [.. new ConcreteMemberDesigner().Check(model, f, ids)]
            // o detalhamento só das vigas do grupo e das que tocam os nós delas (o do modelo inteiro levava 60 s por seção)
            : [.. ConcreteMemberDesigner.WithDetailing(new ConcreteMemberDesigner().Check(model, f, ids), model, f,
                ids.Where(id => model.EffectiveDesign(model.GetMember(id)).Role != Core.Model.MemberRole.Column).SelectMany(id => ConcreteMemberDesigner.SpacingIssues(model, f, id)), clashes: false)];
        // Ancoragem no apoio: o que falta é apoio, não viga. Primeiro as vigas que recebem o grupo nessa ponta, 2 cm mais largas
        // de cada vez (no Beachlife as frentes alargaram de 14 para 16 cm as seis vigas de apoio); a altura da própria viga
        // fica como alternativa.
        string? alternative = null;
        if (concrete && item.Contains("18.3.2.4.1", StringComparison.Ordinal) && cause.Contains("apoio", StringComparison.OrdinalIgnoreCase)
            && WiderSupports(document, forces, rows, Verify) is { } wider)
        {
            alternative = wider;
        }

        List<(string Name, Core.Model.Section Section)> candidates;
        var widths = 0; // onde começam as larguras da viga, tentadas mesmo se as alturas não resolvem
        if (concrete && RectangleCm(member.Section) is var (b, h))
        {
            var length = Math.Sqrt(Math.Pow(member.End.X - member.Start.X, 2) + Math.Pow(member.End.Y - member.Start.Y, 2) + Math.Pow(member.End.Z - member.Start.Z, 2));
            var column = member.Design?.Role == Core.Model.MemberRole.Column
                || (member.Design?.Role is null or Core.Model.MemberRole.Generic && Math.Abs(member.End.Z - member.Start.Z) > 0.9 * length);
            // Viga: primeiro a altura; se a mesma verificação continua reprovando, a largura de 2 em 2 cm (no Beachlife as vigas
            // de apoio de 14 cm reprovavam pela rotação na parede e passaram com 16, com a mesma altura).
            var sizes = column
                ? Enumerable.Range(1, 8).Select(k => (b, h: h + 5 * k)).Concat(Enumerable.Range(1, 8).Select(k => (b: b + 5 * k, h))).OrderBy(x => x.b * x.h).ThenBy(x => x.b).ToList()
                : [.. Enumerable.Range(1, 8).Select(k => (b, h: h + 5 * k)), .. Enumerable.Range(1, 4).Select(k => (b: b + 2 * k, h))];
            widths = column ? 0 : 8;
            candidates = [.. sizes
                .Select(x => ConcreteSections.TryParse($"Ret {x.b}x{x.h}", out var p) && p is not null ? ($"Ret {x.b}x{x.h}", p.ToCoreSection()) : default)
                .Where(x => x.Item1 is not null)];
        }
        else if (!concrete && member.Material.Kind != Core.Model.MaterialKind.Timber && member.Section.Profile is not { Arrangement: not null }
            && ProfileFamilies.Of(member.Section) is { } family)
            candidates = [.. family.Profiles.Where(p => p.MassPerMeter > family.Current.MassPerMeter).OrderBy(p => p.MassPerMeter)
                .Select(p => (p.Designation, p.ToCoreSection(family.Axis)))];
        else
            return Info(null, null, "Sem seções para comparar (madeira, composta, seção sem família ou concreto não retangular): mude a seção ou a armadura pela tela.");

        // Com os esforços de agora a flecha e a rotação quase não mudam com a seção (a carga que a viga puxa vem da rigidez):
        // quando a conta rápida não resolve, a primeira seção maior vai uma vez ao cálculo refeito, a análise inteira.
        FixInfo? Recalculated((string Name, Core.Model.Section Section) c)
        {
            var doc = PropertyEdits.SetMembers(ids, new MemberChanges { Section = c.Section }).Apply(document);
            var again = new ResultDesignForces(AnalysisRunner.Run(doc, version: 0, Cancel.Value));
            var model = ModelBridge.ToModel(doc);
            var results = Verify(model, again);
            return results.Any(r => r.Status == CheckStatus.Fails) ? null
                : Info(c.Name, $$"""{"tipo":"trocar_secao","barras":[{{string.Join(",", ids)}}],"secao":"{{c.Name}}"}""",
                    "Passa só com o cálculo refeito (a seção nova puxa outros esforços); com os esforços de agora ainda reprovava.");
        }

        if (alternative is not null && candidates.Count == 0)
            return Info(SupportLabel, alternative, "Alargar as vigas de apoio resolve.");
        var same = 0;
        var previous = double.PositiveInfinity;
        for (var i = 0; i < Math.Min(candidates.Count, concrete ? MaxFixTries : 4 * MaxFixTries); i++)
        {
            Cancel.Value.ThrowIfCancellationRequested();
            if (same >= 3 && i < widths)
            {
                i = widths - 1; // alturas esgotadas: vai às larguras
                same = 0;
                continue;
            }

            var (name, candidate) = candidates[i];
            var model = ModelBridge.ToModel(PropertyEdits.SetMembers(ids, new MemberChanges { Section = candidate }).Apply(document));
            // Só as barras do grupo (o espaçamento do concreto redetalha o modelo inteiro a cada seção).
            var results = Verify(model, forces);
            var failed = results.Where(r => r.Status == CheckStatus.Fails).ToList();
            if (failed.Count == 0 && alternative is not null)
                return Info(SupportLabel, alternative, $"Alargar as vigas de apoio resolve; a alternativa é subir as do grupo para {name} ({{\"tipo\":\"trocar_secao\",\"barras\":[{string.Join(",", ids)}],\"secao\":\"{name}\"}}). Pergunte ao usuário qual a arquitetura deixa.");
            if (failed.Count == 0 && cause.Contains("fundação", StringComparison.Ordinal))
                return Info(name, $$"""{"tipo":"trocar_secao","barras":[{{string.Join(",", ids)}}],"secao":"{{name}}"}""",
                    $"Com {name} a armadura automática muda e a espera ancora; a outra saída é a fundação mais alta ou barras mais finas no pilar, que o texto da verificação cita: veja reacao_fundacoes e pergunte ao usuário.");
            // Forças localizadas e painel de alma (NBR 8800, 5.7): enrijecedor ou chapa de alma costuma ser menor que o perfil novo.
            if (failed.Count == 0 && !concrete && item.Contains(" 5.7.", StringComparison.Ordinal))
                return Info(name, $$"""{"tipo":"trocar_secao","barras":[{{string.Join(",", ids)}}],"secao":"{{name}}"}""",
                    "Antes de trocar o perfil, pergunte ao usuário por enrijecedor ou chapa de reforço da alma no nó (ligação pela tela ou reacao_ligacoes): costuma ser a mudança menor.");
            if (failed.Count == 0)
                return Info(name, $$"""{"tipo":"trocar_secao","barras":[{{string.Join(",", ids)}}],"secao":"{{name}}"}""",
                    concrete && !section.StartsWith("Ret ", StringComparison.Ordinal) ? $"A seção {section} é lida pelas medidas; a nova vem com o nome Ret." : null);
            // No aço a família sobe devagar (W 150 x 18, W 200 x 15...): a mesma verificação reprovando ainda cai a cada perfil.
            // Parada só quando a mesma verificação reprova sem melhorar (a ancoragem no apoio não muda com a altura); aproveitamento
            // infinito (a seção não fecha a conta) não diz se a próxima fecha: o pilar 128 do Superleste passa com seção maior.
            var now = failed.Where(r => r.Governing?.Title == cause).Select(r => r.Utilization).DefaultIfEmpty(double.NaN).Max();
            same = concrete && double.IsFinite(now) && now >= 0.97 * previous ? same + 1 : 0;
            previous = double.IsNaN(now) ? double.PositiveInfinity : now;
            if (same >= 3 && i >= widths)
                return alternative is not null ? Info(SupportLabel, alternative, "Alargar as vigas de apoio resolve; a própria viga maior não resolve.")
                    : Recalculated(candidates[widths]) ?? Info(null, null, $"Com seções maiores (altura e largura) a mesma verificação continua reprovando ({cause}, {item}): trocar a seção não resolve. A saída é do detalhamento ou da estrutura; mostre a verificação ao usuário.");
        }

        if (alternative is not null)
            return Info(SupportLabel, alternative, "Alargar as vigas de apoio resolve; a própria viga maior não resolve.");
        return Info(null, null, $"Nenhuma das {Math.Min(candidates.Count, concrete ? MaxFixTries : 4 * MaxFixTries)} seções seguintes faz o grupo atender: pergunte ao usuário por outra seção, família, armadura ou mudança na estrutura.");
    }

    /// <summary>
    /// Fundações que não atendem, juntas por causa, tipo, solo e fck. A sapata isolada leva a proposta dimensionar_sapatas
    /// dos nós dela com o solo e o fck gravados nela (a busca da janela de Fundações, refeita com as reações de agora); as
    /// outras só o aviso do que mudar.
    /// </summary>
    private static (List<FixInfo> Groups, int Total) FoundationFixes(ModelDocument document, int max)
    {
        if (document.Foundations.IsEmpty || Analyze(document) is not { HasResults: true } set)
            return ([], 0);
        var kinds = new Dictionary<Core.Model.FoundationKind, string>
        {
            [Core.Model.FoundationKind.Footing] = "sapata isolada", [Core.Model.FoundationKind.EdgeFooting] = "sapata de divisa",
            [Core.Model.FoundationKind.CombinedFooting] = "sapata associada",
        };
        var failing = FoundationChecks.Run(ModelBridge.ToModel(document), set).Where(c => c.Result.Status == CheckStatus.Fails)
            .Select(c => (Check: c, Kind: kinds.GetValueOrDefault(c.Foundation.Kind, "bloco sobre estacas"), Row: Row(c.Result, "", detailed: false, null)))
            .Where(x => x.Row.Governa is not null).ToList();
        var groups = failing.GroupBy(x => (x.Row.Governa!.Titulo, x.Row.Governa.Item, x.Kind, x.Check.Foundation.SoilPressure, x.Check.Foundation.Fck, x.Check.Foundation.FillHeight))
            .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Max(x => x.Row.Aproveitamento ?? 0)).ToList();
        var list = groups.Take(max).Select(g =>
        {
            var ids = g.Select(x => x.Check.Foundation.Id).Distinct().Order().ToList();
            var places = g.Select(x => document.Nodes.TryGetValue(x.Check.Node, out var n) ? FormattableString.Invariant($"{x.Check.Foundation.Id}: nó {n.Id} ({n.X:0.##}; {n.Y:0.##}; {n.Z:0.##})") : $"{x.Check.Foundation.Id}: nó {x.Check.Node}").Distinct().ToList();
            var worst = Math.Round(g.Max(x => x.Row.Aproveitamento ?? 0), 3);
            if (g.Key.Kind != "sapata isolada" || g.Key.SoilPressure is not { } soil)
                return new FixInfo(g.Key.Titulo, g.Key.Item, g.Key.Kind, ids, worst, null, null,
                    "Mude pela janela de Fundações ou pela proposta fundacao, com as medidas que o usuário escolher; só a sapata isolada tem busca automática.") { Elemento = "fundação", Posicoes = places };
            var nodes = g.Select(x => x.Check.Node).Distinct().Order();
            var fill = g.Key.FillHeight is { } h ? FormattableString.Invariant($",\"aterro\":{h}") : "";
            return new FixInfo(g.Key.Titulo, g.Key.Item, g.Key.Kind, ids, worst, "sapata redimensionada",
                FormattableString.Invariant($$"""{"tipo":"dimensionar_sapatas","solo":{{soil}},"fck":{{g.Key.Fck / 1000}}{{fill}},"nos":[{{string.Join(",", nodes)}}]}"""),
                "A sapata mais econômica que atende com as reações de agora (Otimizar as sapatas), com o solo e o fck gravados nela; a diferença do cartão mostra as medidas novas.") { Elemento = "fundação", Posicoes = places };
        }).ToList();
        return (list, groups.Count);
    }

    private static string Where(Core.Model.Member m) => FormattableString.Invariant($"{m.Id}: ({m.Start.X:0.##}; {m.Start.Y:0.##}; {m.Start.Z:0.##}) → ({m.End.X:0.##}; {m.End.Y:0.##}; {m.End.Z:0.##})");

    private const string SupportLabel = "vigas de apoio mais largas";

    /// <summary>
    /// As vigas que recebem o grupo na ponta da ancoragem que reprova (as de outra direção no nó, fora do grupo), com a largura
    /// subindo 2 cm por vez até 6 cm, até o grupo inteiro atender com os esforços de agora. Devolve as operações (uma por
    /// seção de apoio), ou nulo quando alargar não resolve.
    /// </summary>
    private static string? WiderSupports(ModelDocument document, ResultDesignForces forces, List<MemberCheckInfo> rows,
        Func<Core.Model.StructuralModel, ResultDesignForces, List<MemberCheckResult>> verify)
    {
        var ids = rows.Select(r => r.No).ToHashSet();
        var supports = new HashSet<int>();
        foreach (var r in rows)
        {
            var m = document.Members[r.No];
            var length = Math.Sqrt(Math.Pow(m.End.X - m.Start.X, 2) + Math.Pow(m.End.Y - m.Start.Y, 2) + Math.Pow(m.End.Z - m.Start.Z, 2));
            var (ux, uy) = ((m.End.X - m.Start.X) / length, (m.End.Y - m.Start.Y) / length);
            // As duas pontas (a viga pode reprovar nas duas, como a 171 do Beachlife), menos as que têm pilar: ali a barra ancora no pilar.
            foreach (var node in new[] { m.Start, m.End }.Where(n => !document.Members.Values.Any(o => (o.Start.Id == n.Id || o.End.Id == n.Id)
                && ConcreteMemberDesigner.IsConcrete(o.Material) && Math.Abs(o.End.Z - o.Start.Z) > 0.9 * Math.Sqrt(Math.Pow(o.End.X - o.Start.X, 2) + Math.Pow(o.End.Y - o.Start.Y, 2) + Math.Pow(o.End.Z - o.Start.Z, 2)))))
            foreach (var o in document.Members.Values)
            {
                if (ids.Contains(o.Id) || (o.Start.Id != node.Id && o.End.Id != node.Id) || !ConcreteMemberDesigner.IsConcrete(o.Material))
                    continue;
                var ol = Math.Sqrt(Math.Pow(o.End.X - o.Start.X, 2) + Math.Pow(o.End.Y - o.Start.Y, 2) + Math.Pow(o.End.Z - o.Start.Z, 2));
                // viga horizontal de outra direção (a que continua na mesma reta não é apoio)
                if (ol == 0 || Math.Abs(o.End.Z - o.Start.Z) > 0.1 * ol || Math.Abs(((o.End.X - o.Start.X) * ux + (o.End.Y - o.Start.Y) * uy) / ol) > 0.9)
                    continue;
                if (RectangleCm(o.Section) is not null)
                    supports.Add(o.Id);
            }
        }

        if (supports.Count == 0)
            return null;
        var bySection = supports.GroupBy(id => RectangleCm(document.Members[id].Section)!.Value).ToList();
        for (var k = 1; k <= 3; k++)
        {
            Cancel.Value.ThrowIfCancellationRequested();
            var doc = document;
            var ops = new List<string>();
            foreach (var g in bySection)
            {
                var name = $"Ret {g.Key.B + 2 * k}x{g.Key.H}";
                if (!ConcreteSections.TryParse(name, out var p) || p is null)
                    return null;
                doc = PropertyEdits.SetMembers([.. g], new MemberChanges { Section = p.ToCoreSection() }).Apply(doc);
                ops.Add($$"""{"tipo":"trocar_secao","barras":[{{string.Join(",", g.Order())}}],"secao":"{{name}}"}""");
            }

            if (verify(ModelBridge.ToModel(doc), forces).All(r => r.Status != CheckStatus.Fails))
                return string.Join(",", ops);
        }

        return null;
    }
}

/// <summary>O que corrigir: os grupos de barras reprovadas e a proposta com a troca de cada grupo.</summary>
public sealed record FixesReport(string Arquivo, IReadOnlyList<FixInfo> Grupos, string? Proposta, string Aviso)
{
    /// <summary>Grupos que não vieram na lista (pelo parâmetro grupos): barras e fundações.</summary>
    public int GruposFora { get; init; }
}

/// <summary>Um grupo: a causa (verificação e item), a seção de agora, as barras, o pior aproveitamento e a troca que resolve.</summary>
public sealed record FixInfo(string Causa, string Item, string Secao, IReadOnlyList<int> Barras, double PiorAproveitamento,
    string? TrocarPara, string? Proposta, string? Aviso)
{
    /// <summary>barra ou fundação; na fundação, Barras são os números das fundações e Secao o tipo.</summary>
    public string Elemento { get; init; } = "barra";

    /// <summary>Onde está cada peça, "número: (x; y; z) → (x; y; z)" em m (a fundação pelo nó do pilar): os números mudam entre arquivos.</summary>
    public IReadOnlyList<string> Posicoes { get; init; } = [];
}
