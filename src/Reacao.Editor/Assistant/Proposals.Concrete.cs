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
/// centro em relação ao primeiro pilar, <c>VigaAlavanca</c> [largura, altura] em m na de divisa, <c>Estacas</c> [[x, y], ...] a partir do centro do bloco. Com <c>Fundacao</c>,
/// troca a de mesmo número. Os números são do usuário; a verificação é a da janela.
/// </summary>
public sealed record FoundationOp(string Elemento, PilarFundacao[] Pilares, double A, double B, double Altura, double Fck, double Cobrimento = 0.05,
    double? Solo = null, double Rotacao = 0, double[]? Deslocamento = null, int? NoAlavanca = null, double[][]? Estacas = null,
    double? DiametroEstaca = null, double? CargaEstaca = null, string? Aco = null, int? Fundacao = null, double? Aterro = null,
    double? PesoAterro = null, double[]? VigaAlavanca = null, double[]? Calice = null, string? InterfaceCalice = null) : ProposalOperation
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
        (f.Piles is { Count: > 0 } p ? $", {p.Count} estacas" : "") +
        (f.LeverBeam is { } v ? $", viga alavanca {F(v.Width)} × {F(v.Height)} m" : "") +
        (f.Socket is { } c ? $", cálice com embutimento de {F(c.Embedment)} m, parede de {F(c.Wall)} m e folga de {F(c.Gap)} m" : "") +
        (f.Rotation != 0 ? $", lado a girado {F(Math.Round(f.Rotation * 180 / Math.PI, 3))}° a partir de +X" : "") +
        (f.OffsetX != 0 || f.OffsetY != 0 ? $", centro deslocado ({F(f.OffsetX)}; {F(f.OffsetY)}) m do pilar" : "") +
        (f.FillHeight is { } h ? $", aterro {F(h)} m" + (f.FillUnitWeight is { } w ? $" a {F(w)} kN/m³" : "") : "");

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
        // NBR 6118:2023 (8.2.1): classes C20 a C90. Fora disso o mais comum é o valor ter vindo em kPa ou kgf/cm².
        if (Fck is < 20 or > 90)
            throw new ProposalException($"fck {F(Fck)} MPa fora das classes da NBR 6118 (C20 a C90): confira a unidade (MPa).");
        Small("Lado da fundação", Math.Max(A, B), 20, "cm");
        Small("Altura da fundação", Altura, 5, "cm");
        foreach (var p in Pilares ?? [])
            Small("Lado do pilar", Math.Max(p.Ap, p.Bp), 5, "cm");
        // Nenhum solo de fundação direta fica abaixo de 20 kPa; 2 a 5 é o número de kgf/cm² (2 kgf/cm² ≈ 196 kPa).
        if (Solo is > 0 and < 20)
            throw new ProposalException($"Solo {F(Solo.Value)} kPa é baixo demais para fundação direta: se veio em kgf/cm², {F(Solo.Value)} kgf/cm² = {F(Solo.Value * 98.0665)} kPa. " +
                "Escreva em kPa e mostre a conversão na justificativa.");
        foreach (var n in (Pilares ?? []).Select(p => p.No).Concat(NoAlavanca is { } l ? [l] : []))
        {
            if (!d.Supports.ContainsKey(n))
                throw new ProposalException($"O nó {n} não tem apoio: a fundação vai sob um pilar apoiado.");
        }

        if (VigaAlavanca is not (null or { Length: 2 }))
            throw new ProposalException("A viga alavanca é [largura, altura], em m.");
        if (Calice is not (null or { Length: 0 or 3 }))
            throw new ProposalException("O cálice é [embutimento, parede, folga], em m; [] tira o que houver.");
        var surface = Plain(InterfaceCalice ?? "rugosa") switch
        {
            "lisa" => SocketInterface.Smooth,
            "rugosa" => SocketInterface.Rough,
            "chaves" => SocketInterface.Keyed,
            _ => throw new ProposalException($"Interface do cálice \"{InterfaceCalice}\" desconhecida: use lisa, rugosa ou chaves."),
        };
        if (Deslocamento is not (null or { Length: 2 }) || Estacas?.Any(e => e.Length != 2) == true)
            throw new ProposalException("Deslocamento e estacas são [x, y].");
        var id = Fundacao ?? FoundationEdits.NextId(d);
        var old = d.Foundations.FirstOrDefault(x => x.Id == id);
        // Aterro em m (terra sobre a sapata); peso em kN/m³. Altura em cm ou peso em kgf/m³ dariam números absurdos.
        if (Aterro is { } fill && !(fill >= 0 && fill < 10))
            throw new ProposalException($"Aterro {F(fill)} m: é a altura de terra sobre a fundação, em metros (0 se não houver).");
        if (PesoAterro is { } w && !(w >= 10 && w <= 25))
            throw new ProposalException($"Peso do aterro {F(w)} kN/m³ fora de 10 a 25: confira a unidade (18 kN/m³ é o usual; 1800 kgf/m³ = 17,7 kN/m³).");
        var f = new Foundation(id, kind, [.. (Pilares ?? []).Select(p => new FoundationColumn(p.No, p.Ap, p.Bp))], A, B, Altura, Cobrimento, Fck * 1000)
        {
            Rotation = Rotacao * Math.PI / 180,
            OffsetX = Deslocamento?[0] ?? 0,
            OffsetY = Deslocamento?[1] ?? 0,
            SoilPressure = Solo,
            LeverNode = NoAlavanca,
            LeverBeam = kind != FoundationKind.EdgeFooting && VigaAlavanca is null ? null : VigaAlavanca is { } v ? new LeverSection(v[0], v[1]) : old?.LeverBeam,
            Piles = Estacas?.Select(e => new FoundationPile(e[0], e[1])).ToList(),
            PileDiameter = DiametroEstaca,
            PileCapacity = CargaEstaca,
            Pile = kind == FoundationKind.PileCap ? old?.Pile : null,
            Steel = Aco,
            Socket = Calice switch { null => old?.Socket, { Length: 0 } => null, [var depth, var wall, var gap, ..] => new(depth, wall, gap, surface), _ => null },
            FillHeight = Aterro ?? old?.FillHeight,
            FillUnitWeight = PesoAterro ?? old?.FillUnitWeight,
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
        // Bitolas comerciais vão até 40 mm (NBR 7480); estribo além de 1 m não existe.
        foreach (var b in new[] { Inferior, Superior, Longitudinal }.OfType<BarrasArmadura>())
            Small("Diâmetro", b.Diametro, 0.05, "mm");
        if (Estribos is { } e)
        {
            Small("Diâmetro do estribo", e.Diametro, 0.05, "mm");
            Small("Espaçamento dos estribos", e.Espacamento, 1, "cm");
        }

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

/// <summary>Malha de uma face numa direção: diâmetro e espaçamento em m.</summary>
public sealed record MalhaLaje(double Diametro, double Espacamento);

/// <summary>
/// Armadura adotada de uma laje de concreto (formato 34, ADR 0258) nos eixos locais x e y da placa: <c>InferiorX</c>,
/// <c>InferiorY</c>, <c>SuperiorX</c>, <c>SuperiorY</c>. O que vier nulo fica na escolha automática; sem nada, a laje
/// volta toda à automática. Os números são do usuário; quem verifica é a tela NBR 6118.
/// </summary>
public sealed record SlabReinforcementOp(int Laje, MalhaLaje? InferiorX = null, MalhaLaje? InferiorY = null, MalhaLaje? SuperiorX = null,
    MalhaLaje? SuperiorY = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d) =>
        [new ProposalChange($"laje {Laje}, armadura", Text(ReinforcementEdits.OfSlab(d, Laje)), Text(Build(d)))];

    internal override EditCommand ToEdit(ModelDocument d) => ReinforcementEdits.SetSlab(Build(d));

    private static string Text(SlabReinforcement? r)
    {
        static string? Bars(string name, SlabBars? b) => b is null ? null : $"{name} ϕ {F(b.Diameter * 1000)} c/ {F(b.Spacing * 1000)} mm";
        var parts = new[] { Bars("inferior x", r?.BottomX), Bars("inferior y", r?.BottomY), Bars("superior x", r?.TopX), Bars("superior y", r?.TopY) }
            .OfType<string>().ToList();
        return parts.Count == 0 ? "automática" : string.Join("; ", parts);
    }

    private SlabReinforcement Build(ModelDocument d)
    {
        if (!d.Plates.TryGetValue(Laje, out var p))
            throw new ProposalException($"A laje {Laje} não existe.");
        if (p.Kind != PlateKind.Slab || p.Material.Kind is not (MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete))
            throw new ProposalException($"A placa {Laje} não é laje de concreto.");
        foreach (var m in new[] { InferiorX, InferiorY, SuperiorX, SuperiorY }.OfType<MalhaLaje>())
        {
            Small("Diâmetro", m.Diametro, 0.05, "mm");
            Small("Espaçamento", m.Espacamento, 1, "cm");
        }

        static SlabBars? Bars(MalhaLaje? m) => m is null ? null : new SlabBars(m.Diametro, m.Espacamento);
        var r = new SlabReinforcement(Laje) { BottomX = Bars(InferiorX), BottomY = Bars(InferiorY), TopX = Bars(SuperiorX), TopY = Bars(SuperiorY) };
        if (r.Validate() is { Count: > 0 } errors)
            throw new ProposalException(string.Join(" ", errors));
        return r;
    }
}
