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
        if (!document.Foundations.IsEmpty)
        {
            set = Analyze(document);
            messages = Messages(set);
            forces = set.Model is null || !set.HasResults ? null : new ResultDesignForces(set);
            notice = forces is null ? "O modelo não foi calculado: só os dados das fundações (veja as mensagens)."
                : forces.Combinations.Count == 0 ? NoUltimate(document, set) + " Só os dados das fundações."
                : "Verificação pela NBR 6118 com as reações de cada combinação; o solo nas de serviço.";
        }

        var rows = document.Foundations.Where(f => fundacao is null || f.Id == fundacao).OrderBy(f => f.Id).Select(f =>
        {
            var info = new FoundationInfo(f.Id, Kind(f.Kind), [.. f.Columns.Select(c => c.Node)], Mm(f.A), Mm(f.B), Mm(f.H), f.Fck / 1000,
                f.SoilPressure, f.Piles?.Count, f.PileDiameter is { } d ? Mm(d) : null, f.PileCapacity,
                [.. (f.Bars ?? []).Select(b => $"{b.Position}: {b.Count} ϕ {Mm(b.Diameter):0.#}" + (b.Spacing is { } s ? $" c/ {Mm(s):0} mm" : "") + (b.Length is { } l ? $", até {Mm(l) / 10:0} cm da divisa" : ""))]) { VigaAlavanca = f.LeverBeam is { } v ? $"{Mm(v.Width):0} × {Mm(v.Height):0} mm" : null };
            if (forces is null || forces.Combinations.Count == 0)
                return info;

            var (cos, sin) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
            IReadOnlyList<FoundationLoad> LoadsAt(int node) => [.. forces.Combinations
                .Select(c => (c, set!.States.FirstOrDefault(s => s.Name == c.Name)?.State))
                .Where(x => x.State is not null)
                .Select(x =>
                {
                    // O pilar age na fundação com o oposto da reação (como FoundationsViewModel.FromModel), já nos eixos a e b.
                    var r = FoundationChecks.Reaction(set!, x.State!, x.c.Name, node);
                    var (ma, mb) = FoundationChecks.AtCenter(f, node, document.Nodes.TryGetValue(node, out var at) ? (at.X, at.Y) : (0, 0), set.Model, r.Fz, -r.My, r.Mx);
                    var (ha, hb) = (-r.Fx, -r.Fy);
                    return new FoundationLoad(x.c.Name, x.c.Ultimate, r.Fz, ma * cos + mb * sin, -ma * sin + mb * cos, ha * cos + hb * sin, -ha * sin + hb * cos)
                    {
                        LeverFrame = FoundationChecks.LeverFrame(set!, f, x.c.Name),
                        SoilFactor = x.c.Ultimate ? 1 : FoundationChecks.SoilFactor(set!.Model!, x.c.Name, FoundationChecks.Criteria(document.DesignCriteria).WindSoilIncrease),
                        QuasiPermanent = FoundationChecks.IsQuasiPermanent(set!.Model!, x.c.Name),
                    };
                })];
            var result = FoundationDesigner.Check(FoundationChecks.WithColumns(f, document.Members.Values), LoadsAt, n => document.Nodes.TryGetValue(n, out var p) ? (p.X, p.Y) : (0, 0),
                FoundationChecks.Criteria(document.DesignCriteria), seismic: document.SeismicCases.Count > 0 || document.LoadCases.Any(c => c.Nature == Reacao.Core.Model.LoadNature.Seismic),
                pedestal: set!.Model is { } calc ? f.Pedestal(calc) : default);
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
        return new FoundationReport(source, rows, bars, messages, notice);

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

    /// <summary>atende, atende com pendência, não atende ou não verificada (sem verificação ou com nota de erro); nula sem cálculo.</summary>
    public string? Situacao { get; init; }
}

/// <summary>Armadura editada de uma barra de concreto (formato 26): barras inferiores, superiores, longitudinais do pilar e estribos.</summary>
public sealed record ReinforcementInfo(int Barra, string? Inferior, string? Superior, string? Longitudinal, string? Estribos);

/// <summary>As fundações e as armaduras editadas do modelo.</summary>
public sealed record FoundationReport(string Arquivo, IReadOnlyList<FoundationInfo> Fundacoes, IReadOnlyList<ReinforcementInfo> Armaduras,
    IReadOnlyList<MessageInfo> Mensagens, string Aviso);
