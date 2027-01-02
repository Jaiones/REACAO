using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Corbels;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Core.Model;
using Reacao.Codes.Concrete.Stairs;
using Reacao.Codes.Concrete.Walls;

namespace Reacao.Editor.Assistant;

public static partial class AssistantReports
{
    /// <summary>Tipos aceitos por <see cref="ConcreteElement"/> e os dados de cada um (m, kN, kN/m², kN/m³, graus, MPa).</summary>
    public static readonly IReadOnlyDictionary<string, string[]> ElementData = new Dictionary<string, string[]>
    {
        ["muro"] = ["altura", "fuste", "ponta", "talao", "base", "peso_solo", "atrito_solo", "atrito_base", "solo_admissivel", "sobrecarga?", "fck"],
        ["consolo"] = ["fd", "hd", "a", "b", "h", "d", "apoio", "fck", "carga_indireta?", "gama_n?", "tipo_apoio?", "cobrimento?"],
        ["dente_gerber"] = ["fd", "hd", "a", "suspensao", "b", "h", "d", "apoio", "fck", "gama_n?", "tipo_apoio?", "cobrimento?"],
        ["calice"] = ["nd", "md", "vd", "h", "b", "embutimento", "altura_colarinho?", "espessura", "folga", "interface", "fck", "gama_n?", "cobrimento?", "sapata_a?", "sapata_b?", "fundo?", "taxa?"],
        ["furo_viga"] = ["tamanho", "ate_face", "ate_apoio", "ate_proximo?", "zona_tracionada", "h", "cobrimento"],
        ["escada"] = ["vao", "espelho", "piso", "h", "revestimento", "uso", "fck", "patamar_inicio?", "patamar_fim?"],
    };

    /// <summary>
    /// Elementos de concreto calculados à parte do modelo, com as mesmas contas do módulo Concreto: muro de arrimo em
    /// balanço (<see cref="RetainingWall"/>), consolo e dente Gerber (<see cref="Corbel"/>, NBR 6118, 22.5), cálice
    /// de fundação (<see cref="SocketFoundation"/>, NBR 9062, 7.7), furo em viga (<see cref="BeamHoles"/>, 13.2.5.1) e escada biapoiada com patamares (<see cref="Stair"/>). A situação
    /// nunca é só "atende" quando a conta deixa parte da norma de fora: a lista NaoVerificado diz o quê.
    /// </summary>
    public static ElementReport ConcreteElement(string tipo, IReadOnlyDictionary<string, double> dados)
    {
        var kind = (tipo ?? "").Trim().ToLowerInvariant();
        if (!ElementData.TryGetValue(kind, out var keys))
            throw new ProposalException($"Tipo \"{tipo}\" desconhecido: use {string.Join(", ", ElementData.Keys)}.");
        var missing = keys.Where(k => !k.EndsWith('?') && !dados.ContainsKey(k)).ToList();
        if (missing.Count > 0)
            throw new ProposalException($"Faltam dados de {kind}: {string.Join(", ", missing)}.");
        double V(string k, double fallback = double.NaN) => dados.TryGetValue(k, out var v) ? v : fallback;
        try
        {
            return kind switch
            {
                "muro" => Wall(V),
                "consolo" => CorbelReport("consolo", V, gerber: false),
                "dente_gerber" => CorbelReport("dente Gerber", V, gerber: true),
                "calice" => Socket(V),
                "furo_viga" => Hole(V),
                _ => StairReport(V),
            };
        }
        catch (Exception e) when (e is ArgumentException)
        {
            throw new ProposalException(e.Message);
        }
    }

    private static ElementReport Wall(Func<string, double, double> v)
    {
        var g = new RetainingWallGeometry(v("altura", double.NaN), v("fuste", double.NaN), v("ponta", double.NaN), v("talao", double.NaN), v("base", double.NaN));
        var soil = new RetainingSoil(v("peso_solo", double.NaN), v("atrito_solo", double.NaN), v("atrito_base", double.NaN),
            v("solo_admissivel", double.NaN), v("sobrecarga", 0));
        var r = RetainingWall.Check(g, soil, new ConcreteDesignParameters(v("fck", double.NaN)));
        var checks = new List<ElementCheck>
        {
            new("Tombamento em torno da ponta (fator ≥ 2,0, prática da NBR 11682)", R(r.Overturning), r.Overturning >= 2.0),
            new("Deslizamento pelo atrito da base (fator ≥ 1,5, prática da NBR 11682)", R(r.Sliding), r.Sliding >= 1.5),
            new("Maior pressão na base (kPa) contra a admissível", double.IsFinite(r.MaxPressure) ? R(r.MaxPressure) : null,
                r.MaxPressure <= soil.AllowablePressure),
            new("Cortante sem estribos do fuste, da ponta e do talão, Vd ≤ VRd1 (19.4.1), pior aproveitamento",
                R(new[] { r.StemVd / r.StemVRd1, r.ToeVd / Math.Max(r.ToeVRd1, 1e-9), r.HeelVd / Math.Max(r.HeelVRd1, 1e-9) }.Max()), r.ShearOk),
            new($"Barras com fissura até {R(r.CrackLimit * 1000).ToString(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))} mm no fuste, na ponta e no talão (17.3.3.2, cobrimento de 4 cm), maior abertura (mm)",
                r.CrackOk ? R(new[] { r.StemBars, r.ToeBars, r.HeelBars }.Max(x => x?.Crack ?? 0) * 1000) : null, r.CrackOk),
            new("Ancoragem das barras do fuste na base, com a dobra para a ponta (9.4.2.5), dobra (m)", r.StemBars is { } s ? R(s.Bend) : null, r.AnchorageOk),
        };
        static IEnumerable<ElementValue> Bars(string where, WallBars? x) => x is null ? [] :
            [new($"φ das barras {where}", x.Diameter * 1000, "mm"), new($"Espaçamento das barras {where}", R(x.Spacing), "m"), new($"Distribuição {where} (Tabela 19.1)", Cm2(x.Distribution), "cm²/m")];
        return Element("muro de arrimo", checks,
            [new("Ka (Rankine)", R(r.Ka), ""), new("Md no pé do fuste", R(r.StemMd), "kN·m/m"), new("As do fuste, face da terra (17.2.2)", Cm2(r.StemSteel), "cm²/m"),
             new("Md da ponta", R(r.ToeMd), "kN·m/m"), new("As inferior da ponta (17.2.2)", Cm2(r.ToeSteel), "cm²/m"),
             new("Md do talão (positivo traciona em cima)", R(r.HeelMd), "kN·m/m"), new("As do talão (17.2.2)", Cm2(r.HeelSteel), "cm²/m"),
             .. Bars("do fuste", r.StemBars), .. Bars("da ponta", r.ToeBars), .. Bars("do talão", r.HeelBars)],
            ["empuxo passivo à frente (desprezado, a favor da segurança)",
             g.Toe > 0 ? "nó do fuste com a base" : "nó do fuste com a base, que a terra abre no muro sem ponta (arme à mão)",
             "estabilidade global do talude e drenagem"]);
    }

    private static ElementReport CorbelReport(string name, Func<string, double, double> v, bool gerber)
    {
        var c = new ConcreteDesignParameters(v("fck", double.NaN));
        var (fd, hd, a, b, h, d, bearing) = (v("fd", double.NaN), v("hd", double.NaN), v("a", double.NaN), v("b", double.NaN),
            v("h", double.NaN), v("d", double.NaN), v("apoio", double.NaN));
        var gn = v("gama_n", Corbel.AdditionalFactor);
        var type = v("tipo_apoio", 0);
        if (type is not (0 or 1 or 2 or 3 or 4 or 5 or 6))
            throw new ArgumentException("tipo_apoio vai de 1 a 6 (ou 0, com a hd calculada).");
        CorbelSupport? support = type > 0 ? (CorbelSupport)((int)type - 1) : null;
        var r = gerber ? Corbel.Gerber(fd, hd, a, v("suspensao", double.NaN), b, h, d, bearing, c, gammaN: gn, support: support)
            : Corbel.Design(fd, hd, a, b, h, d, bearing, c, indirect: v("carga_indireta", 0) != 0, gammaN: gn, support: support);
        var checks = new List<ElementCheck>
        {
            new("Inclinação da biela, tg θ entre 0,57 e 2 (22.3.1)", R(r.TanTheta), r.AngleOk),
            new("Biela e contato sob o apoio contra fcd3 do nó CCT (22.3.2), aproveitamento", R(r.StrutStress / r.StrutLimit), r.StrutStress <= r.StrutLimit),
        };
        if (r.VeryShort)
            checks.Add(new("Consolo muito curto: τwd contra τwu (NBR 9062, 7.3.4.2), aproveitamento", R(r.ShearStress / r.ShearLimit), r.ShearStress <= r.ShearLimit));
        var layout = CorbelLayout.Of(r, a, b, h, d, bearing, v("cobrimento", 0.03));
        checks.Add(new("Arranjo do tirante e da costura (NBR 9062, 7.3.3): altura útil com as barras, m", R(layout?.EffectiveDepth ?? 0), layout?.EffectiveDepth >= d - 0.0005));
        var outside = new List<string> { "ancoragem do tirante (22.5.1.4.1 e 22.5.2.4.3): confira se o comprimento dado cabe no pilar ou na viga", "aparelho de apoio" };
        if (support is null && hd < Corbel.MinimumHorizontal(fd, CorbelSupport.Elastomer))
            outside.Insert(0, "Hd = 0 ou abaixo de 0,16·Fd: a força horizontal mínima no topo (NBR 9062, 7.3.9: 0,16·Fd no elastômero a 0,8·Fd na junta a seco) não foi considerada; informe tipo_apoio ou hd");
        if (gn < Corbel.AdditionalFactor)
            outside.Insert(0, $"γn = {R(gn)}, abaixo do mínimo de 1,2 da NBR 6118 (22.2): só vale se as cargas já o trazem ou no pré-moldado da NBR 9062 (7.3.1.1)");
        return Element(name, checks,
            [new("γn aplicado a fd e hd (NBR 6118, 22.2)", R(gn), ""), new("Força no tirante", R(r.Tie), "kN"), new("Braço z", R(r.Lever), "m"), new("As do tirante", Cm2(r.TieSteel), "cm²"),
             new("Costura (22.5.1.4.3 e NBR 9062, 7.3.6)", Cm2(r.Stitching), "cm²"), new("Suspensão (22.5.1.4.4)", Cm2(r.Suspension), "cm²"),
             new("Hd usada, com γn (NBR 9062, 7.3.9)", R(r.Horizontal), "kN"),
             .. layout is null ? Array.Empty<ElementValue>() : [new($"Barras do tirante, φ {layout.Diameter * 1000:0.#} mm em alças horizontais", layout.Count, ""),
                new($"Estribos horizontais de costura, φ {layout.StitchDiameter * 1000:0.#} mm", layout.StitchCount, ""), new("Estribos verticais (NBR 9062, 7.3.7.2)", Cm2(layout.VerticalSteel), "cm²"),
                new("a2 mínimo, do aparelho à ponta (7.3.3.4)", R(layout.EdgeDistance), "m"), new("Comprimento mínimo do consolo", R(layout.Length), "m"), new("Altura mínima na ponta (7.3.3.1)", R(layout.TipHeight), "m"),
                new(gerber ? "Ancoragem do tirante na viga, reto, a partir de (dvig − d) depois do primeiro estribo de suspensão (7.4.4.2)" : "Ancoragem do tirante no pilar, reto, a partir da face", R(layout.TieAnchorage(r, c, false)), "m"),
                new("A mesma ancoragem com gancho e cobrimento de 3φ ao lado dele", R(layout.TieAnchorage(r, c, true)), "m"),
                .. gerber ? [new ElementValue("Entrada dos estribos horizontais na viga (7.4.5.1)", R(layout.StitchPenetration(c)), "m")] : Array.Empty<ElementValue>()]],
            outside);
    }

    private static ElementReport Socket(Func<string, double, double> v)
    {
        double X(string k) => v(k, double.NaN);
        if (X("interface") is not (1 or 2 or 3))
            throw new ArgumentException("interface é 1 (lisa), 2 (rugosa) ou 3 (com chaves de cisalhamento).");
        var (kind, embedment, gn) = ((SocketInterface)((int)X("interface") - 1), X("embutimento"), v("gama_n", SocketFoundation.AdditionalFactor));
        var r = SocketFoundation.Design(X("nd"), X("md"), X("vd"), X("h"), X("b"), embedment, X("espessura"), X("folga"), kind, new ConcreteDesignParameters(X("fck")), gammaN: gn,
            collar: v("altura_colarinho", embedment));
        var keyed = kind == SocketInterface.Keyed;
        var checks = new List<ElementCheck>
        {
            new("Embutimento mínimo, m (NBR 9062, Tabela 15 e 7.7.2.4)", R(r.MinimumEmbedment), embedment >= r.MinimumEmbedment - 1e-9),
            new(keyed ? "Compressão na parede do colarinho como seção vazada (7.7.4.2), aproveitamento" : "Compressão do pilar na parede, até 0,4·fcd (7.7.3.6), aproveitamento", R(r.WallStress / r.WallLimit), r.WallOk),
        };
        if (!keyed)
            checks.AddRange([new("Parede longitudinal como consolo, tg β até 2 (22.3.1)", R(r.TanBeta), r.AngleOk), new("Biela da parede longitudinal contra fcd1 (22.3.2), aproveitamento", R(r.StrutStress / r.StrutLimit), r.StrutOk)]);
        var (concrete, cover, collar) = (new ConcreteDesignParameters(X("fck")), v("cobrimento", 0.03), v("altura_colarinho", embedment));
        var bars = SocketBars.Of(r, X("h"), X("b"), embedment, X("espessura"), X("folga"), cover, kind, collar);
        checks.Add(new("Barras do colarinho cabem na parede, com o cobrimento (7.7.5.6)", null, bars is not null));
        var footing = double.IsFinite(X("sapata_a")) && double.IsFinite(X("sapata_b")) && double.IsFinite(X("fundo"));
        if (footing)
        {
            var p = SocketFoundation.Punching(r, X("nd"), X("md"), X("vd"), X("h"), X("b"), embedment, X("espessura"), X("folga"), kind, X("sapata_a"), X("sapata_b"), X("fundo"), cover,
                v("taxa", SocketFoundation.LeastSlabSteel), concrete);
            checks.Add(new("Punção da sapata, no pior contorno (NBR 6118, 19.5; NBR 9062, 7.7.4.6), aproveitamento", R(p.Utilization), p.Utilization <= 1 + 1e-9));
        }

        return Element("cálice de fundação", checks,
            [new("Md/(Nd·h)", R(r.Eccentricity), ""), new("γn aplicado ao colarinho (7.7.1.2)", R(gn), ""), new("Força na parede frontal, Hsfd, com γn", R(r.Front), "kN"),
             .. keyed ? [new ElementValue("Força na parede posterior, Hspd, com γn", R(r.Rear), "kN")] : Array.Empty<ElementValue>(),
             new("Armadura horizontal principal em cada parede, soma dos dois ramos, no terço de cima", Cm2(r.HorizontalSteel), "cm²"),
             new(keyed ? "Armadura vertical em cada parede transversal" : "Armadura vertical principal em cada canto", Cm2(r.VerticalSteel), "cm²"),
             new("Estribos horizontais em cada parede, abaixo do terço de cima", Cm2(r.HorizontalStirrups), "cm²"), new("Estribos verticais em cada parede longitudinal", Cm2(r.VerticalStirrups), "cm²"),
             new(keyed ? "Comprimento para emendar a armadura do pilar com a do colarinho (7.7.5.4)" : "Comprimento para ancorar a armadura do pilar (7.7.5.4)", R(r.Anchorage), "m"),
             new(keyed ? "Força na fundação, pela área de fora do colarinho" : "Força na fundação sob o pilar, Nbd", R(r.Base), "kN"),
             .. bars is null ? Array.Empty<ElementValue>() : SocketBarValues(bars, bars.MainAnchorage(r, concrete, kind))],
            ["flexão oblíqua: um plano por vez; calcule os dois e some as armaduras", "ancoragem ou emenda da armadura do pilar no comprimento dado", footing ? "flexão da fundação" : "punção (informe sapata_a, sapata_b e fundo) e flexão da fundação (fundo de 20 cm no mínimo)",
             "montagem, com o pilar preso por cunhas (7.7.6)"]);
    }

    private static IEnumerable<ElementValue> SocketBarValues(SocketBars b, double anchorage) =>
        [new("Pares de quadros no terço de cima (um por fora e um por dentro)", b.TopPairs, ""), new("φ desses quadros", b.TopDiameter * 1000, "mm"), new("Espaçamento deles", R(b.TopSpacing), "m"),
         new("Pares de quadros abaixo do terço de cima", b.LowPairs, ""), new("φ desses quadros de baixo", b.LowDiameter * 1000, "mm"), new("Espaçamento dos de baixo", R(b.LowSpacing), "m"),
         new("Barras verticais em cada canto", b.MainPerCorner, ""), new("φ das barras de canto", b.MainDiameter * 1000, "mm"), new("Ancoragem das barras de canto na sapata, com gancho", R(anchorage), "m"),
         new("Barras verticais em cada parede, nas duas faces", b.WallBars, ""), new("φ das barras da parede", b.WallDiameter * 1000, "mm"), new("Espaçamento das barras da parede", R(b.WallSpacing), "m")];

    private static ElementReport Hole(Func<string, double, double> v)
    {
        var hole = new BeamHole(v("tamanho", double.NaN), v("ate_face", double.NaN), v("ate_apoio", double.NaN),
            v("ate_proximo", double.PositiveInfinity), v("zona_tracionada", double.NaN) != 0);
        var r = BeamHoles.Check(hole, v("h", double.NaN), v("cobrimento", double.NaN));
        var checks = new List<ElementCheck> { new("Distância do furo à face: 5 cm e 2·cobrimento (13.2.5.1)", null, r.Allowed) };
        var outside = new List<string> { "armaduras não cortadas pelo furo (13.2.5.1 d), fica com o detalhamento" };
        if (!r.Exempt)
            outside.Insert(0, $"seção remanescente da viga no furo: não dispensada (condições {string.Join(", ", r.Failed.Where(f => f != "face"))} de 13.2.5.1) e não calculada");
        return Element("furo em viga", checks, [], outside);
    }

    private static ElementReport StairReport(Func<string, double, double> v)
    {
        var segments = new List<StairSegment>();
        if (v("patamar_inicio", 0) > 0) segments.Add(StairSegment.Landing(v("patamar_inicio", 0)));
        segments.Add(new StairSegment(v("vao", double.NaN), v("espelho", double.NaN), v("piso", double.NaN)));
        if (v("patamar_fim", 0) > 0) segments.Add(StairSegment.Landing(v("patamar_fim", 0)));
        var r = Stair.Design(segments, v("h", double.NaN), v("revestimento", double.NaN), v("uso", double.NaN), new ConcreteDesignParameters(v("fck", double.NaN)));
        var checks = new List<ElementCheck>
        {
            new("Cortante sem estribos, Vd ≤ VRd1 (19.4.1), aproveitamento", R(r.Vd / r.VRd1), r.ShearOk),
            new("Armadura dentro do máximo de 4 % (17.3.5.2.4)", null, !r.Main.ExceedsMaximum),
        };
        return Element("escada", checks,
            [new("Carga de serviço por m² de projeção", R(r.Load), "kN/m²"), new("Md", R(r.Md), "kN·m/m"), new("Vd", R(r.Vd), "kN/m"),
             new("As principal (17.2.2, com a mínima)", Cm2(r.Main.As), "cm²/m"), new("Distribuição (Tabela 19.1)", Cm2(r.Distribution), "cm²/m")],
            ["flecha e fissuração (ELS)", "vibração", "patamar apoiado em três bordas (calculado como faixa)", "escada em L ou U: só cada vão, na direção do lance"]);
    }

    private static ElementReport Element(string name, List<ElementCheck> checks, List<ElementValue> values, IReadOnlyList<string> outside)
    {
        var status = checks.Any(c => !c.Atende) ? "não atende" : outside.Count > 0 ? AtendeComPendencia : "atende";
        return new ElementReport(name, status, checks, values, outside);
    }

    private static double R(double x) => Math.Round(x, 3);

    private static double Cm2(double m2) => Math.Round(m2 * 1e4, 2);
}

/// <summary>
/// Elemento de concreto calculado à parte: situação (atende, atende com pendência, não atende), as verificações feitas,
/// os valores do cálculo e o que a conta não cobre.
/// </summary>
public sealed record ElementReport(string Elemento, string Situacao, IReadOnlyList<ElementCheck> Verificacoes,
    IReadOnlyList<ElementValue> Valores, IReadOnlyList<string> NaoVerificado);

/// <summary>Uma verificação: o que, o valor comparado (nulo quando é só sim ou não) e se atende.</summary>
public sealed record ElementCheck(string Verificacao, double? Valor, bool Atende);

public sealed record ElementValue(string Nome, double Valor, string Unidade);
