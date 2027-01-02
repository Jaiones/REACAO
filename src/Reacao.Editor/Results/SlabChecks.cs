using System.Globalization;
using System.Text.RegularExpressions;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Editor.Results;

/// <summary>
/// Armadura de flexão de uma laje maciça (NBR 6118:2023, 14.7 e 19.3.3.2): o maior momento de Wood e Armer de cada
/// direção e face entre as cascas da laje e as combinações últimas, a armadura de cálculo e a adotada (a maior entre a
/// de cálculo e a mínima). Momentos em kN·m/m, armaduras em m²/m, nas direções locais da malha.
/// </summary>
public sealed record SlabFlexureRow(int Plate, string Name, double Thickness, double D,
    double MdBottomX, double MdBottomY, double MdTopX, double MdTopY,
    double AsBottomX, double AsBottomY, double AsTopX, double AsTopY, double AsMinBottom, double AsMinTop, string? Error)
{
    public bool Ok => Error is null;

    /// <summary>
    /// Maior As necessária (com a mínima) sobre a da malha gravada (formato 34), entre as camadas gravadas; 0 sem malha
    /// gravada. Acima de 1 a malha gravada não atende, mesmo com o cálculo da laje feito (<see cref="Ok"/>).
    /// </summary>
    public double MeshUtilization { get; init; }

    /// <summary>
    /// Algum momento passa do limite de x/d (14.6.4.3) e pede armadura de compressão, que a laje não detalha: a As de
    /// tração mostrada não basta sozinha.
    /// </summary>
    public bool NeedsCompressionSteel { get; init; }

    /// <summary>
    /// Maior VSd/VRd1 (19.4.1, laje sem armadura transversal) entre as cascas, as duas direções e as combinações últimas,
    /// com a cortante da casca por metro e a armadura de flexão adotada nela. Acima de 1 a laje pede armadura transversal
    /// (19.4.2), que o programa não dimensiona: aumente a espessura.
    /// </summary>
    public double ShearUtilization { get; init; }

    /// <summary>Combinação da maior <see cref="ShearUtilization"/>.</summary>
    public string ShearCombination { get; init; } = "";

    /// <summary>
    /// Maior lado das cascas em volta dos pilares com viga (m), quando passa da altura útil e a cortante já usa metade de VRd1: a malha
    /// grossa lê a cortante abaixo da real ali.
    /// </summary>
    public double? CoarseMesh { get; init; }

    /// <summary>O que falta conferir na laje que atende: código (para a tela) e texto.</summary>
    public IReadOnlyList<(string Code, string Message)> Pending => MeshOk && CoarseMesh is { } side
        ? [("LAJE_MALHA_GROSSA", string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), $"A malha junto aos pilares com viga chega a {side:0.00} m, mais que a altura útil ({D:0.00} m): a cortante ali sai abaixo da real. Calcule de novo com a malha desta laje em até {Math.Floor(D * 20) / 20:0.00} m."))]
        : [];

    /// <summary>
    /// Pré-laje: maior τSd/τRd no contato entre a placa e a capa (NBR 9062:2017, 6.3.3 e 6.3.4, superfície áspera e sem armadura de costura),
    /// ao longo das placas; 0 nas outras lajes.
    /// </summary>
    public double InterfaceUtilization { get; init; }

    /// <summary>Combinação da maior <see cref="InterfaceUtilization"/>.</summary>
    public string InterfaceCombination { get; init; } = "";

    /// <summary>Altura útil da armadura de cima em y, na pré-laje; nula = <see cref="D"/> menos uma barra.</summary>
    public double? DepthY { get; init; }

    /// <summary>γn da laje em balanço (NBR 6118:2023, 13.2.4.1 e Tabela 13.2), já nos momentos e na cortante; 1 nas outras.</summary>
    public double GammaN { get; init; } = 1;

    /// <summary>
    /// Espessura mínima (13.2.4.1): 10 cm no balanço, 16 cm na laje lisa (14 cm com capitel em todos os pilares) e 7 cm nas
    /// outras, o valor de cobertura: entre 7 e 8 cm sai <see cref="RoofOnly"/>, porque o programa não sabe o uso da laje.
    /// </summary>
    public double MinimumThickness { get; init; }

    public bool ThicknessOk => Thickness >= MinimumThickness - 1e-9;

    /// <summary>
    /// Nenhuma bitola até h/8 (20.1), no menor espaçamento, cobre alguma das áreas: a laje sairia sem essas barras, ou com as
    /// da vizinha.
    /// </summary>
    public bool NoBars { get; init; }

    /// <summary>Entre 7 e 8 cm: a espessura só serve a laje de cobertura (13.2.4.1 a e b).</summary>
    public bool RoofOnly => Ok && ThicknessOk && Thickness < SlabGeometry.MinimumThickness(SolidSlabUse.Floor) - 1e-9;

    /// <summary>Cálculo feito, com a espessura mínima, sem armadura de compressão pendente, cortante sem estribos e com a malha gravada suficiente.</summary>
    public bool MeshOk => Ok && ThicknessOk && !NeedsCompressionSteel && !NoBars && ShearUtilization <= 1 + 1e-9 && InterfaceUtilization <= 1 + 1e-9 && MeshUtilization <= 1 + 1e-9;
}

/// <summary>Punção num pilar que apoia a laje sem vigas (NBR 6118:2023, 19.5), na combinação que governa.</summary>
/// <param name="Plate">A placa, ou a primeira delas quando várias se encontram no pilar.</param>
/// <param name="Position">Interno, borda ou canto, pelo ângulo de laje em volta do nó, somadas as placas que se encontram nele, e pelas bordas livres a menos de 2d do pilar.</param>
/// <param name="Fsd">Força de punção: o normal do pilar de baixo menos o do de cima, kN; no pilar que nasce na laje (radier), o normal dele.</param>
/// <param name="TendonLift">Σ Pk,inf·sen α dos cabos que atravessam C' (19.5.5), kN; a conta usa FSd − ela.</param>
/// <param name="Utilization">O maior entre τSd/τRd2 no contorno C e τSd/τRd1 no C' (acima de 1 no C' pede armadura de punção).</param>
public sealed partial record PunchingRow(int Column, int Plate, PunchingPosition Position, string Combination, double Fsd, double Msd1, double Msd2,
    PunchingResult Result, double Utilization, PunchingCase Case = PunchingCase.Plain, double TendonLift = 0)
{
    /// <summary>Reações das estacas sob o radier com centro dentro de C', que descem direto; a conta usa FSd menos elas (kN).</summary>
    public double PileRelief { get; init; }

    /// <summary>No radier sobre o solo, quanto a reação do solo perto do pilar alivia a força em C' (<see cref="Punching.SoilRelief"/>, kN).</summary>
    public double SoilRelief { get; init; }

    /// <summary>Disposição dos conectores, em português, para o memorial e o assistente; "—" sem armadura.</summary>
    public string StudText => Result.Steel is { } t
        ? string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), $"{t.Lines} linhas × {t.Contours} φ {t.Diameter * 1000:0.#}, s0 {t.S0 * 100:0.#} e sr {t.Sr * 100:0.#} cm") : "—";

    /// <summary>Comprimento do conector, entre os cobrimentos das duas faces, m.</summary>
    public double StudLength { get; init; }

    /// <summary>
    /// Posição dos conectores na lista de ferros; nula sem armadura ou sem disposição.
    /// shortcut: só a haste; as cabeças e a barra de montagem ficam fora da massa, até haver um conector de catálogo.
    /// </summary>
    public BarMark? Studs => Result.Steel is { } t && StudLength > 0 ? new BarMark($"CP{Column}", t.Diameter, t.Lines * t.Contours, StudLength) : null;

    /// <summary>Por que a punção não foi verificada (sem força do pilar, pilar sem dimensões ou que não é de concreto); nulo se foi.</summary>
    public string? Error { get; init; }

    /// <summary>A biela junto ao pilar não esmaga; a armadura de punção (se pedida) resolve o resto.</summary>
    public bool Ok => Error is null && Result.CrushingOk;
}

public enum PunchingPosition { Interior, Edge, Corner }

/// <summary>Como o pilar foi verificado: sem nada, com capitel ou ábaco (19.5.2.5), com aberturas a menos de 8d (19.5.2.6) sob viga-faixa bem mais larga que ele, sem ou com os estribos dela (<see cref="PunchingResult.TauRd1"/> é então o τRd3), ou com vigas estreitas no nó, só nos trechos de laje entre elas.</summary>
public enum PunchingCase { Plain, Capital, Openings, Band, BandTied, Framed }

/// <summary>Uma direção da nervurada em duas direções: altura útil (m), momentos (kN·m) e cortante (kN) por nervura, armaduras em m².</summary>
public sealed record RibSteel(double D, double MdPositive, double AsPositive, double MdNegative, double AsNegative, double Vd)
{
    /// <summary>Maior cortante junto das vigas da laje com força ou parede, fora dos pilares, kN por nervura; zero sem elas. Pede ancoragem além da carga uniforme.</summary>
    public double EdgeVd { get; init; }
}

/// <summary>
/// Nervurada, treliçada ou de vigota (NBR 6118:2023, 13.2.4.2): a nervura mais solicitada como viga T com mesa igual ao
/// entre-eixo, na envoltória das combinações últimas. Momentos (kN·m) e cortante (kN) por nervura, armaduras em m².
/// </summary>
/// <param name="Ribs">Nervuras da grelha do cálculo; 0 na nervurada em duas direções, calculada como casca equivalente.</param>
/// <param name="AsNegative">Armadura sobre o apoio (retângulo bw × h, mesa tracionada); 0 sem momento negativo.</param>
/// <param name="ShearUtilization">VSd/VRd1 (critério de laje) ou VSd/VRd2 (de viga, com <paramref name="AswPerS"/>).</param>
/// <param name="SolidMd">Maior momento por metro (kN·m/m) nas regiões maciças, verificadas como maciça de h = altura total; 0 sem região.</param>
/// <param name="SolidVd">Maior cortante por metro (kN/m) nas regiões maciças.</param>
/// <param name="SolidAs">Armadura de cima por metro da região maciça (m²/m), para <see cref="ConcreteMemberDesigner.RibbedRebars"/>: com
/// gancho na borda, aumentada para ancorar até a face do pilar de borda (9.4.2.5).</param>
/// <param name="SolidAsBottom">Armadura de baixo por metro da região maciça (m²/m), pelo momento positivo dentro dela.</param>
public sealed record RibbedSlabRow(int Plate, string Name, SlabType Type, int Ribs, double D, double MdPositive, double AsPositive,
    double MdNegative, double AsNegative, double Vd, double ShearUtilization, double? AswPerS, bool GeometryOk, bool FlexureOk, string? Error,
    double SolidMd = 0, double SolidVd = 0, double SolidAs = 0, double SolidAsBottom = 0)
{
    public bool Ok => Error is null && GeometryOk && FlexureOk && ShearUtilization <= 1 && Flange is not { Ok: false } && Service is not { Error: null, Ok: false };

    /// <summary>Mesa entre as nervuras, com entre-eixo acima de 65 cm (13.2.4.2) ou força concentrada nela; nulo nos outros casos.</summary>
    public RibFlange? Flange { get; init; }

    /// <summary>
    /// Nervurada em duas direções: a nervura de cada uma, x a das nervuras (<see cref="SlabSystem.Direction"/>) e y a outra; os
    /// campos da linha ficam com o maior das duas. Nulo na de uma direção.
    /// </summary>
    public (RibSteel X, RibSteel Y)? Ways { get; init; }

    /// <summary>
    /// Maior lado das cascas da região maciça (m), quando passa da altura útil e a cortante dela já usa metade de VRd1: a
    /// malha grossa lê até a metade da cortante junto ao pilar.
    /// </summary>
    public double? CoarseSolid { get; init; }

    /// <summary>Flecha e fissuras da nervura (nulo sem cálculo; com erro quando faltam as combinações de serviço).</summary>
    public SlabServiceRow? Service { get; init; }

    /// <summary>
    /// Verificações que não foram feitas ou que dependem de uma hipótese a conferir: a laje que passa sai "atende com
    /// pendência", nunca "atende" limpo. Código (para a tela) e texto.
    /// </summary>
    public IReadOnlyList<(string Code, string Message)> Pending { get; init; } = [];
}

/// <summary>
/// Lajes de concreto na tela da NBR 6118 (Interface B): flexão pelas cascas da malha e punção nos pilares que apoiam a
/// laje direto, a partir das combinações últimas calculadas. As contas são do Reacao.Codes (<see cref="WoodArmer"/>,
/// <see cref="SlabMinimumSteel"/>, <see cref="Punching"/>); aqui só se juntam os esforços do cálculo.
/// </summary>
public static partial class SlabChecks
{
    /// <summary>
    /// Nome da laje nas tabelas: o do modelo e, quando outra laje tem o mesmo nome (pano dividido no lançamento), com o id
    /// junto, para o leitor distinguir as linhas; "" sem nome (quem mostra usa L&lt;id&gt;).
    /// </summary>
    public static string NameOf(StructuralModel model, Plate plate) =>
        string.IsNullOrEmpty(plate.Name) ? "" : model.Plates.Count(p => p.Name == plate.Name) > 1 ? $"{plate.Name} (L{plate.Id})" : plate.Name;

    private const double Bar = 0.010; // bitola de referência da laje para a altura útil (eixo da 1ª camada a φ/2 do cobrimento)

    /// <summary>
    /// Lajes de concreto do documento com cascas no cálculo (as treliçadas e alveolares ficam de fora, e as com cabos vão
    /// para <see cref="PrestressedUltimate"/>: nas cascas delas o isostático do cabo entra como carga).
    /// </summary>
    public static IReadOnlyList<SlabFlexureRow> Flexure(StructuralModel document, ResultSet set) =>
        Reinforced(document).Select(p => FlexureOf(document, set, p, out _)).Select(r => r.Ok && document.SlabReinforcements.FirstOrDefault(x => x.Plate == r.Plate) is { } saved
            ? r with { MeshUtilization = new[] { (saved.BottomX, r.AsBottomX), (saved.BottomY, r.AsBottomY), (saved.TopX, r.AsTopX), (saved.TopY, r.AsTopY) }
                .Where(x => x.Item1 is not null).Select(x => x.Item2 / (Math.PI * x.Item1!.Diameter * x.Item1.Diameter / 4 / x.Item1.Spacing)).DefaultIfEmpty(0).Max() }
            : r).ToList();

    /// <summary>Punção nos pilares de concreto que apoiam as lajes sem viga chegando no nó, sob viga-faixa (<see cref="BandAt"/>) ou entre vigas estreitas (<see cref="FramedPunching"/>).</summary>
    public static IReadOnlyList<PunchingRow> PunchingChecks(StructuralModel document, ResultSet set)
    {
        var rows = new List<PunchingRow>();
        if (set.Plumb is null)
            return rows;
        var settings = ConcreteCriteria.ForSlabs(document).Punching;
        var forces = new ResultDesignForces(set);
        var ultimate = forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name).ToList();
        // Só quando um pilar pede: no prédio com vigas em todos os nós a flexão das lajes não é refeita à toa.
        List<(Plate Plate, SlabFlexureRow Flexure, Dictionary<int, (double Bx, double By, double Tx, double Ty)> PerShell)>? slabs = null;

        foreach (var node in document.Nodes)
        {
            var touching = document.Members.Where(m => m.Start == node || m.End == node).ToList();
            var columns = touching.Where(m => IsColumn(document, m)).ToList();
            // Pilar de aço ou madeira direto na laje: a punção existe, mas o contorno do perfil ou da placa não é conhecido.
            var other = touching.FirstOrDefault(m => !ConcreteMemberDesigner.IsConcrete(m.Material) && document.EffectiveDesign(m).Role == MemberRole.Column);
            // Com viga chegando no nó, a laje apoia na viga: não é punção. Só a viga-faixa, bem mais larga que o pilar, ainda pode ser furada por ele.
            var band = touching.Any(m => m != other && !IsColumn(document, m)) ? BandAt(document, node, touching) : null;
            if ((columns.Count == 0 && other is null) || (band is null && touching.Any(m => m != other && !IsColumn(document, m))))
                continue;
            slabs ??= band is not null ? null : [.. Slabs(document).Select(p => (Plate: p, Flexure: FlexureOf(document, set, p, out var perShell), PerShell: perShell)).Where(s => s.Flexure.Ok),
                .. SolidZones(document, set)];
            // As placas que se encontram no pilar trabalham como uma laje só: um contorno crítico, com a força inteira.
            var around = band is not null ? band.Plates.Select(p => (Plate: p with { Thickness = band.H }, Flexure: new SlabFlexureRow(p.Id, "", band.H, band.D, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, null) { DepthY = band.D },
                PerShell: new Dictionary<int, (double Bx, double By, double Tx, double Ty)>())).ToList() : slabs!.Where(s => OnPlane(s.Plate, node)).ToList();
            // Nervurada, treliçada ou steel deck direto no pilar: só a região maciça em volta dele leva a punção.
            if (band is null && document.Plates.FirstOrDefault(p => p is { Kind: PlateKind.Slab, System.IsSolid: false } && OnPlane(p, node) && around.All(s => s.Plate.Id != p.Id)) is { } hollow)
            {
                rows.Add(new((other ?? columns[0]).Id, hollow.Id, PunchingPosition.Interior, "", 0, 0, 0, new PunchingResult(0, 0, 0, 0, 0), 0) { Error = NoSolidZoneText });
                continue;
            }

            if (around.Count == 0)
                continue;
            var plate = around[0].Plate;
            var thickness = around.Min(s => s.Plate.Thickness);
            var thinnest = around.MinBy(s => s.Flexure.D + (s.Flexure.DepthY ?? s.Flexure.D - Bar));
            var concrete = new ConcreteDesignParameters(around.Select(s => Fck(s.Plate.Material)!.Value).Concat(band?.Wide.Select(m => Fck(m.Material)!.Value) ?? []).Min());
            var dx = thinnest.Flexure.D;
            var dy = thinnest.Flexure.DepthY ?? dx - Bar;
            // De que lado do nó está cada pilar, pela cota da outra ponta: a barra pode ter sido lançada de cima para baixo.
            var below = columns.FirstOrDefault(m => Other(m, node).Z < node.Z);
            var above = columns.FirstOrDefault(m => Other(m, node).Z > node.Z);
            PunchingRow Fail(int id, string error) => new(id, plate.Id, PunchingPosition.Interior, "", 0, 0, 0, new PunchingResult(0, 0, 0, 0, 0), 0) { Error = error };
            if (other is not null)
            {
                rows.Add(Fail(other.Id, "Pilar que não é de concreto direto na laje: punção não verificada."));
                continue;
            }

            if ((below ?? above) is not { } column)
                continue;
            if (column.Section.Bounds is not { } b)
            {
                rows.Add(Fail(column.Id, "O pilar não tem as dimensões da seção: punção não verificada."));
                continue;
            }

            // Pilar em L, T ou U: contorno em volta do polígono circunscrito à seção (19.5.2.6).
            var corners = ConcreteMemberDesigner.CompositeCorners(column);
            // c1 = largura (y local) e c2 = altura (z local) da seção; planta nos eixos dela, com o pilar girado ou não.
            var (c1, c2) = (b.YMax - b.YMin, b.ZMax - b.ZMin);
            // Pilar circular entra nas fórmulas com o quadrado de mesmo perímetro (πD/4): u0 = πD e u' = π(D + 4d), os do círculo, e
            // K = 0,6. O quadrado D × D tinha 27 % a mais em C e uns 11 % em C', contra a segurança.
            var (p1, p2) = ConcreteMemberDesigner.CircleOf(column) is { } circle ? (Math.PI * circle / 4, Math.PI * circle / 4) : (c1, c2);
            var plan = PlanOf(node, column);
            var center = new Vector3(node.X, node.Y, node.Z);
            // A caixa da seção em L ou T não tem o centro no nó, que é o centroide.
            (double X, double Y) Boxed(Vector3 p) => plan(p) is var q ? (q.X - (b.YMin + b.YMax) / 2, q.Y - (b.ZMin + b.ZMax) / 2) : default;
            if (band is null && around.Any(s => s.Plate.System is { IsSolid: false }) && !Covered([.. around.Select(s => s.Plate)], node, column, c1, c2, dx + dy))
            {
                rows.Add(Fail(column.Id, string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                    $"A região maciça da nervurada precisa passar da face do pilar pelo menos {dx + dy:0.00} m (2d), até o contorno C' da punção: aumente-a. Punção não verificada.")));
                continue;
            }

            var (position, edges) = PositionOf(around.Select(s => s.Plate).ToList(), node, corners is null ? plan : Boxed, c1, c2, 2 * (dx + dy) / 2);
            var perShell = around.SelectMany(s => s.PerShell).ToDictionary(kv => kv.Key, kv => kv.Value);
            var (rhoTop, rhoBottom) = (Rho(set.Plumb, node, perShell, thinnest.Flexure, dx, dy, false), Rho(set.Plumb, node, perShell, thinnest.Flexure, dx, dy, true));
            if (band is not null)
                (rhoTop, rhoBottom) = (BandRho(document, band, column, forces, false), BandRho(document, band, column, forces, true));
            var share = band is null ? (Y: 1.0, Z: 1.0) : SectionAxes(column) is var (ly, lz) ? (Y: BandShare(band, column, ly), Z: BandShare(band, column, lz)) : default;
            var (depth, tied) = band is null ? (1, 0) : BandDepth(document, band, node, column, c1, c2);
            var ties = band is null ? 0 : tied * BandTies(document, band, node, column, forces);
            var piles = below is null ? document.PileGroups.SelectMany(g => g.Nodes, (g, id) => (g.Diameter, Node: document.Nodes.FirstOrDefault(n => n.Id == id)))
                .Where(p => p.Node is not null && around.Any(s => OnPlane(s.Plate, p.Node))).ToList() : [];
            // Capitel ou ábaco em volta do pilar interno; senão, aberturas a menos de 8d do contorno C, em qualquer pilar.
            // shortcut: capitel só quando está inteiro numa placa; repartido entre placas fica de fora, a favor da segurança.
            var capital = band is null && position == PunchingPosition.Interior && around.Count == 1 ? Capital(plate, node, corners is null ? plan : Boxed, c1, c2, dx) : null;
            var openings = capital is null
                ? around.SelectMany(s => Openings(s.Plate, corners is null ? plan : Boxed, c1, c2, (dx + dy) / 2)).ToArray() : [];
            if (corners is not null && (capital is not null || openings.Length > 0))
            {
                rows.Add(Fail(column.Id, "Pilar em L, T ou U com capitel ou com abertura na laje a menos de 8d da face: punção não verificada."));
                continue;
            }

            if (openings.Any(o => o.MinX <= 0 && o.MaxX >= 0 && o.MinY <= 0 && o.MaxY >= 0))
            {
                rows.Add(Fail(column.Id, "O centro do pilar cai dentro de uma abertura da laje: punção não verificada."));
                continue;
            }

            SlabOpening[] turned = [.. openings.Select(o => new SlabOpening(o.MinY, o.MinX, o.MaxY, o.MaxX))]; // x ao longo de c2
            var kind = band is not null ? PunchingCase.Band : capital is not null ? PunchingCase.Capital : openings.Length > 0 ? PunchingCase.Openings : PunchingCase.Plain;
            // Laje protendida: os cabos inclinados que atravessam C' aliviam a força (19.5.5). Só no pilar interno; na borda
            // e no canto o contorno reduzido e a ancoragem perto pedem outro traçado, e a conta fica a favor da segurança.
            var lift = band is null && position == PunchingPosition.Interior && corners is null ? around.Sum(s => TendonLift(s.Plate, plan, p1, p2, (dx + dy) / 2)) : 0;
            // Só no pilar interno simples: na borda e no canto o contorno é cortado, e a conta fica a favor da segurança.
            var soil = below is null && kind == PunchingCase.Plain && position == PunchingPosition.Interior && corners is null && piles.Count == 0 && around.All(s => s.Plate.FoundationModulus is not null);
            PunchingRow? worst = null;
            PunchingResult? steel = null; // a maior armadura pode ser de outra combinação: a mínima segue FSd, não τSd/τRd1
            string? missing = ultimate.Count == 0 ? "Não há combinações últimas nos resultados: punção não verificada." : null;
            foreach (var combination in ultimate)
            {
                var bottom = below is null ? null : AtNode(forces, below, combination, node);
                var top = above is null ? null : AtNode(forces, above, combination, node);
                if ((below is not null && bottom is null) || (above is not null && top is null))
                {
                    missing = $"Sem a força do pilar na combinação {combination}: punção não verificada.";
                    break;
                }

                // Força dos pilares na laje, para cima positiva: o de baixo comprimido empurra para cima e o de cima, para baixo.
                // Na transição e no radier ela sai negativa, e a face tracionada é a de baixo.
                var upward = (top?.N ?? 0) - (bottom?.N ?? 0) - (band is null ? 0 : NarrowReactions(band, forces, combination, node));
                var reaction = Math.Abs(upward);
                var (rhoX, rhoY) = upward < 0 ? rhoBottom : rhoTop;
                var tendons = upward < 0 ? 0 : lift; // o cabo que sobe junto ao pilar só alivia a laje que apoia nele
                var relief = piles.Count == 0 || upward >= 0 || corners is not null ? 0 : PiledRaft.InsideC1(new RaftColumn(0, 0, p1, p2, reaction),
                    piles.Select(p => (At: plan(new(p.Node!.X, p.Node.Y, p.Node.Z)), p.Diameter, p.Node)).Select(p => new RaftPile(p.At.X, p.At.Y, p.Diameter, 0, PileReaction(set, combination, p.Node.Id) ?? 0, 0)),
                    (dx + dy) / 2).Sum(p => Math.Max(p.Design, 0));
                var msd1 = share.Y * Math.Abs((bottom?.Mz ?? 0) - (top?.Mz ?? 0));
                var msd2 = share.Z * Math.Abs((bottom?.My ?? 0) - (top?.My ?? 0));
                var ground = !soil || upward >= 0 ? 0
                    : Punching.SoilRelief(p1, p2, (dx + dy) / 2, reaction, msd1, msd2, NetSoilPressure(set, combination, [.. around.Select(s => s.Plate)], plan, p1, p2, dx + dy, node));
                var fsd = Math.Max(0, reaction - tendons - relief - ground);
                // Sentido do momento no plano perpendicular à borda: positivo quando a carga da laje cai para dentro do pilar, como
                // sob a gravidade; negativo, quando o vento o inverte e ele se soma à excentricidade do contorno reduzido.
                var (slabX, slabY) = plan(center + Unbalanced(forces, new[] { below, above }.OfType<Member>(), combination, node) * (upward < 0 ? -1 : 1));
                (slabX, slabY) = (share.Y * slabX, share.Z * slabY);
                double Sense(double moment, (bool AlongC1, int Inward) e) => e.Inward * (e.AlongC1 ? slabX : slabY) > 0 ? moment : -moment;
                (PunchingResult Result, double Utilization) At(double force) => position switch
                {
                    _ when corners is not null => OutlineCases(corners, position, edges, slabX, slabY).Select(o => Plain(position switch
                    {
                        PunchingPosition.Corner => Punching.CornerOutline(o.Corners, o.Center, dx, dy, rhoX, rhoY, force, concrete, o.M1, thickness, settings: settings),
                        PunchingPosition.Edge => Punching.EdgeOutline(o.Corners, o.Center, dx, dy, rhoX, rhoY, force, concrete, o.M1, o.M2, thickness, settings: settings),
                        _ => Punching.InteriorOutline(o.Corners, dx, dy, rhoX, rhoY, force, concrete, o.M1, o.M2, thickness, settings: settings),
                    })).MaxBy(x => x.Item2),
                    // C1 é o lado perpendicular à borda livre, com o momento desse plano; no canto, cada borda é a adotada na sua vez.
                    PunchingPosition.Corner => edges.Select(e => Plain(e.AlongC1
                        ? Punching.Corner(p1, p2, dx, dy, rhoX, rhoY, force, concrete, Sense(msd1, e), thickness, settings: settings, openings: openings)
                        : Punching.Corner(p2, p1, dx, dy, rhoX, rhoY, force, concrete, Sense(msd2, e), thickness, settings: settings, openings: turned))).MaxBy(x => x.Item2),
                    PunchingPosition.Edge => edges.Select(e => Plain(e.AlongC1
                        ? Punching.Edge(p1, p2, dx, dy, rhoX, rhoY, force, concrete, Sense(msd1, e), msd2, thickness, settings: settings, openings: openings)
                        : Punching.Edge(p2, p1, dx, dy, rhoX, rhoY, force, concrete, Sense(msd2, e), msd1, thickness, settings: settings, openings: turned))).MaxBy(x => x.Item2),
                    _ when capital is { } cap => WithCapital(Punching.InteriorWithCapital(p1, p2, cap.Lc, cap.Dc, cap.Dc, (dx + dy) / 2,
                        rhoX, rhoY, force, concrete, msd1, msd2, cap.Thickness, settings: settings)),
                    _ when openings.Length > 0 => Plain(Punching.InteriorWithOpenings(p1, p2, dx, dy, rhoX, rhoY, force, concrete, openings,
                        msd1, msd2, thickness, settings: settings)),
                    _ => Plain(Punching.Interior(p1, p2, dx, dy, rhoX, rhoY, force, concrete, msd1, msd2, thickness, settings: settings)),
                };
                var (result, u) = At(fsd);
                if (relief + ground > 0)
                {
                    // A estaca ou o solo fora do pilar alivia C', não o contorno C na face: ali passa a força inteira.
                    var (face, _) = At(Math.Max(0, reaction - tendons));
                    (result, u) = (result with { TauSdC = face.TauSdC }, Math.Max(u, face.TauSdC / face.TauRd2));
                }

                // Viga-faixa: a parte de C' que sai dela passa pela laje, mais fina. A armadura dos conectores é a da laje lisa e não serve aqui.
                if (band is not null)
                {
                    result = result with { TauSdC1 = result.TauSdC1 / depth, AswRequired = 0, Steel = null };
                    u = Plain(result).Item2;
                }

                if (result.AswRequired > (steel?.AswRequired ?? 0))
                    steel = result;
                if (worst is null || u > worst.Utilization)
                    worst = new PunchingRow(column.Id, plate.Id, position, combination, reaction, msd1, msd2, result, u, kind, tendons) { PileRelief = relief, SoilRelief = ground };
            }

            // Os estribos da faixa que cruzam o contorno entram como armadura de punção quando o concreto só não basta (19.5.3.3), Asw/(sr·u) = ties.
            if (band is not null && ties > 0 && worst is { Result: { } plain } && plain.TauSdC1 > plain.TauRd1)
            {
                // τRd3 = 0,10/0,13 da parte do concreto de τRd1 mais a dos estribos.
                plain = plain with { TauRd1 = Math.Max(plain.TauRd1, plain.TauRd1 / 1.3 + Punching.TauRd3(band.D, 0, 0, concrete, ties * 0.5 * band.D, 0.5 * band.D, 1, Punching.Fywd(band.H, studs: false))) };
                worst = worst with { Result = plain, Utilization = Plain(plain).Item2, Case = PunchingCase.BandTied };
            }

            if (missing is not null)
                rows.Add(Fail(column.Id, missing));
            else if (band is not null && worst is { Result: { CrushingOk: true } over } && over.TauSdC1 > over.TauRd1)
                rows.Add(worst with { Error = string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                    $"Punção na viga-faixa: a 2d do pilar, τSd = {over.TauSdC1 / 1000:0.00} MPa passa de {(worst.Case == PunchingCase.BandTied ? "τRd3" : "τRd1")} = {over.TauRd1 / 1000:0.00} MPa ({(worst.Case == PunchingCase.BandTied ? "19.5.3.3, com os estribos da faixa" : "19.5.3.2; os estribos da faixa não contam, por estarem a mais de 0,75d ou com ramos a mais de 2d")}). Aumente os estribos da faixa junto ao pilar, a altura dela, a região maciça ou o pilar.") });
            else if (worst is not null)
                rows.Add(steel is null ? worst : worst with
                {
                    Result = worst.Result with { AswRequired = steel.AswRequired, Steel = steel.Steel },
                    // Com capitel, a altura dele em todos: os que passam da borda saem com sobra.
                    StudLength = (capital?.Thickness ?? thickness) - 2 * Criteria(document, plate).NominalCover(ConcreteKind.Reinforced, CoverElement.Slab),
                });
        }

        rows.AddRange(FramedPunching(document, set));
        return rows;
    }

    // Vigas de concreto do nó, as que passam dos dois lados do pilar pelo menos d/2 (Wide), a menor altura delas e a altura útil média, e as lajes do nó.
    private sealed record Band(List<Member> Beams, List<Member> Wide, List<Plate> Plates, double H, double D);

    // Até d/2 de sobra, a fissura a 45° corta a viga de lado a lado e quem governa é a cortante dela. Com mais, o pilar pode furar a faixa.
    private static Band? BandAt(StructuralModel document, Node node, IReadOnlyList<Member> touching)
    {
        if (touching.FirstOrDefault(m => document.EffectiveDesign(m).Role == MemberRole.Column && m.Section.Bounds is not null) is not { } column)
            return null;
        double Depth(Member m, double h) => h - ConcreteCriteria.For(document, m).NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn) - 0.0063 - Bar;
        var beams = touching.Where(m => document.EffectiveDesign(m).Role != MemberRole.Column && ConcreteMemberDesigner.IsConcrete(m.Material) && Math.Abs(m.End.Z - m.Start.Z) < 0.01 && Fck(m.Material) is not null).ToList();
        var wide = beams.Where(m => ConcreteMemberDesigner.WebOf(m) is var (b, h) && (b - Across(column, Side(m))) / 2 >= Depth(m, h) / 2).ToList();
        if (wide.Count == 0)
            return null;
        var plates = document.Plates.Where(p => p.Kind == PlateKind.Slab && ConcreteMemberDesigner.IsConcrete(p.Material) && Fck(p.Material) is not null && OnPlane(p, node)).ToList();
        var low = wide.MinBy(m => ConcreteMemberDesigner.WebOf(m)!.Value.H)!;
        var height = ConcreteMemberDesigner.WebOf(low)!.Value.H;
        return plates.Count == 0 ? null : new(beams, wide, plates, height, Depth(low, height));
    }

    /// <summary>Pilares com viga-faixa em cima, em que a punção não era verificada nem avisada (para o aviso ao abrir).</summary>
    internal static IEnumerable<int> ColumnsUnderBands(StructuralModel document)
    {
        var at = document.Members.SelectMany(m => new[] { (Node: m.Start, Member: m), (Node: m.End, Member: m) }).ToLookup(x => x.Node, x => x.Member);
        return at.Where(g => BandAt(document, g.Key, [.. g]) is not null).Select(g => g.First(m => document.EffectiveDesign(m).Role == MemberRole.Column).Id).Distinct();
    }

    private static Vector3 Side(Member beam) => new Vector3(beam.Start.Y - beam.End.Y, beam.End.X - beam.Start.X, 0).Normalized();

    private static (Vector3 Y, Vector3 Z) SectionAxes(Member m) => m.LocalAxes() is var a ? (new(a[1, 0], a[1, 1], a[1, 2]), new(a[2, 0], a[2, 1], a[2, 2])) : default;

    // Largura do pilar na direção dada.
    private static double Across(Member column, Vector3 side) => (SectionAxes(column), column.Section.Bounds!) is var ((y, z), b)
        ? Math.Abs(Vector3.Dot(side, y)) * (b.YMax - b.YMin) + Math.Abs(Vector3.Dot(side, z)) * (b.ZMax - b.ZMin) : 0;

    // Taxa da face tracionada em cada direção do pilar: a das barras da viga-faixa na largura dela; sem faixa na direção, a mínima de 0,15 %.
    private static (double X, double Y) BandRho(StructuralModel document, Band band, Member column, ResultDesignForces forces, bool bottom)
    {
        double Of(Vector3 axis) => band.Wide.Where(m => Math.Abs(Vector3.Dot(Side(m), axis)) < 0.7)
            .Select(m => ConcreteMemberDesigner.SavedBeamDetail(document, m.Id, forces) is { } x ? ((bottom ? x.Bottom : x.Top)?.Area ?? 0) / (x.Width * band.D) : 0)
            .DefaultIfEmpty(0).Min() is var rho ? Math.Max(rho, 0.0015) : 0;
        var (y, z) = SectionAxes(column);
        return (Of(y), Of(z));
    }

    // Estribos da viga-faixa por área de planta (m²/m²) até C', a menor das faixas do nó; zero com passo acima de 0,75d ou ramos a mais de 2d,
    // quando não servem de armadura de punção (19.5.3.3 e 19.5.3.4).
    private static double BandTies(StructuralModel document, Band band, Node node, Member column, ResultDesignForces forces) => band.Wide.Select(m =>
    {
        if (ConcreteMemberDesigner.SavedBeamDetail(document, m.Id, forces) is not { Stirrups: { } tie } detail || Fck(m.Material) is not { } fck)
            return 0;
        var near = ConcreteMemberDesigner.StirrupBands(detail, m.Length, new ConcreteDesignParameters(fck));
        var reach = column.Section.Bounds is { } b ? Math.Max(b.YMax - b.YMin, b.ZMax - b.ZMin) / 2 + 2 * band.D : 0;
        var spacing = near.Where(z => m.Start == node ? z.From < reach : z.To > m.Length - reach).Select(z => z.Spacing).DefaultIfEmpty(double.PositiveInfinity).Max();
        return spacing <= 0.75 * band.D + 1e-9 && detail.Width / Math.Max(tie.Legs - 1, 1) <= 2 * band.D ? tie.Legs * Math.PI * tie.Diameter * tie.Diameter / 4 / (spacing * detail.Width) : 0;
    }).DefaultIfEmpty(0).Min();

    // O que as vigas comuns do nó (as que não são faixa) levam direto ao pilar pela alma, para baixo positivo: a cortante delas é verificada na
    // própria viga, e essa parte não atravessa o contorno da punção. Vz no começo é a reação para cima na viga; no fim, com o sinal trocado.
    private static double NarrowReactions(Band band, ResultDesignForces forces, string combination, Node node) => band.Beams.Where(m => !band.Wide.Contains(m))
        .Sum(m => (forces.ForcesAt(m.Id, combination, m.Start == node ? 0 : m.Length)?.Vz ?? 0) * (m.Start == node ? 1 : -1) * Math.Sign(m.LocalAxes()[2, 2]));

    // Parte do momento do pilar que passa pelo contorno da punção, no plano do eixo dado. Sem viga nele, toda (o K da Tabela 19.2 tira o que a flexão
    // da laje leva). Com viga, só a das barras fora da largura do pilar: as outras entram nele por flexão. Viga da largura do pilar, nada.
    private static double BandShare(Band band, Member column, Vector3 axis) => band.Beams.Where(m => Math.Abs(Vector3.Dot(Side(m), axis)) < 0.7)
        .Select(m => band.Wide.Contains(m) ? 1 - Across(column, Side(m)) / ConcreteMemberDesigner.WebOf(m)!.Value.B : 0).DefaultIfEmpty(1).Max();

    // Altura útil média no contorno C' (a 2d da faixa), sobre a da faixa: dentro das vigas-faixa, a delas; fora, a da laje maciça ou da
    // região maciça, a das nervuras na proporção bw/s na bidirecional, e nenhuma nas outras lajes de nervura nem nas vigas comuns, que já levam a força delas (NarrowReactions). O trecho fora das lajes não conta.
    // Tied: a parte do contorno dentro das vigas-faixa, a que os estribos delas cruzam.
    private static (double Depth, double Tied) BandDepth(StructuralModel document, Band band, Node node, Member column, double c1, double c2)
    {
        var ((y, z), b, reach) = (SectionAxes(column), column.Section.Bounds!, 2 * band.D);
        var center = new Vector3(node.X, node.Y, node.Z);
        var points = new List<(double Y, double Z, double Length)>();
        const int Parts = 24;
        foreach (var sign in new[] { -1, 1 })
            for (var i = 0; i < Parts; i++)
            {
                var t = (i + 0.5) / Parts - 0.5;
                points.Add((t * c1, sign * (c2 / 2 + reach), c1 / Parts));
                points.Add((sign * (c1 / 2 + reach), t * c2, c2 / Parts));
                var angle = (t + 0.5) * Math.PI / 2;
                foreach (var other in new[] { -1, 1 })
                    points.Add((sign * (c1 / 2 + reach * Math.Cos(angle)), other * (c2 / 2 + reach * Math.Sin(angle)), reach * Math.PI / 2 / Parts));
            }

        var (length, area, tied) = (0.0, 0.0, 0.0);
        foreach (var q in points)
        {
            var p = center + y * ((b.YMin + b.YMax) / 2 + q.Y) + z * ((b.ZMin + b.ZMax) / 2 + q.Z);
            if (band.Plates.FirstOrDefault(s => Inside(s.Outline, p, PlaneGeometry.Normal(s.Outline))) is not { } plate)
                continue;
            length += q.Length;
            if (band.Beams.Any(m => !band.Wide.Contains(m) && InBeam(m, p)))
                continue;
            var within = band.Wide.Any(m => InBeam(m, p));
            tied += within ? q.Length : 0;
            area += q.Length * (within ? band.D : Math.Min(band.D, SlabDepth(plate, p)));
        }

        return length > 0 && area > 0 ? (area / length / band.D, tied / length) : (1, 0);

        double SlabDepth(Plate plate, Vector3 p)
        {
            var (h, part) = plate.System is null or { IsSolid: true } ? (plate.Thickness, 1.0)
                : InSolid(plate, p) ? (plate.System.TotalHeight ?? plate.Thickness, 1)
                : plate.System is { Type: SlabType.Ribbed, TwoWay: true, TotalHeight: { } total, RibSpacing: > 0 and var s } sys ? (total, SlabTypeDesign.MinimumWidth(sys)!.Value / s) : (0, 0);
            return part * Math.Max(0, h - Criteria(document, plate).NominalCover(ConcreteKind.Reinforced, CoverElement.Slab) - Bar);
        }
    }

    private static bool InSolid(Plate plate, Vector3 p) =>
        (plate.Regions ?? []).Any(g => g.Kind == SlabRegionKind.Solid && Inside(g.Outline, p, PlaneGeometry.Normal(plate.Outline)));

    // Ponto do plano da laje dentro da largura da viga, com o deslocamento lateral dela.
    private static bool InBeam(Member m, Vector3 p)
    {
        var (a, e, side) = (m.StartPoint, m.EndPoint, Side(m));
        var along = new Vector3(e.X - a.X, e.Y - a.Y, 0);
        var t = ((p.X - a.X) * along.X + (p.Y - a.Y) * along.Y) / along.Length;
        return t >= -0.01 && t <= along.Length + 0.01 && Math.Abs((p.X - a.X) * side.X + (p.Y - a.Y) * side.Y) <= (ConcreteMemberDesigner.WebOf(m)?.B ?? 0) / 2 + Tolerance;
    }

    private const string NoSolidZoneText = "Laje nervurada, treliçada ou steel deck direto no pilar, sem região maciça de nervurada em duas direções que atenda à flexão em volta dele: punção não verificada.";

    // Regiões maciças das nervuradas como laje de altura total, com a armadura delas.
    private static IEnumerable<(Plate Plate, SlabFlexureRow Flexure, Dictionary<int, (double Bx, double By, double Tx, double Ty)> PerShell)> SolidZones(StructuralModel document, ResultSet set) =>
        from x in RibbedStrength(document, set).Rows
        where x.Row.Error is null && Math.Max(x.Row.SolidAs, x.Row.SolidAsBottom) > 0
        let h = x.Plate.System!.TotalHeight!.Value
        // A taxa da punção é a das barras que cabem, e não a pedida quando nenhuma bitola a cobre.
        let top = Math.Min(x.Row.SolidAs, ConcreteMemberDesigner.SolidLayer(x.Row.SolidAs, h).AreaPerMeter)
        select (x.Plate with { Thickness = h }, new SlabFlexureRow(x.Plate.Id, x.Row.Name, h, x.Row.D, 0, 0, 0, 0,
            x.Row.SolidAsBottom, x.Row.SolidAsBottom, top, top, 0, 0, null), new Dictionary<int, (double, double, double, double)>());

    // O contorno a reach da caixa do pilar fica todo em concreto maciço (o que cai fora das lajes não conta).
    private static bool Covered(IReadOnlyList<Plate> plates, Node node, Member column, double c1, double c2, double reach)
    {
        var (a, b) = (column.LocalAxes(), column.Section.Bounds!);
        var center = new Vector3(node.X, node.Y, node.Z);
        var r = reach - Tolerance;
        foreach (var (sx, sy) in new[] { (1, 1), (1, -1), (-1, 1), (-1, -1) })
            foreach (var angle in new[] { 0, Math.PI / 4, Math.PI / 2 })
            {
                var (y, z) = ((b.YMin + b.YMax) / 2 + sx * (c1 / 2 + r * Math.Cos(angle)), (b.ZMin + b.ZMax) / 2 + sy * (c2 / 2 + r * Math.Sin(angle)));
                var p = center + new Vector3(a[1, 0], a[1, 1], a[1, 2]) * y + new Vector3(a[2, 0], a[2, 1], a[2, 2]) * z;
                var on = plates.Where(s => Inside(s.Outline, p, PlaneGeometry.Normal(s.Outline))).ToList();
                if (on.Count > 0 && !on.Any(s => s.System is null or { IsSolid: true }
                    || (s.Regions ?? []).Any(g => g.Kind == SlabRegionKind.Solid && Inside(g.Outline, p, PlaneGeometry.Normal(s.Outline)))))
                    return false;
            }

        return true;
    }

    /// <summary>Conectores de punção por laje, para o quantitativo e a lista de ferros.</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<BarMark>> Studs(IEnumerable<PunchingRow> rows) =>
        rows.Where(r => r.Studs is not null).GroupBy(r => r.Plate).ToDictionary(g => g.Key, g => (IReadOnlyList<BarMark>)[.. g.Select(r => r.Studs!)]);

    // O pilar em L, T ou U visto de cada borda livre: x para dentro da laje a partir dela (e, no canto, y a partir da outra), com o
    // centroide e os momentos nesses eixos. Borda sem sentido conhecido (0): os dois.
    private static IEnumerable<(IReadOnlyList<(double X, double Y)> Corners, (double X, double Y) Center, double M1, double M2)> OutlineCases(
        IReadOnlyList<(double X, double Y)> corners, PunchingPosition position, (bool AlongC1, int Inward)[] edges, double mx, double my)
    {
        if (position == PunchingPosition.Interior)
        {
            yield return (corners, (0, 0), mx, my);
            yield break;
        }

        static int[] Senses(int inward) => inward == 0 ? [1, -1] : [inward];
        foreach (var e in edges)
            foreach (var s in Senses(e.Inward))
                foreach (var t in position == PunchingPosition.Corner ? edges.Where(o => o.AlongC1 != e.AlongC1).SelectMany(o => Senses(o.Inward)) : [1])
                {
                    var turned = corners.Select(p => e.AlongC1 ? (X: s * p.X, Y: t * p.Y) : (X: s * p.Y, Y: t * p.X)).ToList();
                    var (x0, y0) = (turned.Min(p => p.X), position == PunchingPosition.Corner ? turned.Min(p => p.Y) : 0);
                    yield return ([.. turned.Select(p => (p.X - x0, p.Y - y0))], (-x0, -y0), s * (e.AlongC1 ? mx : my), t * (e.AlongC1 ? my : mx));
                }
    }

    private static Node Other(Member m, Node node) => m.Start == node ? m.End : m.Start;

    // Esforços do pilar na ponta do nó, lidos como se ele subisse: lançado de cima para baixo, o z local troca de lado e My de sinal.
    private static SectionForces? AtNode(ResultDesignForces forces, Member m, string combination, Node node) =>
        forces.ForcesAt(m.Id, combination, m.Start == node ? 0 : m.Length) is { } f ? m.End.Z < m.Start.Z ? f with { My = -f.My } : f : null;

    private static (PunchingResult, double) Plain(PunchingResult r) => (r, Math.Max(r.TauSdC / r.TauRd2, r.TauSdC1 / r.TauRd1));

    // Com capitel vale o pior dos contornos exigidos (C e os C1', C2' que a norma pede).
    private static (PunchingResult, double) WithCapital(CapitalPunchingResult r)
    {
        var (worst, u) = (r.AtColumn, 0.0);
        foreach (var c in new[] { r.AtC1, r.AtC2 }.OfType<PunchingResult>())
        {
            if (c.TauSdC1 / c.TauRd1 > u)
                (worst, u) = (c, c.TauSdC1 / c.TauRd1);
        }

        return (worst with { TauSdC = r.AtColumn.TauSdC, TauRd2 = r.AtColumn.TauRd2 }, Math.Max(r.AtColumn.TauSdC / r.AtColumn.TauRd2, u));
    }

    // Planta com origem no nó e eixos nos lados do pilar: X ao longo de c1 (y local) e Y ao longo de c2 (z local).
    private static Func<Vector3, (double X, double Y)> PlanOf(Node node, Member column)
    {
        var a = column.LocalAxes();
        return p =>
        {
            var (x, y, z) = (p.X - node.X, p.Y - node.Y, p.Z - node.Z);
            return (x * a[1, 0] + y * a[1, 1] + z * a[1, 2], x * a[2, 0] + y * a[2, 1] + z * a[2, 2]);
        };
    }

    // Capitel (região Drop) que contém o pilar: ℓc é o menor balanço da face do pilar à borda, nos eixos do pilar.
    private static (double Lc, double Dc, double Thickness)? Capital(Plate plate, Node node, Func<Vector3, (double X, double Y)> plan, double c1, double c2, double d)
    {
        var p = new Vector3(node.X, node.Y, node.Z);
        var normal = PlaneGeometry.Normal(plate.Outline);
        foreach (var r in plate.Regions ?? [])
        {
            if (r.Kind != SlabRegionKind.Drop || r.Thickness is not { } t || t <= plate.Thickness || !Inside(r.Outline, p, normal))
                continue;
            var o = r.Outline.Select(plan).ToList();
            var lc = Math.Min(Math.Min(o.Max(v => v.X), -o.Min(v => v.X)) - c1 / 2, Math.Min(o.Max(v => v.Y), -o.Min(v => v.Y)) - c2 / 2);
            if (lc > 0)
                return (lc, d + (t - plate.Thickness), t);
        }

        return null;
    }

    // Aberturas da laje como retângulos nos eixos do pilar, com origem no centro dele; a conta descarta as longe.
    private static SlabOpening[] Openings(Plate plate, Func<Vector3, (double X, double Y)> plan, double c1, double c2, double d) =>
        (plate.Openings ?? []).Select(x => x.Select(plan).ToList())
            .Select(o => new SlabOpening(o.Min(v => v.X), o.Min(v => v.Y), o.Max(v => v.X), o.Max(v => v.Y)))
            .Where(o =>
            {
                var gx = Math.Max(0, Math.Max(o.MinX - c1 / 2, -c1 / 2 - o.MaxX));
                var gy = Math.Max(0, Math.Max(o.MinY - c2 / 2, -c2 / 2 - o.MaxY));
                return Math.Sqrt(gx * gx + gy * gy) < 8 * d;
            })
            .ToArray();

    /// <summary>Armadura das nervuradas calculadas (sem erro e com a flexão atendida), para o quantitativo e o Revit.</summary>
    public static IReadOnlyDictionary<int, RibSteelNeed> RibbedSteel(StructuralModel document, ResultSet set) =>
        RibbedStrength(document, set).Rows.Select(x => x.Row).Where(r => r is { Error: null, FlexureOk: true }).ToDictionary(r => r.Plate, r => (r.Ways is var (x, y)
            ? new RibSteelNeed(x.AsPositive, x.AsNegative, r.SolidAs, r.SolidAsBottom, (y.AsPositive, y.AsNegative)) : new RibSteelNeed(r.AsPositive, r.AsNegative, r.SolidAs, r.SolidAsBottom))
            with { Stirrups = r.AswPerS is > 0 and var asw ? (asw, r.ShearUtilization) : null });

    /// <summary>Lajes nervuradas, treliçadas e de vigota de concreto armado (as protendidas e alveolares vão pela tabela do fabricante).</summary>
    public static IReadOnlyList<RibbedSlabRow> Ribbed(StructuralModel document, ResultSet set)
    {
        var (rows, ribs, ribModel) = RibbedStrength(document, set);
        if (rows.Count == 0)
            return [];
        var beams = BeamCorrections(document, set);
        return rows.Select(x =>
        {
            var (p, row, topping) = x;
            if (row.Error is not null)
                return row;
            var service = RibbedServiceOf(document, set, p, row, ribs!.GetValueOrDefault(p.Id), ribModel!, topping, beams);
            return row with { Service = service, Pending = RibbedPending(document, p, row, service) };
        }).ToList();
    }

    // Estados-limites últimos das nervuradas, sem os de serviço.
    private static (IReadOnlyList<(Plate Plate, RibbedSlabRow Row, double Topping)> Rows, IReadOnlyDictionary<int, IReadOnlyList<int>>? Ribs, StructuralModel? RibModel)
        RibbedStrength(StructuralModel document, ResultSet set) => Keep(document, set, "nervuradas", () => NewRibbedStrength(document, set));

    private static (IReadOnlyList<(Plate Plate, RibbedSlabRow Row, double Topping)> Rows, IReadOnlyDictionary<int, IReadOnlyList<int>>? Ribs, StructuralModel? RibModel)
        NewRibbedStrength(StructuralModel document, ResultSet set)
    {
        var plates = document.Plates.Where(p => p.Kind == PlateKind.Slab && p.System is { Type: SlabType.Ribbed or SlabType.Lattice or SlabType.PrecastJoist }
            && ConcreteMemberDesigner.IsConcrete(p.Material)).OrderBy(p => p.Id).ToList();
        if (plates.Count == 0 || set.Plumb is null)
            return ([], null, null);
        var forces = new ResultDesignForces(set);
        var ultimate = forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name).ToList();
        var (ribs, ribModel) = GridOf(document, set.Plumb);
        return ([.. plates.Select(p =>
        {
            var topping = ToppingOf(p, ribs.GetValueOrDefault(p.Id), ribModel);
            return (p, RibbedOf(document, set, forces, ultimate, p, ribs.GetValueOrDefault(p.Id), topping), topping);
        })], ribs, ribModel);
    }

    // A grelha do modelo calculado (sem ela, refeita do documento: mesma malha e mesmos números).
    private static (IReadOnlyDictionary<int, IReadOnlyList<int>> Ribs, StructuralModel Model) GridOf(StructuralModel document, StructuralModel plumb) =>
        AnalysisRunner.RibsOf(plumb) is { } known ? (known, plumb) : AnalysisModel.Build(document) is var built ? (built.PlateRibs, built.Model) : default;

    private static double ToppingOf(Plate plate, IReadOnlyList<int>? ribs, StructuralModel model) =>
        ribs is [var first, ..] && !plate.System!.PinnedRibs ? WithTopping(model.GetMember(first), plate.System!.RibSpacing ?? 0, plate.System.Topping ?? 0) : 1;

    /// <summary>Texto da pendência da vigota engastada no contorno.</summary>
    internal const string FixedJoistText = "A vigota foi calculada engastada nas vigas (nervura contínua com a capa): o momento positivo sai menor que o da vigota "
        + "biapoiada, e o negativo pedido não existe na vigota pré-moldada. Para a armadura da vigota, calcule a laje com as vigotas biapoiadas "
        + "ou confira o positivo à mão (pℓ²/8) e detalhe o negativo na capa.";

    /// <summary>Texto da pendência das barras de baixo que não cabem na nervura.</summary>
    internal const string RibBarsText = "As barras de baixo não cabem na largura da nervura com o cobrimento e o espaço livre de 18.3.2.2: alargue a nervura ou aumente a altura da laje.";

    /// <summary>Texto da pendência de flecha e fissuras da nervurada.</summary>
    internal const string RibbedServiceText = "A flecha (17.3.2) e a abertura de fissuras (17.3.3) da laje nervurada não foram verificadas: confira à mão.";

    // Vigota contínua (sem PinnedRibs, formato 54): a positiva é a da nervura engastada e o negativo não existe na vigota.
    // Flecha e fissuras calculadas (com ou sem passar) tiram a NERVURADA_SEM_ELS; ela fica só quando a conta não saiu.
    private static IReadOnlyList<(string Code, string Message)> RibbedPending(StructuralModel document, Plate plate, RibbedSlabRow row, SlabServiceRow service) =>
        [.. plate.System is { Type: SlabType.Ribbed } && (row.Ways is var (x, y) ? new[] { x.AsPositive, y.AsPositive } : [row.AsPositive]).Any(a => !ConcreteMemberDesigner.RibBars(document, plate, a).Fits)
                ? [("NERVURA_BARRAS", RibBarsText)] : Array.Empty<(string, string)>(),
            .. plate.System is { Type: SlabType.Ribbed } && row.AswPerS is > 0 and var asw && !RibStirrupsFit(document, plate, row, asw)
                ? [("NERVURA_ESTRIBOS", string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), $"Com este entre-eixo as nervuras são vigas no cortante (13.2.4.2) e pedem estribos de {asw * 1e4:0.00} cm²/m por nervura, que não cabem com bitola até bw/10 (18.3.3.2) a cada 7 cm ou mais: alargue a nervura ou aumente a altura da laje."))] : Array.Empty<(string, string)>(),
            .. RibAnchorage(document, plate, row) is { } loose ? [("NERVURA_ANCORAGEM", loose)] : Array.Empty<(string, string)>(),
            .. CutRibs(document, plate) is > 0 and var cut
                ? [("NERVURA_ABERTURA", $"{cut} {(cut == 1 ? "ponta" : "pontas")} de nervura ou vigota {(cut == 1 ? "para" : "param")} numa abertura sem viga na borda: {(plate.System!.IsOneWay ? "no cálculo, só a capa passa a carga às vizinhas, e ela não é verificada nisso" : "a carga delas vai às vizinhas por uma nervura de borda, que não é dimensionada nem entra nas barras")}. Lance uma viga {(plate.System!.IsOneWay ? "" : "ou uma região maciça ")}em cada borda da abertura que corta as nervuras.")] : Array.Empty<(string, string)>(),
            .. row.CoarseSolid is { } side
                ? [("MACICO_MALHA_GROSSA", string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), $"A malha da região maciça chega a {side:0.00} m, mais que a altura útil ({row.D:0.00} m): a cortante junto aos pilares sai abaixo da real, até a metade. Calcule de novo com a malha desta laje em até {Math.Floor(row.D * 20) / 20:0.00} m."))] : Array.Empty<(string, string)>(),
            .. LooseFlangeNodes(document, plate) is { Count: > 0 } points
                ? [("MESA_CARGA_CONCENTRADA", $"Há força ou momento concentrado na mesa, entre as vigas ({(points.Count == 1 ? "nó" : "nós")} {string.Join(", ", points.Take(5).Select(n => n.Id))}{(points.Count > 5 ? " e outros" : "")}), que não entra na verificação da mesa (13.2.4.2 e 19.5): ela cobre força fora do contorno da laje e sem momento. Confira à mão ou ponha uma região maciça ou uma viga ali.")] : Array.Empty<(string, string)>(),
            .. plate.System is { Type: SlabType.Lattice or SlabType.PrecastJoist, PinnedRibs: false } ? [("VIGOTA_ENGASTADA", FixedJoistText)] : Array.Empty<(string, string)>(),
            .. plate.System is { Type: SlabType.Lattice or SlabType.PrecastJoist, Filler: null } open
                ? [("ENCHIMENTO_SEM_PESO", string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), $"O enchimento desta laje não foi escolhido e o peso próprio conta só o concreto. Com lajota cerâmica faltam cerca de {SlabTypeDesign.FillerWeight(open with { Filler = "Lajota H8 30x20" }):0.00} kN/m²; com EPS, quase nada. Escolha o enchimento nas propriedades da laje."))] : Array.Empty<(string, string)>(),
            .. service.Error is { } e ? [("NERVURADA_SEM_ELS", $"{RibbedServiceText} {e}")] : Array.Empty<(string, string)>()];

    // Nós carregados da mesa que RibbedFlange não cobre: os com momento e os do contorno, onde a mesa é um balanço.
    private static List<Node> LooseFlangeNodes(StructuralModel document, Plate plate) => [.. ConcreteMemberDesigner.FlangeNodes(document, plate).Where(n =>
        ConcreteMemberDesigner.OnOutline(plate, new(n.X, n.Y, n.Z)) || document.LoadCases.Any(c => c.NodalLoads.Any(l => l.Node == n && (l.Mx != 0 || l.My != 0 || l.Mz != 0))))];

    private static bool RibStirrupsFit(StructuralModel document, Plate plate, RibbedSlabRow row, double asw) =>
        (row.Ways is var (x, y) ? new[] { x.AsPositive, y.AsPositive } : [row.AsPositive]).All(a => ConcreteMemberDesigner.RibStirrups(plate,
            Criteria(document, plate).NominalCover(ConcreteKind.Reinforced, CoverElement.Slab), (asw, row.ShearUtilization), ConcreteMemberDesigner.RibBars(document, plate, a).N).Fits);

    /// <summary>
    /// Pontas de nervura que param numa abertura sem viga nem parede embaixo a até 30 cm da borda dela, nem região maciça na borda. As
    /// nervuras são as do cálculo: a primeira a meio entre-eixo do contorno, nas duas direções na nervurada bidirecional.
    /// </summary>
    internal static int CutRibs(StructuralModel document, Plate plate)
    {
        if (plate.System is not { RibSpacing: > 0 and var s } system || plate.Openings is not { Count: > 0 } openings)
            return 0;
        const double Reach = 0.30;
        var normal = PlaneGeometry.Normal(plate.Outline);
        var origin = plate.Outline[0];
        var d = system.Direction ?? plate.Outline[1] - origin;
        var first = (d - normal * Vector3.Dot(d, normal)).Normalized();
        return (system.IsOneWay ? [first] : new[] { first, Vector3.Cross(normal, first) }).Sum(Cut);

        int Cut(Vector3 along)
        {
            var across = Vector3.Cross(normal, along);
            (double U, double V) To(Vector3 p) => (Vector3.Dot(p - origin, along), Vector3.Dot(p - origin, across));
            bool InPlane(Vector3 p) => Math.Abs(Vector3.Dot(p - origin, normal)) < 0.01;
            var supports = document.Members.Select(m => (A: new Vector3(m.Start.X, m.Start.Y, m.Start.Z), B: new Vector3(m.End.X, m.End.Y, m.End.Z)))
                .Concat(WallsUnder(document, plate).SelectMany(w => w.Outline.Select((p, i) => (A: p, B: w.Outline[(i + 1) % w.Outline.Count]))))
                .Where(x => InPlane(x.A) && InPlane(x.B)).Select(x => (A: To(x.A), B: To(x.B))).Where(x => Math.Abs(x.A.V - x.B.V) > 0.01).ToList();
            var (v0, v1) = (plate.Outline.Min(p => To(p).V), plate.Outline.Max(p => To(p).V));
            var cut = 0;
            foreach (var o in openings.Select(o => o.Select(To).ToList()))
                for (var c = v0 + s / 2; c < v1 - 1e-6; c += s)
                    if (c > o.Min(p => p.V) && c < o.Max(p => p.V))
                        foreach (var (edge, sign) in new[] { (o.Min(p => p.U), -1), (o.Max(p => p.U), 1) })
                            if (origin + along * (edge + sign * 0.05) + across * c is var beside && Inside(plate.Outline, beside, normal)
                                && !(plate.Regions ?? []).Any(r => r.Kind == SlabRegionKind.Solid && Inside(r.Outline, beside, normal)) && !supports.Any(x => c > Math.Min(x.A.V, x.B.V) - 0.01 && c < Math.Max(x.A.V, x.B.V) + 0.01
                                && sign * (x.A.U + (x.B.U - x.A.U) * (c - x.A.V) / (x.B.V - x.A.V) - edge) is > -0.01 and < Reach))
                                cut++;
            return cut;
        }
    }

    // Barra de baixo na viga de borda (18.3.2.4): FSd = 1,5·VSd contra o que ancora entre as faces da viga. A cortante é a maior da
    // laje. Na nervurada em duas direções ela pode ser a do contorno do maciço, e não passa da faixa biengastada (16,2·d/ℓ de As).
    private static string? RibAnchorage(StructuralModel document, Plate plate, RibbedSlabRow row)
    {
        const double fyd = 500_000 / 1.15;
        (double Need, double Has)? worst = null;
        (double Room, double Minimum)? tight = null;
        foreach (var (rib, cross) in row.Ways is var (x, y) ? new[] { (x, false), (y, true) } : [(new RibSteel(row.D, row.MdPositive, row.AsPositive, row.MdNegative, row.AsNegative, row.Vd), false)])
        {
            if (ConcreteMemberDesigner.RibAnchored(document, plate, rib.AsPositive, cross) is not { } at)
                continue;
            if (at.Short is { } s && !(tight?.Room <= s.Room))
                tight = s;
            var need = 1.5 * rib.Vd / fyd;
            if (row.Ways is not null)
                need = Math.Min(need, Math.Max(16.2 * rib.D / at.Span * rib.AsPositive, 1.5 * rib.EdgeVd / fyd));
            if (need > at.Area * (1 + 1e-6) && (worst is not { } w || need / at.Area > w.Need / w.Has))
                worst = (need, at.Area);
        }

        var pt = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
        return worst is var (required, anchored) ? string.Create(pt,
            $"Na viga de borda a cortante pede {required * 1e4:0.00} cm² ancorados por nervura, e entre as faces da viga ancoram {anchored * 1e4:0.00} cm² (18.3.2.4 e 9.4.2.5): alargue a viga ou ponha grampos ou mais barras finas no apoio.")
            : tight is var (room, minimum) ? string.Create(pt,
            $"A viga de borda deixa {room * 100:0.0} cm retos para o gancho da barra de baixo, e o mínimo é {minimum * 100:0.0} cm (9.4.2.5): alargue a viga ou ponha mais barras finas no apoio.") : null;
    }

    /// <summary>Por que a nervurada bidirecional com triângulos na malha fica sem verificação.</summary>
    internal const string TwistLockedText = "A malha desta nervurada em duas direções tem triângulos (contorno torto ou abertura fora do esquadro), "
        + "e o triângulo não deixa a casca torcer como a nervurada: o momento positivo da nervura sairia baixo, contra a segurança. "
        + "Use contorno e aberturas com lados paralelos ou perpendiculares, para a malha sair em quadriláteros.";

    /// <summary>
    /// Nervurada bidirecional cuja casca equivalente tem triângulos com a torção reduzida (<see cref="ShellModifiers.Twist"/>):
    /// o triângulo de w linear prende a torção pelo cortante parasita e o fator quase não vale (docs/limitacoes.md).
    /// </summary>
    internal static bool TwistLocked(StructuralModel analysis, Plate plate)
    {
        if (plate.System is not { Type: SlabType.Ribbed, TwoWay: true })
            return false;
        var first = (long)plate.Id * AnalysisModel.PlateShellBlock;
        return analysis.Shells.Any(x => x.Id > first && x.Id <= first + AnalysisModel.PlateShellBlock && x.IsTriangle && x.Modifiers is { Twist: < 1 });
    }

    private static RibbedSlabRow RibbedOf(StructuralModel document, ResultSet set, ResultDesignForces forces, IReadOnlyList<string> ultimate,
        Plate plate, IReadOnlyList<int>? ribIds, double topping)
    {
        var sys = plate.System!;
        var name = NameOf(document, plate);
        RibbedSlabRow Fail(string error) => new(plate.Id, name, sys.Type, 0, 0, 0, 0, 0, 0, 0, 0, null, false, false, error);
        if (Fck(plate.Material) is not { } fck || fck < 20 || fck > 90)
            return Fail($"O nome do concreto \"{plate.Material.Name}\" não diz a classe (C20 a C90).");
        if (sys.Validate("Laje").FirstOrDefault() is { } invalid)
            return Fail(invalid);
        if (sys is not { RibSpacing: { } s, RibWidth: { } bw, TotalHeight: { } h, Topping: { } hf } || !(bw < s && hf < h))
            return Fail("Faltam o entre-eixo, a nervura, a altura total ou a capa.");
        if (ultimate.Count == 0)
            return Fail("Não há combinações últimas nos resultados.");
        if (TwistLocked(set.Plumb!, plate))
            return Fail(TwistLockedText);
        var cover = Criteria(document, plate).NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
        var d = h - cover - ConcreteMemberDesigner.RibStirrup(plate) - Bar / 2;
        if (!(d > hf))
            return Fail("Nervura baixa demais para o cobrimento.");

        double mPos = 0, mNeg = 0, v = 0, yPos = 0, yNeg = 0, vy = 0, solidTop = 0, solidBottom = 0, solidV = 0, solidSide = 0;
        // As mesmas cortantes com o que a tração no plano tira do concreto (0,15·σcp de VRd1, 19.4.1) somado ao esforço; com estribos, eles levam essa parte.
        double pulledV = 0, pulledVy = 0, pulledSolidV = 0, edgeX = 0, edgeY = 0;
        double? coarse = null;
        HashSet<int> solid = [];
        // Momento de cima por metro na face do pilar de borda, por borda ancorada (SolidEdgeAnchorage).
        var anchors = new List<(double Room, double Top)>();
        var count = ribIds?.Count ?? 0;
        if (count > 0)
        {
            Dictionary<(string Combination, int Rib), List<(double At, double V, double N)>> shared;
            try
            {
                shared = ToppingForces(set, plate, ribIds!, ultimate, s);
            }
            catch (Exception e) when (e is KeyNotFoundException or NotSupportedException)
            {
                return Fail("Sem os esforços das nervuras ou da capa no cálculo: laje não verificada.");
            }

            // A tração no plano, da capa e da barra da nervura juntas, passa pelo centro do T (a y da face de cima): a barra de baixo
            // leva M + N·(z − d + y) ≤ M + N·y e a de cima, M + N·d, a favor da segurança.
            var center = RibCenter(sys);
            var loss = 0.15 * d * SlabTypeDesign.MinimumWidth(sys)!.Value / (s * hf + SlabTypeDesign.MinimumWidth(sys)!.Value * (h - hf));
            foreach (var rib in ribIds!.AsParallel().Select(id =>
                     {
                         var (pos, neg, shear, pulled) = (0.0, 0.0, 0.0, 0.0);
                         foreach (var (f, q) in ultimate.SelectMany(c => forces.Stations(id, c).Select(f => (f, At(shared.GetValueOrDefault((c, id)), f.X)))))
                         {
                             var n = q.N + Math.Max(f.N, 0);
                             var vd = Math.Abs(f.Vz + (sys.PinnedRibs ? 0 : q.V));
                             (pos, neg) = (Math.Max(pos, PulledRib(topping * f.My, n, center)), Math.Min(neg, -PulledRib(-topping * f.My, n, d)));
                             (shear, pulled) = (Math.Max(shear, vd), Math.Max(pulled, vd + loss * n));
                         }

                         return (Pos: pos, Neg: neg, Shear: shear, Pulled: pulled);
                     }))
                (mPos, mNeg, v, pulledV) = (Math.Max(mPos, rib.Pos), Math.Min(mNeg, rib.Neg), Math.Max(v, rib.Shear), Math.Max(pulledV, rib.Pulled));
        }
        else
        {
            // Nervurada em duas direções: casca equivalente; esforço por metro vezes o entre-eixo dá o de uma nervura.
            var first = (long)plate.Id * AnalysisModel.PlateShellBlock;
            var states = set.States.Where(x => x.State is not null && ultimate.Contains(x.Name)).ToList();
            var shells = set.Plumb!.Shells.Where(x => x.Id > first && x.Id <= first + AnalysisModel.PlateShellBlock).ToList();
            var inside = new Dictionary<int, Vector3?>();
            var all = new Dictionary<(string Combination, int Shell), Reacao.Solver.ShellForces>();
            // Região maciça em volta dos pilares (SlabRegion Solid): esforço por metro, verificada como maciça com h = altura total.
            solid = AnalysisRunner.SolidShellsOf(set.Plumb)?.GetValueOrDefault(plate.Id)?.ToHashSet() ?? [];
            var toFace = ToSupportFace(document, set.Plumb, plate, shells, inside, solid);
            // As nervuras seguem a direção da laje ou, sem ela, o primeiro lado do contorno, como no desenho delas.
            var ribs = (plate with { LocalAxisX = sys.Direction ?? plate.LocalAxisX ?? plate.Outline[1] - plate.Outline[0] }).DesignAxes().X;
            var across = (plate with { LocalAxisX = ribs }).DesignAxes().Y;
            // Pilar sem viga na região maciça: a média da faixa dele na face, e o piso da transferência na borda, como na laje lisa.
            var massive = plate with { Thickness = h, LocalAxisX = ribs };
            var columns = solid.Count == 0 ? [] : ColumnsOn(document, massive);
            var rows = RowsAt(massive, [.. shells.Where(x => solid.Contains(x.Id))], columns);
            // No canto reentrante sem apoio, as nervuras também vão até a linha do canto; a média é a do entre-eixo, logo abaixo.
            var corners = CornerStrips(massive, shells, ColumnsOn(document, massive), toFace).Values.SelectMany(x => x.X.Concat(x.Y)).Distinct().Where(x => !x.Edge)
                .SelectMany(x => x.Sides.SelectMany(p => p)).Where(p => !solid.Contains(p.Shell)).ToLookup(p => p.Shell, p => p.ToLine);
            var neighbors = columns.Count == 0 ? [] : document.Plates.Where(p => p.Kind == PlateKind.Slab && ConcreteMemberDesigner.IsConcrete(p.Material)).ToList();
            foreach (var column in rows.Values.Select(x => x.Column).Distinct())
                if (Transfer(document, forces, ultimate, neighbors, massive, column, d) is var floor)
                    (solidBottom, solidTop) = (Math.Max(solidBottom, Math.Max(floor.BottomX, floor.BottomY)), Math.Max(solidTop, Math.Max(floor.TopX, floor.TopY)));
            var ribMoments = new Dictionary<(string Combination, int Shell), (double BottomX, double BottomY, double TopX, double TopY)>();
            var moments = new Dictionary<(string Combination, int Shell), SlabDesignMoments>();
            SlabDesignMoments Design(Reacao.Solver.IResultState state, string combination, int id) => moments.TryGetValue((combination, id), out var known) ? known
                : moments[(combination, id)] = Along(state.Shell(id), set.Plumb.GetShell(id), ribs) is var g ? Pulled(g, h) : default!;
            foreach (var sh in shells)
            {
                foreach (var st in states)
                {
                    Reacao.Solver.ShellForces f;
                    try
                    {
                        f = st.State!.Shell(sh.Id);
                        if (rows.TryGetValue(sh.Id, out var near))
                        {
                            var own = Design(st.State!, st.Name, sh.Id);
                            double Row(IReadOnlyList<List<RowPart>> lines, Func<SlabDesignMoments, double> value) => RowAverage(lines, id => value(Design(st.State!, st.Name, id)), value(own));
                            solidBottom = Math.Max(solidBottom, Math.Max(Row(near.X, m => m.BottomX), Row(near.Y, m => m.BottomY)));
                            solidTop = Math.Max(solidTop, Math.Max(Row(near.X, m => -m.TopX), Row(near.Y, m => -m.TopY)));
                            all[(st.Name, sh.Id)] = f;
                            continue;
                        }
                    }
                    catch (Exception e) when (e is KeyNotFoundException or NotSupportedException)
                    {
                        return Fail($"Sem os esforços da casca {sh.Id} na combinação {st.Name}: laje não verificada.");
                    }

                    all[(st.Name, sh.Id)] = f;
                    foreach (var g in solid.Contains(sh.Id) ? FaceForces(f, sh) : AtFaces(f, sh, [.. toFace.GetValueOrDefault(sh.Id) ?? [], .. corners[sh.Id]], ribs))
                    {
                        var m = Pulled(g, h, !solid.Contains(sh.Id));
                        if (solid.Contains(sh.Id))
                        {
                            (solidBottom, solidTop) = (Math.Max(solidBottom, Math.Max(m.BottomX, m.BottomY)), Math.Max(solidTop, Math.Max(-m.TopX, -m.TopY)));
                            continue;
                        }

                        var known = ribMoments.GetValueOrDefault((st.Name, sh.Id));
                        ribMoments[(st.Name, sh.Id)] = (Math.Max(known.BottomX, m.BottomX), Math.Max(known.BottomY, m.BottomY), Math.Min(known.TopX, m.TopX), Math.Min(known.TopY, m.TopY));
                    }
                }
            }

            // A nervura leva o momento do entre-eixo dela, como a cortante: o pico de uma casca sobre o canto de dentro da laje ou
            // ao lado de um pilar crescia com a malha. Cada direção com o momento dela: antes o maior das duas armava as duas, e
            // num painel com lados na razão 1,5 a nervura longa levava quase o dobro do que pede.
            var momentStrips = RibStrips([.. shells.Where(x => !solid.Contains(x.Id))], ribs, across, s);
            foreach (var (shId, strip) in momentStrips)
                foreach (var st in states)
                {
                    double Mean(List<RowPart> row, Func<(double BottomX, double BottomY, double TopX, double TopY), double> value) => s * row.Sum(p => p.Width * value(ribMoments[(st.Name, p.Shell)]));
                    (mPos, mNeg) = (Math.Max(mPos, Mean(strip.X, m => m.BottomX)), Math.Min(mNeg, Mean(strip.X, m => m.TopX)));
                    (yPos, yNeg) = (Math.Max(yPos, Mean(strip.Y, m => m.BottomY)), Math.Min(yNeg, Mean(strip.Y, m => m.TopY)));
                }

            // Cortante pelo equilíbrio dos momentos, como na maciça (a do elemento erra o dobro ou mais junto aos apoios), fora
            // das cascas que caem dentro da viga de apoio.
            var byId = shells.ToDictionary(x => x.Id);
            // Malha grossa: a casca do maciço que passa da face com o centro dentro da viga, sem outra do maciço além dela, vale
            // no centro (a favor da segurança). Sem ela, a cortante do maciço ali não seria lida.
            var clear = shells.Where(x => solid.Contains(x.Id) && !inside.ContainsKey(x.Id)).SelectMany(x => x.Nodes).Select(n => n.Id).ToHashSet();
            bool LastOfSolid(ShellElement sh) => solid.Contains(sh.Id) && inside[sh.Id] is { } step && !sh.Nodes.Any(n => clear.Contains(n.Id))
                && sh.Nodes.Max(n => Vector3.Dot(new Vector3(n.X, n.Y, n.Z) - sh.LocalAxes().Center, step.Normalized())) > step.Length + Tolerance;
            var shears = EquilibriumShear(shells, states.Select(st => st.Name).ToList(), all,
                    Punched(shells.Where(x => solid.Contains(x.Id)), columns, ribs, across, d - Bar / 2))
                .Where(x => !inside.ContainsKey(x.Key.Shell) || LastOfSolid(byId[x.Key.Shell]))
                .ToDictionary(x => x.Key, x => Along(all[x.Key] with { Qx = x.Value.Qx, Qy = x.Value.Qy }, byId[x.Key.Shell], ribs));
            // A nervura leva a cortante do entre-eixo dela: o pico da casca no canto da região maciça ou no canto de dentro da
            // laje crescia sem parar com a malha (de 149 para 206 kN, de 0,50 para 0,25 m).
            var strips = RibStrips([.. shells.Where(x => !solid.Contains(x.Id) && !inside.ContainsKey(x.Id))], ribs, across, s);
            // Na região maciça, a média em 4d, a largura em que Lantsoght, de Boer e van der Veen (Engineering Structures 148, 2017)
            // repartem o pico de cortante da análise linear: o de uma casca ia de 171 a 345 kN/m, de 0,75 para 0,25 m de malha.
            solidSide = shells.Where(x => solid.Contains(x.Id)).SelectMany(x => x.Nodes.Select((n, i) => (A: n, B: x.Nodes[(i + 1) % x.Nodes.Count])))
                .Select(e => new Vector3(e.B.X - e.A.X, e.B.Y - e.A.Y, e.B.Z - e.A.Z).Length).DefaultIfEmpty(0).Max();
            var solidStrips = RibStrips([.. shears.Keys.Select(x => x.Shell).Distinct().Where(solid.Contains).Select(id => byId[id])], ribs, across, 4 * d, shift: true);
            var web = SlabTypeDesign.MinimumWidth(sys)!.Value;
            var loss = 0.15 * d * web * s / (s * hf + web * (h - hf));
            foreach (var ((combination, shId), r) in shears)
            {
                var massiveShell = solid.Contains(shId);
                var near = massiveShell ? solidStrips[shId] : strips[shId];
                double Mean(List<RowPart> row, Func<Reacao.Solver.ShellForces, double> value) => row.Sum(p => p.Width * value(shears[(combination, p.Shell)]));
                var (qx, qy) = (Math.Abs(Mean(near.X, f => f.Qx)), Math.Abs(Mean(near.Y, f => f.Qy)));
                var (nx, ny) = (Mean(near.X, f => Math.Max(f.Nx, 0)), Mean(near.Y, f => Math.Max(f.Ny, 0)));
                if (massiveShell)
                    (solidV, pulledSolidV) = (Math.Max(solidV, Math.Max(qx, qy)), Math.Max(pulledSolidV, Math.Max(qx + 0.15 * nx / h * d, qy + 0.15 * ny / h * d)));
                else
                    (v, vy, pulledV, pulledVy) = (Math.Max(v, qx * s), Math.Max(vy, qy * s), Math.Max(pulledV, qx * s + loss * nx), Math.Max(pulledVy, qy * s + loss * ny));
            }

            // Laje com força ou parede: entre ela e a viga, o degrau que a superfície do equilíbrio alisa, também na média do entre-eixo. A
            // maior cortante junto das vigas, fora do pico dos pilares, vai à ancoragem das barras de baixo.
            var loaded = NearForce(set.Plumb, shells);
            if (loaded.Count > 0)
            {
                // Passo de cada casca até a viga; com malha fina, a fileira logo depois das cascas de dentro da viga. Os da borda da região maciça não entram.
                var toBeam = ToSupportFace(document, set.Plumb, plate, shells).ToDictionary(x => x.Key, x => x.Value.ToList());
                var within = shells.Where(x => inside.GetValueOrDefault(x.Id) is not null).SelectMany(x => x.Nodes.Select(n => (n.Id, x))).ToLookup(x => x.Id, x => x.x);
                foreach (var sh in shells.Where(x => strips.ContainsKey(x.Id)))
                    foreach (var step in sh.Nodes.SelectMany(n => within[n.Id]).Distinct().Select(o => inside[o.Id]!.Value * -1).DistinctBy(x => (Math.Round(x.X, 3), Math.Round(x.Y, 3))))
                        (toBeam.TryGetValue(sh.Id, out var known) ? known : toBeam[sh.Id] = []).Add(step);
                var steps = StepShear(set.Plumb, shells, toFace, states.Select(st => st.Name), (st, id) => all[(st, id)]);
                var beside = shells.Where(x => (toFace.ContainsKey(x.Id) || toBeam.ContainsKey(x.Id)) && strips.ContainsKey(x.Id)).ToList();
                var edge = RibStrips([.. beside.Where(x => toFace.ContainsKey(x.Id))], ribs, across, s);
                var peaks = Inside(beside, [.. ColumnsOn(document, massive), .. ColumnsOn(document, massive, framed: true)], d).Select(x => x.Id).ToHashSet();
                foreach (var id in beside.Select(x => x.Id))
                    foreach (var st in states)
                    {
                        double Step(List<RowPart> row, Func<Reacao.Solver.ShellForces, double> value) => !loaded.Contains(id) || !edge.ContainsKey(id) ? 0 : s * Math.Abs(row.Sum(p => p.Width
                            * value(Along(all[(st.Name, p.Shell)] with { Qx = steps[(st.Name, p.Shell)].Qx, Qy = steps[(st.Name, p.Shell)].Qy }, byId[p.Shell], ribs))));
                        double Fit(List<RowPart> row, Func<Reacao.Solver.ShellForces, double> value) => s * Math.Abs(row.Sum(p => p.Width * value(shears[(st.Name, p.Shell)])));
                        // Só a viga da borda do contorno: nas de dentro a barra passa direto.
                        bool Toward(Vector3 axis) => !peaks.Contains(id) && toBeam.GetValueOrDefault(id)?.Any(t => Vector3.Dot(t.Normalized(), axis) is var side && Math.Abs(side) > 0.5
                            && plate.Outline.Max(p => Vector3.Dot(p - byId[id].LocalAxes().Center - t, axis) * Math.Sign(side)) < 1) == true;
                        var near = edge.GetValueOrDefault(id, ([], []));
                        var (qx, qy) = (Step(near.X, f => f.Qx), Step(near.Y, f => f.Qy));
                        (v, vy, pulledV, pulledVy) = (Math.Max(v, qx), Math.Max(vy, qy), Math.Max(pulledV, qx), Math.Max(pulledVy, qy));
                        if (Toward(ribs))
                            edgeX = Math.Max(edgeX, Math.Max(qx, Fit(strips[id].X, f => f.Qx)));
                        if (Toward(across))
                            edgeY = Math.Max(edgeY, Math.Max(qy, Fit(strips[id].Y, f => f.Qy)));
                    }
            }

            // Na região maciça, a casca com o centro dentro da viga de apoio vale na face dela, pelo equilíbrio com a cortante
            // da própria casca: dentro do apoio o momento sobe até o pico do nó do pilar.
            IEnumerable<Reacao.Solver.ShellForces> FaceForces(Reacao.Solver.ShellForces f, ShellElement sh) =>
                inside.GetValueOrDefault(sh.Id) is { } step ? [FromInside(f, sh, step, ribs)] : AtFaces(f, sh, toFace.GetValueOrDefault(sh.Id), ribs);

            // Ancoragem do gancho no pilar de borda: o momento médio na face, na largura do pilar mais 1,5·h de cada lado (a faixa
            // que leva o momento ao pilar no ACI 318-19, 8.4.2.2.3), com as cascas encostadas na borda.
            foreach (var a in SolidEdgeAnchorage(document, plate with { LocalAxisX = ribs }, cover, h))
            {
                var row = shells.Where(x => solid.Contains(x.Id)).Select(x => (Shell: x, Width: a.Overlap(x))).Where(x => x.Width > 1e-6).ToList();
                var width = row.Sum(x => x.Width);
                if (width > 0)
                    anchors.Add((a.Room, states.Max(st => row.Sum(x => x.Width * FaceForces(all[(st.Name, x.Shell.Id)], x.Shell).Max(g =>
                        Pulled(g, h) is var m ? Math.Max(0, a.AlongX ? -m.TopX : -m.TopY) : 0)) / width)));
            }
        }

        // Toda coberta pela região maciça, não sobra nervura: valem as contas dela, mais abaixo.
        var ribless = mPos == 0 && mNeg == 0 && yPos == 0 && yNeg == 0;
        if (ribless && Math.Max(solidTop, solidBottom) <= 0)
            return Fail("A laje não tem esforços no cálculo (grelha ou casca).");

        var concrete = new ConcreteDesignParameters(fck);
        (RibSteel Steel, bool Ok) x;
        (RibSteel? Steel, bool Ok) y = default;
        try
        {
            x = Way(d, mPos, mNeg, v);
            if (count == 0)
            {
                // As barras da direção de menor armadura ficam por cima das outras (RibbedRebars): altura útil uma bitola menor.
                var second = d - Bar;
                y = Way(yPos > mPos ? d : second, yPos, yNeg, vy);
                if (yPos > mPos)
                    x = Way(second, mPos, mNeg, v);
                // Momentos quase iguais: a que ficaria por cima pede mais, e a ordem se inverteria. As duas com a altura menor.
                if (yPos > mPos ? x.Steel.AsPositive > y.Steel!.AsPositive : y.Steel!.AsPositive > x.Steel.AsPositive)
                    (x, y) = (Way(second, mPos, mNeg, v), Way(second, yPos, yNeg, vy));
            }
        }
        catch (ArgumentException)
        {
            return Fail("Não atende à flexão: o momento passa do que a altura da nervura suporta (14.6.4.3). Aumente a altura.");
        }

        (RibSteel Steel, bool Ok) Way(double depth, double positiveMd, double negativeMd, double vd)
        {
            var positive = SlabTypeDesign.RibFlexure(sys, depth, positiveMd, concrete);
            var negative = negativeMd < 0 ? Reacao.Codes.Concrete.Beams.RectangularBeamFlexure.Design(SlabTypeDesign.MinimumWidth(sys)!.Value, h, depth, h - depth, -negativeMd, concrete) : null;
            return (new RibSteel(depth, positiveMd, positive.As, negativeMd, negative?.As ?? 0, vd),
                !positive.ExceedsMaximum && !positive.DoubleReinforced && negative is not { ExceedsMaximum: true } and not { DoubleReinforced: true });
        }

        var (shear, _, aswPerS) = SlabTypeDesign.RibShear(sys, x.Steel.D, Math.Max(v, pulledV), Math.Max(x.Steel.AsPositive, 1e-6), concrete);
        if (count == 0)
        {
            var (shearY, _, aswY) = SlabTypeDesign.RibShear(sys, y.Steel!.D, Math.Max(vy, pulledVy), Math.Max(y.Steel.AsPositive, 1e-6), concrete);
            (shear, aswPerS) = (Math.Max(shear, shearY), aswPerS is { } ax && aswY is { } ay ? Math.Max(ax, ay) : aswPerS ?? aswY);
        }
        var (solidOk, solidAs, solidAsBottom) = (true, 0.0, 0.0);
        var solidM = Math.Max(solidTop, solidBottom);
        if (solid.Count > 0 && (solidM > 0 || solidV > 0))
        {
            // Faixa de 1 m da região maciça: flexão com a mesma altura útil e cortante sem estribos (19.4.1) com a armadura dela.
            // Em cima e embaixo separados: antes só saía a de cima, com o maior dos dois, e o positivo dentro da região ficava
            // só com as barras das nervuras (cobertura do prédio de Paiva: 20,4 pedidos contra 15,8 kN·m/m).
            try
            {
                var top = Reacao.Codes.Concrete.Beams.RectangularBeamFlexure.Design(1, h, d, h - d, solidTop, concrete);
                var bottom = Reacao.Codes.Concrete.Beams.RectangularBeamFlexure.Design(1, h, d, h - d, solidBottom, concrete);
                (solidOk, solidAs, solidAsBottom) = (!top.ExceedsMaximum && !top.DoubleReinforced && !bottom.ExceedsMaximum && !bottom.DoubleReinforced, top.As, bottom.As);
                var solidShear = Math.Max(solidV, pulledSolidV) / SlabShear.VRd1(1, d, Math.Max(Math.Max(top.As, bottom.As), 1e-6), concrete);
                shear = Math.Max(shear, solidShear);
                if (solidShear > 0.5 && solidSide > d)
                    coarse = solidSide;
                // Cada borda ancora o momento dela, e não o maior da laje inteira: antes o pico sobre qualquer pilar ia para o
                // pilar de borda mais estreito, e as nervuradas do prédio de Paiva reprovavam sem motivo.
                foreach (var (room, moment) in anchors)
                {
                    var required = Reacao.Codes.Concrete.Beams.RectangularBeamFlexure.Design(1, h, d, h - d, moment, concrete).As;
                    if (required <= 0)
                        continue;
                    var (anchored, fits) = ConcreteMemberDesigner.HookedSolidTop(required, h, room, concrete, top.As);
                    (solidAs, solidOk) = (Math.Max(solidAs, anchored), solidOk && fits);
                }

                // Sem bitola que cubra a área no menor espaçamento, não atende, como a maciça.
                solidOk = solidOk && ConcreteMemberDesigner.SolidBarsFit(solidAs, h) && ConcreteMemberDesigner.SolidBarsFit(solidAsBottom, h);
            }
            catch (ArgumentException)
            {
                solidOk = false;
            }
        }

        return new RibbedSlabRow(plate.Id, name, sys.Type, count, d, Math.Max(mPos, yPos),
            Math.Max(x.Steel.AsPositive, y.Steel?.AsPositive ?? 0), Math.Min(mNeg, yNeg), Math.Max(x.Steel.AsNegative, y.Steel?.AsNegative ?? 0),
            Math.Max(v, vy), shear, ribless ? null : aswPerS, SlabTypeDesign.Geometry(sys).Ok, solidOk && x.Ok && (count > 0 || y.Ok), null,
            solidM, solidV, solidAs, solidAsBottom) { Ways = count == 0 ? (x.Steel with { EdgeVd = edgeX }, y.Steel! with { EdgeVd = edgeY }) : null, Flange = ribless ? null : ConcreteMemberDesigner.RibbedFlange(document, plate), CoarseSolid = coarse };
    }

    // Distância da face de cima ao centro do T da nervura.
    private static double RibCenter(SlabSystem sys)
    {
        var (s, h, hf, bw) = (sys.RibSpacing!.Value, sys.TotalHeight!.Value, sys.Topping!.Value, SlabTypeDesign.MinimumWidth(sys)!.Value);
        return (s * hf * hf / 2 + bw * (h - hf) * (h + hf) / 2) / (s * hf + bw * (h - hf));
    }

    // Momento que dá, na barra da nervura, o aço do momento dela mais o da tração da capa. Só na face que o momento traciona: onde a
    // nervura biapoiada não tem momento, a malha da capa leva a tração (LAJE_TRACIONADA_NO_PLANO avisa acima de fctd).
    private static double PulledRib(double moment, double n, double arm) => moment > 1e-3 ? moment + n * arm : Math.Max(moment, 0);

    // Cortante (V) e tração no plano (N, por nervura) que a capa em casca leva ao longo de cada nervura (distância do começo e média das cascas pela largura que têm dentro do entre-eixo, vezes ele,
    // com o sinal de Vz da barra), por combinação. A capa é bem mais rígida ao cortante que à flexão: com o fator das inércias (WithTopping) a nervura ficava
    // com 2/3 da cortante do equilíbrio (Bocchi Júnior, 1995, exemplo 4: 4,7 contra 7,3 kN).
    private static Dictionary<(string Combination, int Rib), List<(double At, double V, double N)>> ToppingForces(ResultSet set, Plate plate, IReadOnlyList<int> ribIds,
        IReadOnlyList<string> ultimate, double spacing)
    {
        var first = (long)plate.Id * AnalysisModel.PlateShellBlock;
        var shells = set.Plumb!.Shells.Where(x => x.Id > first && x.Id <= first + AnalysisModel.PlateShellBlock).Select(x => (Shell: x, x.LocalAxes().Center)).ToList();
        // Só pela linha da nervura: a barra do modelo pode ser o primeiro trecho dela, e Stations percorre todos.
        var ribs = ribIds.Select(set.Plumb.GetMember).Select(m =>
        {
            var axis = (m.EndPoint - m.StartPoint).Normalized();
            var z = m.LocalAxes();
            var up = new Vector3(z[2, 0], z[2, 1], z[2, 2]);
            return (m.Id, Axis: axis, Up: up, Rows: shells.Select(x => (x.Shell, At: Vector3.Dot(x.Center - m.StartPoint, axis), Width: Inside(x.Shell, m.StartPoint, Vector3.Cross(up, axis))))
                .Where(x => x.At > 0 && x.Width > 1e-6).GroupBy(x => Math.Round(x.At, 3)).Select(g => (At: g.Key, Shells: g.ToList())).ToList());
        }).ToList();
        if (plate.System?.PinnedRibs != true && ribs.Any(r => r.Rows.Count == 0))
            throw new KeyNotFoundException("Nervura sem a capa em casca.");
        return set.States.Where(x => x.State is not null && ultimate.Contains(x.Name)).DistinctBy(x => x.Name)
            .SelectMany(st => ribs.Select(r => (Key: (st.Name, r.Id), Rows: r.Rows.Select(row => (row.At, -spacing * row.Shells.Sum(x => x.Width * Along(st.State!.Shell(x.Shell.Id), x.Shell, r.Axis).Qx * Math.Sign(Vector3.Dot(x.Shell.LocalAxes().Z, r.Up))) / row.Shells.Sum(x => x.Width),
                spacing * row.Shells.Sum(x => x.Width * (Along(st.State!.Shell(x.Shell.Id), x.Shell, r.Axis) is var g ? Pull(g.Nx, g.Nxy) : 0)) / row.Shells.Sum(x => x.Width))).ToList())))
            .ToDictionary(x => x.Key, x => x.Rows);

        // Largura da casca dentro do entre-eixo da nervura.
        double Inside(ShellElement shell, Vector3 start, Vector3 side)
        {
            var off = shell.Nodes.Select(n => Vector3.Dot(new Vector3(n.X, n.Y, n.Z) - start, side)).ToList();
            return Math.Min(off.Max(), spacing / 2) - Math.Max(off.Min(), -spacing / 2);
        }
    }

    // A da capa na faixa mais perto da seção; no meio de duas (o nó sobre a viga), a maior em módulo.
    private static (double V, double N) At(List<(double At, double V, double N)>? rows, double x)
    {
        if (rows is not { Count: > 0 })
            return default;
        var near = rows.Min(r => Math.Abs(r.At - x)) + 1e-3;
        var at = rows.Where(r => Math.Abs(r.At - x) <= near).ToList();
        return (at.MaxBy(r => Math.Abs(r.V)).V, at.Max(r => r.N));
    }

    // Borda da laje sobre um pilar de borda numa região maciça: a folga da barra (Room), a direção dela e quanto de cada casca
    // encosta na borda dentro da faixa do pilar (Overlap, m).
    private sealed record EdgeAnchor(bool AlongX, double Room, Func<ShellElement, double> Overlap);

    // Por região maciça e pilar de borda: o que as barras de cima têm para ancorar, da ponta à face de dentro do
    // pilar de borda sob a região, pela dimensão do pilar perpendicular à borda. A ponta fica um cobrimento antes da face de
    // fora da viga de borda ou, sem viga, da borda da laje. Só as direções com pilar de borda entram.
    private static List<EdgeAnchor> SolidEdgeAnchorage(StructuralModel document, Plate plate, double cover, double h)
    {
        var (ex, ey, ez) = plate.DesignAxes();
        var o = plate.Outline[0];
        (double X, double Y) L(Vector3 p) => (Vector3.Dot(p - o, ex), Vector3.Dot(p - o, ey));
        var outline = plate.Outline.Select(L).ToList();
        var anchors = new List<EdgeAnchor>();
        foreach (var region in (plate.Regions ?? []).Where(r => r.Kind == SlabRegionKind.Solid))
        {
            var r = region.Outline.Select(L).ToList();
            var (x0, x1, y0, y1) = (r.Min(q => q.X), r.Max(q => q.X), r.Min(q => q.Y), r.Max(q => q.Y));
            foreach (var m in document.Members.Where(m => document.EffectiveDesign(m).Role == MemberRole.Column && ConcreteMemberDesigner.IsConcrete(m.Material)))
            {
                if (m.Section.Bounds is not { } b)
                    continue;
                var axes = m.LocalAxes();
                var (ly, lz) = (new Vector3(axes[1, 0], axes[1, 1], axes[1, 2]), new Vector3(axes[2, 0], axes[2, 1], axes[2, 2]));
                foreach (var n in new[] { m.Start, m.End })
                {
                    var p = new Vector3(n.X, n.Y, n.Z);
                    if (Math.Abs(Vector3.Dot(p - o, ez)) > 1.0)
                        continue;
                    var q = L(p);
                    if (q.X < x0 - 1e-6 || q.X > x1 + 1e-6 || q.Y < y0 - 1e-6 || q.Y > y1 + 1e-6)
                        continue;
                    // Pilar de canto: uma borda em cada direção.
                    for (var i = 0; i < outline.Count; i++)
                    {
                        var (a0, a1) = (outline[i], outline[(i + 1) % outline.Count]);
                        var edge = Distance(q, a0, a1);
                        var normal = ey * (a1.X - a0.X) - ex * (a1.Y - a0.Y);
                        normal = normal * (1 / Math.Max(normal.Length, 1e-12));
                        var c = Math.Abs(Vector3.Dot(normal, ly)) * (b.YMax - b.YMin) + Math.Abs(Vector3.Dot(normal, lz)) * (b.ZMax - b.ZMin);
                        if (edge > c / 2 + 0.05)
                            continue;
                        var alongX = Math.Abs(Vector3.Dot(normal, ex)) > Math.Abs(Vector3.Dot(normal, ey));
                        // O trecho da borda na região, como no desenho das barras.
                        var (e0, e1) = alongX ? (o + ex * a0.X + ey * y0, o + ex * a0.X + ey * y1) : (o + ex * x0 + ey * a0.Y, o + ex * x1 + ey * a0.Y);
                        var room = edge + c / 2 - cover + ConcreteMemberDesigner.EdgeBeamHalf(document, e0, e1);
                        var along = alongX ? ey : ex;
                        var ct = Math.Abs(Vector3.Dot(along, ly)) * (b.YMax - b.YMin) + Math.Abs(Vector3.Dot(along, lz)) * (b.ZMax - b.ZMin);
                        var at = alongX ? q.Y : q.X;
                        var (s0, s1) = (Math.Max(at - ct / 2 - 1.5 * h, alongX ? y0 : x0), Math.Min(at + ct / 2 + 1.5 * h, alongX ? y1 : x1));
                        var line = alongX ? a0.X : a0.Y;
                        anchors.Add(new EdgeAnchor(alongX, room, shell =>
                        {
                            var on = shell.Nodes.Select(k => L(new Vector3(k.X, k.Y, k.Z))).Where(k => Math.Abs((alongX ? k.X : k.Y) - line) < 1e-3)
                                .Select(k => alongX ? k.Y : k.X).ToList();
                            return on.Count < 2 ? 0 : Math.Max(0, Math.Min(on.Max(), s1) - Math.Max(on.Min(), s0));
                        }));
                    }
                }
            }
        }

        return anchors;

        static double Distance((double X, double Y) p, (double X, double Y) a, (double X, double Y) b)
        {
            var (dx, dy) = (b.X - a.X, b.Y - a.Y);
            var t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / Math.Max(dx * dx + dy * dy, 1e-12), 0, 1);
            return Math.Sqrt(Math.Pow(p.X - a.X - t * dx, 2) + Math.Pow(p.Y - a.Y - t * dy, 2));
        }
    }

    /// <summary>
    /// Mx e My mínimos, com sinal (envoltória das combinações últimas), no centro de cada casca das lajes maciças e das nervuradas em
    /// duas direções e nas seções das nervuras contínuas da grelha (por metro, só na direção delas), para o comprimento dos negativos (<see cref="ConcreteMemberDesigner.SlabRebars"/>). Vazio sem resultados.
    /// shortcut: só a flexão. Com |Mxy| e a tração no plano, a casca do canto esticava as barras da borda inteira e dobrava o aço de cima
    /// num prédio de nervuradas; separar a faixa do canto quando o detalhamento tiver barras de canto.
    /// </summary>
    public static IReadOnlyList<SlabMoment> Moments(StructuralModel document, ResultSet set)
    {
        if (set.Plumb is null)
            return [];
        var forces = new ResultDesignForces(set);
        var states = set.States.Where(s => s.State is not null && forces.Combinations.Any(c => c.Ultimate && c.Name == s.Name)).ToList();
        var list = new List<SlabMoment>();
        foreach (var plate in Slabs(document).Concat(document.Plates.Where(p => p.System is { Type: SlabType.Ribbed, TwoWay: true } && ConcreteMemberDesigner.IsConcrete(p.Material))))
        {
            var first = (long)plate.Id * AnalysisModel.PlateShellBlock;
            var axes = plate.DesignAxes().X;
            var mesh = ConcreteMemberDesigner.FlangeMeshMoment(document, plate); // o que a malha da capa já leva, na nervurada
            var shells = set.Plumb.Shells.Where(s => s.Id > first && s.Id <= first + AnalysisModel.PlateShellBlock).ToList();
            var shear = plate.System is { Type: SlabType.Ribbed } ? [] : EdgeShear(document, plate, set.Plumb, shells, states);
            foreach (var sh in shells)
            {
                var (mx, my) = (double.PositiveInfinity, double.PositiveInfinity);
                foreach (var st in states)
                {
                    try
                    {
                        var f = Along(st.State!.Shell(sh.Id), sh, axes);
                        (mx, my) = (Math.Min(mx, f.Mx), Math.Min(my, f.My));
                    }
                    catch (Exception e) when (e is KeyNotFoundException or NotSupportedException)
                    {
                    }
                }

                var c = new Vector3(sh.Nodes.Average(n => n.X), sh.Nodes.Average(n => n.Y), sh.Nodes.Average(n => n.Z));
                if (mx < double.PositiveInfinity)
                    list.Add(new SlabMoment(c, mx + mesh, my + mesh, shear.GetValueOrDefault(sh.Id).Vx, shear.GetValueOrDefault(sh.Id).Vy));
            }
        }

        var grids = document.Plates.Where(p => p.Kind == PlateKind.Slab && p.System is { Type: SlabType.Ribbed or SlabType.Lattice or SlabType.PrecastJoist, PinnedRibs: false, RibSpacing: > 0 }
            && ConcreteMemberDesigner.IsConcrete(p.Material)).ToList();
        if (grids.Count == 0)
            return list;
        var (ribs, ribModel) = GridOf(document, set.Plumb);
        foreach (var plate in grids)
        {
            var lines = ribs.GetValueOrDefault(plate.Id) ?? [];
            var perMeter = ToppingOf(plate, lines, ribModel) / plate.System!.RibSpacing!.Value;
            var mesh = ConcreteMemberDesigner.FlangeMeshMoment(document, plate);
            var (ex, ey, _) = plate.DesignAxes();
            foreach (var rib in lines.Select(ribModel.GetMember))
            {
                var axis = (rib.EndPoint - rib.StartPoint).Normalized();
                // Nervura enviesada em relação às barras de cima: fica a regra prática.
                var (alongX, alongY) = (Math.Abs(Vector3.Dot(axis, ex)) > 0.99, Math.Abs(Vector3.Dot(axis, ey)) > 0.99);
                if (!alongX && !alongY)
                    continue;
                try
                {
                    list.AddRange(states.SelectMany(st => forces.Stations(rib.Id, st.Name)).GroupBy(f => Math.Round(f.X, 3))
                        .Select(g => (At: rib.StartPoint + axis * g.Key, M: g.Min(f => f.My) * perMeter + mesh))
                        .Select(x => new SlabMoment(x.At, alongX ? x.M : 0, alongY ? x.M : 0)));
                }
                catch (Exception e) when (e is KeyNotFoundException or NotSupportedException)
                {
                }
            }
        }

        return list;
    }

    // Cascas com força concentrada ou parede dentro delas ou num nó delas, fora das barras.
    private static HashSet<int> NearForce(StructuralModel analysis, IReadOnlyList<ShellElement> shells)
    {
        var joined = analysis.Members.SelectMany(m => new[] { m.Start.Id, m.End.Id }).ToHashSet();
        var loaded = analysis.LoadCases.SelectMany(c => c.NodalLoads).Where(l => l.Fz != 0 && !joined.Contains(l.Node.Id)).Select(l => l.Node.Id)
            .Concat(analysis.LoadCases.SelectMany(c => c.ShellPointLoads).SelectMany(l => l.Shell.Nodes.Select(n => n.Id))).ToHashSet();
        return loaded.Count == 0 ? [] : shells.Where(s => s.Nodes.Any(n => loaded.Contains(n.Id))).Select(s => s.Id).ToHashSet();
    }

    // Cortante do próprio elemento, por metro e nos eixos dele, nas cascas que encostam num apoio, para o degrau entre a força ou parede e esse
    // apoio. Com a parede dentro da casca, a do elemento é a média dos dois lados dela: do lado do apoio soma-se a parte que falta, P·(1 − t),
    // com t a distância da parede ao lado do apoio sobre o da casca. A parede por cima do próprio apoio desce direto nele.
    private static Dictionary<(string Combination, int Shell), (double Qx, double Qy)> StepShear(StructuralModel analysis, IReadOnlyList<ShellElement> shells,
        IReadOnlyDictionary<int, List<Vector3>> toFace, IEnumerable<string> states, Func<string, int, Reacao.Solver.ShellForces> force)
    {
        var result = new Dictionary<(string, int), (double, double)>();
        foreach (var name in states)
        {
            var points = (analysis.Combinations.FirstOrDefault(c => c.Name == name)?.Terms ?? [])
                .SelectMany(t => t.Case.ShellPointLoads.Select(l => (l.Shell.Id, l.Point, Force: l.Force * t.Factor))).ToLookup(l => l.Id);
            foreach (var sh in shells.Where(x => toFace.ContainsKey(x.Id)))
            {
                var (ex, ey, ez, center) = sh.LocalAxes();
                var own = force(name, sh.Id);
                var q = ex * own.Qx + ey * own.Qy;
                foreach (var step in toFace[sh.Id])
                {
                    var to = step.Normalized();
                    var sides = sh.Nodes.Select(n => Vector3.Dot(new Vector3(n.X, n.Y, n.Z) - center, to)).ToList();
                    var (far, near) = (sides.Min(), sides.Max());
                    foreach (var (_, point, load) in points[sh.Id])
                        if (Vector3.Dot(point - center, to) is var at && at < step.Length)
                            q += to * (-Vector3.Dot(load, ez) * (at - far) / sh.Area);
                }

                result[(name, sh.Id)] = (Vector3.Dot(q, ex), Vector3.Dot(q, ey));
            }
        }

        return result;
    }

    // Maior cortante em módulo nas direções x e y da placa, por casca, para a ancoragem das barras de baixo nos apoios: a do equilíbrio dos
    // momentos, sem as cascas dentro dos pilares com viga e a menos de h deles, onde ela é o pico do nó. Entre a força concentrada e o apoio a
    // superfície do equilíbrio alisa o degrau (28 % a menos com uma casca só entre os dois): ali vale também a de StepShear.
    private static Dictionary<int, (double Vx, double Vy)> EdgeShear(StructuralModel document, Plate plate, StructuralModel analysis, IReadOnlyList<ShellElement> shells, IReadOnlyList<ResultState> states)
    {
        try
        {
            var all = states.SelectMany(st => shells.Select(sh => (Key: (st.Name, sh.Id), Force: st.State!.Shell(sh.Id)))).ToDictionary(x => x.Key, x => x.Force);
            var peaks = Inside(shells, ColumnsOn(document, plate, framed: true), plate.Thickness).Select(x => x.Id).ToHashSet();
            var byId = shells.ToDictionary(x => x.Id);
            var near = NearForce(analysis, shells);
            var step = near.Count == 0 ? [] : StepShear(analysis, [.. shells.Where(x => near.Contains(x.Id))], ToSupportFace(document, analysis, plate, [.. shells]), states.Select(s => s.Name), (st, id) => all[(st, id)]);
            var (ax, ay, _) = plate.DesignAxes();
            return EquilibriumShear(shells, [.. states.Select(s => s.Name)], all, peaks).GroupBy(x => x.Key.Shell).ToDictionary(g => g.Key, g =>
            {
                var (ex, ey, _, _) = byId[g.Key].LocalAxes();
                var q = g.Select(x => x.Value).Concat(g.Where(x => step.ContainsKey(x.Key)).Select(x => step[x.Key])).ToList();
                double Most(Vector3 axis) => q.Max(v => Math.Abs(v.Item1 * Vector3.Dot(ex, axis) + v.Item2 * Vector3.Dot(ey, axis)));
                return (Most(ax), Most(ay));
            });
        }
        catch (Exception e) when (e is KeyNotFoundException or NotSupportedException)
        {
            return [];
        }
    }

    /// <summary>
    /// A punção deste modelo saía com força errada (até zero) antes do formato 45: pilar que nasce na laje ou no radier, ou
    /// lançado de cima para baixo. Quem abre um arquivo daquela época precisa verificar de novo.
    /// </summary>
    public static bool PunchingWasWrong(StructuralModel document)
    {
        var slabs = Reinforced(document).ToList();
        if (slabs.Count == 0)
            return false;
        var at = document.Members.SelectMany(m => new[] { (Node: m.Start, Member: m), (Node: m.End, Member: m) }).ToLookup(x => x.Node, x => x.Member);
        return at.Any(g => g.All(m => IsColumn(document, m))
            && (g.Any(m => m.Start.Z > m.End.Z) || g.All(m => Other(m, g.Key).Z > g.Key.Z))
            && slabs.Any(p => OnPlane(p, g.Key)));
    }

    /// <summary>Lajes de concreto armado: as maciças sem cabos e as pré-lajes.</summary>
    private static IEnumerable<Plate> Reinforced(StructuralModel document) => Slabs(document).Where(p => p.Tendons is not { Count: > 0 });

    private static IEnumerable<Plate> Slabs(StructuralModel document) =>
        document.Plates.Where(p => p.Kind == PlateKind.Slab && p.System is null or { IsSolid: true } && ConcreteMemberDesigner.IsConcrete(p.Material))
            .OrderBy(p => p.Id);

    private static bool IsColumn(StructuralModel model, Member m) =>
        ConcreteMemberDesigner.IsConcrete(m.Material) && model.EffectiveDesign(m).Role == MemberRole.Column;

    /// <summary>
    /// Esforços da casca com o x na direção <paramref name="x"/> (no plano dela). O cálculo dá os esforços nos eixos do
    /// elemento, que seguem o primeiro lado do contorno e, na malha de triângulos, mudam de um elemento para o outro.
    /// </summary>
    internal static Reacao.Solver.ShellForces Along(Reacao.Solver.ShellForces f, ShellElement shell, Vector3 x)
    {
        var (ex, ey, _, _) = shell.LocalAxes();
        var (c, s) = (Vector3.Dot(ex, x), Vector3.Dot(ey, x));
        if (Math.Abs(s) < 1e-9 && c > 0)
            return f;
        return f with
        {
            Nx = f.Nx * c * c + f.Ny * s * s + 2 * f.Nxy * c * s, Ny = f.Nx * s * s + f.Ny * c * c - 2 * f.Nxy * c * s,
            Nxy = (f.Ny - f.Nx) * c * s + f.Nxy * (c * c - s * s),
            Mx = f.Mx * c * c + f.My * s * s + 2 * f.Mxy * c * s, My = f.Mx * s * s + f.My * c * c - 2 * f.Mxy * c * s,
            Mxy = (f.My - f.Mx) * c * s + f.Mxy * (c * c - s * s),
            Qx = f.Qx * c + f.Qy * s, Qy = -f.Qx * s + f.Qy * c,
        };
    }

    /// <summary>
    /// Momentos de Wood e Armer com a tração no plano da laje. A barra de uma face leva M/(z·fyd) + N/fyd·(1 − e/z), com
    /// e = d − h/2 a distância dela ao meio da laje: o mesmo aço do momento M + N·(z − e), que com z ≤ d não passa de M + N·h/2.
    /// N de cada direção com a cortante no plano, n + |nxy|; a compressão não alivia. Na face que o momento comprime, o que sobra
    /// da tração (N·h/2 − M): com pouco momento, a laje puxada precisa de barras nas duas faces.
    /// </summary>
    private static SlabDesignMoments Pulled(Reacao.Solver.ShellForces f, double h, bool rib = false)
    {
        var m = WoodArmer.Moments(f.Mx, f.My, f.Mxy);
        var (x, y, t) = (Pull(f.Nx, f.Nxy) * h / 2, Pull(f.Ny, f.Nxy) * h / 2, Math.Abs(f.Mxy));
        var top = rib ? 1.5 : 1; // no T o centro fica perto da capa: z − e chega a 3/4·h para a barra de cima
        static double Face(double designed, double raw, double pull) => pull == 0 ? designed : Math.Max(0, (designed > 0 ? designed : Math.Min(raw, 0)) + pull);
        return new(Face(m.BottomX, f.Mx + t, x), Face(m.BottomY, f.My + t, y), -Face(-m.TopX, t - f.Mx, top * x), -Face(-m.TopY, t - f.My, top * y));
    }

    // Tração de uma direção com a cortante no plano; a compressão é desprezada.
    private static double Pull(double n, double nxy) => Math.Max(n + Math.Abs(nxy), 0);

    // Do centro de cada casca até a face da viga, da parede ou do apoio em linha em que ela encosta (vetor no plano).
    // O esforço da casca é o do centro, a meia malha do apoio: sem este passo o momento negativo sai menor quanto maior a malha.
    // shortcut: a laje lisa junto ao pilar fica com o valor do centro (o pico no nó é singular); refinar a malha ali.
    // Em inside, as cascas com o centro dentro da largura do apoio (viga, parede): a cortante delas não é a da laje.
    // Com solid, a borda da região maciça também é face para as cascas de nervura que encostam nela.
    private static Dictionary<int, List<Vector3>> ToSupportFace(StructuralModel document, StructuralModel analysis, Plate plate, List<ShellElement> shells,
        Dictionary<int, Vector3?>? inside = null, IReadOnlySet<int>? solid = null)
    {
        var solidEdges = shells.Where(x => solid?.Contains(x.Id) == true)
            .SelectMany(x => x.Nodes.Select((n, i) => Edge(n, x.Nodes[(i + 1) % x.Nodes.Count]))).ToHashSet();
        static (int, int) Edge(Node a, Node b) => (Math.Min(a.Id, b.Id), Math.Max(a.Id, b.Id));
        static Vector3 P(Node n) => new(n.X, n.Y, n.Z);
        var normal = PlaneGeometry.Normal(plate.Outline);
        bool InPlane(Node n) => Math.Abs(Vector3.Dot(P(n) - plate.Outline[0], normal)) <= Tolerance;
        static bool On(Vector3 a, Vector3 b, Vector3 p) =>
            Vector3.Dot(p - a, (b - a).Normalized()) is var t && t >= -Tolerance && t <= (b - a).Length + Tolerance && (a + (b - a).Normalized() * t - p).Length <= Tolerance;
        var beams = analysis.Members.Where(m => InPlane(m.Start) && InPlane(m.End))
            .Select(m => (A: P(m.Start), B: P(m.End), Half: m.Section.Bounds is { } b ? (b.YMax - b.YMin) / 2 : 0)).ToList();
        var walls = document.Plates.Where(p => Math.Abs(Vector3.Dot(PlaneGeometry.Normal(p.Outline), normal)) < 0.5).ToList();
        var fixedNodes = analysis.Supports.Where(s => s.Fixes[2]).Select(s => s.Node.Id).ToHashSet();
        var strips = inside is null ? [] : BeamStrips(beams);
        var result = new Dictionary<int, List<Vector3>>();
        foreach (var sh in shells)
        {
            var center = sh.LocalAxes().Center;
            for (var i = 0; i < sh.Nodes.Count; i++)
            {
                var (n1, n2) = (sh.Nodes[i], sh.Nodes[(i + 1) % sh.Nodes.Count]);
                var (a, b) = (P(n1), P(n2));
                // A borda pode cruzar a divisão de duas barras da mesma viga: basta cada ponta estar numa barra alinhada com ela.
                var along = beams.Where(m => Vector3.Cross((m.B - m.A).Normalized(), (b - a).Normalized()).Length < 1e-3
                    && (On(m.A, m.B, a) || On(m.A, m.B, b))).ToList();
                var onBeam = along.Any(m => On(m.A, m.B, a)) && along.Any(m => On(m.A, m.B, b));
                var half = (onBeam ? along : []).Select(m => m.Half)
                    .Concat(walls.Where(w => OnPlane(w, n1) && OnPlane(w, n2)).Select(w => w.Thickness / 2))
                    .Concat(fixedNodes.Contains(n1.Id) && fixedNodes.Contains(n2.Id) ? [0.0] : [])
                    .Concat(solidEdges.Contains(Edge(n1, n2)) && !solid!.Contains(sh.Id) ? [0.0] : [])
                    .DefaultIfEmpty(double.PositiveInfinity).Max();
                var foot = a + (b - a).Normalized() * Vector3.Dot(center - a, (b - a).Normalized()) - center;
                // Dentro da viga: o passo até a face dela, para longe do eixo; dentro de duas vigas (canto), nenhum: vale o centro.
                if (half < double.PositiveInfinity && foot.Length < half - Tolerance && inside is not null)
                    inside[sh.Id] = inside.ContainsKey(sh.Id) ? null : foot.Normalized() * (foot.Length - half);
                if (foot.Length - half is var reach && reach > Tolerance)
                {
                    if (!result.TryGetValue(sh.Id, out var list))
                        result[sh.Id] = list = [];
                    list.Add(foot.Normalized() * reach);
                }
            }

            // Viga larga ou malha fina: as cascas dentro da viga que não encostam no eixo dela. Sem isto, a cortante lida ao lado
            // do pilar crescia com a malha (viga-faixa de 2 m: 139 e 243 kN/m, com malha de 0,75 e 0,25 m).
            if (inside is null || inside.ContainsKey(sh.Id))
                continue;
            var over = strips.Select(x => (Strip: x, Away: center - x.Origin - x.Axis * Vector3.Dot(center - x.Origin, x.Axis), At: Vector3.Dot(center - x.Origin, x.Axis)))
                .Where(x => x.At > x.Strip.From && x.At < x.Strip.To && x.Away.Length is var r && r > Tolerance && r < x.Strip.Half - Tolerance).ToList();
            if (over.Count > 0)
                inside[sh.Id] = over.Count > 1 ? null : over[0].Away.Normalized() * (over[0].Strip.Half - over[0].Away.Length);
        }

        return result;
    }

    // Faixa em planta de cada linha de vigas: os trechos alinhados, de mesma largura e em sequência viram um só.
    private static List<(Vector3 Origin, Vector3 Axis, double From, double To, double Half)> BeamStrips(IReadOnlyList<(Vector3 A, Vector3 B, double Half)> beams)
    {
        var result = new List<(Vector3 Origin, Vector3 Axis, double From, double To, double Half)>();
        foreach (var (a, b, half) in beams.Where(x => x.Half > Tolerance))
        {
            var i = result.FindIndex(x => Math.Abs(x.Half - half) <= Tolerance && Vector3.Cross(x.Axis, (b - a).Normalized()).Length < 1e-3
                && (a - x.Origin - x.Axis * Vector3.Dot(a - x.Origin, x.Axis)).Length <= Tolerance
                && Math.Min(Vector3.Dot(a - x.Origin, x.Axis), Vector3.Dot(b - x.Origin, x.Axis)) <= x.To + Tolerance
                && Math.Max(Vector3.Dot(a - x.Origin, x.Axis), Vector3.Dot(b - x.Origin, x.Axis)) >= x.From - Tolerance);
            if (i < 0)
            {
                result.Add((a, (b - a).Normalized(), 0, (b - a).Length, half));
                continue;
            }

            var (s, t) = (Vector3.Dot(a - result[i].Origin, result[i].Axis), Vector3.Dot(b - result[i].Origin, result[i].Axis));
            result[i] = result[i] with { From = Math.Min(result[i].From, Math.Min(s, t)), To = Math.Max(result[i].To, Math.Max(s, t)) };
        }

        return result;
    }

    // O esforço do centro e o levado a cada face de apoio pelo equilíbrio, com a cortante da própria casca. Na linha de
    // continuidade a laje não gira ao longo do apoio e o momento de torção é nulo; o do centro já entra no primeiro.
    private static IEnumerable<Reacao.Solver.ShellForces> AtFaces(Reacao.Solver.ShellForces f, ShellElement shell, List<Vector3>? toFace, Vector3 x)
    {
        yield return Along(f, shell, x);
        foreach (var step in toFace ?? [])
            yield return AtFace(f, shell, step, x);
    }

    // Da casca com o centro dentro do apoio para a face dele. Junto ao pilar a cortante é um pico, e com ela o negativo passava de
    // zero e saía positivo na face (199 kN·m/m num salão em que nenhuma casca passava de 58). O momento não troca de sinal dentro do
    // apoio: o do vão vem das cascas de fora.
    private static Reacao.Solver.ShellForces FromInside(Reacao.Solver.ShellForces f, ShellElement shell, Vector3 step, Vector3 x) => AtFace(f, shell, step, x, keepSign: true);

    private static Reacao.Solver.ShellForces AtFace(Reacao.Solver.ShellForces f, ShellElement shell, Vector3 step, Vector3 x, bool keepSign = false)
    {
        var n = step.Normalized();
        var (own, g) = (Along(f, shell, x), Along(f, shell, n));
        // De volta aos eixos da laje: a direção x vista do referencial (n, z × n).
        var (c, s) = (Vector3.Dot(n, x), Vector3.Dot(Vector3.Cross(shell.LocalAxes().Z, n), x));
        var (mn, mt) = (g.Mx - g.Qx * step.Length, g.My);
        if (keepSign && mn * g.Mx < 0)
            mn = 0;
        return g with { Mx = mn * c * c + mt * s * s, My = mn * s * s + mt * c * c, Mxy = (mt - mn) * c * s, Nx = own.Nx, Ny = own.Ny, Nxy = own.Nxy };
    }

    // Armadura adotada (m²/m) de cada casca da laje, envoltória das combinações últimas: base X, base Y, topo X, topo Y.
    internal static SlabFlexureRow FlexureOf(StructuralModel document, ResultSet set, Plate plate,
        out Dictionary<int, (double Bx, double By, double Tx, double Ty)> perShell)
    {
        (var row, perShell) = Keep(document, set, plate, () => (NewFlexureOf(document, set, plate, out var steel), steel));
        return row;
    }

    private static SlabFlexureRow NewFlexureOf(StructuralModel document, ResultSet set, Plate plate,
        out Dictionary<int, (double Bx, double By, double Tx, double Ty)> perShell)
    {
        perShell = [];
        var name = NameOf(document, plate);
        SlabFlexureRow Fail(string error) => new(plate.Id, name, plate.Thickness, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, error);
        if (Fck(plate.Material) is not { } fck || fck < 20 || fck > 90)
            return Fail($"O nome do concreto \"{plate.Material.Name}\" não diz a classe (C20 a C90).");
        if (set.Plumb is null)
            return Fail("Sem resultados.");
        var h = plate.Thickness;
        var cover = Criteria(document, plate).NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        var depths = ConcreteMemberDesigner.SlabDepths(plate, cover, Bar, Bar, Bar, Bar);
        var (d, dy) = plate.PlanksAlongX is null ? (h - cover - Bar / 2, h - cover - 1.5 * Bar) : (Math.Min(depths.BottomX, depths.TopX), Math.Min(depths.BottomY, depths.TopY));
        if (!(Math.Min(d, plate.PlanksAlongX is null ? d : dy) > Bar && d < h))
            return Fail(plate.PlanksAlongX is null ? "Laje fina demais para o cobrimento." : "Capa da pré-laje fina demais para o cobrimento e a armadura de cima.");
        // Seção que trabalha em cada direção: atravessando as juntas da pré-laje, só a capa.
        var (hx, hy) = (plate.PlanksAlongX == false ? h - plate.PlankThickness : h, plate.PlanksAlongX == true ? h - plate.PlankThickness : h);
        var first = (long)plate.Id * AnalysisModel.PlateShellBlock;
        var shells = set.Plumb.Shells.Where(s => s.Id > first && s.Id <= first + AnalysisModel.PlateShellBlock).ToList();
        if (shells.Count == 0)
            return Fail("A laje não tem cascas no cálculo (malha renumerada ou laje por faixas).");
        var forces = new ResultDesignForces(set);
        var states = set.States.Where(s => s.State is not null && forces.Combinations.Any(c => c.Ultimate && c.Name == s.Name)).ToList();
        if (states.Count == 0)
            return Fail("Não há combinações últimas nos resultados.");

        var concrete = new ConcreteDesignParameters(fck);
        var compression = false;
        // Balanço (Tabela 13.2): abaixo de 10 cm a laje reprova pela espessura, com o γn do limite.
        // Na placa única que passa além da viga, só as cascas do balanço levam o fator.
        var overhangs = Overhangs(document, plate);
        var overhang = overhangs.Count > 0;
        var gammaN = overhang ? SlabGeometry.CantileverGammaN(Math.Max(h, 0.10)) : 1;
        var planeNormal = PlaneGeometry.Normal(plate.Outline);
        var cantilevered = gammaN > 1 ? shells.Where(s => overhangs.Any(o => Inside(o, s.LocalAxes().Item4, planeNormal))).Select(s => s.Id).ToHashSet() : [];
        double GammaOf(int shell) => cantilevered.Contains(shell) ? gammaN : 1;
        Reacao.Solver.ShellForces Forces(ResultState st, int shell)
        {
            var (f, g) = (st.State!.Shell(shell), GammaOf(shell));
            return f with { Mx = g * f.Mx, My = g * f.My, Mxy = g * f.Mxy, Qx = g * f.Qx, Qy = g * f.Qy };
        }

        double Steel(double md, double dd, double depth)
        {
            var r = Reacao.Codes.Concrete.Beams.RectangularBeamFlexure.Design(1, depth, dd, depth - dd, md, concrete);
            compression |= r.DoubleReinforced;
            return r.AsRequired;
        }

        double bx = 0, by = 0, tx = 0, ty = 0;
        var all = new Dictionary<(string Combination, int Shell), Reacao.Solver.ShellForces>();
        var inside = new Dictionary<int, Vector3?>();
        var toFace = ToSupportFace(document, set.Plumb, plate, shells, inside);
        var (axes, across, _) = plate.DesignAxes();
        var columns = ColumnsOn(document, plate);
        bool Fine(ShellElement x) => Math.Sqrt(x.Area) < 2 * d;
        var framed = ColumnsOn(document, plate, framed: true);
        var rows = FaceRows(plate, shells, columns, framed, d);
        var corners = CornerStrips(plate, shells, columns, toFace);
        // Momentos de cálculo de cada casca na faixa dos pilares, por combinação, e o piso da transferência de momento em cada pilar.
        var design = new Dictionary<(string Combination, int Shell), SlabDesignMoments>();
        var byId = shells.ToDictionary(s => s.Id);
        var plates = columns.Count == 0 ? [] : Slabs(document).ToList();
        var transfer = columns.ToDictionary(c => c, c => Transfer(document, forces, [.. states.Select(s => s.Name)], plates, plate, c, d));
        foreach (var part in rows.Values.SelectMany(r => r.X.Concat(r.Y)).SelectMany(r => r).Select(p => p.Shell).Distinct())
            foreach (var st in states)
                try
                {
                    var f = Along(Forces(st, part), byId[part], axes);
                    design[(st.Name, part)] = Pulled(f, h);
                }
                catch (Exception e) when (e is KeyNotFoundException or NotSupportedException)
                {
                    return Fail($"Sem os esforços da casca {part} na combinação {st.Name}: laje não verificada.");
                }

        foreach (var sh in shells)
        {
            double sbx = 0, sby = 0, stx = 0, sty = 0;
            if (rows.TryGetValue(sh.Id, out var near) && transfer.TryGetValue(near.Column, out var floor))
            {
                (sbx, sby, stx, sty) = (floor.BottomX, floor.BottomY, -floor.TopX, -floor.TopY);
            }

            foreach (var st in states)
            {
                Reacao.Solver.ShellForces f;
                try
                {
                    f = Forces(st, sh.Id);
                }
                catch (Exception e) when (e is KeyNotFoundException or NotSupportedException)
                {
                    return Fail($"Sem os esforços da casca {sh.Id} na combinação {st.Name}: laje não verificada.");
                }

                all[(st.Name, sh.Id)] = st.State!.Shell(sh.Id); // sem o γn: a cortante sai da derivada, que não pode ver o degrau dele na viga
                if (near is not null)
                {
                    var o = Along(f, sh, axes);
                    var own = Pulled(o, h);
                    double Row(IReadOnlyList<List<RowPart>> lines, Func<SlabDesignMoments, double> value) => RowAverage(lines, id => value(design[(st.Name, id)]), value(own));
                    (sbx, stx) = (Math.Max(sbx, Row(near.X, m => m.BottomX)), Math.Min(stx, -Row(near.X, m => -m.TopX)));
                    (sby, sty) = (Math.Max(sby, Row(near.Y, m => m.BottomY)), Math.Min(sty, -Row(near.Y, m => -m.TopY)));
                    continue;
                }

                // No canto reentrante, o negativo médio da faixa de projeto no lugar do negativo da casca; o levado à face de um
                // apoio segue valendo na direção dele.
                var strips = corners.GetValueOrDefault(sh.Id);
                double Corner(List<CornerStrip>? list, Func<SlabDesignMoments, double> top) =>
                    (list ?? []).Min(x => (double?)-x.Average((id, step) => -top(Pulled(AtCorner(x, Forces(st, id), byId[id], step, axes), h)))) ?? 0;
                (stx, sty) = (Math.Min(stx, Corner(strips.X, m => m.TopX)), Math.Min(sty, Corner(strips.Y, m => m.TopY)));
                var steps = toFace.GetValueOrDefault(sh.Id) ?? [];
                foreach (var m in AtFaces(f, sh, steps, axes).Select(g => Pulled(g, h)))
                    (sbx, sby) = (Math.Max(sbx, m.BottomX), Math.Max(sby, m.BottomY));
                double Top(List<CornerStrip>? list, Vector3 axis, Func<SlabDesignMoments, double> top) =>
                    AtFaces(f, sh, [.. StepsBeside(list, sh.Id, steps, axis)], axes).Skip(list is { Count: > 0 } ? 1 : 0).Min(g => (double?)top(Pulled(g, h))) ?? 0;
                (stx, sty) = (Math.Min(stx, Top(strips.X, axes, m => m.TopX)), Math.Min(sty, Top(strips.Y, across, m => m.TopY)));
            }

            try
            {
                perShell[sh.Id] = (Steel(sbx, d, hx), Steel(sby, dy, hy), Steel(stx, d, hx), Steel(sty, dy, hy));
            }
            catch (ArgumentException)
            {
                // Laje fina: nem a armadura de compressão trabalharia. Só esta laje reprova; as outras seguem.
                var md = new[] { sbx, sby, -stx, -sty }.Max();
                return Fail($"Não atende à flexão: o momento de {md.ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))} kN·m/m passa do que a espessura suporta (14.6.4.3). Aumente a espessura.");
            }

            (bx, by, tx, ty) = (Math.Max(bx, sbx), Math.Max(by, sby), Math.Min(tx, stx), Math.Min(ty, sty));
        }

        var minBottom = SlabMinimumSteel.PerMeter(SlabSteelPosition.PositiveTwoWay, h, d, concrete);
        var minTop = SlabMinimumSteel.PerMeter(SlabSteelPosition.Negative, h, d, concrete);
        // Cortante sem estribos (19.4.1) com ρ1 da armadura adotada na casca, a maior das duas faces na direção. A cortante
        // vem do equilíbrio dos momentos (Qx = ∂Mx/∂x + ∂Mxy/∂y), com uma superfície de 2º grau ajustada por mínimos
        // quadrados nos centros das cascas de duas voltas em torno desta e derivada no centro dela: a cortante própria do
        // elemento chega a errar o dobro junto aos apoios.
        // Ao lado do apoio vale a cortante a d da face dele (19.4.1), e não a do centro da casca, que com malha de 1 m fica a uns 40 cm.
        // shortcut: a face de maior armadura conta como a tracionada; trocar se aparecer laje que passa por pouco.
        var (shearU, shearCombination) = (0.0, "");
        var punched = Punched(shells, columns, axes, across, d - Bar / 2);
        // Sobre o pilar com viga a cortante também é o pico do nó: vale a partir da face dele e, com cascas de até 2d, de d da face (19.4.1).
        // Fora da viga-faixa, dentro de C' (a 2d) quem verifica é a punção (FramedPunching), como no pilar direto na laje.
        punched.UnionWith(Inside(shells, framed).Concat(Inside(shells.Where(Fine), framed, d))
            .Concat(Inside(shells.Where(Fine), [.. framed.Where(c => BandAt(document, c.Node, [.. document.Members.Where(m => m.Start == c.Node || m.End == c.Node)]) is null)], 2 * d)).Select(x => x.Id));
        var toD = toFace.Where(x => !inside.ContainsKey(x.Key)).ToDictionary(x => x.Key, x => x.Value.Where(v => v.Length > d).Select(v => v * (1 - d / v.Length)).ToList());
        var nearFace = new Dictionary<(string Combination, int Shell), List<(double Qx, double Qy)>>();
        var q = EquilibriumShear(shells, states.Select(st => st.Name).ToList(), all, punched, toD, nearFace);
        // Logo ao lado desse pilar, a média em 4d, como na região maciça da nervurada: a malha fina mostra o pico que a laje reparte.
        var loose = framed.Count == 0 ? [] : Inside(shells.Where(x => !inside.ContainsKey(x.Id) && !punched.Contains(x.Id)), framed, 10 * d).ToList();
        var beside = Inside(loose.Where(Fine), framed, 6 * d).Select(x => x.Id).ToHashSet();
        var spread = beside.Count == 0 ? [] : RibStrips(loose, axes, across, 4 * d, shift: true);
        // Entre uma força ou parede e o apoio a cortante tem um degrau que a superfície alisa (28 % a menos com uma casca só entre os dois): ali
        // vale também a do próprio elemento (StepShear), na média em 4d.
        var stepped = NearForce(set.Plumb, shells).Where(id => toFace.ContainsKey(id) && !inside.ContainsKey(id) && !punched.Contains(id) && !beside.Contains(id)).ToHashSet();
        var stepShear = stepped.Count == 0 ? [] : StepShear(set.Plumb, shells, toFace, states.Select(st => st.Name), (st, id) => all[(st, id)]);
        var ownStrips = stepped.Count == 0 ? [] : RibStrips([.. shells.Where(x => toFace.ContainsKey(x.Id) && !inside.ContainsKey(x.Id) && !punched.Contains(x.Id))], axes, across, 4 * d, shift: true);
        foreach (var sh in shells.Where(sh => !inside.ContainsKey(sh.Id) && !punched.Contains(sh.Id)))
        {
            var a = perShell[sh.Id];
            var vx = SlabShear.VRd1(1, d, Math.Max(Math.Max(a.Bx, a.Tx), minBottom), concrete);
            var vy = SlabShear.VRd1(1, dy, Math.Max(Math.Max(a.By, a.Ty), minBottom), concrete);
            foreach (var st in states)
            {
                // A tração no plano da laje baixa a resistência (0,15·σcp, com a compressão desprezada).
                double Lower(double v, double n, double dd) => Math.Max(v - 0.15 * Math.Max(n, 0) / h * dd, 1e-6);
                Reacao.Solver.ShellForces Shear(ShellElement x, (double Qx, double Qy) v) =>
                    Along(all[(st.Name, x.Id)] with { Qx = GammaOf(x.Id) * v.Qx, Qy = GammaOf(x.Id) * v.Qy }, x, axes);
                double Mean(List<RowPart> row, Func<Reacao.Solver.ShellForces, double> value) => row.Sum(p => p.Width * value(Shear(byId[p.Shell], q[(st.Name, p.Shell)])));
                double Own(List<RowPart> row, Func<Reacao.Solver.ShellForces, double> value) => row.Sum(p => p.Width * value(Shear(byId[p.Shell], stepShear[(st.Name, p.Shell)])));
                void Check(Reacao.Solver.ShellForces r)
                {
                    if (Math.Max(Math.Abs(r.Qx) / Lower(vx, r.Nx, d), Math.Abs(r.Qy) / Lower(vy, r.Ny, dy)) is var u && u > shearU)
                        (shearU, shearCombination) = (u, st.Name);
                }

                if (stepped.Contains(sh.Id))
                    Check(Shear(sh, default) with { Qx = Own(ownStrips[sh.Id].X, f => f.Qx), Qy = Own(ownStrips[sh.Id].Y, f => f.Qy) });
                foreach (var v in beside.Contains(sh.Id) ? [q[(st.Name, sh.Id)]] : nearFace.GetValueOrDefault((st.Name, sh.Id), []).Prepend(q[(st.Name, sh.Id)]))
                {
                    // Nas direções da armadura (a de x com d, a de y com d − φ).
                    var r = Shear(sh, v);
                    if (beside.Contains(sh.Id))
                        r = r with { Qx = Mean(spread[sh.Id].X, f => f.Qx), Qy = Mean(spread[sh.Id].Y, f => f.Qy) };
                    Check(r);
                }
            }
        }

        var (contact, contactCombination) = plate.PlanksAlongX is { } alongX
            ? PlankContact([.. shells.Where(x => !inside.ContainsKey(x.Id))], states, all, q, axes, alongX, alongX ? d : dy, GammaOf, PrecastInterface.Resistance(0, concrete)) : (0, "");
        var area = (BottomX: Math.Max(Steel(bx, d, hx), minBottom), BottomY: Math.Max(Steel(by, dy, hy), minBottom), TopX: Math.Max(Steel(tx, d, hx), minTop), TopY: Math.Max(Steel(ty, dy, hy), minTop));
        // A conta acima é com φ10. Barra mais grossa fica mais para dentro: a área sobe para a altura útil dela, e a bitola pode subir de novo.
        for (var turn = 0; turn < SlabDetailing.Standard.Count; turn++)
        {
            var (px, py, nx, ny) = ConcreteMemberDesigner.SlabLayers(document, plate.Id, area);
            double Phi(SlabLayer? layer) => Math.Max(layer?.Diameter ?? Bar, Bar);
            var real = ConcreteMemberDesigner.SlabDepths(plate, cover, Phi(px), Phi(py), Phi(nx), Phi(ny));
            var before = area;
            try
            {
                area = (Math.Max(area.BottomX, Steel(bx, Math.Min(d, real.BottomX), hx)), Math.Max(area.BottomY, Steel(by, Math.Min(dy, real.BottomY), hy)),
                    Math.Max(area.TopX, Steel(tx, Math.Min(d, real.TopX), hx)), Math.Max(area.TopY, Steel(ty, Math.Min(dy, real.TopY), hy)));
            }
            catch (ArgumentException)
            {
                compression = true; // com a altura útil da barra grossa, nem a de compressão trabalharia
                break;
            }

            if (area == before)
                break;
        }

        // Ao lado do pilar com viga a cortante só é lida a d da face com cascas menores que 2d; maiores que d, ainda sai abaixo da real.
        var side = framed.Count == 0 || shearU <= 0.5 ? 0 : Inside(shells, framed, 6 * d).SelectMany(x => x.Nodes.Select((n, i) => (A: n, B: x.Nodes[(i + 1) % x.Nodes.Count])))
            .Select(e => new Vector3(e.B.X - e.A.X, e.B.Y - e.A.Y, e.B.Z - e.A.Z).Length).DefaultIfEmpty(0).Max();
        var row = new SlabFlexureRow(plate.Id, name, h, d, bx, by, tx, ty, area.BottomX, area.BottomY, area.TopX, area.TopY, minBottom, minTop, null)
        {
            CoarseMesh = side > d + 1e-6 ? side : null, NeedsCompressionSteel = compression, ShearUtilization = shearU, ShearCombination = shearCombination, GammaN = gammaN,
            InterfaceUtilization = contact, InterfaceCombination = contactCombination, DepthY = plate.PlanksAlongX is null ? null : dy,
            MinimumThickness = Math.Max(overhang ? SlabGeometry.MinimumThickness(SolidSlabUse.Cantilever) : 0, SlabGeometry.MinimumThickness(FlatUse(document, plate, columns))),
        };
        var layers = ConcreteMemberDesigner.SlabLayers(document, plate.Id, (row.AsBottomX, row.AsBottomY, row.AsTopX, row.AsTopY));
        return row with { NoBars = layers.BottomX is null || layers.BottomY is null || layers.TopX is null || layers.TopY is null };
    }

    // Contato da pré-laje com a capa (NBR 9062:2017, 6.3.3): τSd = Fd/(av·b), com av do apoio, ou do momento nulo, ao momento máximo. Como
    // dF/dx = V/z, a média de V/(0,9·d) no trecho em que a cortante e o momento não mudam de sinal dá o mesmo valor, sem achar o momento máximo.
    private static (double Utilization, string Combination) PlankContact(IReadOnlyList<Reacao.Core.Model.ShellElement> shells, IReadOnlyList<ResultState> states,
        Dictionary<(string Combination, int Shell), Reacao.Solver.ShellForces> all, Dictionary<(string Combination, int Shell), (double Qx, double Qy)> shear,
        Vector3 axes, bool alongX, double d, Func<int, double> gamma, double resistance)
    {
        var (worst, name) = (0.0, "");
        // Faixas da largura da malha, com as cascas na ordem das placas.
        var size = Math.Sqrt(shells.Average(s => s.Area));
        var strips = shells.Select(s => (Shell: s, At: s.LocalAxes().Item4, Normal: s.LocalAxes().Z)).Select(s => (s.Shell, X: Vector3.Dot(s.At, axes), Y: Vector3.Dot(s.At, Vector3.Cross(s.Normal, axes))))
            .Select(s => (s.Shell, Along: alongX ? s.X : s.Y, Across: alongX ? s.Y : s.X)).GroupBy(s => Math.Round(s.Across / size)).Select(g => g.OrderBy(s => s.Along).ToList()).ToList();
        foreach (var st in states)
            foreach (var strip in strips)
            {
                var runs = new List<(int V, int M, double Sum, int Count)>();
                foreach (var (shell, _, _) in strip)
                {
                    if (!shear.TryGetValue((st.Name, shell.Id), out var q))
                        continue;
                    var f = Along(all[(st.Name, shell.Id)] with { Qx = q.Qx, Qy = q.Qy }, shell, axes);
                    var (v, m) = alongX ? (gamma(shell.Id) * f.Qx, f.Mx) : (gamma(shell.Id) * f.Qy, f.My);
                    if (runs.Count > 0 && runs[^1].V == Math.Sign(v) && runs[^1].M == Math.Sign(m))
                        runs[^1] = runs[^1] with { Sum = runs[^1].Sum + Math.Abs(v), Count = runs[^1].Count + 1 };
                    else
                        runs.Add((Math.Sign(v), Math.Sign(m), Math.Abs(v), 1));
                }

                foreach (var run in runs)
                    if (run.Sum / run.Count / (0.9 * d) / resistance is var u && u > worst)
                        (worst, name) = (u, st.Name);
            }

        return (worst, name);
    }

    // Laje lisa: algum pilar de baixo direto nela. O radier (pilares só para cima) não é laje deste item.
    private static SolidSlabUse FlatUse(StructuralModel document, Plate plate, IReadOnlyList<SlabColumn> columns)
    {
        var under = columns.Where(c => c.Members.Any(m => Other(m, c.Node).Z < c.Node.Z)).ToList();
        var normal = PlaneGeometry.Normal(plate.Outline);
        return under.Count == 0 ? SolidSlabUse.Roof
            : under.All(c => (plate.Regions ?? []).Any(r => r.Kind == SlabRegionKind.Drop && r.Thickness > plate.Thickness
                && Inside(r.Outline, new Vector3(c.Node.X, c.Node.Y, c.Node.Z), normal))) ? SolidSlabUse.Mushroom : SolidSlabUse.Flat;
    }

    // Cortante por metro de cada casca em cada combinação pelo equilíbrio dos momentos (Qx = ∂Mx/∂x + ∂Mxy/∂y), com uma
    // superfície de 2º grau ajustada nos centros das cascas de duas voltas em torno dela; a do elemento se faltar vizinho. Em
    // atPoints, a mesma superfície nos pontos points, medidos do centro da casca.
    private static Dictionary<(string Combination, int Shell), (double Qx, double Qy)> EquilibriumShear(
        IReadOnlyList<Reacao.Core.Model.ShellElement> shells, IReadOnlyList<string> states, Dictionary<(string Combination, int Shell), Reacao.Solver.ShellForces> all,
        IReadOnlySet<int>? punched = null, IReadOnlyDictionary<int, List<Vector3>>? points = null, Dictionary<(string Combination, int Shell), List<(double Qx, double Qy)>>? atPoints = null)
    {
        var result = new Dictionary<(string, int), (double, double)>();
        var around = shells.SelectMany(sh => sh.Nodes.Select(n => (n.Id, sh))).ToLookup(x => x.Id, x => x.sh);
        // As cascas dentro do contorno da punção (punched) ficam de fora, também do ajuste das vizinhas: o pico no nó do pilar o entorta.
        foreach (var sh in shells.Where(x => punched?.Contains(x.Id) != true))
        {
            var (ex, ey, _, center) = sh.LocalAxes();
            var ring = sh.Nodes.SelectMany(n => around[n.Id]).Distinct().ToList();
            var near = ring.SelectMany(o => o.Nodes.SelectMany(n => around[n.Id])).Distinct().Where(o => punched?.Contains(o.Id) != true)
                .Select(o => (Shell: o, X: Vector3.Dot(o.LocalAxes().Item4 - center, ex), Y: Vector3.Dot(o.LocalAxes().Item4 - center, ey))).ToList();
            var fit = Gradient(near.Select(o => (o.X, o.Y)).ToList());
            var fits = points?.GetValueOrDefault(sh.Id)?.Select(v => Gradient([.. near.Select(o => (o.X - Vector3.Dot(v, ex), o.Y - Vector3.Dot(v, ey)))])).ToList();
            foreach (var st in states)
            {
                var own = all[(st, sh.Id)];
                // Derivadas pelos pesos; a cortante do próprio elemento se faltar vizinho.
                (double Qx, double Qy) Shear((double Dx, double Dy)[]? weights)
                {
                    if (weights is null)
                        return (own.Qx, own.Qy);
                    var (qx, qy) = (0.0, 0.0);
                    for (var i = 0; i < near.Count; i++)
                    {
                        var (f, (dx, dy)) = (all[(st, near[i].Shell.Id)], weights[i]);
                        (qx, qy) = (qx + dx * f.Mx + dy * f.Mxy, qy + dx * f.Mxy + dy * f.My);
                    }

                    return (qx, qy);
                }

                result[(st, sh.Id)] = Shear(fit);
                if (fits is { Count: > 0 })
                    atPoints![(st, sh.Id)] = [.. fits.Select(Shear)];
            }
        }

        return result;
    }

    // Peso do valor em cada ponto nas derivadas em x e em y no centro da casca (x = y = 0): superfície a + b·x + c·y + d·x² + e·x·y + f·y²
    // por mínimos quadrados, ou plano quando os centros não bastam; nulo com centros alinhados. Só depende da malha: serve a todas as combinações.
    private static (double Dx, double Dy)[]? Gradient(List<(double X, double Y)> points)
    {
        foreach (var terms in new[] { 6, 3 })
        {
            if (points.Count < terms + (terms == 6 ? 2 : 0))
                continue;
            double[] Basis(double x, double y) => terms == 6 ? [1, x, y, x * x, x * y, y * y] : [1, x, y];
            var rows = points.Select(p => Basis(p.X, p.Y)).ToList();
            var a = new double[terms, terms + 3];
            foreach (var row in rows)
                for (var i = 0; i < terms; i++)
                    for (var j = 0; j < terms; j++)
                        a[i, j] += row[i] * row[j];
            (a[1, terms], a[2, terms + 1]) = (1, 1); // linhas de b e de c na inversa
            if (Solve(a, terms) is { } x)
                return [.. rows.Select(row => (Enumerable.Range(0, terms).Sum(i => x[i, 0] * row[i]), Enumerable.Range(0, terms).Sum(i => x[i, 1] * row[i])))];
        }

        return null;
    }

    // Gauss com pivô parcial sobre [A | B] (B com 3 colunas); nulo com A singular.
    private static double[,]? Solve(double[,] a, int n)
    {
        var scale = 0.0;
        for (var i = 0; i < n; i++)
            scale = Math.Max(scale, Math.Abs(a[i, i]));
        for (var c = 0; c < n; c++)
        {
            var pivot = Enumerable.Range(c, n - c).MaxBy(r => Math.Abs(a[r, c]));
            if (Math.Abs(a[pivot, c]) <= 1e-12 * scale)
                return null;
            for (var j = 0; j < n + 3; j++)
                (a[c, j], a[pivot, j]) = (a[pivot, j], a[c, j]);
            for (var r = 0; r < n; r++)
            {
                if (r == c)
                    continue;
                var f = a[r, c] / a[c, c];
                for (var j = c; j < n + 3; j++)
                    a[r, j] -= f * a[c, j];
            }
        }

        var x = new double[n, 3];
        for (var i = 0; i < n; i++)
            for (var k = 0; k < 3; k++)
                x[i, k] = a[i, n + k] / a[i, i];
        return x;
    }

    // ρ das armaduras de topo junto ao pilar (de baixo no pilar que nasce na laje): média das cascas que tocam o nó, com a mínima por baixo (19.5.3.2).
    private static (double X, double Y) Rho(StructuralModel analysis, Node node,
        Dictionary<int, (double Bx, double By, double Tx, double Ty)> perShell, SlabFlexureRow row, double dx, double dy, bool bottom)
    {
        var around = analysis.Shells.Where(s => perShell.ContainsKey(s.Id) && s.Nodes.Any(n => n.Id == node.Id)).Select(s => perShell[s.Id]).ToList();
        var asx = around.Count == 0 ? (bottom ? row.AsBottomX : row.AsTopX) : Math.Max(around.Average(a => bottom ? a.Bx : a.Tx), bottom ? row.AsMinBottom : row.AsMinTop);
        var asy = around.Count == 0 ? (bottom ? row.AsBottomY : row.AsTopY) : Math.Max(around.Average(a => bottom ? a.By : a.Ty), bottom ? row.AsMinBottom : row.AsMinTop);
        return (asx / dx, asy / dy);
    }

    private static ConcreteCriteria Criteria(StructuralModel model, Plate plate) => ConcreteCriteria.ForSlab(model, plate);

    private const double Tolerance = 1e-3;

    internal static bool OnPlane(Plate plate, Node n)
    {
        var p = new Vector3(n.X, n.Y, n.Z);
        var o = plate.Outline[0];
        var normal = PlaneGeometry.Normal(plate.Outline);
        if (Math.Abs(Vector3.Dot(p - o, normal)) > Tolerance)
            return false;
        return Inside(plate.Outline, p, normal) || EdgesThrough(plate, p) > 0;
    }

    // Volta inteira de laje é interno; metade ou mais (inclusive canto reentrante, a favor da segurança) é borda; menos é canto.
    // A borda livre a menos de 2d da face corta o contorno C' e também vale, mesmo com o nó para dentro da laje. Edges: cada
    // borda livre pelo lado do pilar perpendicular a ela (true: c1) e o sentido dele que entra na laje.
    // shortcut: borda enviesada em relação ao pilar usa o lado mais perto da perpendicular.
    private static (PunchingPosition Position, (bool AlongC1, int Inward)[] Edges) PositionOf(IReadOnlyList<Plate> plates, Node node,
        Func<Vector3, (double X, double Y)> plan, double c1, double c2, double reach)
    {
        var angle = plates.Sum(p => AngleAt(p, node));
        var center = new Vector3(node.X, node.Y, node.Z);
        var edges = new HashSet<(bool AlongC1, int Inward)>();
        foreach (var plate in plates)
        {
            var o = plate.Outline;
            var normal = PlaneGeometry.Normal(o);
            for (var i = 0; i < o.Count; i++)
            {
                var (a, b) = (o[i], o[(i + 1) % o.Count]);
                var along = b - a;
                var length = along.Length;
                if (length <= Tolerance)
                    continue;
                var t = Math.Clamp(Vector3.Dot(center - a, along) / (length * length), 0, 1);
                var near = a + along * t;
                var (x, y) = plan(near);
                var gap = Math.Sqrt(Math.Pow(Math.Max(Math.Abs(x) - c1 / 2, 0), 2) + Math.Pow(Math.Max(Math.Abs(y) - c2 / 2, 0), 2));
                if (gap >= reach)
                    continue;
                // Livre: logo depois da borda, a 1 cm da ponta para dentro dela, não há laje.
                var inner = a + along * Math.Clamp(t, Math.Min(0.01 / length, 0.5), Math.Max(1 - 0.01 / length, 0.5));
                var outside = inner + Vector3.Cross(along, normal) * (0.01 / length);
                if (plates.Any(p => p != plate && Inside(p.Outline, outside, normal)))
                    continue;
                var (ax, ay) = (plan(b).X - plan(a).X, plan(b).Y - plan(a).Y);
                var alongC1 = Math.Abs(ax) <= Math.Abs(ay);
                var (out1, in1) = (plan(outside), plan(inner));
                edges.Add((alongC1, -Math.Sign(alongC1 ? out1.X - in1.X : out1.Y - in1.Y)));
            }
        }

        var missing = new List<(bool, int)>();
        var position = angle < Math.PI - 0.01 ? PunchingPosition.Corner
            : angle > Math.PI + 0.01 && angle < 2 * Math.PI - 0.01 ? PunchingPosition.Edge
            : edges.Select(e => e.AlongC1).Distinct().Count() switch { 0 => PunchingPosition.Interior, 1 => PunchingPosition.Edge, _ => PunchingPosition.Corner };
        // Sem borda achada (laje fina junto a outra de fora da conta): os dois lados, valendo o pior. No canto, sempre os dois.
        // Sem o sentido da borda (0), o momento vale no pior deles.
        foreach (var side in new[] { true, false })
            if (!edges.Any(e => e.AlongC1 == side) && (edges.Count == 0 || position == PunchingPosition.Corner))
                missing.Add((side, 0));
        return (position, [.. edges, .. missing]);
    }

    // Ângulo em volta do ponto coberto pela placa, rad: 2π dentro dela, π num lado e o ângulo interno num vértice.
    private static double AngleAt(Plate plate, Node n)
    {
        var p = new Vector3(n.X, n.Y, n.Z);
        var o = plate.Outline;
        var vertex = Enumerable.Range(0, o.Count).FirstOrDefault(i => (o[i] - p).Length <= Tolerance, -1);
        if (vertex < 0)
            return EdgesThrough(plate, p) > 0 ? Math.PI : 2 * Math.PI;
        var next = o[(vertex + 1) % o.Count] - o[vertex];
        var last = o[(vertex + o.Count - 1) % o.Count] - o[vertex];
        var angle = Math.Atan2(Vector3.Dot(Vector3.Cross(next, last), PlaneGeometry.Normal(o)), Vector3.Dot(next, last));
        return angle < 0 ? angle + 2 * Math.PI : angle;
    }

    // Lados do contorno que passam pelo ponto (dois no vértice).
    private static int EdgesThrough(Plate plate, Vector3 p)
    {
        var o = plate.Outline;
        var count = 0;
        for (var i = 0; i < o.Count; i++)
        {
            var (a, b) = (o[i], o[(i + 1) % o.Count]);
            var ab = b - a;
            var t = Math.Clamp(Vector3.Dot(p - a, ab) / Vector3.Dot(ab, ab), 0, 1);
            if ((a + ab * t - p).Length <= Tolerance)
                count++;
        }

        return count;
    }

    private static bool Inside(IReadOnlyList<Vector3> outline, Vector3 p, Vector3 normal) => PlaneGeometry.Contains(outline, p, normal);

    /// <summary>
    /// Fator que leva o esforço da barra da nervura (ou da faixa) ao da seção inteira: no cálculo a capa é casca nos mesmos
    /// nós e a barra fica com a inércia menos a da capa (AnalysisModel), de modo que as duas curvam juntas e dividem o
    /// momento na proporção das inércias; (I_barra + b·h_f³/12) / I_barra devolve a parte da capa.
    /// </summary>
    internal static double WithTopping(Member rib, double width, double topping) =>
        rib.Section.InertiaY > 0 && topping > 0 ? (rib.Section.InertiaY + width * topping * topping * topping / 12) / rib.Section.InertiaY : 1;

    private static double? Fck(Material material) => Reacao.Codes.Concrete.ConcreteMemberDesigner.FckOf(material);
}
