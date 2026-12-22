using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>Pilar que nasce na fundação: nó de apoio e lados ap (na direção a) e bp, em m.</summary>
public sealed record PilarFundacao(int No, double Ap, double Bp);

/// <summary>
/// Grava uma fundação (formato 24, ADR 0248), como o botão Gravar da janela de Fundações (<see cref="FoundationEdits.Set"/>).
/// <c>Elemento</c>: sapata, divisa, associada ou bloco. Medidas em m, <c>Fck</c> em MPa, <c>Solo</c> (tensão admissível)
/// em kPa, <c>CargaEstaca</c> em kN, <c>Rotacao</c> do eixo a em graus a partir de +X, <c>Deslocamento</c> [x, y] do
/// centro em relação ao primeiro pilar, <c>Estacas</c> [[x, y], ...] a partir do centro do bloco. Com <c>Fundacao</c>,
/// troca a de mesmo número. Os números são do usuário; a verificação é a da janela.
/// </summary>
public sealed record FoundationOp(string Elemento, PilarFundacao[] Pilares, double A, double B, double Altura, double Fck, double Cobrimento = 0.05,
    double? Solo = null, double Rotacao = 0, double[]? Deslocamento = null, int? NoAlavanca = null, double[][]? Estacas = null,
    double? DiametroEstaca = null, double? CargaEstaca = null, string? Aco = null, int? Fundacao = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var f = Build(d);
        var old = d.Foundations.FirstOrDefault(x => x.Id == f.Id);
        return [new ProposalChange($"fundação {f.Id}", old is null ? "—" : Text(old), Text(f))];
    }

    internal override EditCommand ToEdit(ModelDocument d) => FoundationEdits.Set(Build(d));

    private static string Text(Foundation f) =>
        $"{Name(f.Kind)} {F(f.A)} × {F(f.B)} × {F(f.H)} m no(s) nó(s) {string.Join(", ", f.Columns.Select(c => c.Node))}" +
        (f.Piles is { Count: > 0 } p ? $", {p.Count} estacas" : "");

    private static string Name(FoundationKind k) => k switch
    {
        FoundationKind.Footing => "sapata isolada",
        FoundationKind.EdgeFooting => "sapata de divisa",
        FoundationKind.CombinedFooting => "sapata associada",
        _ => "bloco sobre estacas",
    };

    private Foundation Build(ModelDocument d)
    {
        var kind = Plain(Elemento) switch
        {
            "sapata" or "sapata isolada" => FoundationKind.Footing,
            "divisa" or "sapata de divisa" => FoundationKind.EdgeFooting,
            "associada" or "sapata associada" => FoundationKind.CombinedFooting,
            "bloco" or "bloco sobre estacas" => FoundationKind.PileCap,
            _ => throw new ProposalException($"Elemento \"{Elemento}\" desconhecido: use sapata, divisa, associada ou bloco."),
        };
        if (Fundacao is { } wanted && d.Foundations.All(x => x.Id != wanted))
            throw new ProposalException($"A fundação {wanted} não existe.");
        foreach (var n in (Pilares ?? []).Select(p => p.No).Concat(NoAlavanca is { } l ? [l] : []))
        {
            if (!d.Supports.ContainsKey(n))
                throw new ProposalException($"O nó {n} não tem apoio: a fundação vai sob um pilar apoiado.");
        }

        if (Deslocamento is not (null or { Length: 2 }) || Estacas?.Any(e => e.Length != 2) == true)
            throw new ProposalException("Deslocamento e estacas são [x, y].");
        var id = Fundacao ?? FoundationEdits.NextId(d);
        var f = new Foundation(id, kind, [.. (Pilares ?? []).Select(p => new FoundationColumn(p.No, p.Ap, p.Bp))], A, B, Altura, Cobrimento, Fck * 1000)
        {
            Rotation = Rotacao * Math.PI / 180,
            OffsetX = Deslocamento?[0] ?? 0,
            OffsetY = Deslocamento?[1] ?? 0,
            SoilPressure = Solo,
            LeverNode = NoAlavanca,
            Piles = Estacas?.Select(e => new FoundationPile(e[0], e[1])).ToList(),
            PileDiameter = DiametroEstaca,
            PileCapacity = CargaEstaca,
            Steel = Aco,
        };
        if (f.Validate() is { Count: > 0 } errors)
            throw new ProposalException(string.Join(" ", errors));
        return f;
    }
}

/// <summary>Barras longitudinais: quantidade e diâmetro (m).</summary>
public sealed record BarrasArmadura(int Quantidade, double Diametro);

/// <summary>Estribos: diâmetro e espaçamento (m) e ramos.</summary>
public sealed record EstribosArmadura(double Diametro, double Espacamento, int Ramos = 2);

/// <summary>
/// Grava a armadura adotada de uma barra de concreto (formato 26, ADR 0250), como a edição da janela do Concreto
/// (<see cref="ReinforcementEdits.Set"/>): viga com <c>Inferior</c>, <c>Superior</c> e <c>Estribos</c>; pilar com
/// <c>Longitudinal</c> e <c>Estribos</c>. O que vier nulo fica na escolha automática; sem nada, a barra volta toda à
/// automática. Os números são do usuário; quem verifica é a tela NBR 6118.
/// </summary>
public sealed record ReinforcementOp(int Barra, BarrasArmadura? Inferior = null, BarrasArmadura? Superior = null, BarrasArmadura? Longitudinal = null,
    EstribosArmadura? Estribos = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var r = Build(d);
        return [new ProposalChange($"barra {Barra}, armadura", Text(ReinforcementEdits.Of(d, Barra)), Text(r))];
    }

    internal override EditCommand ToEdit(ModelDocument d) => ReinforcementEdits.Set(Build(d));

    private static string Text(MemberReinforcement? r)
    {
        static string? Bars(string name, BarSet? b) => b is null ? null : $"{name} {b.Count} ϕ {F(b.Diameter * 1000)}";
        var parts = new[]
        {
            Bars("inferior", r?.Bottom), Bars("superior", r?.Top), Bars("longitudinal", r?.Longitudinal),
            r?.Stirrups is { } s ? $"estribos ϕ {F(s.Diameter * 1000)} c/ {F(s.Spacing * 1000)} mm, {s.Legs} ramos" : null,
        }.OfType<string>().ToList();
        return parts.Count == 0 ? "automática" : string.Join("; ", parts);
    }

    private MemberReinforcement Build(ModelDocument d)
    {
        if (!d.Members.TryGetValue(Barra, out var m))
            throw new ProposalException($"A barra {Barra} não existe.");
        if (m.Material.Kind is not (MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete))
            throw new ProposalException($"A barra {Barra} não é de concreto.");
        static BarSet? Bars(BarrasArmadura? b) => b is null ? null : new BarSet(b.Quantidade, b.Diametro);
        var r = new MemberReinforcement(Barra)
        {
            Bottom = Bars(Inferior),
            Top = Bars(Superior),
            Longitudinal = Bars(Longitudinal),
            Stirrups = Estribos is { } s ? new StirrupSet(s.Diametro, s.Espacamento, s.Ramos) : null,
        };
        if (r.Validate() is { Count: > 0 } errors)
            throw new ProposalException(string.Join(" ", errors));
        return r;
    }
}
