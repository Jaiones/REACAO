using Reacao.Connections.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;

namespace Reacao.Editor.Assistant;

public static partial class AssistantReports
{
    /// <summary>
    /// As ligações de aço do modelo (formato 18, ADR 0242), com as medidas em mm, as barras ligadas e a verificação do
    /// <see cref="ConnectionChecks"/> na combinação última de maior cortante. Com <paramref name="ligacao"/>, só ela e a trilha.
    /// Só leitura: a IA lê o aproveitamento, nunca o produz.
    /// </summary>
    public static ConnectionReport Connections(ModelDocument document, string source, int? ligacao = null)
    {
        using var profileScope = Catalog.ProfileScope.For(document);
        if (ligacao is { } wanted && document.Connections.All(c => c.Id != wanted))
            throw new ProposalException($"A ligação {wanted} não existe no modelo.");
        var checks = new Dictionary<int, ConnectionCheckResult>();
        var notice = "Nenhuma ligação no modelo.";
        var messages = (IReadOnlyList<MessageInfo>)[];
        if (!document.Connections.IsEmpty)
        {
            var result = Analyze(document);
            messages = Messages(result);
            var forces = result.Model is null ? null : new ResultDesignForces(result);
            if (forces is null)
                notice = "O modelo não foi calculado: só os dados das ligações (veja as mensagens).";
            else if (!forces.Combinations.Any(c => c.Ultimate))
                notice = NoUltimate(document, result) + " Só os dados das ligações.";
            else
            {
                checks = forces.ConnectionChecks().ToDictionary(r => r.Connection.Id);
                notice = "Verificação pela NBR 8800 na combinação última de maior cortante na ponta da barra apoiada.";
            }
        }

        static double Mm(double m) => Math.Round(m * 1000, 3);
        static BoltInfo Bolts(BoltGroup b) => new(b.Count, b.Grade, Mm(b.Diameter), b.Rows, b.Columns, Mm(b.Pitch), Mm(b.Gauge), Mm(b.EdgeDistance), Mm(b.EndDistance));
        static string Weld(FilletWeld w) => $"filete {Mm(w.Leg)} mm × {Mm(w.Length)} mm, f_w {w.ElectrodeStrength / 1000:0.#} MPa";
        static string Plate(ConnectionPlate p) => $"{Mm(p.Thickness)} × {Mm(p.Width)} × {Mm(p.Height)} mm, {p.Steel}";

        var mismatch = document.Connections.IsEmpty ? new Dictionary<int, ConnectionMismatch>()
            : ConnectionGenerator.Mismatches(ModelBridge.ToModel(document), document.Connections).Where(x => x.Connection is not null)
                .GroupBy(x => x.Connection!.Value).ToDictionary(g => g.Key, g => g.First());
        var rows = document.Connections.Where(c => ligacao is null || c.Id == ligacao).OrderBy(c => c.Id).Select(c =>
        {
            var face = c.Face switch { SupportFace.ColumnFlange => "mesa do pilar", SupportFace.ColumnWeb => "alma do pilar", _ => "alma da viga" };
            var info = c switch
            {
                ShearPlateConnection s => new ConnectionInfo(c.Id, "chapa de cisalhamento", c.Node, c.SupportingMember, c.SupportedMember, face,
                    Plate(s.Plate), null, [Bolts(s.Bolts)], [Weld(s.Weld)]),
                DoubleAngleConnection a => new ConnectionInfo(c.Id, "cantoneiras duplas", c.Node, c.SupportingMember, c.SupportedMember, face, null,
                    $"{Mm(a.Angles.LegOnBeam)} × {Mm(a.Angles.LegOnSupport)} × {Mm(a.Angles.Thickness)} mm, {Mm(a.Angles.Length)} mm, {a.Angles.Steel}",
                    [Bolts(a.BeamBolts), Bolts(a.SupportBolts)], []),
                EndPlateConnection e => new ConnectionInfo(c.Id, "chapa de extremidade", c.Node, c.SupportingMember, c.SupportedMember, face,
                    Plate(e.Plate), null, [Bolts(e.Bolts)], [Weld(e.FlangeWeld), Weld(e.WebWeld)]),
                _ => new ConnectionInfo(c.Id, c is GenericConnection { Template: { } t } ? $"genérica, modelo {t}" : c.GetType().Name, c.Node, c.SupportingMember, c.SupportedMember, face, null, null, [], []),
            };
            if (mismatch.TryGetValue(c.Id, out var mm))
                info = info with { Motivo = Mismatch(mm) };
            if (!checks.TryGetValue(c.Id, out var check))
                return info with { Situacao = "não verificada" };
            var verdict = check.Trail?.Verdict;
            // Nó de tubo em vários planos fora das tabelas da EN 1993-1-8 (#1331): só esse passo reprova, e ele é pendência,
            // não conta que reprovou. Sai "não verificada", com o motivo, como a linha própria da tela.
            var multiplanar = check.Problem is null && check.Trail is { } tr && tr.All().Any(x => x.Id == BracingDesign.MultiplanarId)
                && tr.All().Where(x => x.Verdict is { Ok: false } && x.Steps.Count == 0).All(x => x.Id == BracingDesign.MultiplanarId);
            return info with
            {
                // Sem veredito (sem esforço, problema de geometria) é "não verificada", como na tela; nunca "atende".
                Situacao = verdict is null || check.Problem is not null || multiplanar ? "não verificada" : verdict.Ok ? (check.Pending.Count > 0 ? "atende com pendência" : "atende") : "não atende",
                Combinacao = check.Combination,
                Cortante = check.Combination is null ? null : Math.Round(check.Shear, 3),
                Aproveitamento = verdict?.Utilization,
                Atende = verdict?.Ok,
                Problema = check.Problem ?? (multiplanar ? "nó de tubo em vários planos com tipos diferentes ou ângulo fora das tabelas 7.9/7.20 da EN 1993-1-8: a norma não o cobre e ele fica pendente (ensaio, elementos finitos ou outro detalhe)" : null),
                Trilha = ligacao is null ? null : check.Trail?.ToText(1),
                Motivo = info.Motivo ?? (c is ColumnBaseConnection && check.Trail is { } wt
                    && wt.All().Any(x => x.Id == WeakMomentId && x.Verdict is { Ok: false }) ? WeakBase : null),
            };
        }).ToList();
        return new ConnectionReport(source, rows, messages, notice);
    }

    private const string WeakMomentId = "ligacao.momento-eixo-fraco";

    // Com momento no eixo fraco, só as mesas levam a solda, e a largura delas decide.
    private const string WeakBase = "o momento no eixo fraco do pilar reprova a base (pelos elementos finitos; "
        + "no eixo fraco só as mesas levam a solda). Saídas, que o usuário escolhe: refazer as ligações (ligacoes_projeto refazer), que dimensiona solda, placa e chumbadores pela malha; pilar de mesas mais largas (perfil H, trocar_secao) e refazer as ligações (ligacoes_projeto refazer), "
        + "travar a estrutura nesse plano (contraventamento) ou aumentar o filete, a placa ou os chumbadores na janela de Ligações.";

    /// <summary>A contradição da ligação com a ponta da barra no cálculo, dita como a janela de Ligações diz, com as saídas.</summary>
    internal static string Mismatch(ConnectionMismatch m) => m.Kind switch
    {
        ConnectionMismatchKind.PinnedOnContinuousEnd =>
            $"ligação articulada na ponta contínua da barra {m.Member} no nó {m.Node}: o cálculo passa momento por ela e a ligação não o leva. " +
            "Pergunte ao usuário: soltar a ponta (alterar_barras com rotulas, se a viga é mesmo articulada, e refazer a verificação), girar o pilar para a viga chegar na mesa, onde há ligação rígida pronta, ou fazer a ligação rígida genérica na janela de Ligações (na alma do pilar não há modelo rígido pronto).",
        ConnectionMismatchKind.RigidOnReleasedEnd =>
            $"ligação rígida na ponta liberada da barra {m.Member} no nó {m.Node}: o cálculo não passa momento por ela. Pergunte ao usuário se a ponta é rígida (alterar_barras com rotulas nenhuma) ou se a ligação deve ser articulada.",
        _ => $"ponta contínua da barra {m.Member} no nó {m.Node} sem ligação.",
    };
}

/// <summary>Grupo de parafusos (mm). Nas cantoneiras, o primeiro grupo é o da viga e o segundo o do apoio.</summary>
public sealed record BoltInfo(int Quantidade, string Material, double Diametro, int Linhas, int Colunas, double Espacamento, double Gabarito,
    double Borda, double Extremidade);

/// <summary>
/// Uma ligação: tipo, nó, barra que apoia, barra apoiada, face e as peças.
/// A verificação: combinação que governa, V_Sd (kN), aproveitamento e se atende; ou o problema que impediu verificar.
/// A trilha só vem quando se pede uma ligação.
/// </summary>
public sealed record ConnectionInfo(int Ligacao, string Tipo, int No, int Apoio, int Apoiada, string Face, string? Chapa, string? Cantoneiras,
    IReadOnlyList<BoltInfo> Parafusos, IReadOnlyList<string> Soldas)
{
    public string? Combinacao { get; init; }
    public double? Cortante { get; init; }
    public double? Aproveitamento { get; init; }
    public bool? Atende { get; init; }
    public string? Problema { get; init; }
    public string? Trilha { get; init; }

    /// <summary>
    /// Quando o tipo contradiz a ponta da barra no cálculo (articulada em ponta contínua ou rígida em ponta liberada): por
    /// que reprova e o que o usuário escolhe. Nulo quando não há contradição.
    /// </summary>
    public string? Motivo { get; init; }

    /// <summary>atende, atende com pendência, não atende ou não verificada (sem cálculo, sem esforço ou com problema que impediu verificar).</summary>
    public string Situacao { get; init; } = "não verificada";
}

/// <summary>As ligações do modelo.</summary>
public sealed record ConnectionReport(string Arquivo, IReadOnlyList<ConnectionInfo> Ligacoes, IReadOnlyList<MessageInfo> Mensagens, string Aviso);
