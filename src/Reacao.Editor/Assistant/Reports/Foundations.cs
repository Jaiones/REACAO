using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;

namespace Reacao.Editor.Assistant;

public static partial class AssistantReports
{
    /// <summary>
    /// As fundações gravadas (formato 24, ADR 0248) e a verificação de <see cref="FoundationDesigner.Check"/> com as
    /// reações de cada pilar nas combinações do cálculo, como o botão "do modelo" da janela de Fundações; e as armaduras
    /// editadas das barras de concreto (formato 26, ADR 0250). Com <paramref name="fundacao"/>, só ela e as trilhas.
    /// Só leitura: a IA lê o aproveitamento, nunca o produz.
    /// </summary>
    public static FoundationReport Foundations(ModelDocument document, string source, int? fundacao = null)
    {
        if (fundacao is { } wanted && document.Foundations.All(f => f.Id != wanted))
            throw new ProposalException($"A fundação {wanted} não existe no modelo.");
        var messages = (IReadOnlyList<MessageInfo>)[];
        var notice = "Nenhuma fundação no modelo.";
        ResultSet? set = null;
        ResultDesignForces? forces = null;
        if (!document.Foundations.IsEmpty || document.StripFootings.Any(f => f.Wall is not null))
        {
            set = Analyze(document);
            messages = Messages(set);
            forces = set.Model is null || !set.HasResults ? null : new ResultDesignForces(set);
            notice = forces is null ? "O modelo não foi calculado: só os dados das fundações (veja as mensagens)."
                : forces.Combinations.Count == 0 ? NoUltimate(document, set) + " Só os dados das fundações."
                : "Verificação pela NBR 6118 com as reações de cada combinação; o solo nas de serviço.";
        }

        // A mesma conta da lista de resultados e do memorial.
        var checks = forces is { Combinations.Count: > 0 } ? FoundationChecks.Run(ModelBridge.ToModel(document), set!).ToDictionary(c => c.Foundation.Id, c => c.Result) : [];
        var rows = document.Foundations.Where(f => fundacao is null || f.Id == fundacao).OrderBy(f => f.Id).Select(f =>
        {
            var info = new FoundationInfo(f.Id, Kind(f.Kind), [.. f.Columns.Select(c => c.Node)], Mm(f.A), Mm(f.B), Mm(f.H), f.Fck / 1000,
                f.SoilPressure, f.Piles?.Count, f.PileDiameter is { } d ? Mm(d) : null, f.PileCapacity,
                [.. (f.Bars ?? []).Select(b => $"{b.Position}: {b.Count} ϕ {Mm(b.Diameter):0.#}" + (b.Spacing is { } s ? $" c/ {Mm(s):0} mm" : "") + (b.Length is { } l ? $", até {Mm(l) / 10:0} cm da divisa" : ""))]) { VigaAlavanca = f.LeverBeam is { } v ? $"{Mm(v.Width):0} × {Mm(v.Height):0} mm" : null,
                Calice = f.Socket is { } c ? $"embutimento {Mm(c.Embedment):0}, parede {Mm(c.Wall):0}, folga {Mm(c.Gap):0} mm, interface {c.Interface switch { SocketInterface.Smooth => "lisa", SocketInterface.Rough => "rugosa", _ => "com chaves" }}" : null };
            if (forces is null || forces.Combinations.Count == 0)
                return info;

            var result = checks[f.Id];
            return info with
            {
                Verificacoes = [.. result.Checks.Select(c => new FoundationCheckInfo(c.Title, c.Combination,
                    double.IsFinite(c.Utilization) ? Math.Round(c.Utilization, 3) : null, c.Ok, fundacao is null ? null : c.Trail.ToText()))],
                Notas = [.. result.Notes.Select(n => n.Message)],
                Situacao = Situation(result),
            };
        }).ToList();

        var bars = fundacao is null
            ? document.Reinforcements.OrderBy(r => r.Member).Select(r => new ReinforcementInfo(r.Member, Bars(r.Bottom), Bars(r.Top), Bars(r.Longitudinal),
                r.Stirrups is { } st ? $"ϕ {Mm(st.Diameter):0.#} c/ {Mm(st.Spacing):0} mm, {st.Legs} ramos" : null)).ToList()
            : [];
        var strips = fundacao is not null ? [] : StripFootingChecks.Run(ModelBridge.ToModel(document), set).Select(c => new StripFootingInfo(c.Footing.Id, c.Footing.Wall, Mm(c.Footing.B), Mm(c.Footing.H),
            Math.Round(c.Footing.Length, 3), c.Footing.SoilPressure, c.Footing.Wall is null ? [c.Footing.Dead, c.Footing.Live] : null, Spaced(c.Footing.Main), Spaced(c.Footing.Distribution),
            [.. c.Result.Checks.Select(k => new FoundationCheckInfo(k.Title, k.Combination, double.IsFinite(k.Utilization) ? Math.Round(k.Utilization, 3) : null, k.Ok, null))],
            [.. c.Result.Notes.Select(n => n.Message)], Situation(c.Result))
        {
            ParedeNaBorda = c.Footing.Edge == StripEdge.None ? null : true,
            Travessas = c.Footing.Tie is { } tie ? $"{Mm(tie.Width)} x {Mm(tie.Height)} mm a cada {tie.Spacing:0.##} m, {tie.Span:0.##} m até a fundação interna{(tie.InnerStrip is { } inner ? $" (sapata corrida {inner})" : tie.InnerNodes is { Count: > 0 } held ? $" (nós {string.Join(", ", held)})" : ", que não foi informada")}" : null,
        }).ToList();
        if (document.Foundations.IsEmpty && strips.Count > 0)
            notice = "Só sapatas corridas sob parede, verificadas pela NBR 6118 (o solo em serviço).";
        return new FoundationReport(source, rows, bars, messages, notice) { SapatasCorridas = strips.Count > 0 ? strips : null };

        static string? Spaced(StripBars? b) => b is null ? null : $"ϕ {Mm(b.Diameter):0.#} c/ {Mm(b.Spacing):0} mm";

        static double Mm(double m) => Math.Round(m * 1000, 3);
        static string? Bars(BarSet? b) => b is null ? null : $"{b.Count} ϕ {Mm(b.Diameter):0.#}";
        static string Kind(FoundationKind k) => k switch
        {
            FoundationKind.Footing => "sapata isolada",
            FoundationKind.EdgeFooting => "sapata de divisa",
            FoundationKind.CombinedFooting => "sapata associada",
            _ => "bloco sobre estacas",
        };
    }
}

/// <summary>Uma verificação da fundação: título, combinação, aproveitamento e se atende; a trilha só quando se pede uma fundação.</summary>
public sealed record FoundationCheckInfo(string Verificacao, string Combinacao, double? Aproveitamento, bool Atende, string? Trilha);

/// <summary>
/// Uma fundação: tipo, nós dos pilares, A, B e altura (mm), fck (MPa), tensão admissível do solo (kPa), estacas (quantidade,
/// diâmetro em mm e carga admissível em kN), armadura adotada; e a verificação, quando há cálculo.
/// </summary>
public sealed record FoundationInfo(int Fundacao, string Tipo, IReadOnlyList<int> Pilares, double A, double B, double Altura, double Fck,
    double? SoloAdmissivel, int? Estacas, double? DiametroEstaca, double? CargaEstaca, IReadOnlyList<string> Armadura)
{
    public IReadOnlyList<FoundationCheckInfo>? Verificacoes { get; init; }
    public IReadOnlyList<string>? Notas { get; init; }

    /// <summary>Seção da viga alavanca da sapata de divisa (largura × altura, mm); nula sem ela.</summary>
    public string? VigaAlavanca { get; init; }

    /// <summary>Cálice do pilar pré-moldado; nulo sem ele. A altura é a espessura sob o pilar.</summary>
    public string? Calice { get; init; }

    /// <summary>atende, atende com pendência, não atende ou não verificada (sem verificação ou com nota de erro); nula sem cálculo.</summary>
    public string? Situacao { get; init; }
}

/// <summary>Armadura editada de uma barra de concreto (formato 26): barras inferiores, superiores, longitudinais do pilar e estribos.</summary>
public sealed record ReinforcementInfo(int Barra, string? Inferior, string? Superior, string? Longitudinal, string? Estribos);

/// <summary>As fundações e as armaduras editadas do modelo.</summary>
public sealed record FoundationReport(string Arquivo, IReadOnlyList<FoundationInfo> Fundacoes, IReadOnlyList<ReinforcementInfo> Armaduras,
    IReadOnlyList<MessageInfo> Mensagens, string Aviso)
{
    public IReadOnlyList<StripFootingInfo>? SapatasCorridas { get; init; }
}

/// <summary>
/// Sapata corrida sob parede (formato 69): largura e altura em mm, comprimento em m, solo admissível em kPa, carga digitada [G, Q] em kN/m
/// (nula sob parede do modelo, onde valem as reações) e a verificação.
/// </summary>
public sealed record StripFootingInfo(int Sapata, int? Parede, double Largura, double Altura, double Comprimento, double SoloAdmissivel, IReadOnlyList<double>? Carga,
    string? Principal, string? Distribuicao, IReadOnlyList<FoundationCheckInfo> Verificacoes, IReadOnlyList<string> Notas, string? Situacao)
{
    /// <summary>Parede de divisa, rente à borda da sapata.</summary>
    public bool? ParedeNaBorda { get; init; }

    public string? Travessas { get; init; }
}
