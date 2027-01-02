using Reacao.Codes.Concrete;
using Reacao.Editor.Document;
using Reacao.Editor.Results;

namespace Reacao.Editor.Assistant;

public static partial class AssistantReports
{
    /// <summary>
    /// Concreto do modelo para o assistente, pelas mesmas contas da tela NBR 6118 e da janela do Concreto: o quantitativo
    /// das vigas e pilares (<see cref="ConcreteMemberDesigner.Quantities"/>: volume, fôrma e aço da lista de ferros), a
    /// armadura de flexão das lajes e a punção (<see cref="SlabChecks"/>). Só leitura: a IA repete os números.
    /// </summary>
    /// <summary>Quantitativo do concreto como a janela do Concreto (para a planilha); nulo se o modelo não calcula.</summary>
    public static ConcreteQuantities? ConcreteQuantities(ModelDocument document)
    {
        var set = Analyze(document);
        return set.Model is null || !set.HasResults ? null : ConcreteTakeoff(ModelOf(document), set).Quantities;
    }

    private static (IReadOnlyList<SlabFlexureRow> Flexure, ConcreteQuantities Quantities) ConcreteTakeoff(Core.Model.StructuralModel model, ResultSet set)
    {
        var flexure = SlabChecks.Flexure(model, set);
        return (flexure, ConcreteMemberDesigner.Quantities(model, new ResultDesignForces(set),
            slabSteel: flexure.ToDictionary(s => s.Plate, s => (s.AsBottomX, s.AsBottomY, s.AsTopX, s.AsTopY)), slabMoments: SlabChecks.Moments(model, set), ribbedSteel: SlabChecks.RibbedSteel(model, set),
            slabStuds: SlabChecks.Studs(SlabChecks.PunchingChecks(model, set)), wallLayers: SlabChecks.WallLayers(SlabChecks.Walls(model, set))) with { Stairs = StairDetail.Quantities(model) });
    }

    public static ConcreteReport Concrete(ModelDocument document, string source)
    {
        var set = Analyze(document);
        if (set.Model is null || !set.HasResults)
            return new ConcreteReport(source, [], null, [], [], Messages(set), "O modelo não foi calculado: veja as mensagens.");
        var model = ModelOf(document);
        var (flexure, q) = ConcreteTakeoff(model, set);
        static double R(double v, int digits = 3) => Math.Round(v, digits);
        static double Cm2(double m2) => Math.Round(m2 * 1e4, 2);

        var members = q.Members.Select(m => new ConcreteMemberInfo(m.MemberId, m.Role.ToString(), R(m.Volume), R(m.Formwork), R(m.SteelMass, 1),
            m.Marks.Count > 0)).ToList();
        var total = members.Count == 0 ? null : new ConcreteTotal(R(q.Volume), R(q.Formwork), R(q.SteelMass, 1), R(q.Rate, 1),
            [.. q.Summary.Select(l => new BarTotal(Math.Round(l.Diameter * 1000, 1), R(l.Length, 2), R(l.Mass, 1)))]);
        var rafts = SlabChecks.RaftSoil(model, set).Where(r => !r.Ok).ToDictionary(r => r.Plate, r => r.Error
            ?? (r.PressureOk ? $"Não atende: só {r.Contact * 100:0} % do radier em contato com o solo na {r.ContactCombination}, menos de 2/3 (NBR 6122:2019, 7.6.2)."
                : $"Não atende: tensão no solo de {r.Pressure:0.0} kN/m², acima da admissível de {r.Limit:0.0} kN/m², na {r.Combination}."));
        var slabs = flexure.Select(s => new SlabInfo(s.Plate, s.Name, R(s.Thickness * 1000, 1),
            R(s.MdBottomX, 2), R(s.MdBottomY, 2), R(s.MdTopX, 2), R(s.MdTopY, 2),
            Cm2(s.AsBottomX), Cm2(s.AsBottomY), Cm2(s.AsTopX), Cm2(s.AsTopY), Cm2(s.AsMinBottom), Cm2(s.AsMinTop),
            s.Error ?? (!s.ThicknessOk ? $"Não atende: espessura mínima de {s.MinimumThickness * 100:0.#} cm (13.2.4.1)."
                : s.NeedsCompressionSteel ? "Não atende: pede armadura de compressão (14.6.4.3); aumente a espessura."
                : s.NoBars ? "Não atende: nenhuma bitola até h/8 (20.1) cobre a armadura; aumente a espessura."
                : s.ShearUtilization > 1 + 1e-9 ? $"Não atende: cortante sem estribos VSd/VRd1 = {s.ShearUtilization:0.00} (19.4.1); aumente a espessura."
                : s.InterfaceUtilization > 1 + 1e-9 ? $"Não atende: contato da pré-laje com a capa τSd/τRd = {s.InterfaceUtilization:0.00} (NBR 9062:2017, 6.3.3); aumente a espessura."
                : rafts.GetValueOrDefault(s.Plate)))
        {
            Adotadas = s.Error is null ? Adopted(model, s) : [],
            Observacao = s.GammaN > 1 ? $"Laje em balanço: esforços com γn = {s.GammaN:0.00} (NBR 6118:2023, Tabela 13.2)."
                : s.RoofOnly ? "Espessura só permitida em cobertura; piso pede ao menos 8 cm (13.2.4.1)."
                : s.Pending.Count > 0 ? s.Pending[0].Message : null,
        }).ToList();
        var allPunching = SlabChecks.PunchingChecks(model, set);
        var punching = allPunching.Where(p => !p.Minor).Select(p => new PunchingInfo(p.Column, p.Plate,
            p.Position switch { PunchingPosition.Interior => "interno", PunchingPosition.Edge => "borda", _ => "canto" },
            p.Combination, R(p.Fsd, 2), R(p.Utilization), p.Ok, p.Result.NeedsReinforcement, Cm2(p.Result.AswRequired), p.Error)
            { Conectores = p.Result.Steel is null ? null : p.StudText }).ToList();
        // Lajes com cabos: as mesmas linhas da tela e do memorial (tensões no ato e em serviço, ELU e ELS-W que governam).
        var prestressed = SlabChecks.Prestressed(model, set).Select(r => new PrestressedSlabInfo(r.Plate, $"tensões, {r.Check.Situation}", r.Combination,
                r.Direction.ToString(), R(r.Check.Utilization), r.Ok, $"topo {R(r.Check.Top / 1000, 2)} e base {R(r.Check.Bottom / 1000, 2)} MPa ({r.Check.Item})"))
            .Concat(PrestressDesignSummary.Ultimate(SlabChecks.PrestressedUltimate(model, set)).Select(r => new PrestressedSlabInfo(r.Plate,
                $"flexão no ELU, faixa {r.Strip}, face {(r.Top ? "superior" : "inferior")}", r.Combination, r.Direction.ToString(), null, r.Ok,
                $"Md = {R(r.Md, 2)} kN·m em {R(r.Width, 2)} m, As = {Cm2(r.AsPerMeter)} cm²/m")))
            .Concat(SlabChecks.PrestressedShear(model, set).Select(r => new PrestressedSlabInfo(r.Plate, $"força cortante sem estribos (19.4.1), faixa {r.Strip}", r.Combination,
                r.Direction.ToString(), R(r.Utilization), r.Ok, $"VSd = {R(r.Vsd, 1)} e VRd1 = {R(r.Vrd1, 1)} kN/m"
                    + (r.ThicknessOk ? "" : $"; espessura menor que {R(r.Thickness.Minimum * 100, 0)} cm (13.2.4.1)"))))
            .Concat(PrestressDesignSummary.Cracking(SlabChecks.PrestressedCracking(model, set)).Select(r => new PrestressedSlabInfo(r.Plate,
                $"abertura de fissuras, faixa {r.Strip}, face {(r.Top ? "superior" : "inferior")}", r.Combination, r.Direction.ToString(),
                R(r.WkLimit > 0 ? r.Wk / r.WkLimit : 0), r.Ok, $"wk = {R(r.Wk * 1000, 3)} mm, limite {R(r.WkLimit * 1000, 2)} mm")))
            .ToList();
        return new ConcreteReport(source, members, total, slabs, punching, Messages(set),
            "NBR 6118:2023 nas combinações últimas do cálculo; quantitativo com as armaduras gravadas ou automáticas."
                + (allPunching.Count - punching.Count is > 0 and var minor ? $" Punção em pilar com viga estreita: {minor} encontro(s) abaixo de metade da resistência, fora da lista." : ""))
        {
            Protendidas = prestressed,
            Paredes = [.. SlabChecks.Walls(model, set).Select(r => new WallInfo(r.Plate, r.Name, R(r.Thickness * 1000, 1), $"{r.Front} / {r.Back}",
                Cm2(r.VerticalFront), Cm2(r.VerticalBack), Cm2(r.HorizontalFront), Cm2(r.HorizontalBack), r.BarText, R(r.Compression, 1), R(r.Lambda, 1),
                R(r.Wk * 1000, 3), R(r.Deflection * 1000, 1), R(r.DeflectionLimit * 1000, 1), R(r.ShearUtilization), r.Issue,
                r.Fire is not { } f ? null : f.Error ?? $"{(f.Ok ? "atende" : "NÃO ATENDE")} a {f.Minutes} min: espessura {R(f.Height * 1000, 0)} e mínima {R(f.HeightNeeded * 1000, 0)} mm, c1 {R(f.C1 * 1000, 1)} e mínimo {R(f.C1Needed * 1000, 1)} mm (NBR 15200, 8.2.4)"))],
        };
    }
}

public static partial class AssistantReports
{
    // Malhas adotadas da laje como a tela as mostra: a gravada (formato 34) ou a escolha automática para a área de
    // cálculo com a mínima; o assistente só repete.
    private static List<string> Adopted(Core.Model.StructuralModel model, SlabFlexureRow s)
    {
        var saved = model.SlabReinforcements.FirstOrDefault(r => r.Plate == s.Plate);
        var (bx, by, tx, ty) = ConcreteMemberDesigner.SlabLayers(model, s.Plate,
            (Math.Max(s.AsBottomX, s.AsMinBottom), Math.Max(s.AsBottomY, s.AsMinBottom), Math.Max(s.AsTopX, s.AsMinTop), Math.Max(s.AsTopY, s.AsMinTop)));
        static string? Text(string name, Reacao.Codes.Concrete.Detailing.SlabLayer? l, object? stored) => l is null ? null
            : $"{name}: ϕ {l.Diameter * 1000:0.#} c/ {l.Spacing * 1000:0} mm ({(stored is null ? "automática" : "gravada")})";
        return [.. new[]
        {
            Text("inferior x", bx, saved?.BottomX), Text("inferior y", by, saved?.BottomY),
            Text("superior x", tx, saved?.TopX), Text("superior y", ty, saved?.TopY),
        }.OfType<string>()];
    }
}

/// <summary>Viga ou pilar de concreto: volume (m³), fôrma (m²), aço (kg) e se a armadura foi detalhada.</summary>
public sealed record ConcreteMemberInfo(int Barra, string Papel, double Volume, double Forma, double Aco, bool Detalhada);

/// <summary>Aço de uma bitola (mm) no modelo: comprimento (m) e massa (kg).</summary>
public sealed record BarTotal(double Bitola, double Comprimento, double Massa);

/// <summary>Totais: volume (m³), fôrma (m²), aço (kg), taxa (kg/m³ das barras detalhadas) e aço por bitola.</summary>
public sealed record ConcreteTotal(double Volume, double Forma, double Aco, double Taxa, IReadOnlyList<BarTotal> PorBitola);

/// <summary>
/// Flexão de uma laje maciça: espessura (mm), momentos de cálculo de Wood e Armer (kN·m/m) e armaduras de cálculo e
/// mínimas (cm²/m), nas direções locais da malha; ou o erro que impediu.
/// </summary>
public sealed record SlabInfo(int Laje, string Nome, double Espessura, double MdInferiorX, double MdInferiorY, double MdSuperiorX, double MdSuperiorY,
    double AsInferiorX, double AsInferiorY, double AsSuperiorX, double AsSuperiorY, double AsMinInferior, double AsMinSuperior, string? Erro)
{
    /// <summary>Malhas adotadas por face e direção (gravadas ou automáticas), em mm.</summary>
    public IReadOnlyList<string> Adotadas { get; init; } = [];

    /// <summary>γn da laje em balanço, já nos momentos, ou o uso que a espessura permite; nulo nas outras.</summary>
    public string? Observacao { get; init; }
}

/// <summary>Punção num pilar (19.5): posição, combinação, F_Sd (kN), aproveitamento, se a biela atende e a armadura por contorno (cm²).</summary>
public sealed record PunchingInfo(int Pilar, int Laje, string Posicao, string Combinacao, double Fsd, double Aproveitamento, bool Atende,
    bool PedeArmadura, double ArmaduraPorContorno, string? Erro)
{
    /// <summary>Linhas radiais × conectores por linha, bitola (mm), s0 e sr (cm).</summary>
    public string? Conectores { get; init; }
}

/// <summary>O concreto do modelo.</summary>
public sealed record ConcreteReport(string Arquivo, IReadOnlyList<ConcreteMemberInfo> Barras, ConcreteTotal? Total, IReadOnlyList<SlabInfo> Lajes,
    IReadOnlyList<PunchingInfo> Puncao, IReadOnlyList<MessageInfo> Mensagens, string Aviso)
{
    /// <summary>Verificações das lajes com cabos de pós-tração; vazia sem cabos.</summary>
    public IReadOnlyList<PrestressedSlabInfo> Protendidas { get; init; } = [];

    /// <summary>Paredes de concreto do modelo; vazia sem elas.</summary>
    public IReadOnlyList<WallInfo> Paredes { get; init; } = [];
}

/// <summary>
/// Parede de concreto: espessura (mm), para que lado cada face olha, armaduras (cm²/m) na ordem dessas faces, barras sugeridas, maior
/// compressão vertical (kN/m), esbeltez, fissura (mm), flecha total e limite (mm), VSd/VRd1, o que não atende e a situação de incêndio (nula sem TRRF no critério).
/// </summary>
public sealed record WallInfo(int Parede, string Nome, double Espessura, string Faces, double AsVerticalFace1, double AsVerticalFace2,
    double AsHorizontalFace1, double AsHorizontalFace2, string Barras, double Compressao, double Esbeltez, double Fissura, double Flecha, double LimiteFlecha, double Cortante, string? Problema, string? Incendio);

/// <summary>
/// Uma verificação de laje protendida: o que é, combinação ou situação, direção dos cabos, aproveitamento (nulo no ELU,
/// que dá a armadura) e se atende, com o detalhe dos números.
/// </summary>
public sealed record PrestressedSlabInfo(int Laje, string Verificacao, string Combinacao, string Direcao, double? Aproveitamento, bool Atende, string Detalhe);
