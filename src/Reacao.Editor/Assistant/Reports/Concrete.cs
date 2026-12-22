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
    public static ConcreteReport Concrete(ModelDocument document, string source)
    {
        var set = AnalysisRunner.Run(document, version: 0);
        if (set.Model is null)
            return new ConcreteReport(source, [], null, [], [], Messages(set), "O modelo não foi calculado: veja as mensagens.");
        var model = ModelBridge.ToModel(document);
        var flexure = SlabChecks.Flexure(model, set);
        var q = ConcreteMemberDesigner.Quantities(model, new ResultDesignForces(set),
            slabSteel: flexure.ToDictionary(s => s.Plate, s => (s.AsBottomX, s.AsBottomY, s.AsTopX, s.AsTopY)), slabMoments: SlabChecks.Moments(model, set));
        static double R(double v, int digits = 3) => Math.Round(v, digits);
        static double Cm2(double m2) => Math.Round(m2 * 1e4, 2);

        var members = q.Members.Select(m => new ConcreteMemberInfo(m.MemberId, m.Role.ToString(), R(m.Volume), R(m.Formwork), R(m.SteelMass, 1),
            m.Marks.Count > 0)).ToList();
        var total = members.Count == 0 ? null : new ConcreteTotal(R(q.Volume), R(q.Formwork), R(q.SteelMass, 1), R(q.Rate, 1),
            [.. q.Summary.Select(l => new BarTotal(Math.Round(l.Diameter * 1000, 1), R(l.Length, 2), R(l.Mass, 1)))]);
        var slabs = flexure.Select(s => new SlabInfo(s.Plate, s.Name, R(s.Thickness * 1000, 1),
            R(s.MdBottomX, 2), R(s.MdBottomY, 2), R(s.MdTopX, 2), R(s.MdTopY, 2),
            Cm2(s.AsBottomX), Cm2(s.AsBottomY), Cm2(s.AsTopX), Cm2(s.AsTopY), Cm2(s.AsMinBottom), Cm2(s.AsMinTop), s.Error)
        {
            Adotadas = s.Error is null ? Adopted(model, s) : [],
        }).ToList();
        var punching = SlabChecks.PunchingChecks(model, set).Select(p => new PunchingInfo(p.Column, p.Plate,
            p.Position switch { PunchingPosition.Interior => "interno", PunchingPosition.Edge => "borda", _ => "canto" },
            p.Combination, R(p.Fsd, 2), R(p.Utilization), p.Ok, p.Result.NeedsReinforcement, Cm2(p.Result.AswRequired))).ToList();
        return new ConcreteReport(source, members, total, slabs, punching, Messages(set),
            "NBR 6118:2023 nas combinações últimas do cálculo; quantitativo com as armaduras gravadas ou automáticas.");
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
}

/// <summary>Punção num pilar (19.5): posição, combinação, F_Sd (kN), aproveitamento, se a biela atende e a armadura por contorno (cm²).</summary>
public sealed record PunchingInfo(int Pilar, int Laje, string Posicao, string Combinacao, double Fsd, double Aproveitamento, bool Atende,
    bool PedeArmadura, double ArmaduraPorContorno);

/// <summary>O concreto do modelo.</summary>
public sealed record ConcreteReport(string Arquivo, IReadOnlyList<ConcreteMemberInfo> Barras, ConcreteTotal? Total, IReadOnlyList<SlabInfo> Lajes,
    IReadOnlyList<PunchingInfo> Puncao, IReadOnlyList<MessageInfo> Mensagens, string Aviso);
