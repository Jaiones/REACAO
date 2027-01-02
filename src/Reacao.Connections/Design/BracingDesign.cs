using Reacao.Catalogs.Profiles;
using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>Forma da diagonal na ligação com cartela (catálogo, item 4 e 5; ADR 0165).</summary>
public enum BraceShape
{
    /// <summary>Cantoneira, ligada por uma aba.</summary>
    Angle,

    /// <summary>Perfil U, ligado pela alma.</summary>
    Channel,

    /// <summary>Barra chata.</summary>
    Flat,

    /// <summary>Tubo circular (CHS).</summary>
    CircularTube,

    /// <summary>Tubo retangular ou quadrado (RHS).</summary>
    RectangularTube,

    /// <summary>Perfil I (só barra marcada como contraventamento ou tirante), com a alma no plano da cartela e chapas de emenda dos dois lados.</summary>
    ISection,

    /// <summary>Duas cantoneiras costas com costas (2L em T), com a cartela entre elas: ligação centrada, parafusos em corte duplo.</summary>
    DoubleAngle,

    /// <summary>Barra redonda (só marcada como contraventamento ou tirante), deitada na cartela e soldada nela dos dois lados.</summary>
    RoundBar,
}

/// <summary>A seção da diagonal como a ligação a vê (m, m²).</summary>
/// <param name="Shape">Forma.</param>
/// <param name="Area">A_g.</param>
/// <param name="Width">Largura do elemento ligado no plano da cartela: aba, alma do U, largura da barra, diâmetro ou lado do tubo.</param>
/// <param name="Thickness">Espessura do elemento ligado (parede, no tubo).</param>
/// <param name="Eccentricity">e_c de 5.2.5: do plano da ligação ao centroide.</param>
/// <param name="Depth">Outra dimensão (aba de fora, mesa do U, lado do tubo perpendicular à cartela, mesa do I).</param>
/// <param name="Flange">Espessura da mesa, no perfil I; 0 nos outros.</param>
/// <param name="ColdFormed">Formado a frio (cantoneira ou U dobrados).</param>
public sealed record BraceSection(BraceShape Shape, double Area, double Width, double Thickness, double Eccentricity, double Depth, double Flange = 0, bool ColdFormed = false, bool Vertex = false)
{
    /// <summary>Parede ligada pela NBR 14762 (formado a frio até 4,75 mm, 10.3.1); senão pela NBR 8800.</summary>
    public bool ThinWall => ColdFormed && Thickness <= 0.00475 + 1e-12;

    /// <summary>U com enrijecedores de borda: eles fecham as abas, e ele não entra como barra de alma no nó soldado de U.</summary>
    public bool Lipped { get; init; }

    /// <summary>Tubo: entra na cartela por um rasgo.</summary>
    public bool Tube => Shape is BraceShape.CircularTube or BraceShape.RectangularTube;

    /// <summary>
    /// Cantoneira (ou 2L costas com costas) parafusada: da linha do centroide à linha de furos no meio da aba ligada, no
    /// plano da cartela (onde a porca não bate na outra aba e o rasgamento da aba é medido). Zero nas outras formas.
    /// </summary>
    public double LegOffset => Shape is BraceShape.Angle or BraceShape.DoubleAngle && !Vertex
        ? Width / 2 - (Width * Width / 2 + (Depth - Thickness) * Thickness / 2) / (Width + Depth - Thickness)
        : 0;
}

/// <summary>Cantoneiras nas mesas da diagonal I emendada na cartela ("Bracing I splice angle" do Revit), uma por mesa.</summary>
/// <param name="Leg">Largura de cada aba (cantoneira de abas iguais).</param>
/// <param name="Thickness">Espessura da cantoneira.</param>
/// <param name="Bolts">Parafusos em linha em cada aba (na cartela e na mesa), com o d dos parafusos da alma.</param>
/// <param name="Pitch">Espaçamento entre eles.</param>
/// <param name="EndDistance">Do furo à ponta da aba.</param>
/// <param name="Gauge">Do dorso da cantoneira à linha de parafusos, nas duas abas.</param>
public sealed record FlangeAngleLayout(double Leg, double Thickness, int Bolts, double Pitch, double EndDistance, double Gauge);

/// <summary>Cantoneira de apoio da diagonal de tubo (<see cref="Model.BracingTemplates.AngleCleat"/>): a aba na face do apoio.</summary>
/// <param name="Bolts">Parafusos em linha ao longo da face do apoio.</param>
/// <param name="Diameter">d_b.</param>
/// <param name="Pitch">Espaçamento entre eles.</param>
/// <param name="EndDistance">Do furo extremo à ponta da aba, ao longo da face.</param>
/// <param name="Gauge">Do dorso da cantoneira (face de fora da aba da diagonal) à linha de parafusos.</param>
/// <param name="Leg">Largura da aba no apoio, a partir do dorso.</param>
public sealed record CleatLayout(int Bolts, double Diameter, double Pitch, double EndDistance, double Gauge, double Leg);

/// <summary>
/// Dimensões da ligação da diagonal na cartela (m). Parafusos numa linha ao longo da diagonal; sem parafusos, soldada.
/// Na diagonal tubular parafusada, uma chapa entra no rasgo do tubo (soldada) e é parafusada na cartela; na soldada, a
/// própria cartela entra no rasgo.
/// </summary>
/// <param name="Bolts">Parafusos em linha (0 = soldada).</param>
/// <param name="Diameter">d_b.</param>
/// <param name="Pitch">Espaçamento entre parafusos.</param>
/// <param name="EndDistance">Do furo à ponta da peça, na direção da força.</param>
/// <param name="Gusset">Espessura da cartela.</param>
/// <param name="WeldLeg">Perna do filete da diagonal na cartela (ou da chapa no rasgo do tubo).</param>
/// <param name="WeldLength">Comprimento de cada cordão desse filete (no tubo, o comprimento do rasgo).</param>
/// <param name="SupportWeldLeg">Perna do filete duplo da cartela na barra de apoio.</param>
/// <param name="Tab">Espessura da chapa no rasgo do tubo parafusado; 0 nos outros casos.</param>
/// <param name="Sandwich">Tubo com duas chapas, uma de cada lado da cartela (parafusos em corte duplo, ligação centrada).</param>
public sealed record BraceLayout(int Bolts, double Diameter, double Pitch, double EndDistance, double Gusset, double WeldLeg, double WeldLength, double SupportWeldLeg,
    double Tab = 0, bool Sandwich = false)
{
    /// <summary>Soldada (sem parafusos).</summary>
    public bool Welded => Bolts == 0;
}

/// <summary>
/// Medidas da ligação no plano da cartela (m), com u ao longo da diagonal a partir do nó: onde a diagonal (ou a chapa do
/// tubo) começa, onde a cartela termina, larguras e comprimentos que a verificação usa.
/// </summary>
/// <param name="Start">u da ponta da peça ligada à cartela (diagonal ou chapa do tubo).</param>
/// <param name="FirstBolt">u do primeiro parafuso (o mais perto do apoio).</param>
/// <param name="GussetEnd">u da borda da cartela do lado da diagonal.</param>
/// <param name="TubeEnd">u da ponta do tubo, quando há chapa no rasgo; senão igual a <paramref name="Start"/>.</param>
/// <param name="GussetWidth">Largura da cartela, perpendicular à diagonal.</param>
/// <param name="Whitmore">Largura de Whitmore (30° a partir do primeiro parafuso ou do início da solda), limitada à cartela.</param>
/// <param name="SupportWeld">Comprimento de cada cordão da cartela na barra de apoio.</param>
/// <param name="Free">Comprimento livre da cartela, do apoio até a peça ligada, no eixo da diagonal.</param>
public sealed record BraceGeometry(double Start, double FirstBolt, double GussetEnd, double TubeEnd, double GussetWidth, double Whitmore, double SupportWeld, double Free)
{
    /// <summary>Comprimento da sobreposição entre a peça ligada e a cartela.</summary>
    public double Lap => GussetEnd - Start;

    /// <summary>Distância, no plano da cartela, do centro da solda no apoio à linha da força da diagonal: a solda leva N·e.</summary>
    public double WeldArm { get; init; }
}

/// <summary>Emenda de tubo circular com chapas de topo parafusadas (m): n parafusos em círculo de raio D/2 + e₁, chapa até e₂ além dele.</summary>
public sealed record TubeSpliceLayout(int Bolts, double Diameter, double Plate, double E1, double E2, double WeldLeg);

/// <summary>
/// Emenda de tubo retangular com chapas de topo parafusadas (m), como no SCI P358 item 6.7: duas linhas de
/// <paramref name="Rows"/> parafusos paralelas às faces de altura h, a e₁ da parede; chapa até e₂ além delas e e₂ além
/// dos parafusos das pontas.
/// </summary>
public sealed record BoxSpliceLayout(int Rows, double Diameter, double Pitch, double Plate, double E1, double E2, double WeldLeg)
{
    /// <summary>Número de parafusos.</summary>
    public int Bolts => 2 * Rows;

    /// <summary>Lado da chapa ao longo de h.</summary>
    public double Height => (Rows - 1) * Pitch + 2 * E2;

    /// <summary>Lado da chapa ao longo de b, para o tubo de largura <paramref name="b"/>.</summary>
    public double Width(double b) => b + 2 * (E1 + E2);
}

/// <summary>
/// Dimensionamento das ligações de contraventamento com cartela e das emendas de tubo (catálogo de ligações clássicas,
/// itens 4 e 5; ADR 0165), pela NBR 8800:2024. A diagonal (cantoneira, U, barra chata, tubo) leva só força axial e se
/// liga a uma cartela soldada na barra de apoio por um lado (filete duplo). Verificações:
/// <list type="bullet">
/// <item>diagonal à tração (5.2) com C_t de 5.2.5;</item>
/// <item>parafusos ao corte (6.3.3.2), pressão de contato (6.3.3.3), espaçamentos (6.3.9 a 6.3.12) e colapso por rasgamento da aba (6.5.6);</item>
/// <item>cartela à tração na largura de Whitmore (6.5.3) e à compressão: com sobreposição excêntrica, pelas linhas de
/// plastificação do SCI P358 item 8.5; concêntrica (tubo com rasgo), como elemento comprimido (6.5.4) com K = 1,2 no
/// comprimento livre (<see cref="WhitmoreK"/>);</item>
/// <item>filetes (6.2.5) da diagonal ou da chapa no rasgo e da cartela no apoio, este pela resultante (SCI P358 item 8.4).</item>
/// </list>
/// Fica de fora a verificação local da barra de apoio sob a cartela e o momento da excentricidade no apoio (P358 8.4).
/// </summary>
public static class BracingDesign
{
    private const string Prefix = "ligacao.contraventamento";
    internal const string Grade = "ASTM F3125 A325", Steel = "ASTM A36";

    /// <summary>Calço mais grosso (m) que só reduz a resistência do parafuso (NBR 8800:2024, 6.5.7.2-a).</summary>
    private const double MaxFiller = 0.019;

    /// <summary>
    /// K da cartela comprimida na largura de Whitmore. A cartela é soldada numa borda só e a ponta desloca de lado junto
    /// com a diagonal (modo com deslocamento lateral), então K = 1,2, o mesmo k_amp do SCI P358 8.5 (<see cref="LapBuckling"/>),
    /// e não o 0,65 de Thornton, que vale para a cartela presa nas duas bordas. Conferido no OpenSees (cascas J2, grandes
    /// deslocamentos, desvio inicial livre/200): de 6% abaixo a 7% acima do colapso (A36); com 0,65 ficava até 56% acima.
    /// </summary>
    public const double WhitmoreK = 1.2;
    internal const double Fw = 485e3;
    private static readonly double Tan30 = Math.Tan(Math.PI / 6);

    /// <summary>
    /// Contorno da barra para assentar numa chapa: <see cref="Section"/>, ou o perfil I de catálogo em qualquer papel (o
    /// pilar sob a chapa de topo); nulo se nenhum.
    /// </summary>
    public static BraceSection? Footprint(Member m) =>
        Section(m) ?? (ConnectionChecks.Dimension(m, "d") is { } d && ConnectionChecks.Dimension(m, "bf") is { } bf
            && ConnectionChecks.Dimension(m, "tw") is { } tw && ConnectionChecks.Dimension(m, "tf") is { } tf
                ? new BraceSection(BraceShape.ISection, m.Section.Area, d, tw, 0, bf, tf)
                : null);

    /// <summary>A conta do nó de treliça de U com a força de cada barra de alma dada por <paramref name="axial"/>, e a combinação da mais carregada.</summary>
    internal static (string Combination, CalcStep Trail) ChannelJointTrail(StructuralModel model, GenericConnection c,
        Func<Member, (string Combination, double Tension, double Compression)> axial)
    {
        var joint = BracingTemplates.ReadChannelJoint(model, c)!.Value;
        var axis = BracingTemplates.Direction(joint.Chord, c.Node);
        var plate = BracingTemplates.ReadChannelPlate(model, c);
        var widths = plate is null ? null : BracingTemplates.ChannelNetWidths(model, c);
        var webs = joint.Webs.Select(x =>
        {
            var (name, tension, compression) = axial(x.Brace);
            var cos = Reacao.Core.Model.Vector3.Dot(BracingTemplates.Direction(x.Brace, c.Node), axis);
            var (e, w) = BracingTemplates.ChannelEccentricity(model, c, x.Brace) ?? (0, 0);
            var notch = plate is null ? null : BracingTemplates.ChannelNotchWeld(model, c, joint.Chord, x.Brace, plate.Height);
            return (Name: name, F: new ChannelWebForce(x.Brace.Id, Section(x.Brace)!, x.Brace.Material, Math.Sqrt(Math.Max(0, 1 - cos * cos)), x.Web, tension, compression, e, w)
                { Cos = cos, Notch = notch?.NotchLength ?? 0, PlateWidth = widths?.GetValueOrDefault(x.Brace.Id) ?? 0 });
        }).ToList();
        return (webs.MaxBy(w => Math.Max(w.F.Tension, w.F.Compression)).Name,
            ChannelJointDesign.Check(Section(joint.Chord)!, joint.Chord.Material, webs.Select(w => w.F).ToList(), c.Id, plate));
    }

    /// <summary>A seção da diagonal pelo perfil de catálogo; nula fora das formas aceitas.</summary>
    public static BraceSection? Section(Member m)
    {
        ArgumentNullException.ThrowIfNull(m);
        if (m.Section.Profile is not { } reference
            || ProfileCatalogs.WithUser.FirstOrDefault(c => c.Name == reference.Catalog) is not { } catalog
            || !catalog.TryFind(reference.Designation, out var p))
        {
            return null;
        }

        double D(string n) => p.Dimensions.TryGetValue(n, out var v) ? v / 1000 : double.NaN;
        var area = m.Section.Area;
        // Perfil composto: duas cantoneiras costas com costas ou pelos vértices (cartela entre elas, cada uma ligada por uma
        // aba, as abas ligadas para lados opostos); as outras disposições ficam sem ligação com cartela.
        var vertex = reference.Arrangement == nameof(CompositeArrangement.DoubleVertex);
        var twin = vertex || reference.Arrangement == nameof(CompositeArrangement.DoubleTee);
        if (reference.Arrangement is not null && !(twin && p.Shape is ProfileShape.Angle or ProfileShape.ColdFormedAngle))
        {
            return null;
        }

        switch (p.Shape)
        {
            case ProfileShape.Angle or ProfileShape.ColdFormedAngle:
            {
                var (b, t) = (D("b"), D("t"));
                var a = double.IsNaN(D("a")) ? b : D("a");
                var (leg, outer) = (Math.Max(a, b), Math.Min(a, b));
                // Distância do dorso da aba ligada ao centroide: aba ligada (leg·t) e aba de fora ((outer − t)·t). Na 2L é a
                // mesma de cada cantoneira (5.2.5 trata cada metade com o seu plano de ligação).
                var ec = (leg * t * t / 2 + (outer - t) * t * (t + (outer - t) / 2)) / (t * (leg + outer - t));
                return new(twin ? BraceShape.DoubleAngle : BraceShape.Angle, area, leg, t, ec, outer, ColdFormed: p.Shape == ProfileShape.ColdFormedAngle, Vertex: vertex);
            }

            case ProfileShape.TaperedFlangeChannel or ProfileShape.ColdFormedChannel:
            {
                var cold = p.Shape == ProfileShape.ColdFormedChannel;
                var (d, bf) = (cold ? D("bw") : D("d"), D("bf"));
                var (tw, tf) = cold ? (D("t"), D("t")) : (D("tw"), D("tf"));
                var ec = (d * tw * tw / 2 + 2 * (bf - tw) * tf * (tw + (bf - tw) / 2)) / (d * tw + 2 * (bf - tw) * tf);
                return new(BraceShape.Channel, area, d, tw, ec, bf, ColdFormed: cold);
            }

            // U enrijecido (terça usada como escora entre pilares): pela alma, como o U simples.
            case ProfileShape.ColdFormedLippedChannel when m.Design?.Role is MemberRole.Brace or MemberRole.Tie:
            {
                var (d, bf, lip, t) = (D("bw"), D("bf"), D("D"), D("t"));
                var (flanges, lips) = (2 * (bf - t) * t, 2 * (lip - t) * t);
                var ec = (d * t * t / 2 + flanges * (t + (bf - t) / 2) + lips * (bf - t / 2)) / (d * t + flanges + lips);
                return new(BraceShape.Channel, area, d, t, ec, bf, ColdFormed: true) { Lipped = true };
            }

            case ProfileShape.ParallelFlangeI or ProfileShape.TaperedFlangeI when m.Design?.Role is MemberRole.Brace or MemberRole.Tie:
            {
                var (d, bf, tw, tf) = (D("d"), D("bf"), D("tw"), D("tf"));
                // e_c de 5.2.5 para a alma ligada: centroide de meio perfil (cortado no plano da alma) até esse plano.
                var (flanges, web) = (bf * tf, (d - 2 * tf) * tw / 2);
                var ec = (flanges * bf / 4 + web * tw / 4) / (flanges + web);
                return new(BraceShape.ISection, area, d, tw, ec, bf, tf);
            }

            case ProfileShape.FlatBar:
                return new(BraceShape.Flat, area, D("b"), D("t"), D("t") / 2, D("t"));
            case ProfileShape.RoundBar when m.Design?.Role is MemberRole.Brace or MemberRole.Tie:
                return new(BraceShape.RoundBar, area, D("d"), D("d"), D("d") / 2, D("d"));
            case ProfileShape.CircularTube:
                return new(BraceShape.CircularTube, area, D("d"), D("t"), D("d") / Math.PI, D("d"));
            case ProfileShape.RectangularTube:
            {
                // shortcut: h no plano da cartela e b perpendicular, sem olhar a orientação da barra; ler o giro da seção quando importar.
                var (b, h) = (D("b"), D("h"));
                return new(BraceShape.RectangularTube, area, h, D("t"), (b * b + 2 * b * h) / (4 * (b + h)), b);
            }

            default:
                return null;
        }
    }

    /// <summary>
    /// Verifica a ligação da diagonal na cartela para a tração e a compressão de cálculo (kN, valores positivos).
    /// Devolve a trilha; o passo raiz traz o veredito e o maior aproveitamento.
    /// </summary>
    /// <param name="shear">Cortante na ponta, no plano da cartela (kN, valor absoluto): vai aos parafusos ou aos cordões do tubo soldado no rasgo.</param>
    /// <param name="moment">Momento na ponta, no plano da cartela (kN·m, valor absoluto): com o da cortante até o centro dos
    /// parafusos, vai a eles pelo método elástico.</param>
    /// <param name="outShear">Cortante na ponta normal à cartela (kN, valor absoluto).</param>
    /// <param name="outMoment">Momento fletor na ponta que dobra a cartela fora do plano (kN·m, valor absoluto).</param>
    /// <param name="torsion">Torção da diagonal na ponta (kN·m, valor absoluto): dobra a cartela em torno do eixo da diagonal.</param>
    public static CalcStep Check(BraceSection s, BraceLayout l, BraceGeometry g, ConnectionSteel braceSteel, double tension, double compression, int id = 0,
        double shear = 0, double moment = 0, double outShear = 0, double outMoment = 0, double torsion = 0, FlangeAngleLayout? angles = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(l);
        ArgumentNullException.ThrowIfNull(g);
        if (!(tension >= 0) || !(compression >= 0))
        {
            throw new ArgumentException("Tração e compressão entram como valores positivos.");
        }

        if (s.Shape == BraceShape.RoundBar && !l.Welded)
        {
            throw new ArgumentException("Barra redonda: só a ligação soldada na cartela.");
        }

        if (s.Vertex && !l.Welded)
        {
            throw new ArgumentException("2L pelos vértices: só a ligação soldada na cartela.");
        }

        if (!l.Welded && (l.Bolts < 2 || !(l.Pitch > 0) || !(l.EndDistance > 0)))
        {
            throw new ArgumentException("A ligação parafusada precisa de ao menos dois parafusos, espaçamento e distância à ponta.");
        }

        if (s.Shape == BraceShape.ISection)
        {
            return CheckISplice(s, l, g, braceSteel, tension, compression, id, angles);
        }

        var steel = ConnectionMaterials.Steel(braceSteel);
        var plate = ConnectionMaterials.Steel(Steel);
        var n = Math.Max(tension, compression);
        var tabbed = s.Tube && !l.Welded;
        var sandwich = tabbed && l.Sandwich;
        // 2L: a cartela fica entre as duas cantoneiras, como entre as duas chapas do sanduíche.
        var twin = s.Shape == BraceShape.DoubleAngle;
        var tabs = sandwich || twin ? 2 : 1;
        var legs = twin ? 2 : 1;
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {id}: diagonal na cartela" };
        // Diagonal à tração (5.2): área líquida no rasgo do tubo ou na linha de furos; C_t de 5.2.5.
        var hole = l.Welded ? 0 : Nbr8800Tension.HoleWidth(Nbr8800Connections.Hole(l.Diameter, HoleKind.Standard).Width);
        var slot = (tabbed ? l.Tab : l.Gusset) + 0.002;
        var net = s.Tube ? s.Area - 2 * tabs * s.Thickness * slot : s.Area - legs * hole * s.Thickness;
        var lc = l.Welded || s.Tube ? l.WeldLength : (l.Bolts - 1) * l.Pitch;
        var ct = s.Shape switch
        {
            BraceShape.Flat or BraceShape.RoundBar => l.Welded ? Nbr8800Tension.CtPlate(lc, s.Width, s.Thickness) : 1,
            BraceShape.CircularTube or BraceShape.RectangularTube => Nbr8800Tension.CtTube(s.Eccentricity, lc),
            _ => Nbr8800Tension.CtOpenSection(s.Eccentricity, lc, legs * s.Width * s.Thickness, s.Area),
        };
        var thin = s.ThinWall && !l.Welded;
        root.Add((thin ? ThinTension(s, l, legs, steel, tension) : Nbr8800Tension.Resistance(s.Area, Math.Min(net, s.Area), Math.Min(ct, 1), steel, tension).Trail)
            .Titled("Diagonal à tração"));

        if (!l.Welded)
        {
            // Parafusos em corte simples (duplo com chapas sanduíche), força dividida igualmente.
            var bolt = n / l.Bolts;
            // Na cantoneira a linha de furos fica no meio da aba, fora do centroide (LegOffset). Essa excentricidade não entra
            // no grupo de parafusos: a ponta de cantoneira simples ou dupla é a exceção da AISC 360-22, J1.7; na barra ela
            // está no C_t de 5.2.5 e no rasgamento da aba, medido do furo no meio dela.
            if (shear > 0 || moment > 0)
            {
                // Linha de parafusos ao longo da diagonal (método elástico): o momento no centro do grupo, M + V·e, dá a
                // cada parafuso uma força transversal M·r/Σr², somada à cortante dividida igualmente.
                var e = g.FirstBolt + (l.Bolts - 1) * l.Pitch / 2;
                var mc = moment + shear * e;
                var rmax = (l.Bolts - 1) * l.Pitch / 2;
                var sum = l.Pitch * l.Pitch * l.Bolts * (l.Bolts * l.Bolts - 1) / 12.0;
                var across = shear / l.Bolts + mc * rmax / sum;
                bolt = Math.Sqrt(bolt * bolt + across * across);
                root.Add(new CalcStep
                {
                    Id = Prefix + ".parafuso-resultante",
                    Title = "Força no parafuso mais solicitado (normal, cortante e momento no plano da cartela)",
                    Formula = "F = √[(N/n)² + (V/n + (M + V·e)·r_máx/Σr²)²]",
                    Symbols = new[]
                    {
                        new TrailSymbol("N", n, "kN", "normal"), new TrailSymbol("V", shear, "kN", "cortante no plano"),
                        new TrailSymbol("M", moment, "kN·m", "momento no plano, na ponta"), new TrailSymbol("e", e, "m", "da ponta ao centro dos parafusos"),
                        new TrailSymbol("Σr²", sum, "m²", "linha de parafusos"),
                    },
                    Value = bolt,
                    Unit = "kN",
                    Books = new[] { new BookReference("pfeil-2009", "Ligações excêntricas por corte, método elástico") },
                });
            }

            // A linha de furos é a coluna do grupo: o espaçamento ao longo da diagonal entra como gabarito.
            // shortcut: a distância lateral do furo à borda não é conferida (a cartela é mais larga); conferir quando a furação tiver duas linhas.
            var group = new BoltGroup(l.Diameter, Grade, 1, l.Bolts, 0, l.Pitch, l.EndDistance, l.EndDistance);
            root.Add(Nbr8800Connections.BoltShear(l.Diameter, ConnectionMaterials.Bolt(Grade), true, tabs, force: bolt).Trail
                .Titled(tabs == 2 ? "Parafuso, corte duplo" : "Parafuso, corte simples"));
            // A borda máxima de 12·t é da chapa laminada (NBR 8800, 6.3.12); a parede formada a frio segue a NBR 14762 (10.3).
            Parts.Spacing(root, group, thin ? l.Gusset : Math.Min(l.Gusset, tabbed ? l.Tab : s.Thickness), Prefix);
            var std = Nbr8800Connections.Hole(l.Diameter, HoleKind.Standard).Width;
            var clear = Math.Min(l.Pitch - std, l.EndDistance - std / 2);
            root.Add(Nbr8800Connections.Bearing(clear, l.Diameter, l.Gusset, plate, force: bolt).Trail.Titled("Pressão de contato na cartela"));
            if (thin)
            {
                root.Add(Nbr14762Connections.Bearing(l.Diameter, s.Thickness, steel, bolt / legs).Trail.Titled("Esmagamento da parede da diagonal"));
                root.Add(Nbr14762Connections.TearOut(s.Thickness, Math.Min(l.EndDistance, l.Pitch - std / 2), steel, bolt / legs).Trail
                    .Titled("Rasgamento da diagonal entre furos ou até a ponta"));
            }
            else root.Add(tabbed
                ? Nbr8800Connections.Bearing(clear, l.Diameter, l.Tab, plate, force: bolt / tabs).Trail.Titled(sandwich ? "Pressão de contato em cada chapa do tubo" : "Pressão de contato na chapa do tubo")
                : Nbr8800Connections.Bearing(clear, l.Diameter, s.Thickness, steel, force: bolt / legs).Trail.Titled(twin ? "Pressão de contato em cada cantoneira" : "Pressão de contato na diagonal"));

            if (s.Shape is BraceShape.Angle or BraceShape.DoubleAngle)
            {
                // Rasgamento da aba: corte ao longo da linha de furos e tração da linha até a ponta da aba (furo no meio da
                // aba); na 2L, cada cantoneira com metade da força.
                var gv = (l.EndDistance + (l.Bolts - 1) * l.Pitch) * s.Thickness;
                var nv = gv - (l.Bolts - 0.5) * hole * s.Thickness;
                var nt = (s.Width / 2 - hole / 2) * s.Thickness;
                root.Add(Nbr8800Connections.BlockShear(gv, nv, nt, steel, force: tension / legs).Trail.Titled(twin ? "Colapso por rasgamento de cada aba" : "Colapso por rasgamento da aba"));
            }

            if (tabbed)
            {
                root.Add(Nbr8800Connections.ElementTension(s.Width * l.Tab, (s.Width - hole) * l.Tab, plate, force: tension / tabs).Trail
                    .Titled(sandwich ? "Cada chapa do tubo à tração" : "Chapa do tubo à tração"));
            }
        }

        // Cartela à tração na largura de Whitmore.
        var whitmore = g.Whitmore * l.Gusset;
        root.Add(Nbr8800Connections.ElementTension(whitmore, whitmore - hole * l.Gusset, plate, force: tension).Trail.Titled("Cartela à tração (largura de Whitmore)"));

        // Cartela à compressão.
        // Soldada ou entre duas chapas, a força passa centrada: flambagem da cartela livre na largura de Whitmore.
        if ((s.Tube && (l.Welded || sandwich)) || twin)
        {
            root.Add(Nbr8800Connections.ElementCompression(whitmore, WhitmoreK * Math.Max(g.Free, 0.001), l.Gusset / Math.Sqrt(12), plate, compression).Trail
                .Titled("Cartela à compressão (Whitmore, K = 1,2)"));
        }
        else
        {
            var (wTab, tTab) = tabbed ? (s.Width, l.Tab) : (s.Width, s.Thickness);
            root.Add(LapBuckling(wTab, tTab, tabbed ? g.TubeEnd - g.GussetEnd : 0, plate, g.GussetWidth, l.Gusset, g.Free, plate, g.Lap, compression, gussetOnly: !tabbed));
        }

        // Soldas.
        if (l.Welded || tabbed)
        {
            var cords = s.Tube ? 4 * tabs : 2 * legs;
            var what = tabbed ? $"Solda da{(sandwich ? "s chapas" : " chapa")} no rasgo do tubo, por cordão" : s.Tube ? "Solda do tubo na cartela, por cordão" : "Solda da diagonal na cartela, por cordão";
            var cord = n / cords;
            if (s.Tube && (shear > 0 || moment > 0) && l.WeldLength > 0)
            {
                // Tubo no rasgo: quatro cordões por chapa ao longo do eixo, dois em cada parede, a ±a do eixo no plano da cartela. Método
                // elástico do grupo de linhas: momento no centro dos cordões, M + V·e, com I_p = n_c·(L³/12 + L·a²) por unidade de garganta.
                // shortcut: a = metade da largura do catálogo (tubo quadrado ou circular); no retangular deitado vale a outra face.
                var (lw, a) = (l.WeldLength, s.Width / 2);
                var e = g.TubeEnd + lw / 2;
                var mc = moment + shear * e;
                var ip = cords * (lw * lw * lw / 12 + lw * a * a);
                var fx = n / (cords * lw) + mc * a / ip;
                var fy = shear / (cords * lw) + mc * (lw / 2) / ip;
                cord = Math.Sqrt(fx * fx + fy * fy) * lw;
                root.Add(new CalcStep
                {
                    Id = Prefix + ".solda-resultante",
                    Title = "Força no cordão mais solicitado (normal, cortante e momento no plano da cartela)",
                    Formula = $"F = L·√[(N/{cords}L + (M + V·e)·a/I_p)² + (V/{cords}L + (M + V·e)·(L/2)/I_p)²], I_p = {cords}·(L³/12 + L·a²)",
                    Symbols = new[]
                    {
                        new TrailSymbol("N", n, "kN", "normal"), new TrailSymbol("V", shear, "kN", "cortante no plano"),
                        new TrailSymbol("M", moment, "kN·m", "momento no plano, na ponta"), new TrailSymbol("e", e, "m", "da ponta ao centro dos cordões"),
                        new TrailSymbol("L", lw, "m", "cordão"), new TrailSymbol("a", a, "m", "do eixo ao cordão"),
                    },
                    Value = cord,
                    Unit = "kN",
                    Books = new[] { new BookReference("pfeil-2009", "Ligações excêntricas por solda, método elástico") },
                });
            }

            // Barra redonda na chapa: a garganta do chanfro natural entre as duas é 5/16 do raio (AISC 360-22, Tabela J2.2), por maior
            // que seja o filete por cima; entra como a perna de mesma garganta.
            var legUsed = s.Shape == BraceShape.RoundBar ? Math.Min(l.WeldLeg, 5.0 / 16 * s.Width / 2 * Math.Sqrt(2)) : l.WeldLeg;
            root.Add(Nbr8800Connections.FilletWeld(legUsed, Nbr8800Connections.FilletEffectiveLength(l.WeldLength, l.WeldLeg), Fw, force: cord).Trail.Titled(what));
            if (s.Tube)
            {
                var wall = cords * l.WeldLength * s.Thickness;
                root.Add(Nbr8800Connections.ElementShear(wall, wall, steel, n).Trail.Titled("Parede do tubo ao cisalhamento junto à solda"));
            }
        }

        if (outShear > 0 || outMoment > 0 || torsion > 0)
        {
            OutOfPlane(root, s, l, g, plate, n, compression > 0, outShear, outMoment, torsion);
        }

        if (shear > 0 || moment > 0)
        {
            InPlaneBending(root, s, l, g, plate, steel, n, shear, moment);
        }

        // Sem perna de solda no apoio: chapa central do cruzamento, sem barra de apoio.
        if (l.SupportWeldLeg > 0)
        {
            SupportWeld(root, l, g, n, shear, moment, outShear, outMoment);
        }
        return Parts.Close(root);
    }

    /// <summary>
    /// Diagonal em perfil I com a alma no plano da cartela, emendada nela por duas chapas (uma de cada lado da alma e da
    /// cartela), com uma linha de parafusos em corte duplo na cartela e outra na alma ("Bracing I splice" do Revit).
    /// Verificações pela NBR 8800: I à tração com C_t da alma ligada (5.2.5-c), parafusos em corte duplo (6.3.3.2),
    /// espaçamentos, pressão de contato na cartela, na alma e em cada chapa (6.3.3.3), chapas à tração e à compressão
    /// entre as duas linhas de parafusos (6.5), cartela na largura de Whitmore à tração e à compressão (K = 1,2) e solda
    /// da cartela no apoio. Com cantoneiras nas mesas (<paramref name="angles"/>), a força se reparte pelas áreas: a alma leva
    /// N·A_w/A pelas chapas e cada mesa N·A_f/A pela cantoneira; o I fica com todos os elementos ligados (C_t = 1, 5.2.5-a) e
    /// os furos da alma e das mesas; cada cantoneira tem parafusos em corte simples na mesa e na cartela, pressão de contato
    /// nas três peças, tração com C_t da aba ligada (5.2.5-c) e compressão entre as linhas (6.5.4, r = t/√12); a cartela leva
    /// N na largura de Whitmore da alma somada às das cantoneiras.
    /// </summary>
    public static CalcStep CheckISplice(BraceSection s, BraceLayout l, BraceGeometry g, ConnectionSteel braceSteel, double tension, double compression, int id = 0,
        FlangeAngleLayout? angles = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(l);
        ArgumentNullException.ThrowIfNull(g);
        if (s.Shape != BraceShape.ISection || l.Welded || l.Bolts < 2 || !(l.Tab > 0) || !(l.Pitch > 0) || !(l.EndDistance > 0))
        {
            throw new ArgumentException("A emenda do I na cartela precisa de perfil I, ao menos dois parafusos por linha e chapas de emenda.");
        }

        var steel = ConnectionMaterials.Steel(braceSteel);
        var plate = ConnectionMaterials.Steel(Steel);
        var n = Math.Max(tension, compression);
        var root = new CalcStep { Id = Prefix + ".emenda-i", Title = $"Ligação {id}: diagonal I emendada na cartela" };
        var hole = Nbr8800Tension.HoleWidth(Nbr8800Connections.Hole(l.Diameter, HoleKind.Standard).Width);
        var lc = (l.Bolts - 1) * l.Pitch;
        var aw = (s.Width - 2 * s.Flange) * s.Thickness;
        var ct = angles is null ? Nbr8800Tension.CtOpenSection(s.Eccentricity, lc, aw, s.Area) : 1;
        var net = s.Area - hole * s.Thickness - (angles is null ? 0 : 2 * hole * s.Flange);
        root.Add(Nbr8800Tension.Resistance(s.Area, net, ct, steel, tension).Trail.Titled("Diagonal à tração"));
        // Parcela da alma (chapas de emenda); o resto vai às cantoneiras das mesas.
        var share = angles is null ? 1 : Math.Min(1, aw / s.Area);
        var whitmoreAngles = 0.0;
        if (angles is { } fa)
        {
            whitmoreAngles = 2 * 2 * (fa.Bolts - 1) * fa.Pitch * Tan30;
            var f = Math.Max(tension, compression) * (1 - share) / 2;
            var (ft, fc) = (tension * (1 - share) / 2, compression * (1 - share) / 2);
            var each = f / fa.Bolts;
            var bolts = ConnectionMaterials.Bolt(Grade);
            var stdA = Nbr8800Connections.Hole(l.Diameter, HoleKind.Standard).Width;
            var clearA = fa.Bolts > 1 ? Math.Min(fa.Pitch - stdA, fa.EndDistance - stdA / 2) : fa.EndDistance - stdA / 2;
            var plateA = ConnectionMaterials.Steel(Steel);
            var side = new CalcStep { Id = Prefix + ".emenda-i.cantoneira", Title = "Cantoneira de cada mesa" };
            side.Add(new CalcStep
            {
                Id = Prefix + ".emenda-i.cantoneira.forca",
                Title = "Força em cada cantoneira",
                Formula = "F = N·A_f/A, A_f = (A − A_w)/2",
                Symbols = new[] { new TrailSymbol("A", s.Area, "m²", "perfil"), new TrailSymbol("A_w", aw, "m²", "alma entre as mesas") },
                Value = f,
                Unit = "kN",
            });
            side.Add(Nbr8800Connections.BoltShear(l.Diameter, bolts, true, 1, force: each).Trail.Titled("Parafuso da cantoneira, corte simples"));
            Parts.Spacing(side, new BoltGroup(l.Diameter, Grade, 1, fa.Bolts, 0, fa.Pitch, fa.Leg - fa.Gauge, fa.EndDistance), Math.Min(fa.Thickness, s.Flange), Prefix + ".emenda-i.cantoneira");
            side.Add(Nbr8800Connections.Bearing(clearA, l.Diameter, fa.Thickness, plateA, force: each).Trail.Titled("Pressão de contato na cantoneira"));
            side.Add(Nbr8800Connections.Bearing(clearA, l.Diameter, s.Flange, steel, force: each).Trail.Titled("Pressão de contato na mesa"));
            side.Add(Nbr8800Connections.Bearing(clearA, l.Diameter, l.Gusset, plateA, force: each).Trail.Titled("Pressão de contato na cartela, sob a cantoneira"));
            var gross = (2 * fa.Leg - fa.Thickness) * fa.Thickness;
            // Centroide da cantoneira de abas iguais a partir da face de fora de uma aba.
            var xbar = (fa.Leg * fa.Leg + fa.Leg * fa.Thickness - fa.Thickness * fa.Thickness) / (2 * (2 * fa.Leg - fa.Thickness));
            var ctA = fa.Bolts > 1 ? Nbr8800Tension.CtOpenSection(xbar, (fa.Bolts - 1) * fa.Pitch, fa.Leg * fa.Thickness, gross) : 0.6;
            side.Add(Nbr8800Tension.Resistance(gross, gross - hole * fa.Thickness, ctA, plateA, ft).Trail.Titled("Cantoneira à tração"));
            side.Add(Nbr8800Connections.ElementCompression(gross, BracingTemplates.Gap + 2 * fa.EndDistance, fa.Thickness / Math.Sqrt(12), plateA, fc).Trail
                .Titled("Cantoneira à compressão, entre as linhas de parafusos"));
            root.Add(Parts.Close(side));
        }

        var bolt = n * share / l.Bolts;
        // A alma e a cartela têm espessuras diferentes: as chapas de emenda pedem calço na mais fina, e o parafuso perde resistência.
        var filler = Math.Abs(l.Gusset - s.Thickness);
        root.Add(Nbr8800Connections.BoltShear(l.Diameter, ConnectionMaterials.Bolt(Grade), true, 2, 2 * l.Tab + Math.Max(l.Gusset, s.Thickness), Math.Min(filler, MaxFiller), force: bolt)
            .Trail.Titled("Parafuso, corte duplo"));
        if (filler > MaxFiller)
        {
            root.Add(new CalcStep
            {
                Id = Prefix + ".emenda-i.calco",
                Title = "Calço entre a alma e as chapas de emenda",
                Formula = "|t_cartela − t_w| ≤ 19 mm",
                Value = filler,
                Unit = "m",
                Norm = Nbr8800.Ref("6.5.7.2"),
                Comment = "Acima de 19 mm o calço precisa ser prolongado e parafusado à parte. Use cartela com espessura mais perto da alma.",
                Verdict = new TrailVerdict(false, filler / MaxFiller),
            });
        }

        var group = new BoltGroup(l.Diameter, Grade, 1, l.Bolts, 0, l.Pitch, l.EndDistance, l.EndDistance);
        Parts.Spacing(root, group, Math.Min(Math.Min(l.Gusset, s.Thickness), l.Tab), Prefix + ".emenda-i");
        var std = Nbr8800Connections.Hole(l.Diameter, HoleKind.Standard).Width;
        var clear = Math.Min(l.Pitch - std, l.EndDistance - std / 2);
        root.Add(Nbr8800Connections.Bearing(clear, l.Diameter, l.Gusset, plate, force: bolt).Trail.Titled("Pressão de contato na cartela"));
        root.Add(Nbr8800Connections.Bearing(clear, l.Diameter, s.Thickness, steel, force: bolt).Trail.Titled("Pressão de contato na alma"));
        root.Add(Nbr8800Connections.Bearing(clear, l.Diameter, l.Tab, plate, force: bolt / 2).Trail.Titled("Pressão de contato em cada chapa de emenda"));

        var h = ISplicePlateHeight(s);
        root.Add(Nbr8800Connections.ElementTension(h * l.Tab, (h - hole) * l.Tab, plate, boltedSplicePlate: true, force: tension * share / 2).Trail.Titled("Cada chapa de emenda à tração"));
        root.Add(Nbr8800Connections.ElementCompression(h * l.Tab, BracingTemplates.Gap + 2 * l.EndDistance, l.Tab / Math.Sqrt(12), plate, compression * share / 2).Trail
            .Titled("Cada chapa de emenda à compressão, entre as linhas de parafusos"));

        var whitmore = Math.Min(g.GussetWidth, 2 * (l.Bolts - 1) * l.Pitch * Tan30 + whitmoreAngles) * l.Gusset;
        root.Add(Nbr8800Connections.ElementTension(whitmore, whitmore - hole * l.Gusset, plate, force: tension).Trail.Titled("Cartela à tração (largura de Whitmore)"));
        root.Add(Nbr8800Connections.ElementCompression(whitmore, WhitmoreK * Math.Max(g.Free, 0.001), l.Gusset / Math.Sqrt(12), plate, compression).Trail
            .Titled("Cartela à compressão (Whitmore, K = 1,2)"));
        if (l.SupportWeldLeg > 0)
        {
            SupportWeld(root, l, g, n);
        }

        return Parts.Close(root);
    }

    /// <summary>
    /// Parafusos da chapa de nó na aba da perna de cantoneira (torre): uma linha ao longo da perna, no meio da parte
    /// livre da aba, em corte simples, pela resultante das barras na chapa. Pressão de contato na chapa e na aba.
    /// </summary>
    /// <param name="resultant">Maior resultante, no plano da chapa, das forças das barras (kN).</param>
    public static CalcStep CheckLegBolts(BoltGroup g, double gusset, double leg, ConnectionSteel legSteel, double resultant)
    {
        ArgumentNullException.ThrowIfNull(g);
        var root = new CalcStep { Id = $"{Prefix}.perna", Title = "Chapa de nó aparafusada na aba da perna" };
        var n = g.Rows * g.Columns;
        var bolt = resultant / n;
        root.Add(Nbr8800Connections.BoltShear(g.Diameter, ConnectionMaterials.Bolt(Grade), true, 1, force: bolt).Trail.Titled("Parafuso da chapa na perna, corte simples (resultante)"));
        Parts.Spacing(root, g, Math.Min(gusset, leg), Prefix);
        var std = Nbr8800Connections.Hole(g.Diameter, HoleKind.Standard).Width;
        // Linha única: o espaçamento entre colunas é o gabarito do grupo.
        var clear = n > 1 ? Math.Min(g.Gauge - std, g.EndDistance - std / 2) : g.EndDistance - std / 2;
        root.Add(Nbr8800Connections.Bearing(clear, g.Diameter, gusset, ConnectionMaterials.Steel(Steel), force: bolt).Trail.Titled("Pressão de contato na chapa de nó"));
        root.Add(Nbr8800Connections.Bearing(clear, g.Diameter, leg, ConnectionMaterials.Steel(legSteel), force: bolt).Trail.Titled("Pressão de contato na aba da perna"));
        return Parts.Close(root);
    }

    /// <summary>
    /// Aba da cantoneira de apoio na face do apoio (<see cref="Model.BracingTemplates.AngleCleat"/>). A força da diagonal N chega
    /// pela aba da diagonal: N_⊥ = N·cos (só a tração puxa os parafusos; a compressão encosta a aba na face) e N_∥ = N·sen ao
    /// longo da face, a e = g − t/2 da linha de parafusos. Parafusos: corte pela resultante de N_∥/n e do momento N_∥·e na linha
    /// (método elástico), tração N_⊥/n e a interação (6.3.3.1, 6.3.3.2, 6.3.3.4); pressão de contato na aba e no apoio
    /// (6.3.3.3); cisalhamento da aba ao longo da face (6.5.5); efeito alavanca (6.3.5) na aba (b = g − t, a = aba − g) e na
    /// mesa do apoio de perfil I (<paramref name="wall"/>: espessura, b até a face da alma e a até a borda). Sem
    /// <paramref name="wall"/> (alma de perfil I, parede de tubo), a flexão da parede fica pendente quando há tração.
    /// </summary>
    /// <param name="across">Cosseno do ângulo entre a diagonal e a normal da face.</param>
    public static CalcStep CheckCleat(CleatLayout k, double t, ConnectionSteel supportSteel, (double Thickness, double B, double A)? wall, double tension, double compression, double across)
    {
        ArgumentNullException.ThrowIfNull(k);
        if (k.Bolts < 2 || !(t > 0) || !(tension >= 0) || !(compression >= 0) || !(across is >= 0 and <= 1 + 1e-9))
        {
            throw new ArgumentException("Cantoneira de apoio com ao menos dois parafusos, espessura positiva e forças positivas.");
        }

        var root = new CalcStep { Id = $"{Prefix}.cantoneira", Title = "Cantoneira de apoio na face do apoio" };
        var n = k.Bolts;
        var along = Math.Sqrt(Math.Max(0, 1 - across * across));
        var (pull, slide) = (tension * across, Math.Max(tension, compression) * along);
        var e = k.Gauge - t / 2;
        var sumX2 = k.Pitch * k.Pitch * n * (n * n - 1) / 12.0;
        var shear = Math.Sqrt(Math.Pow(slide / n, 2) + Math.Pow(slide * e * (n - 1) * k.Pitch / 2 / sumX2, 2));
        var tb = pull / n;
        var bolt = ConnectionMaterials.Bolt(Grade);
        var fv = Nbr8800Connections.BoltShear(k.Diameter, bolt, true, 1, force: shear);
        root.Add(fv.Trail.Titled("Parafuso da cantoneira no apoio, corte (N_∥ e o momento N_∥·e na linha)"));
        var ft = Nbr8800Connections.BoltTension(k.Diameter, bolt, force: tb);
        if (tb > 0)
        {
            root.Add(ft.Trail.Titled("Parafuso da cantoneira no apoio, tração"));
            root.Add(Nbr8800Connections.BoltInteraction(tb, ft.Resistance, shear, fv.Resistance));
        }

        var group = new BoltGroup(k.Diameter, Grade, 1, n, 0, k.Pitch, k.Leg - k.Gauge, k.EndDistance);
        Parts.Spacing(root, group, t, Prefix);
        var hole = Nbr8800Connections.Hole(k.Diameter, HoleKind.Standard).Width;
        var clear = Math.Min(k.Pitch - hole, k.EndDistance - hole / 2);
        var plate = ConnectionMaterials.Steel(Steel);
        var support = ConnectionMaterials.Steel(supportSteel);
        root.Add(Nbr8800Connections.Bearing(clear, k.Diameter, t, plate, force: shear).Trail.Titled("Pressão de contato na aba da cantoneira"));
        if (wall is { } w)
        {
            root.Add(Nbr8800Connections.Bearing(clear, k.Diameter, w.Thickness, support, force: shear).Trail.Titled("Pressão de contato na parede do apoio"));
        }

        var length = (n - 1) * k.Pitch + 2 * k.EndDistance;
        root.Add(Nbr8800Connections.ElementShear(length * t, (length - n * Nbr8800Tension.HoleWidth(hole)) * t, plate, force: slide).Trail
            .Titled("Aba da cantoneira no apoio ao cisalhamento, ao longo da face"));
        if (tb > 0 && tb < ft.Resistance)
        {
            var p = length / n;
            root.Add(Nbr8800Connections.Prying(k.Gauge - t, k.Leg - k.Gauge, k.Diameter, hole, p, t, ft.Resistance, tb, plate).Trail.Titled("Efeito alavanca na aba da cantoneira"));
            if (wall is { } w2 && w2.B > k.Diameter / 2 && w2.A > 0)
            {
                root.Add(Nbr8800Connections.Prying(w2.B, w2.A, k.Diameter, hole, p, w2.Thickness, ft.Resistance, tb, support).Trail.Titled("Efeito alavanca na parede do apoio"));
            }
            else
            {
                root.Add(new CalcStep
                {
                    Id = $"{Prefix}.cantoneira.parede.aviso",
                    Title = "Flexão da parede do apoio sob a tração dos parafusos",
                    Norm = Nbr8800.Ref("6.3.5"),
                    Comment = wall is null
                        ? "Parafusos numa parede sem borda rígida junto deles (alma de perfil I ou parede de tubo): a flexão dela pela tração não é verificada. Use cartela soldada ou verifique à parte."
                        : "Parafuso fora da mesa do apoio (sem borda além dele): mude o gabarito ou a cantoneira.",
                    Verdict = new TrailVerdict(false, 99),
                });
            }
        }

        return Parts.Close(root);
    }

    /// <summary>
    /// Medidas usuais das cantoneiras das mesas (editáveis): 6,35 mm, os parafusos da alma (mesmo d, número, passo e ponta),
    /// gabarito t + 1,25·d e aba gabarito + distância mínima à borda (Tabela 14), arredondados a 5 mm. Nula se a aba não couber na meia mesa.
    /// </summary>
    public static FlangeAngleLayout? FlangeAngleDefault(BraceSection s, BraceLayout l)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(l);
        static double Up(double x) => Math.Ceiling(x * 200 - 1e-6) / 200;
        const double t = 0.00635;
        var gauge = Up(t + 1.25 * l.Diameter);
        var leg = Up(gauge + Nbr8800Connections.MinEdgeDistance(l.Diameter));
        return leg + l.Gusset / 2 <= s.Depth / 2 + 1e-9 ? new FlangeAngleLayout(leg, t, l.Bolts, l.Pitch, l.EndDistance, gauge) : null;
    }

    /// <summary>
    /// Medidas usuais da cantoneira de apoio (editáveis): o d dos parafusos da diagonal, dois parafusos a 3·d, ponta a 2·d,
    /// gabarito t + 1,75·d (folga da chave junto à aba) e aba gabarito + 1,5·d, arredondados a 5 mm.
    /// </summary>
    public static CleatLayout CleatDefault(BraceLayout l)
    {
        ArgumentNullException.ThrowIfNull(l);
        static double Up(double x) => Math.Ceiling(x * 200 - 1e-6) / 200;
        var d = l.Diameter;
        var gauge = Up(l.Gusset + 1.75 * d);
        return new CleatLayout(2, d, Up(3 * d), Up(2 * d), gauge, Up(gauge + 1.5 * d));
    }

    /// <summary>A verificação da cantoneira de apoio da ligação, com a força da diagonal; nula se a ligação não tiver uma.</summary>
    private static CalcStep? Cleat(StructuralModel model, IDesignForces forces, GenericConnection c, BraceRead brace)
    {
        if (BracingTemplates.ReadCleat(c) is not { } k || model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is not { } support
            || BracingTemplates.PlaneOf(model, c.Node, brace.Brace, support) is not { } p)
        {
            return null;
        }

        var (_, tension, compression) = MinimumForce.Axial(model, forces, brace.Brace, c.Node);
        (double, double, double)? wall = null;
        // Face na mesa do perfil I (cartela no plano da alma): parafuso a |dorso + g| do plano da alma.
        if (ConnectionChecks.Dimension(support, "tf") is { } tf && ConnectionChecks.Dimension(support, "tw") is { } tw && ConnectionChecks.Dimension(support, "bf") is { } bf
            && p.Face > tw / 2 + 1e-4)
        {
            var at = Math.Abs(k.Back + k.Layout.Gauge);
            wall = (tf, at - tw / 2, bf / 2 - at);
        }

        return CheckCleat(k.Layout, k.Thickness, support.Material, wall, tension, compression, p.Nu);
    }

    /// <summary>
    /// Parafusos da chapa de nó na perna: d de 16 a 25 mm que caiba na parte livre da aba (meia largura livre ≥ 1,5·d),
    /// de 2 a 8 em linha, passo 3·d e distância à ponta 2·d (ao 5 mm de cima); o primeiro que passa.
    /// </summary>
    public static BoltGroup SizeLegBolts(double gusset, double leg, double free, ConnectionSteel legSteel, double resultant)
    {
        BoltGroup? last = null;
        foreach (var d in new[] { 0.016, 0.019, 0.022, 0.025 }.Where(d => free / 2 >= 1.5 * d - 1e-9))
        {
            var (pitch, end) = (Math.Ceiling(3 * d / 0.005 - 1e-9) * 0.005, Math.Ceiling(2 * d / 0.005 - 1e-9) * 0.005);
            for (var n = 2; n <= 8; n++)
            {
                last = new BoltGroup(d, Grade, 1, n, 0, pitch, end, end);
                if (CheckLegBolts(last, gusset, leg, legSteel, resultant).Verdict!.Ok)
                {
                    return last;
                }
            }
        }

        return last ?? new BoltGroup(0.016, Grade, 1, 2, 0, 0.05, 0.035, 0.035);
    }

    /// <summary>
    /// Esforços da ponta fora do plano da cartela: a cartela fletida no eixo fraco, com M_Rd = Z·f_y/γ_a1 da chapa
    /// (Z = b·t²/4, NBR 8800:2024 5.4.2 e Anexo G, M_pl ≤ 1,5·M_y já respeitado na chapa), na largura de Whitmore (no primeiro
    /// parafuso ou no início da solda) e junto ao apoio (no comprimento da solda), com o momento crescendo da ponta até a seção
    /// pela cortante (|M| + |V|·u, u medido do nó, a favor da segurança), somado linearmente à normal na largura de Whitmore;
    /// a torção dobra a cartela em torno do eixo da diagonal no comprimento da sobreposição. Nos parafusos, a cortante normal
    /// à cartela e o momento viram tração (o momento como binário entre o primeiro e o último parafuso), com a interação de 6.3.3.4.
    /// </summary>
    private const string Weak = "A cartela é fina no eixo fraco e não segura esse esforço fora do plano. Se a ponta da barra é rígida só no modelo, "
        + "solte-a (rótula fora do plano da cartela); se o momento é real, use ligação que o leve (chapa de topo ou ligação genérica pelos elementos finitos).";

    /// <summary>
    /// Solda da cartela no apoio, por cordão: N/2 e, com o centro da solda fora da linha da força, o momento N·e pelo
    /// método elástico da linha (pico 6·M/L² por cordão, somado à parcela de N, a favor da segurança). Achado da frente
    /// Testes, 27/12: a cartela aparada na bissetriz (correção 77) deixava a solda fora da linha da força, e a conta seguia
    /// concêntrica.
    /// </summary>
    /// <remarks>
    /// Com cortante e momento na ponta, a resultante junta as três forças, o momento no plano (|M| + |V|·u) soma a N·e e o de
    /// fora do plano vira um binário entre os dois cordões, à distância da espessura da cartela.
    /// </remarks>
    private static void SupportWeld(CalcStep root, BraceLayout l, BraceGeometry g, double n, double shear = 0, double moment = 0, double outShear = 0, double outMoment = 0)
    {
        var u = Math.Max(g.Start - g.Free, 0);
        var m = n * g.WeldArm + moment + shear * u;
        var resultant = Math.Sqrt(n * n + shear * shear + outShear * outShear);
        var extra = (g.SupportWeld > 0 ? 3 * m / g.SupportWeld : 0) + (outMoment + outShear * u) / l.Gusset;
        var ends = shear > 0 || moment > 0 || outShear > 0 || outMoment > 0;
        root.Add(Nbr8800Connections.FilletWeld(l.SupportWeldLeg, Nbr8800Connections.FilletEffectiveLength(g.SupportWeld, l.SupportWeldLeg), Fw, force: resultant / 2 + extra).Trail
            .Titled(ends ? "Solda da cartela no apoio, por cordão (resultante e momentos)"
                : m > 0 ? "Solda da cartela no apoio, por cordão (resultante e momento N·e)" : "Solda da cartela no apoio, por cordão (resultante)"));
    }

    /// <summary>
    /// Cortante e momento da ponta no plano da cartela: a cartela na largura toda, no centro da ligação, com a normal na largura
    /// de Whitmore (o maior aproveitamento da cartela à tração ou à compressão), e o tubo na seção dos rasgos.
    /// </summary>
    private static void InPlaneBending(CalcStep root, BraceSection s, BraceLayout l, BraceGeometry g, Codes.Nbr.SteelGrade plate, Codes.Nbr.SteelGrade steel, double n,
        double shear, double moment)
    {
        var e = l.Welded ? g.TubeEnd + l.WeldLength / 2 : g.FirstBolt + (l.Bolts - 1) * l.Pitch / 2;
        var m = moment + shear * e;
        var axial = root.All().Where(x => x.Title.StartsWith("Cartela à ", StringComparison.Ordinal)).Select(x => x.Verdict?.Utilization ?? 0)
            .Append(n / (g.Whitmore * l.Gusset * plate.Fy / Nbr8800.GammaA1)).Max();
        // shortcut: M_Rd elástico e sem flambagem lateral (trecho livre curto); conferir λ da Tabela D.1 se a cartela livre passar de umas 20 espessuras.
        var mrd = l.Gusset * g.GussetWidth * g.GussetWidth / 6 * plate.Fy / Nbr8800.GammaA1;
        var value = axial + m / mrd;
        root.Add(new CalcStep
        {
            Id = Prefix + ".plano-cartela",
            Title = "Cartela com o momento no plano dela (normal e flexão)",
            Formula = "N_Sd/N_Rd + (|M| + |V|·e)/(t·b²/6·f_y/γ_a1) ≤ 1",
            Symbols =
            [
                new("N_Sd/N_Rd", axial, "", "maior da cartela na largura de Whitmore"), new("M", moment, "kN·m", "momento no plano, na ponta"), new("V", shear, "kN", "cortante no plano"),
                new("e", e, "m", "da ponta ao centro da ligação"), new("b", g.GussetWidth, "m", "largura da cartela"),
            ],
            Value = value,
            Norm = Nbr8800.Ref("5.5.1.2"),
            Verdict = new TrailVerdict(value <= 1, value),
        });
        if (!s.Tube)
            return;
        // Tubo na ponta: o rasgo tira parede nos dois lados mais longe do eixo no plano da cartela. Inércia de parede fina.
        var tabs = l.Welded ? 1 : l.Sandwich ? 2 : 1;
        var slot = (l.Welded ? l.Gusset : l.Tab) + 0.002;
        var (b, d, t) = (s.Width - s.Thickness, s.Depth - s.Thickness, s.Thickness);
        var full = s.Shape == BraceShape.CircularTube ? Math.PI * b * b * b * t / 8 : t * b * b * b / 6 + t * d * b * b / 2;
        var w = (full - 2 * tabs * slot * t * b * b / 4) / (s.Width / 2);
        var net = Math.Max(s.Area - 2 * tabs * slot * t, 0);
        var fy = steel.Fy;
        var ratio = w > 0 && net > 0 ? n / (net * fy / Nbr8800.GammaA1) + m / (w * fy / Nbr8800.GammaA1) : double.PositiveInfinity;
        root.Add(new CalcStep
        {
            Id = Prefix + ".plano-tubo",
            Title = "Tubo na seção dos rasgos com o momento no plano da cartela",
            Formula = "N_Sd/(A_n·f_y/γ_a1) + (|M| + |V|·e)/(W_n·f_y/γ_a1) ≤ 1",
            Symbols = [new("A_n", net, "m²", "tubo menos os rasgos"), new("W_n", w, "m³", "módulo elástico menos os rasgos")],
            Value = ratio,
            Norm = Nbr8800.Ref("5.5.1.2"),
            Verdict = new TrailVerdict(ratio <= 1, ratio),
        });
    }

    // shortcut: momento fora do plano e normal somados linearmente (sem a 5.5.1.2 com flambagem da cartela); afinar se reprovar à toa.
    private static void OutOfPlane(CalcStep root, BraceSection s, BraceLayout l, BraceGeometry g, Codes.Nbr.SteelGrade plate, double n, bool compressed,
        double v, double m, double t)
    {
        var mrd = (double width) => width * l.Gusset * l.Gusset / 4 * plate.Fy / Nbr8800.GammaA1;
        var uw = l.Welded ? g.Start : g.FirstBolt;
        var us = Math.Max(g.Start - g.Free, 0);
        var whitmore = g.Whitmore * l.Gusset;
        var nrd = whitmore * plate.Fy / Nbr8800.GammaA1;
        var (mw, ms) = (m + v * uw, m + v * us);
        var rw = n / nrd + mw / mrd(g.Whitmore);
        root.Add(new CalcStep
        {
            Id = Prefix + ".fora-whitmore",
            Title = "Cartela fora do plano na largura de Whitmore (normal e flexão no eixo fraco)",
            Formula = "N_Sd/(b_w·t·f_y/γ_a1) + M_Sd/(b_w·t²/4·f_y/γ_a1) ≤ 1, M_Sd = |M| + |V_n|·u",
            Symbols = new[]
            {
                new TrailSymbol("N_Sd", n, "kN", compressed ? "maior normal (compressão inclusive)" : "maior normal"), new TrailSymbol("V_n", v, "kN", "normal à cartela"),
                new TrailSymbol("M", m, "kN·m", "fora do plano, no nó"), new TrailSymbol("u", uw, "m", "do nó à seção"),
                new TrailSymbol("b_w", g.Whitmore, "m", "largura de Whitmore"), new TrailSymbol("M_Sd", mw, "kN·m", "na seção"),
            },
            Value = rw,
            Norm = Nbr8800.Ref("5.5.1.2"),
            Comment = rw > 1 ? Weak : null,
            Verdict = new TrailVerdict(rw <= 1, rw),
        });
        if (g.SupportWeld > 0)
        {
            var rs = ms / mrd(g.SupportWeld) + v / (0.6 * plate.Fy * g.SupportWeld * l.Gusset / Nbr8800.GammaA1);
            root.Add(new CalcStep
            {
                Id = Prefix + ".fora-apoio",
                Title = "Cartela fora do plano junto ao apoio (flexão no eixo fraco e cortante)",
                Formula = "M_Sd/(L·t²/4·f_y/γ_a1) + V_n/(0,6·f_y·L·t/γ_a1) ≤ 1",
                Symbols = new[] { new TrailSymbol("L", g.SupportWeld, "m", "cartela no apoio"), new TrailSymbol("M_Sd", ms, "kN·m", "|M| + |V_n|·u no apoio") },
                Value = rs,
                Norm = Nbr8800.Ref("5.4.3"),
                Comment = rs > 1 ? Weak : null,
                Verdict = new TrailVerdict(rs <= 1, rs),
            });
        }

        if (t > 0 && g.Lap > 0)
        {
            var tr = t / mrd(g.Lap);
            root.Add(new CalcStep
            {
                Id = Prefix + ".fora-torcao",
                Title = "Torção da diagonal: cartela fletida em torno do eixo da diagonal",
                Formula = "T_Sd ≤ L_s·t²/4·f_y/γ_a1",
                Symbols = new[] { new TrailSymbol("T_Sd", t, "kN·m", "torção na ponta"), new TrailSymbol("L_s", g.Lap, "m", "sobreposição") },
                Value = tr,
                Norm = Nbr8800.Ref("5.4.2"),
                Comment = tr > 1 ? Weak : null,
                Verdict = new TrailVerdict(tr <= 1, tr),
            });
        }

        if (!l.Welded && l.Bolts >= 2)
        {
            var bolt = ConnectionMaterials.Bolt(Grade);
            var ft = v / l.Bolts + m / ((l.Bolts - 1) * l.Pitch) + t / Math.Max(s.Width / 2, 0.01) / l.Bolts;
            var ftrd = Nbr8800Connections.BoltTension(l.Diameter, bolt).Resistance;
            var fvrd = Nbr8800Connections.BoltShear(l.Diameter, bolt, true, 1).Resistance;
            var shearEach = root.All().FirstOrDefault(x => x.Id == Prefix + ".parafuso-resultante")?.Value ?? n / l.Bolts;
            root.Add(Nbr8800Connections.BoltInteraction(ft, ftrd, shearEach, fvrd).Titled("Parafuso mais solicitado: tração fora do plano e corte"));
        }
    }

    /// <summary>
    /// Seção da chapa de nó que passa a força de uma barra para a que segue do outro lado (emenda do banzo, diagonal do X
    /// cortada no cruzamento): no nó, perpendicular à barra, com as forças das barras de um lado do corte. Os eixos se
    /// cruzam no nó e a chapa nem sempre fica centrada nele, então a normal leva também M = N·e. Escoamento da seção bruta
    /// com N e M somados (NBR 8800:2024, 5.2.2 e 5.4.2) e cortante 0,6·f_y·A (5.4.3). Nula sem duas barras em linha.
    /// </summary>
    // shortcut: a flambagem da chapa no vão entre as pontas não é vista aqui; cada barra confere a sua no trecho de Whitmore.
    internal static CalcStep? PlateSection(StructuralModel model, IDesignForces forces, GenericConnection c, IReadOnlyList<Member> bars)
    {
        if (c.Operations.OfType<PlateOperation>().FirstOrDefault(o => o.Enabled && o.Outline is { Count: > 2 }) is not { } plate)
        {
            return null;
        }

        var f = ConnectionGeometry.Frame(model, c.Node, plate.At);
        var fy = ConnectionMaterials.Steel(plate.Steel).Fy;
        var origin = model.Nodes.First(n => n.Id == c.Node) is var o ? new Vector3(o.X, o.Y, o.Z) - f.Origin : default;
        var (ou, ov) = (Vector3.Dot(origin, f.U), Vector3.Dot(origin, f.V));
        (double Ratio, string Name, int Bar, double Height, double E, double N, double M, double V)? worst = null;
        foreach (var bar in bars.Where(b => bars.Any(x => x != b && BracingTemplates.Cos(x, b, c.Node) < -Math.Cos(BracingTemplates.Kink))))
        {
            var d = BracingTemplates.Direction(bar, c.Node);
            var (nu, nv) = (Vector3.Dot(d, f.U), Vector3.Dot(d, f.V));
            // Cruzamentos do contorno (convexo) com a reta do corte, medidos ao longo dela a partir do nó.
            var side = plate.Outline!.Select(p => (S: (p.U - ou) * nu + (p.V - ov) * nv, T: -(p.U - ou) * nv + (p.V - ov) * nu)).ToList();
            var cut = side.Zip(side.Skip(1).Append(side[0])).Where(x => x.First.S * x.Second.S < 0)
                .Select(x => x.First.T + (x.Second.T - x.First.T) * x.First.S / (x.First.S - x.Second.S)).Concat(side.Where(x => Math.Abs(x.S) < 1e-9).Select(x => x.T)).ToList();
            if (cut.Count < 2)
            {
                continue;
            }

            var (h, e) = (cut.Max() - cut.Min(), Math.Abs(cut.Max() + cut.Min()) / 2);
            var near = bars.Select(b => (Bar: b, Dir: BracingTemplates.Direction(b, c.Node))).Where(x => Vector3.Dot(x.Dir, d) > 0.05)
                .Select(x => (x.Bar, Along: Vector3.Dot(x.Dir, d), Across: -Vector3.Dot(x.Dir, f.U) * nv + Vector3.Dot(x.Dir, f.V) * nu,
                    Scale: GoverningAxial(forces, x.Bar, c.Node) is var g ? MinimumForce.Scale(model, forces, x.Bar, Math.Max(g.Tension, g.Compression)) : 1)).ToList();
            foreach (var k in forces.Combinations.Where(k => k.Ultimate))
            {
                var (n, v) = (0.0, 0.0);
                foreach (var x in near)
                {
                    if (forces.Stations(x.Bar.Id, k.Name) is { Count: > 0 } s)
                    {
                        var axial = x.Scale * (x.Bar.Start.Id == c.Node ? s[0] : s[^1]).N;
                        (n, v) = (n + axial * x.Along, v + axial * x.Across);
                    }
                }

                (n, v) = (Math.Abs(n), Math.Abs(v));
                var area = h * plate.Thickness;
                var ratio = Math.Max(n / (area * fy / Nbr8800.GammaA1) + n * e / (area * h / 4 * fy / Nbr8800.GammaA1), v / (0.6 * fy * area / Nbr8800.GammaA1));
                if (worst is null || ratio > worst.Value.Ratio)
                {
                    worst = (ratio, k.Name, bar.Id, h, e, n, n * e, v);
                }
            }
        }

        return worst is not { } w ? null : new CalcStep
        {
            Id = Prefix + ".chapa-no",
            Title = $"Seção da chapa de nó entre as barras em linha (barra {w.Bar})",
            Formula = "máx(N_Sd/(h·t·f_y/γ_a1) + N_Sd·e/(t·h²/4·f_y/γ_a1); V_Sd/(0,6·h·t·f_y/γ_a1)) ≤ 1",
            Symbols =
            [
                new TrailSymbol("h", w.Height, "m", "chapa no nó, perpendicular à barra"), new TrailSymbol("t", plate.Thickness, "m", "chapa"),
                new TrailSymbol("e", w.E, "m", "eixo da barra ao meio da seção"), new TrailSymbol("N_Sd", w.N, "kN", w.Name),
                new TrailSymbol("M_Sd", w.M, "kN·m", "N_Sd·e"), new TrailSymbol("V_Sd", w.V, "kN", "barras do mesmo lado do corte"),
            ],
            Value = w.Ratio,
            Norm = Nbr8800.Ref("5.2.2"),
            Verdict = new TrailVerdict(w.Ratio <= 1, w.Ratio),
        };
    }

    /// <summary>
    /// Perna de cantoneira da torre com a chapa de nó: a chapa fica na face interna da aba, fora do centroide, e a soma das
    /// forças das barras ao longo da perna dá na perna o momento M = F_∥·e. Interação da NBR 8800:2024, 5.5.1.2: na
    /// compressão com a N_c,Rd da verificação da barra (flambagem entre nós), na tração com A_n·f_y/γ_a1 (um furo), e
    /// M_Rd = W·f_y/γ_a1 elástico. O momento inteiro em cada perna, sem repartir entre a de cima e a de baixo.
    /// </summary>
    // shortcut: forças máximas de cada barra com o sinal que mais soma (envoltória, a favor da segurança); casar combinações se pesar.
    internal static CalcStep? LegEccentricity(StructuralModel model, IDesignForces forces, GenericConnection c, Member leg,
        IReadOnlyList<(Member Brace, double Force)> bars, double plate, double bolt)
    {
        if (BracingTemplates.LegBending(model, c.Node, bars[0].Brace, leg, plate) is not { } bend || Section(leg) is not { } s)
        {
            return null;
        }

        var axis = BracingTemplates.Away(leg, c.Node);
        var along = bars.Sum(x => x.Force * Math.Abs(Vector3.Dot(BracingTemplates.Away(x.Brace, c.Node), axis)));
        var m = along * bend.Eccentricity;
        // Pernas do nó (a que apoia e a que segue em linha, mesma seção): maior tração e maior compressão, e a menor N_c,Rd
        // com flambagem, da verificação da barra (5.3.2 e 5.3.5.3 nos eixos principais, comprimento entre nós).
        var legs = model.Members.Where(x => (x.Start.Id == c.Node || x.End.Id == c.Node) && x.Section.Name == leg.Section.Name
            && Math.Abs(Vector3.Dot(BracingTemplates.Away(x, c.Node), axis)) > 0.99).ToList();
        var axial = legs.Select(x => GoverningAxial(forces, x, c.Node)).ToList();
        var (nt, nc) = (axial.Max(x => x.Tension), axial.Max(x => x.Compression));
        var fy = ConnectionMaterials.Steel(leg.Material).Fy;
        var hole = Nbr8800Tension.HoleWidth(Nbr8800Connections.Hole(bolt, HoleKind.Standard).Width);
        var ntrd = (s.Area - hole * s.Thickness) * fy / Nbr8800.GammaA1;
        var ncrd = nc > 0
            ? new SteelMemberDesigner().Check(model, forces, legs.Select(x => x.Id).ToList())
                .SelectMany(r => r.Checks).Where(k => k.Id == "nbr8800.compressao").Select(k => k.Trail.Value).DefaultIfEmpty(double.NaN).Min()
            : double.PositiveInfinity;
        if (double.IsNaN(ncrd))
        {
            // Sem a compressão da barra (perfil fora da fachada): a perna fica como pendência, nunca como "atende".
            return new CalcStep
            {
                Id = Prefix + ".perna-excentricidade",
                Title = $"Perna {leg.Id}: flambagem com o momento da excentricidade da chapa não verificada",
                Symbols = new[] { new TrailSymbol("M_Sd", m, "kN·m", "F_∥·e"), new TrailSymbol("N_c,Sd", nc, "kN", "perna") },
                Value = double.NaN,
                Norm = Nbr8800.Ref("5.5.1.2"),
                Comment = "A verificação da barra não deu a força de compressão resistente da perna.",
                Verdict = new TrailVerdict(false, 99),
            };
        }

        var mrd = bend.Inertia / bend.Fiber * fy / Nbr8800.GammaA1;
        static double Ratio(double n, double nrd, double m, double mrd) => n / nrd >= 0.2 ? n / nrd + 8.0 / 9 * m / mrd : n / (2 * nrd) + m / mrd;
        var (rc, rt) = (Ratio(nc, ncrd, m, mrd), Ratio(nt, ntrd, m, mrd));
        var compressed = rc >= rt;
        var (nsd, nrd) = compressed ? (nc, ncrd) : (nt, ntrd);
        var ratio = Math.Max(rc, rt);
        return new CalcStep
        {
            Id = Prefix + ".perna-excentricidade",
            Title = $"Perna {leg.Id}: normal e momento da excentricidade da chapa",
            Formula = nsd / nrd >= 0.2 ? "N_Sd/N_Rd + 8/9·M_Sd/M_Rd ≤ 1, M_Sd = F_∥·e" : "N_Sd/(2·N_Rd) + M_Sd/M_Rd ≤ 1, M_Sd = F_∥·e",
            Symbols = new[]
            {
                new TrailSymbol("F_∥", along, "kN", "soma das barras ao longo da perna"), new TrailSymbol("e", bend.Eccentricity, "m", "plano médio da chapa ao centroide"),
                new TrailSymbol("M_Sd", m, "kN·m", "na seção do nó"), new TrailSymbol("N_Sd", nsd, "kN", compressed ? "compressão da perna" : "tração da perna"),
                new TrailSymbol("N_Rd", nrd, "kN", compressed ? "N_c,Rd com flambagem (verificação da barra)" : "A_n·f_y/γ_a1"), new TrailSymbol("M_Rd", mrd, "kN·m", "W·f_y/γ_a1"),
            },
            Value = ratio,
            Norm = Nbr8800.Ref("5.5.1.2"),
            Comment = "Flexocompressão da perna com o momento da chapa: N_c,Rd com a flambagem da barra entre nós e M_Rd elástico em torno do eixo paralelo à aba encostada, com o momento inteiro na perna (a favor da segurança).",
            Verdict = new TrailVerdict(ratio <= 1, ratio),
        };
    }

    /// <summary>
    /// Maior resultante, no plano da chapa, das forças das barras de <paramref name="bars"/> (direção saindo do
    /// nó) e as forças máximas (tração ou compressão) em qualquer combinação de sinais: envoltória a favor da segurança.
    /// </summary>
    public static double Resultant(IReadOnlyList<(Vector3 Direction, double Force)> bars)
    {
        ArgumentNullException.ThrowIfNull(bars);
        var best = 0.0;
        for (var mask = 0; mask < 1 << bars.Count; mask++)
        {
            var sum = Vector3.Zero;
            for (var i = 0; i < bars.Count; i++)
            {
                sum += bars[i].Direction * (((mask >> i) & 1) == 1 ? bars[i].Force : -bars[i].Force);
            }

            best = Math.Max(best, sum.Length);
        }

        return best;
    }

    /// <summary>Tração na parede formada a frio parafusada (NBR 14762, 9.6.2), com uma linha de furos e C_t = 1 − 1,2·x/L.</summary>
    private static CalcStep ThinTension(BraceSection s, BraceLayout l, int legs, Codes.Nbr.SteelGrade steel, double tension)
    {
        var net = Nbr14762Members.NetArea(s.Area, legs, Nbr14762Connections.Hole(l.Diameter, HoleKind.Standard).Width, s.Thickness);
        return Nbr14762Members.Tension(s.Area, s.Area, net, Nbr14762Members.CtProfile(s.Eccentricity, (l.Bolts - 1) * l.Pitch), steel, tension);
    }

    /// <summary>Altura das chapas de emenda do I: a alma livre entre as mesas, menos 10 mm de cada lado (raio e solda).</summary>
    public static double ISplicePlateHeight(BraceSection s) => s.Width - 2 * s.Flange - 0.02;

    /// <summary>
    /// Diagonal (cantoneira ou chata) parafusada direto na mesa da barra de apoio, sem cartela: tração com C_t,
    /// parafusos em corte simples, espaçamentos, pressão de contato na mesa e na diagonal e rasgamento da aba. A
    /// compressão fica com a barra (a ligação é curta e encostada na mesa).
    /// </summary>
    /// <param name="flange">Espessura da mesa do apoio.</param>
    /// <param name="supportSteel">Aço do apoio.</param>
    /// <param name="thin">Apoio de chapa fina (alma de U formado a frio, até 4,75 mm): esmagamento pela NBR 14762.</param>
    public static CalcStep CheckDirect(BraceSection s, BraceLayout l, double flange, ConnectionSteel supportSteel, ConnectionSteel braceSteel, double tension, double compression, int id = 0,
        bool thin = false)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(l);
        if (l.Welded || l.Bolts < 2 || !(flange > 0))
        {
            throw new ArgumentException("A diagonal direto na mesa precisa de ao menos dois parafusos e da espessura da mesa.");
        }

        var steel = ConnectionMaterials.Steel(braceSteel);
        var mesa = ConnectionMaterials.Steel(supportSteel);
        var n = Math.Max(tension, compression);
        var root = new CalcStep { Id = $"{Prefix}.direta", Title = $"Ligação {id}: diagonal parafusada direto na mesa" };
        var hole = Nbr8800Tension.HoleWidth(Nbr8800Connections.Hole(l.Diameter, HoleKind.Standard).Width);
        var lc = (l.Bolts - 1) * l.Pitch;
        var ct = s.Shape == BraceShape.Flat ? 1 : Nbr8800Tension.CtOpenSection(s.Eccentricity, lc, s.Width * s.Thickness, s.Area);
        root.Add(Nbr8800Tension.Resistance(s.Area, s.Area - hole * s.Thickness, Math.Min(ct, 1), steel, tension).Trail.Titled("Diagonal à tração"));
        var bolt = n / l.Bolts;
        var group = new BoltGroup(l.Diameter, Grade, 1, l.Bolts, 0, l.Pitch, l.EndDistance, l.EndDistance);
        root.Add(Nbr8800Connections.BoltShear(l.Diameter, ConnectionMaterials.Bolt(Grade), true, 1, force: bolt).Trail.Titled("Parafuso, corte simples"));
        // Na alma fina os furos ficam longe das bordas dela: as distâncias às bordas são as da diagonal.
        Parts.Spacing(root, group, thin ? s.Thickness : Math.Min(flange, s.Thickness), Prefix);
        var std = Nbr8800Connections.Hole(l.Diameter, HoleKind.Standard).Width;
        var clear = Math.Min(l.Pitch - std, l.EndDistance - std / 2);
        root.Add(thin
            ? Nbr14762Connections.Bearing(l.Diameter, flange, mesa, bolt).Trail.Titled("Esmagamento da alma do apoio (NBR 14762)")
            : Nbr8800Connections.Bearing(l.Pitch - std, l.Diameter, flange, mesa, force: bolt).Trail.Titled("Pressão de contato na mesa"));
        root.Add(Nbr8800Connections.Bearing(clear, l.Diameter, s.Thickness, steel, force: bolt).Trail.Titled("Pressão de contato na diagonal"));
        if (s.Shape == BraceShape.Angle)
        {
            var gv = (l.EndDistance + (l.Bolts - 1) * l.Pitch) * s.Thickness;
            var nv = gv - (l.Bolts - 0.5) * hole * s.Thickness;
            var nt = (s.Width / 2 - hole / 2) * s.Thickness;
            root.Add(Nbr8800Connections.BlockShear(gv, nv, nt, steel, force: tension).Trail.Titled("Colapso por rasgamento da aba"));
        }

        return Parts.Close(root);
    }

    /// <summary>Apoio de U ou Z formado a frio (sem mesa de perfil I) com alma até 4,75 mm.</summary>
    internal static bool ThinSupport(Member support) =>
        ConnectionChecks.Dimension(support, "tf") is null && PurlinDesign.Section(support) is { ThinWall: true };

    /// <summary>
    /// Resistência da sobreposição excêntrica (chapa da diagonal sobre a cartela) à compressão pelas linhas de
    /// plastificação do SCI P358 (2014) item 8.5, passos 1 a 5, com a cartela apoiada numa borda (k_amp = 1,2):
    /// N_Rd = w·f_y·t²/[(5·k_amp·e·β + t)·γ_a1], e = (t_tab + t_guss)/2, β pela rigidez de cada trecho. Larguras
    /// limitadas a 20·t. Com <paramref name="gussetOnly"/> (perfil sobreposto direto, rígido), só a cartela, com β = 1.
    /// </summary>
    public static CalcStep LapBuckling(double wTab, double tTab, double lTab, Codes.Nbr.SteelGrade tabSteel, double wGuss, double tGuss, double lGuss,
        Codes.Nbr.SteelGrade gussSteel, double lLap, double force, bool gussetOnly = false)
    {
        ArgumentNullException.ThrowIfNull(tabSteel);
        ArgumentNullException.ThrowIfNull(gussSteel);
        Positive(wTab, tTab, wGuss, tGuss, lLap);
        const double kamp = 1.2;
        wTab = Math.Min(wTab, 20 * tTab);
        wGuss = Math.Min(wGuss, 20 * tGuss);
        var e = (tTab + tGuss) / 2;
        // E é o mesmo nas três partes e se cancela em β.
        var iTab = wTab * Math.Pow(tTab, 3) / 12;
        var iLap = 0.5 * (wTab + wGuss) * Math.Pow(tTab + tGuss, 3) / 12;
        var iGuss = wGuss * Math.Pow(tGuss, 3) / 12;
        var mTab = 1 / (lTab / iTab + lLap / (2 * iLap));
        var mGuss = 1 / (lGuss / iGuss + lLap / (2 * iLap));
        var (bTab, bGuss) = gussetOnly ? (0.0, 1.0) : (mTab / (mTab + mGuss), mGuss / (mTab + mGuss));
        double Rd(double w, double t, double fy, double beta) => w * fy * t * t / ((5 * kamp * e * beta + t) * Nbr8800.GammaA1);
        var guss = Rd(wGuss, tGuss, gussSteel.Fy, bGuss);
        var rd = gussetOnly ? guss : Math.Min(guss, Rd(wTab, tTab, tabSteel.Fy, bTab));
        return new CalcStep
        {
            Id = Prefix + ".flambagem-cartela",
            Title = "Cartela e chapa sobrepostas à compressão",
            Formula = "N_Rd = min(w·f_y·t²/[(5·k_amp·e·β + t)·γ_a1]) na chapa e na cartela, e = (t_tab + t_guss)/2",
            Symbols = new[]
            {
                new TrailSymbol("w_tab", wTab, "m", "linha de plastificação na chapa (≤ 20·t)"),
                new TrailSymbol("w_guss", wGuss, "m", "linha de plastificação na cartela (≤ 20·t)"),
                new TrailSymbol("β_tab", bTab, "", "parcela do momento na chapa"),
                new TrailSymbol("β_guss", bGuss, "", "parcela do momento na cartela"),
                new TrailSymbol("k_amp", kamp, "", "2ª ordem, cartela apoiada numa borda"),
                new TrailSymbol("N_Sd", force, "kN", "compressão de cálculo"),
            },
            Value = rd,
            Unit = "kN",
            Books = new[] { new BookReference("sci-p358", "item 8.5, passos 1 a 5") },
            Comment = gussetOnly ? "Perfil sobreposto direto na cartela: só a cartela plastifica (β = 1)." : null,
            Verdict = Verdict(force, rd),
        };
    }

    private static TrailVerdict Verdict(double force, double resistance) => new(force <= resistance, force / resistance);

    private static void Positive(params double[] values)
    {
        if (values.Any(v => !(v > 0)))
        {
            throw new ArgumentException("As medidas precisam ser positivas.");
        }
    }

    /// <summary>Fator f₃ da chapa de topo de tubo circular (SCI P358 item 6.8, verificação 2, regra do CIDECT).</summary>
    public static double TubeEndPlateFactor(double d, double t, double e1)
    {
        Positive(d, t, e1);
        var (r2, r3) = (d / 2 + e1, (d - t) / 2);
        var k1 = Math.Log(r2 / r3);
        var k3 = k1 + 2;
        return (k3 + Math.Sqrt(k3 * k3 - 4 * k1)) / (2 * k1);
    }

    /// <summary>Chapa de topo de tubo circular à tração (P358 6.8, verificação 2): t_p²·f_y·π·f₃/(2·γ).</summary>
    public static double TubeEndPlate(double plate, double fy, double f3, double gamma) => plate * plate * fy * Math.PI * f3 / (2 * gamma);

    /// <summary>
    /// Chapa e parafusos juntos (P358 6.8, verificação 3): n·F_t,Rd/(1 − 1/f₃ + 1/(f₃·ln(r₁/r₂))), r₁ = D/2 + e₁ + e_ef,
    /// r₂ = D/2 + e₁, e_ef = min(e₂; 1,25·e₁).
    /// </summary>
    public static double TubeEndPlateBolts(int bolts, double boltTension, double f3, double d, double e1, double e2)
    {
        var r2 = d / 2 + e1;
        var r1 = r2 + Math.Min(e2, 1.25 * e1);
        return bolts * boltTension / (1 - 1 / f3 + 1 / (f3 * Math.Log(r1 / r2)));
    }

    /// <summary>
    /// Emenda de tubo circular com chapas de topo à tração (SCI P358 item 6.8, verificações 1 a 5), com as resistências
    /// da NBR 8800: chapa (γ_a1), parafusos à tração (6.3.3.1), tubo à tração (5.2, C_t = 1 com solda em todo o contorno)
    /// e filete em volta do tubo (6.2.5). A compressão passa por contato entre as chapas.
    /// </summary>
    public static CalcStep CheckSplice(double d, double t, double area, ConnectionSteel tubeSteel, TubeSpliceLayout l, double tension, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(l);
        if (l.Bolts < 4 || !(tension >= 0))
        {
            throw new ArgumentException("A emenda de tubo precisa de ao menos 4 parafusos e tração não negativa.");
        }

        var tube = ConnectionMaterials.Steel(tubeSteel);
        var plate = ConnectionMaterials.Steel(Steel);
        var root = new CalcStep { Id = Prefix + ".emenda-tubo", Title = $"Ligação {id}: emenda de tubo com chapas de topo" };
        root.Add(Nbr8800Tension.Resistance(area, area, 1, tube, tension).Trail.Titled("Tubo à tração"));

        var pitch = Math.PI * (d + 2 * l.E1) / l.Bolts;
        var group = new BoltGroup(l.Diameter, Grade, 1, 2, 0, pitch, l.E2, l.E2);
        Parts.Spacing(root, group, l.Plate, Prefix + ".emenda-tubo");

        var f3 = TubeEndPlateFactor(d, t, l.E1);
        var rdPlate = TubeEndPlate(l.Plate, plate.Fy, f3, Nbr8800.GammaA1);
        var books = new[] { new BookReference("sci-p358", "item 6.8 e exemplo 5 do item 6.9") };
        root.Add(new CalcStep
        {
            Id = Prefix + ".emenda-tubo.chapa",
            Title = "Chapa de topo à tração",
            Formula = "N_Rd = t_p²·f_y·π·f₃/(2·γ_a1), f₃ = [k₃ + √(k₃² − 4·k₁)]/(2·k₁), k₁ = ln(r₂/r₃), k₃ = k₁ + 2",
            Symbols = new[] { new TrailSymbol("t_p", l.Plate, "m", "chapa"), new TrailSymbol("f₃", f3, "", "fator da chapa"), new TrailSymbol("e₁", l.E1, "m", "da parede ao parafuso") },
            Value = rdPlate,
            Unit = "kN",
            Books = books,
            Verdict = Verdict(tension, rdPlate),
        });

        var ft = Nbr8800Connections.BoltTension(l.Diameter, ConnectionMaterials.Bolt(Grade));
        root.Add(Nbr8800Connections.BoltTension(l.Diameter, ConnectionMaterials.Bolt(Grade), force: tension / l.Bolts).Trail.Titled("Parafuso à tração"));
        var rdBoth = TubeEndPlateBolts(l.Bolts, ft.Resistance, f3, d, l.E1, l.E2);
        root.Add(new CalcStep
        {
            Id = Prefix + ".emenda-tubo.chapa-parafusos",
            Title = "Chapa e parafusos (efeito de alavanca)",
            Formula = "N_Rd = n·F_t,Rd/[1 − 1/f₃ + 1/(f₃·ln(r₁/r₂))]",
            Symbols = new[] { new TrailSymbol("n", l.Bolts, "", "parafusos"), new TrailSymbol("F_t,Rd", ft.Resistance, "kN", "6.3.3.1") },
            Value = rdBoth,
            Unit = "kN",
            Books = books,
            Verdict = Verdict(tension, rdBoth),
        });

        root.Add(Nbr8800Connections.FilletWeld(l.WeldLeg, Math.PI * d, Fw, force: tension).Trail.Titled("Solda do tubo na chapa, em todo o contorno"));
        return Parts.Close(root);
    }

    /// <summary>
    /// Chapa de topo do tubo retangular com os parafusos (T-stub do SCI P358 item 6.7, verificação 3, com o efeito de alavanca):
    /// F_Rd = t_p²·(1 + δ·α)·n/K, δ = 1 − d₀/p, K = 4·(e₁ − d/2 + t)/(f_y·p),
    /// α = (K·F_t,Rd/t_p² − 1)·(e_ef + d/2)/[δ·(e_ef + e₁ + t)] ≥ 0, e_ef = min(e₂; 1,25·e₁). Unidades kN e m.
    /// </summary>
    public static double BoxEndPlate(int bolts, double plate, double fy, double d, double hole, double pitch, double e1, double e2, double wall, double boltTension)
    {
        var delta = 1 - hole / pitch;
        var k = 4 * (e1 - d / 2 + wall) / (fy * pitch);
        var eEff = Math.Min(e2, 1.25 * e1);
        var alpha = Math.Max(0, (k * boltTension / (plate * plate) - 1) * (eEff + d / 2) / (delta * (eEff + e1 + wall)));
        return plate * plate * (1 + delta * alpha) * bolts / k;
    }

    /// <summary>
    /// Emenda de tubo retangular com chapas de topo à tração (SCI P358 item 6.7, verificações 3 a 5), com as resistências
    /// da NBR 8800: chapa e parafusos (f_y/γ_a1), parafusos à tração (6.3.3.1), tubo à tração (5.2, C_t = 1) e filete nas
    /// duas faces de altura h junto aos parafusos (6.2.5; o P358 conta só esse trecho). A compressão passa por contato.
    /// </summary>
    public static CalcStep CheckBoxSplice(double h, double b, double t, double area, ConnectionSteel tubeSteel, BoxSpliceLayout l, double tension, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(l);
        if (l.Rows < 2 || !(tension >= 0))
        {
            throw new ArgumentException("A emenda de tubo retangular precisa de ao menos 2 parafusos por linha e tração não negativa.");
        }

        var tube = ConnectionMaterials.Steel(tubeSteel);
        var plate = ConnectionMaterials.Steel(Steel);
        var root = new CalcStep { Id = Prefix + ".emenda-tubo", Title = $"Ligação {id}: emenda de tubo retangular com chapas de topo" };
        root.Add(Nbr8800Tension.Resistance(area, area, 1, tube, tension).Trail.Titled("Tubo à tração"));
        Parts.Spacing(root, BoxSpliceGroup(l), l.Plate, Prefix + ".emenda-tubo");

        var ft = Nbr8800Connections.BoltTension(l.Diameter, ConnectionMaterials.Bolt(Grade));
        root.Add(Nbr8800Connections.BoltTension(l.Diameter, ConnectionMaterials.Bolt(Grade), force: tension / l.Bolts).Trail.Titled("Parafuso à tração"));
        var hole = Nbr8800Connections.Hole(l.Diameter, HoleKind.Standard).Width;
        var rd = BoxEndPlate(l.Bolts, l.Plate, plate.Fy / Nbr8800.GammaA1, l.Diameter, hole, l.Pitch, l.E1, l.E2, t, ft.Resistance);
        root.Add(new CalcStep
        {
            Id = Prefix + ".emenda-tubo.chapa-parafusos",
            Title = "Chapa de topo e parafusos (efeito de alavanca)",
            Formula = "F_Rd = t_p²·(1 + δ·α)·n/K, δ = 1 − d₀/p, K = 4·(e₁ − d/2 + t)·γ_a1/(f_y·p)",
            Symbols = new[]
            {
                new TrailSymbol("t_p", l.Plate, "m", "chapa"), new TrailSymbol("n", l.Bolts, "", "parafusos"), new TrailSymbol("p", l.Pitch, "m", "passo"),
                new TrailSymbol("e₁", l.E1, "m", "da parede ao parafuso"), new TrailSymbol("F_t,Rd", ft.Resistance, "kN", "6.3.3.1"),
            },
            Value = rd,
            Unit = "kN",
            Books = new[] { new BookReference("sci-p358", "item 6.7 e exemplo 4 do item 6.9") },
            Verdict = Verdict(tension, rd),
        });

        root.Add(Nbr8800Connections.FilletWeld(l.WeldLeg, 2 * h, Fw, force: tension).Trail.Titled("Solda do tubo na chapa, faces junto aos parafusos"));
        return Parts.Close(root);
    }

    /// <summary>Grupo de uma linha de parafusos da emenda retangular, para as distâncias mínimas.</summary>
    private static BoltGroup BoxSpliceGroup(BoxSpliceLayout l) => new(l.Diameter, Grade, l.Rows, 1, l.Pitch, 0, l.E2, l.E2);

    /// <summary>
    /// Degraus da emenda de tubo retangular: chapa de 12,5 a 25 mm (a faixa ensaiada do P358 é 12 a 26 mm), e₁ = 2·d_b + 5 mm e
    /// e₂ = 2·d_b arredondados a 5 mm, passo ≥ 2,7·d_b e chapa cobrindo h.
    /// </summary>
    public static IEnumerable<BoxSpliceLayout> BoxSpliceLadder(double h)
    {
        foreach (var plate in new[] { 0.0125, 0.016, 0.019, 0.0224, 0.025 })
        {
            foreach (var db in new[] { 0.016, 0.020, 0.024, 0.027 })
            {
                var e1 = Math.Ceiling((2 * db + 0.005) / 0.005) * 0.005;
                var e2 = Math.Ceiling(2 * db / 0.005) * 0.005;
                for (var rows = 2; rows <= 6; rows++)
                {
                    var pitch = Math.Ceiling(Math.Max(Nbr8800Connections.MinSpacing(db), (h - 2 * e2) / (rows - 1)) / 0.005 - 1e-9) * 0.005;
                    yield return new BoxSpliceLayout(rows, db, pitch, plate, e1, e2, 0.008);
                }
            }
        }
    }

    /// <summary>O primeiro degrau de <see cref="BoxSpliceLadder"/> que passa; senão, o de menor aproveitamento.</summary>
    public static BoxSpliceLayout SizeBoxSplice(double h, double b, double t, double area, ConnectionSteel tubeSteel, double tension)
    {
        BoxSpliceLayout? best = null;
        var lowest = double.MaxValue;
        foreach (var l in BoxSpliceLadder(h))
        {
            var v = CheckBoxSplice(h, b, t, area, tubeSteel, l, tension).Verdict!;
            if (v.Ok)
            {
                return l;
            }

            if (v.Utilization < lowest)
            {
                (best, lowest) = (l, v.Utilization);
            }
        }

        return best!;
    }

    /// <summary>Junta à trilha o passo de <see cref="AxialOnly"/>, quando houver.</summary>
    private static CalcStep Flag(CalcStep trail, IDesignForces forces, Member m, int node)
    {
        if (AxialOnly(forces, [m], node) is { } unread)
        {
            trail.Add(unread);
            Parts.Close(trail);
        }

        return trail;
    }

    /// <summary>
    /// Verificação do nó soldado de tubo (<see cref="BracingTemplates.TubeJoint"/>): circular pela <see cref="TubeJointDesign"/>,
    /// retangular pela <see cref="RhsJointDesign"/>. Com <paramref name="chordAs"/>, o banzo é conferido com essa seção (mesmo
    /// aço e mesmos esforços): é o que a saída "banzo mais espesso" e a troca pelo mais leve usam.
    /// </summary>
    internal static (string? Combination, CalcStep Trail) TubeJointTrail(StructuralModel model, IDesignForces forces, GenericConnection c, Member chord,
        IReadOnlyList<(Member Brace, double WeldLeg)> braces, BraceSection? chordAs)
    {
        var cs = chordAs ?? Section(chord)!;
        // Viga ou pilar de tubo soldado de topo: também a cortante e o momento da ponta.
        CalcStep Bent(CalcStep trail)
        {
            var steps = braces.SelectMany(b => TubeBeamDesign.Check(model, forces, chord, cs, b.Brace, c.Node, b.WeldLeg,
                ChordCompression(model, forces, chord, c.Node, cs, BracingTemplates.Kink) / cs.Area / ConnectionMaterials.Steel(chord.Material).Fy)).ToList();
            steps.ForEach(x => trail.Add(x));
            return steps.Count > 0 ? Parts.Close(trail) : trail;
        }

        // Emenda de topo do banzo no nó: a ponta emendada pela resistência da seção bruta.
        CalcStep Spliced(CalcStep trail)
        {
            if (BracingTemplates.SplicedChord(model, c) is { } tail)
            {
                var f = GoverningAxial(forces, tail, c.Node);
                trail.Add(TubeJointDesign.ButtSplice(cs.Area, tail.Material, Math.Max(f.Tension, f.Compression), tail.Id));
                return Parts.Close(trail);
            }

            return trail;
        }

        // Nó com os eixos afastados: o momento da excentricidade no banzo comprimido, com a e que a verificação do nó adotou.
        CalcStep Eccentric(CalcStep trail)
        {
            var depth = cs.Width;
            var ratio = trail.Steps.SelectMany(x => x.Symbols).FirstOrDefault(x => x.Name.StartsWith("e/", StringComparison.Ordinal))?.Value ?? 0;
            if (Math.Abs(ratio) > 1e-9 && ChordEccentricity(model, forces, c, chord, braces.Select(x => x.Brace).ToList(), cs, Math.Abs(ratio) * depth) is { } step)
            {
                trail.Add(step);
                return Parts.Close(trail);
            }

            return trail;
        }

        // Maior compressão nos dois lados do banzo (as barras do nó com a seção do banzo), com o momento dele (σ = N/A + M/W).
        var chordCompression = ChordCompression(model, forces, chord, c.Node, cs, BracingTemplates.Kink);
        var webs = braces.Select(b => (Brace: b, F: MinimumForce.Axial(model, forces, b.Brace, c.Node))).ToList();
        var name = webs.OrderByDescending(x => Math.Max(x.F.Tension, x.F.Compression)).First().F.Combination;
        var group = braces.Select(b => b.Brace).ToList();
        (double Angle, double Lean) Foot(Member b) => BracingTemplates.Foot(model, b, chord, c.Node);
        if (cs.Shape == BraceShape.RectangularTube)
        {
            var rhs = webs.Select(x => Section(x.Brace.Brace)! is var ws
                && BracingTemplates.FootSize(x.Brace.Brace, ws, chord, c.Node) is var foot ? new RhsBrace(x.Brace.Brace.Id, foot.H, foot.B, ws.Thickness, ws.Shape == BraceShape.CircularTube,
                    Foot(x.Brace.Brace).Angle, Foot(x.Brace.Brace).Lean,
                    x.F.Tension, x.F.Compression, x.Brace.WeldLeg)
                : null).ToList();
            var planes = webs.Select(x => Multiplanar(model, forces, c.Node, chord, group, x.Brace.Brace, rectangular: true)).ToList();
            var (h0, b0) = BracingTemplates.ChordSize(chord, cs, braces[0].Brace, c.Node);
            return (name.Length > 0 ? name : null, Bent(Spliced(Eccentric(WithMultiplanar(RhsJointDesign.Check(h0, b0, cs.Thickness, cs.Area, chord.Material, chordCompression,
                rhs!, braces[0].Brace.Material, c.Id, ChordGap(model, forces, chord, c.Node, group),
                braces.Count == 1 && Crossed(model, c.Node, chord, braces[0].Brace)), planes.Min(p => p.Mu), planes.Select(p => p.Outside).FirstOrDefault(o => o is not null), rectangular: true,
                planes.Select(p => p.Calibrated).FirstOrDefault(o => o is not null))))));
        }

        var circular = webs.Select(x => Multiplanar(model, forces, c.Node, chord, group, x.Brace.Brace)).ToList();

        var tubes = webs.Select(x => new TubeBrace(x.Brace.Brace.Id, Section(x.Brace.Brace)!.Width, Section(x.Brace.Brace)!.Thickness,
            Foot(x.Brace.Brace).Angle, x.F.Tension, x.F.Compression, x.Brace.WeldLeg)
            {
                Lean = Foot(x.Brace.Brace).Lean,
                Crossed = braces.Count == 1 && Crossed(model, c.Node, chord, x.Brace.Brace),
                Multiplanar = Multiplanar(model, forces, c.Node, chord, group, x.Brace.Brace).Mu,
            }).ToList();
        return (name.Length > 0 ? name : null, Bent(Spliced(Eccentric(WithMultiplanar(TubeJointDesign.Check(cs.Width, cs.Thickness, cs.Area, chord.Material, chordCompression, tubes,
            braces[0].Brace.Material, c.Id), 1, circular.Select(p => p.Outside).FirstOrDefault(o => o is not null), rectangular: false,
            circular.Select(p => p.Calibrated).FirstOrDefault(o => o is not null))))));
    }

    /// <summary>
    /// Banzo comprimido com o momento da excentricidade do nó, M = ΣN_i·cos θ_i·e, que a EN 1993-1-8:2005, 5.1.5, manda
    /// incluir no banzo comprimido mesmo com −0,55·d₀ ≤ e ≤ 0,25·d₀ (no tracionado e nas diagonais não). O momento se reparte
    /// pelos lados do banzo na razão de I/L (mesma seção: 1/L) e soma com o momento da análise na ponta. Interação da
    /// NBR 8800:2024, 5.5.1.2, por combinação, com a N_c,Rd da verificação da barra. Nula se nenhum lado comprime.
    /// </summary>
    internal static CalcStep? ChordEccentricity(StructuralModel model, IDesignForces forces, GenericConnection c, Member chord,
        IReadOnlyList<Member> braces, BraceSection cs, double e)
    {
        SectionForces? At(Member m, string combination) => forces.Stations(m.Id, combination) is { Count: > 0 } s ? m.Start.Id == c.Node ? s[0] : s[^1] : null;
        var axis = BracingTemplates.Direction(chord, c.Node);
        var sides = model.Members.Where(m => (m.Start.Id == c.Node || m.End.Id == c.Node) && (m.Id == chord.Id || BracingTemplates.SameChord(m, chord, c.Node))).ToList();
        var stiffness = sides.Sum(m => 1 / m.Length);
        (double Ratio, Member Side, string Name, double N, double NRd, double MEcc, double M, double MRd)? worst = null;
        foreach (var m in sides)
        {
            var compressed = forces.Combinations.Where(k => k.Ultimate).Select(k => (k.Name, F: At(m, k.Name))).Where(x => x.F is { N: < -1e-6 }).ToList();
            if (compressed.Count == 0)
            {
                continue;
            }

            var grade = ConnectionMaterials.Steel(m.Material);
            // shortcut: o momento da análise soma |M_y| + |M_z| sobre o menor M_Rd; ler o eixo no plano da treliça se reprovar à toa.
            var (mrd, least) = TubeMoment(cs, grade, m.Length);
            var nrd = ChordCompressionResistance(model, forces, m, cs);
            foreach (var (name, f) in compressed)
            {
                var jump = Math.Abs(braces.Sum(b => (At(b, name)?.N ?? 0) * Vector3.Dot(BracingTemplates.Direction(b, c.Node), axis)));
                var ecc = jump * e / m.Length / stiffness;
                var n = -f!.N;
                var bending = ecc / mrd + (Math.Abs(f.My) + Math.Abs(f.Mz)) / least;
                var ratio = double.IsNaN(nrd) ? double.NaN : n / nrd >= 0.2 ? n / nrd + 8.0 / 9 * bending : n / (2 * nrd) + bending;
                if (worst is null || ratio > worst.Value.Ratio)
                {
                    worst = (ratio, m, name, n, nrd, ecc, Math.Abs(f.My) + Math.Abs(f.Mz), mrd);
                }
            }
        }

        if (worst is not { } w)
        {
            return null;
        }

        var known = !double.IsNaN(w.Ratio);
        return new CalcStep
        {
            Id = Prefix + ".no-tubo.excentricidade",
            Title = known ? $"Banzo comprimido (barra {w.Side.Id}) com o momento da excentricidade do nó" : $"Banzo comprimido (barra {w.Side.Id}): momento da excentricidade do nó não verificado",
            Formula = w.N / w.NRd >= 0.2 ? "N_Sd/N_c,Rd + 8/9·(M_e + M_Sd)/M_Rd ≤ 1" : "N_Sd/(2·N_c,Rd) + (M_e + M_Sd)/M_Rd ≤ 1",
            Symbols =
            [
                new TrailSymbol("e", e, "m", "eixos das diagonais ao eixo do banzo"), new TrailSymbol("M_e", w.MEcc, "kN·m", "parte de ΣN_i·cos θ_i·e neste lado"),
                new TrailSymbol("M_Sd", w.M, "kN·m", "da análise, na ponta"), new TrailSymbol("M_Rd", w.MRd, "kN·m", "no plano da treliça"),
                new TrailSymbol("N_Sd", w.N, "kN", w.Name), new TrailSymbol("N_c,Rd", w.NRd, "kN", "com flambagem (verificação da barra)"),
            ],
            Value = w.Ratio,
            Norm = Nbr8800.Ref("5.5.1.2"),
            Comment = known ? "O momento da excentricidade entra no banzo comprimido pela EN 1993-1-8, 5.1.5, repartido pelos dois lados do nó na razão da rigidez; no banzo tracionado e nas diagonais a norma o dispensa."
                : "A verificação da barra não deu a força de compressão resistente do banzo.",
            Verdict = known ? new TrailVerdict(w.Ratio <= 1, w.Ratio) : new TrailVerdict(false, 99),
        };
    }

    /// <summary>M_Rd do tubo com a altura no plano da treliça e o menor entre os dois eixos.</summary>
    private static (double InPlane, double Least) TubeMoment(BraceSection s, Codes.Nbr.SteelGrade grade, double length)
    {
        if (s.Shape == BraceShape.CircularTube)
        {
            var round = Nbr8800FlexureShapes.CircularTube(s.Width, s.Thickness, grade).Resistance;
            return (round, round);
        }

        double Box(double b, double h) => Nbr8800FlexureShapes.Box(BoxSection.RectangularTube(b, h, s.Thickness), grade, length).Resistance;
        var own = Box(s.Depth, s.Width);
        return (own, Math.Min(own, Box(s.Width, s.Depth)));
    }

    /// <summary>
    /// N_c,Rd do banzo na verificação da barra; com outra parede (saída "banzo mais espesso"), na razão da menor entre a área e a
    /// inércia, que limita a curva de flambagem dos dois lados.
    /// </summary>
    private static double ChordCompressionResistance(StructuralModel model, IDesignForces forces, Member m, BraceSection cs)
    {
        var own = ChordResistances.GetValue(forces, _ => []).GetOrAdd((m.Id, m.Section.Name), _ => new SteelMemberDesigner().Check(model, forces, [m.Id])
            .SelectMany(r => r.Checks).Where(k => k.Id == "nbr8800.compressao").Select(k => k.Trail.Value).DefaultIfEmpty(double.NaN).Min());
        if (Section(m) is not { } s || Math.Abs(s.Thickness - cs.Thickness) < 1e-9)
        {
            return own;
        }

        static double Inertia(BraceSection x) => x.Shape == BraceShape.CircularTube
            ? Math.Pow(x.Width, 4) - Math.Pow(x.Width - 2 * x.Thickness, 4)
            : Math.Min(x.Depth * Math.Pow(x.Width, 3) - (x.Depth - 2 * x.Thickness) * Math.Pow(x.Width - 2 * x.Thickness, 3),
                x.Width * Math.Pow(x.Depth, 3) - (x.Width - 2 * x.Thickness) * Math.Pow(x.Depth - 2 * x.Thickness, 3));
        return own * Math.Min(cs.Area / s.Area, Inertia(cs) / Inertia(s));
    }

    // Por fonte de esforços: o mesmo banzo passa por muitos nós, e a verificação da barra percorre as combinações todas.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IDesignForces, System.Collections.Concurrent.ConcurrentDictionary<(int Member, string Section), double>> ChordResistances = [];

    /// <summary>
    /// Nó em vários planos (multiplano) de tubo, pela EN 1993-1-8:2005, 7.4.3 e tabela 7.9 (banzo circular) e 7.5.3 e
    /// tabela 7.20 (banzo retangular): com barras de tubo soldadas no banzo fora do plano de <paramref name="brace"/>, a
    /// resistência do plano vai vezes μ. As tabelas cobrem só o mesmo tipo de nó nos planos (TT, XX ou KK com afastamento) e o
    /// ângulo φ entre os planos de 60° a 90°; fora disso (K com X, T com K, KT, φ &lt; 60°) a verificação plana não vale e o
    /// motivo sai em Outside, para o nó ficar pendente. Circular: TT 1, XX 1 + 0,33·N₂/N₁, KK 0,9; retangular: 0,9, 0,9·(1 +
    /// 0,33·N₂/N₁) e 0,9. N₂/N₁ entra só com sinal contrário (pela pior razão das envoltórias, até −1); μ não passa do valor
    /// com N₂ = 0. Nó plano: μ = 1 e sem motivo.
    /// </summary>
    // shortcut: envoltórias de tração e compressão de combinações diferentes (a favor da segurança); usar a mesma combinação se reprovar à toa.
    internal static (double Mu, string? Outside, string? Calibrated) Multiplanar(StructuralModel model, IDesignForces forces, int node, Member chord, IReadOnlyList<Member> group,
        Member brace, bool rectangular = false)
    {
        var axis = BracingTemplates.Direction(chord, node);
        Vector3 Side(Member m)
        {
            var d = BracingTemplates.Direction(m, node);
            var p = d - axis * Vector3.Dot(d, axis);
            return p.Length < 1e-6 ? default : p * (1 / p.Length);
        }

        var own = Side(brace);
        var others = model.Members.Where(m => (m.Start.Id == node || m.End.Id == node) && m.Id != chord.Id && !BracingTemplates.SameChord(m, chord, node) && !group.Any(g => g.Id == m.Id)
            && m.Design?.Role != MemberRole.Purlin && Section(m) is { Tube: true } && Side(m) is var s && s != default && Math.Abs(Vector3.Dot(s, own)) < 0.99
            && !model.Connections.Any(x => x.Node == node && x is GenericConnection { Template: nameof(BracingTemplates.Gusset) } plated
                && (plated.SupportedMember == m.Id || plated.OtherMembers?.Contains(m.Id) == true))).ToList();
        if (others.Count == 0 || own == default)
        {
            return (1, null, null);
        }

        if (!rectangular && others.FirstOrDefault(o => FeetCross(model, node, chord, brace, o) is not null) is { } other && FeetCross(model, node, chord, brace, other) is var (a0, a1, dpsi))
        {
            return (1, $"Pés das barras {brace.Id} e {other.Id}, em planos diferentes, se cruzam na parede do banzo (meio ângulo dos pés "
                + $"{a0:0.0}° e {a1:0.0}°, {dpsi:0}° entre os planos): nenhuma tabela da EN 1993-1-8 "
                + "cobre esse nó, que fica pendente (afaste as barras, use cartela ou chapa de nó).", null);
        }

        var crossed = group.Count == 1 && Crossed(model, node, chord, brace);
        var type = group.Count switch { 2 => "K", 3 => "KT", _ => crossed ? "X" : "T" };
        string TypeOf(Member o) => others.Any(p => p.Id != o.Id && Vector3.Dot(Side(o), Side(p)) < -0.99) ? "X"
            : others.Count(p => Vector3.Dot(Side(o), Side(p)) > 0.99) switch { 1 => "T", 2 => "K", _ => "KT" };
        var types = others.Select(TypeOf).Distinct().ToList();
        var phi = others.Select(o => Math.Acos(Math.Clamp(Math.Abs(Vector3.Dot(Side(o), own)), 0, 1)) * 180 / Math.PI).Min();
        if (phi < 60 - 1e-6)
        {
            return (1, $"Nó em vários planos ({type} neste plano com {string.Join("/", types)} noutro, φ = {phi:0}°): as tabelas 7.9 e 7.20 da EN 1993-1-8 "
                + "só cobrem φ de 60° a 90°, e a calibração do Reação também. A verificação plana não vale para este nó, que fica pendente "
                + "(ensaio, elementos finitos ou outra disposição).", null);
        }

        // Tipos diferentes nos planos (ou KT): fora das tabelas 7.9 e 7.20. Calibração do Reação pela ponte OpenSees (26/12): 250 nós em
        // casca até o colapso (3% de d₀ ou b₀, ou o pico), com as forças dos dois planos crescendo juntas até a resistência plana;
        // menor colapso/resistência com μ = 0,9 no circular 1,12 e com μ = 0,75 no retangular 1,01 (K+X com β de 0,37 e 0,25).
        if (type == "KT" || types.Any(t => t != type))
        {
            var mu = rectangular ? 0.75 : 0.9;
            return (mu, null, $"Nó em vários planos ({type} neste plano com {string.Join("/", types)} noutro, φ = {phi:0}°), fora das tabelas 7.9 e 7.20 da "
                + $"EN 1993-1-8: a resistência de cada plano vai vezes μ = {mu.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))}. "
                + "Calibração do Reação com elementos finitos de casca (OpenSees, 250 nós de dois planos até o colapso; menor colapso/resistência "
                + (rectangular ? "1,01" : "1,12") + "), não é da norma; ângulo entre planos de 60° a 90°.");
        }

        var factor = rectangular ? 0.9 : 1.0;
        if (type == "X")
        {
            var n1 = GoverningAxial(forces, brace, node);
            var ratio = others.Select(o => GoverningAxial(forces, o, node)).Max(n2 => Math.Max(
                n1.Compression > 1e-9 ? n2.Tension / n1.Compression : 0, n1.Tension > 1e-9 ? n2.Compression / n1.Tension : 0));
            return (factor * (1 - 0.33 * Math.Min(1, ratio)), null, null);
        }

        return (type == "K" ? 0.9 : factor, null, null);
    }

    /// <summary>
    /// Os pés de duas barras de tubo de planos diferentes se cruzam na parede do banzo circular? Cada pé é uma elipse em
    /// (posição ao longo do eixo, ângulo em volta): centro onde o eixo da barra fura a parede, x = d₀/(2·tg θ), meio
    /// comprimento d/(2·sen θ) e meio ângulo asen(d/d₀). Pés que se cruzam não formam nó em vários planos de tabela nenhuma
    /// (achado da ponte OpenSees, 26/12). Devolve os meios ângulos e o ângulo entre os planos (graus); nulo se não se cruzam.
    /// </summary>
    // shortcut: só no banzo circular; no retangular os planos caem em faces diferentes, conferir os cantos se aparecer caso.
    internal static (double First, double Second, double Between)? FeetCross(StructuralModel model, int node, Member chord, Member a, Member b)
    {
        if (Section(chord) is not { Shape: BraceShape.CircularTube } cs || Section(a) is not { } sa || Section(b) is not { } sb)
        {
            return null;
        }

        var axis = BracingTemplates.Direction(chord, node);
        (double X, Vector3 Side, double L, double A) Foot(Member m, BraceSection s)
        {
            var d = BracingTemplates.Direction(m, node);
            var c = Vector3.Dot(d, axis);
            var sin = Math.Sqrt(Math.Max(1e-9, 1 - c * c));
            return (cs.Width / 2 * c / sin, (d - axis * c) * (1 / sin), s.Width / (2 * sin), Math.Asin(Math.Min(1, s.Width / cs.Width)));
        }

        var (f, g) = (Foot(a, sa), Foot(b, sb));
        var between = Math.Acos(Math.Clamp(Vector3.Dot(f.Side, g.Side), -1, 1));
        const double deg = 180 / Math.PI;
        return Math.Pow((g.X - f.X) / (g.L + f.L), 2) + Math.Pow(between / (g.A + f.A), 2) < 1 ? (f.A * deg, g.A * deg, between * deg) : null;
    }

    /// <summary>
    /// Nó em vários planos no banzo retangular: as resistências do nó (passos ".modo") vezes μ (tabela 7.20); com o tipo ou o
    /// ângulo fora da tabela, um passo reprovado com o motivo, para o nó ficar pendente. No circular o μ entra na própria conta
    /// (<see cref="TubeBrace.Multiplanar"/>) e aqui só o motivo.
    /// </summary>
    /// <summary>Passo do nó em vários planos fora das tabelas (termina em ".aviso": o memorial traz o motivo).</summary>
    public const string MultiplanarId = "ligacao.no-tubo.multiplano.aviso";

    /// <summary>Aviso do nó em vários planos com tipos diferentes, calculado pela calibração do Reação (atende, com aviso).</summary>
    public const string MultiplanarCalibratedId = "ligacao.no-tubo.multiplano.calibrado.aviso";

    private static CalcStep WithMultiplanar(CalcStep root, double mu, string? outside, bool rectangular, string? calibrated = null)
    {
        if (rectangular && mu < 1)
        {
            foreach (var step in root.All().Where(x => x != root && x.Id == RhsJointDesign.StepId && x.Unit == "kN" && double.IsFinite(x.Value) && x.Verdict is { } v))
            {
                var u = step.Verdict!.Utilization / mu;
                step.Value *= mu;
                step.Formula += " × μ (nó em vários planos, tabela 7.20)";
                step.Symbols = [.. step.Symbols, new TrailSymbol("μ", mu, "", "nó em vários planos (EN 1993-1-8, tabela 7.20)")];
                step.Verdict = new TrailVerdict(u <= 1, u);
            }
        }

        if (calibrated is not null && outside is null)
        {
            root.Add(new CalcStep
            {
                Id = MultiplanarCalibratedId,
                Title = "Nó em vários planos com tipos diferentes (calibração do Reação)",
                Symbols = new[] { new TrailSymbol("μ", rectangular ? 0.75 : 0.9, "", "calibração com elementos finitos de casca") },
                Norm = new NormReference("EN 1993-1-8", "2005", rectangular ? "7.5.3" : "7.4.3", rectangular ? "Tabela 7.20" : "Tabela 7.9"),
                Comment = calibrated,
            });
        }

        if (outside is not null)
        {
            root.Add(new CalcStep
            {
                Id = MultiplanarId,
                Title = "Nó em vários planos fora da norma",
                Norm = new NormReference("EN 1993-1-8", "2005", rectangular ? "7.5.3" : "7.4.3", rectangular ? "Tabela 7.20" : "Tabela 7.9"),
                Comment = outside,
                Verdict = new TrailVerdict(false, 99),
            });
        }

        root.Verdict = null;
        return Parts.Close(root);
    }

    /// <summary>
    /// Há outra barra de tubo do outro lado do banzo, no mesmo plano (nó X): a diagonal <paramref name="brace"/> e ela empurram ou
    /// puxam a parede do banzo dos dois lados.
    /// </summary>
    internal static bool Crossed(StructuralModel model, int node, Member chord, Member brace)
    {
        var axis = BracingTemplates.Direction(chord, node);
        Vector3 Side(Member m)
        {
            var d = BracingTemplates.Direction(m, node);
            var p = d - axis * Vector3.Dot(d, axis);
            return p.Length < 1e-9 ? p : p * (1 / p.Length);
        }

        var own = Side(brace);
        return own.Length > 0 && model.Members.Any(m => m.Id != brace.Id && m.Id != chord.Id && !BracingTemplates.SameChord(m, chord, node) && (m.Start.Id == node || m.End.Id == node)
            && m.Design?.Role != MemberRole.Purlin && Section(m) is { Tube: true } && Vector3.Dot(Side(m), own) < -0.99);
    }

    /// <summary>O perfil I da barra para as forças localizadas de 5.7; nulo se não for I.</summary>
    private static ISection? Shape(Member m) =>
        (ConnectionChecks.Dimension(m, "d"), ConnectionChecks.Dimension(m, "bf"), ConnectionChecks.Dimension(m, "tf"), ConnectionChecks.Dimension(m, "tw"))
            is ({ } d, { } bf, { } tf, { } tw)
            ? new ISection(d, bf, tf, tw, d - 2 * tf, m.Section.Area, m.Section.InertiaY, m.Section.InertiaZ, m.Section.TorsionConstant, 0, 0) : null;

    /// <summary>A barra segue do outro lado do nó com o mesmo perfil, em linha.</summary>
    private static bool Continues(StructuralModel model, Member m, int node) => model.Members.Any(o => o != m && (o.Start.Id == node || o.End.Id == node)
        && Vector3.Dot(BracingTemplates.Away(o, node), BracingTemplates.Away(m, node)) < -0.99 && o.Section.Name == m.Section.Name);

    /// <summary>
    /// Alma do perfil I de apoio sob a cartela soldada na mesa, no plano da alma: a soma das componentes das diagonais
    /// normais à mesa, espalhada no comprimento da solda (ℓ_n), pela NBR 8800:2024 5.7.3 (escoamento local da alma) e,
    /// comprimindo, 5.7.4 (enrugamento). Com o apoio terminando no nó, as expressões junto à extremidade. Nulo se o apoio
    /// não é I, se a cartela vai na alma ou se não há solda no apoio.
    /// </summary>
    // shortcut: soma dos máximos de cada diagonal (envoltórias de combinações diferentes, a favor da segurança); somar por combinação se pesar.
    internal static CalcStep? SupportWeb(StructuralModel model, IDesignForces forces, GenericConnection c, IReadOnlyList<Member> braces)
    {
        if (model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is not { } support || braces.Any(b => b.Id == support.Id)
            || Shape(support) is not { } section
            || c.Operations.OfType<WeldOperation>().FirstOrDefault(w => w.Enabled && w.TargetIsMember && w.Target == support.Id) is not { } weld)
        {
            return null;
        }

        var axis = BracingTemplates.Away(support, c.Node);
        var r = support.LocalAxes();
        var height = support.Section.AxisOnLocalY == SectionAxis.Y ? new Vector3(r[1, 0], r[1, 1], r[1, 2]) : new Vector3(r[2, 0], r[2, 1], r[2, 2]);
        var (tension, compression) = (0.0, 0.0);
        foreach (var b in braces)
        {
            var dir = BracingTemplates.Away(b, c.Node);
            var across = dir - axis * Vector3.Dot(dir, axis);
            if (across.Length < 1e-9 || Math.Abs(Vector3.Dot(across.Normalized(), height)) < 0.9)
            {
                return null;
            }

            var (_, t, k) = MinimumForce.Axial(model, forces, b, c.Node);
            (tension, compression) = (tension + t * across.Length, compression + k * across.Length);
        }

        var end = Continues(model, support, c.Node) ? double.PositiveInfinity : 0;
        var g = ConnectionMaterials.Steel(support.Material);
        var root = new CalcStep { Id = Prefix + ".alma-apoio", Title = $"Alma da barra {support.Id} sob a cartela" };
        var k0 = section.Tf + (ConnectionChecks.Dimension(support, "r") ?? 0);
        root.Add(Nbr8800LocalForces.WebYielding(section, g, weld.Weld.Length, end, k0, Math.Max(tension, compression)));
        if (compression > 0)
        {
            root.Add(Nbr8800LocalForces.WebCrippling(section, g, weld.Weld.Length, end, compression));
        }

        return Parts.Close(root);
    }

    /// <summary>
    /// Parede do tubo (banzo ou pilar) sob a cartela soldada nele (chapa longitudinal de comprimento h₁). Circular: EN
    /// 1993-1-8:2005, tabela 7.5, N_Rd = 5·k_p·f_y0·t₀²·(1 + 0,25·η)/γ_a1 com η = h₁/d₀ ≤ 4 e d₀/t₀ ≤ 50, e no plano
    /// M_ip,Rd = h₁·N_Rd. Retangular: tabela 7.12, N_Rd = k_m·f_y0·t₀²/(1 − t₁/b₀)·(2·h₁/b₀ + 4·√(1 − t₁/b₀))/γ_a1, k_m =
    /// 1,3·(1 − n) ≤ 1, b₀ a maior face (a favor da segurança) e b₀/t₀ ≤ 35; o momento vira um binário em duas metades da
    /// cartela, cada uma com N_Rd de h₁/2. Em cada combinação, N_⊥ é a soma com sinal das componentes das diagonais
    /// perpendiculares ao banzo (no nó K elas se descontam) e o momento na face é a soma das componentes ao longo do banzo
    /// vezes meia altura dele (as diagonais se encontram no eixo). Nulo se o apoio não for tubo.
    /// Cartela passante no tubo circular (<see cref="BracingTemplates.Through"/>): as duas paredes trabalham, uma tracionada e a outra
    /// comprimida; ensaios de Voth e Packer (2012), na formulação de Packer (Steel Tube Institute, 2015): φ·R_n =
    /// 0,85·f_y0·t₀²·[7,2·(1 + 0,7·η) + 10,2·(1 + 0,6·η)]·Q_f, para 20 ≤ d₀/t₀ ≤ 46 e 0,2 ≤ η ≤ 2,5. η sem os cordões e o momento
    /// como binário em h₁/2, a favor da segurança; Q_f tem a mesma expressão de k_p.
    /// </summary>
    /// <param name="scale">Fator dos esforços (força mínima da ligação) já conhecido por quem chama; nulo = o de cada diagonal.</param>
    /// <param name="tubeAs">O tubo de apoio conferido com esta seção (mesmo aço e esforços): a saída "tubo de parede mais grossa".</param>
    /// <param name="plate">
    /// Chapa de reforço soldada na face do tubo retangular, desta espessura (m), sob a cartela: a tabela 7.12 com t_p,
    /// b_p = b₀ − 2·t₀ e f_yp no lugar de t₀, b₀ e f_y0, como a tabela 7.14 faz no nó reforçado. Ignorada no tubo circular.
    /// </param>
    internal static CalcStep? ChordWall(StructuralModel model, IDesignForces forces, GenericConnection c, IReadOnlyList<Member> braces,
        BraceSection? tubeAs = null, double plate = 0, double plateLength = 0, double? scale = null)
    {
        if (model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is not { } chord || (tubeAs ?? Section(chord)) is not { Tube: true } cs
            || braces.Any(b => b.Id == chord.Id)
            || c.Operations.OfType<WeldOperation>().FirstOrDefault(w => w.Enabled && w.TargetIsMember && w.Target == chord.Id) is not { } weld)
        {
            return null;
        }

        var axis = BracingTemplates.Away(chord, c.Node);
        var along = braces.Select(b => Vector3.Dot(BracingTemplates.Away(b, c.Node), axis)).ToList();
        var across = along.Select(x => Math.Sqrt(Math.Max(0, 1 - x * x))).ToList();
        var circular = cs.Shape == BraceShape.CircularTube;
        var lever = (circular ? cs.Width : BracingTemplates.Breadth(cs)) / 2;
        var fy0 = ConnectionMaterials.Steel(chord.Material).Fy;
        var (h1, t1, t0) = (weld.Weld.Length, c.Operations.OfType<PlateOperation>().FirstOrDefault(o => o.Id == weld.Part)?.Thickness ?? 0, cs.Thickness);
        var chordCompression = ChordCompression(model, forces, chord, c.Node, cs, BracingTemplates.Kink);
        var n = chordCompression / cs.Area / fy0;
        var reinforced = !circular && plate > 0;
        var (tf, bf, fyf) = reinforced
            ? (plate, Math.Max(cs.Width, BracingTemplates.Breadth(cs)) - 2 * t0, ConnectionMaterials.Steel(Steel).Fy)
            : (t0, Math.Max(cs.Width, BracingTemplates.Breadth(cs)), fy0);
        // Fora do domínio dos ensaios, a passante vale como a cartela numa face só.
        var through = circular && BracingTemplates.Through(c, chord.Id) && cs.Width / t0 is >= 20 and <= 46 && h1 / cs.Width >= 0.2;
        double Resistance(double length)
        {
            if (through)
            {
                var eta = Math.Min(length / cs.Width, 2.5);
                return 0.85 * fy0 * t0 * t0 * (7.2 * (1 + 0.7 * eta) + 10.2 * (1 + 0.6 * eta)) * TubeJointDesign.Kp(n);
            }

            if (circular)
            {
                return 5 * TubeJointDesign.Kp(n) * fy0 * t0 * t0 * (1 + 0.25 * Math.Min(length / cs.Width, 4)) / Nbr8800.GammaA1;
            }

            return Math.Min(1, 1.3 * (1 - n)) * fyf * tf * tf / (1 - t1 / bf) * (2 * length / bf + 4 * Math.Sqrt(1 - t1 / bf)) / Nbr8800.GammaA1;
        }

        var nRd = Resistance(h1);
        var mRd = circular && !through ? h1 * nRd : h1 / 2 * Resistance(h1 / 2);
        // Com reforço, as paredes laterais do tubo cedem antes da face (conferido no OpenSees: acima de 12,5 mm a 7.12 cresce
        // com t_p² e passa do colapso). Linha das paredes laterais de β = 1 da tabela 7.11 (N) e da 7.14 (M_ip), com o
        // comprimento da chapa no lugar de h₁ e f_b = χ·f_y0 (curva c) também na tração, a favor da segurança.
        var (sideN, sideM) = (double.PositiveInfinity, double.PositiveInfinity);
        if (reinforced)
        {
            var lp = Math.Max(plateLength, h1);
            var h0 = Math.Min(cs.Width, BracingTemplates.Breadth(cs));
            var fb = SideWall(h0, t0, chord.Material);
            (sideN, sideM) = (fb * t0 * (2 * lp + 10 * t0) / Nbr8800.GammaA1, 0.5 * fb * t0 * Math.Pow(lp + 5 * t0, 2) / Nbr8800.GammaA1);
            (nRd, mRd) = (Math.Min(nRd, sideN), Math.Min(mRd, sideM));
        }

        var (u, nSd, mSd, combination) = (0.0, 0.0, 0.0, "");
        var minimum = braces.Select(b => scale ?? MinimumForce.EndScale(model, forces, b, c.Node)).ToList();
        foreach (var k in forces.Combinations.Where(k => k.Ultimate))
        {
            var (normal, moment) = (0.0, 0.0);
            for (var i = 0; i < braces.Count; i++)
            {
                if (forces.Stations(braces[i].Id, k.Name) is { Count: > 0 } s)
                {
                    var f = minimum[i] * (braces[i].Start.Id == c.Node ? s[0] : s[^1]).N;
                    normal += f * across[i];
                    moment += f * along[i] * lever;
                }
            }

            // shortcut: N e M somados linearmente (a favor da segurança); a tabela não dá a interação.
            var x = Math.Abs(normal) / nRd + Math.Abs(moment) / mRd;
            if (x > u)
            {
                (u, nSd, mSd, combination) = (x, Math.Abs(normal), Math.Abs(moment), k.Name);
            }
        }

        var (slender, limit) = circular ? (cs.Width / t0, 50.0) : (bf / tf, 35.0);
        u = Math.Max(u, slender > limit ? slender / limit : 0);
        return new CalcStep
        {
            Id = Prefix + ".parede-banzo",
            Title = $"Parede do tubo sob a {(scale is null ? "cartela" : "chapa da viga")}{(through ? " passante" : "")} (barra {chord.Id})" + (reinforced ? $", com chapa de reforço de {plate * 1000:0.#} mm" : ""),
            Formula = (through ? "N_Rd = 0,85·f_y0·t₀²·[7,2·(1 + 0,7·η) + 10,2·(1 + 0,6·η)]·Q_f; M_Rd = h₁/2·N_Rd(h₁/2)" : circular ? "N_Rd = 5·k_p·f_y0·t₀²·(1 + 0,25·η)/γ_a1; M_ip,Rd = h₁·N_Rd" : "N_Rd = k_m·f_y0·t₀²/(1 − t₁/b₀)·(2·h₁/b₀ + 4·√(1 − t₁/b₀))/γ_a1")
                + "; N_⊥/N_Rd + M/M_Rd ≤ 1",
            Symbols = new[]
            {
                new TrailSymbol("h₁", h1, "m", "cartela ao longo do banzo"), new TrailSymbol(circular ? "d₀/t₀" : reinforced ? "b_p/t_p" : "b₀/t₀", slender, "", $"até {limit:0}"),
                new TrailSymbol("N_⊥", nSd, "kN", combination), new TrailSymbol("N_Rd", nRd, "kN", ""),
                new TrailSymbol("M", mSd, "kN·m", "componentes ao longo do banzo × meia altura"), new TrailSymbol("M_Rd", mRd, "kN·m", circular && !through ? "h₁·N_Rd" : "binário em h₁/2"),
            }.Concat(reinforced
                ? new[] { new TrailSymbol("N_paredes", sideN, "kN", "paredes laterais: f_b·t₀·(2·ℓ_p + 10·t₀)/γ_a1"), new TrailSymbol("M_paredes", sideM, "kN·m", "paredes laterais: 0,5·f_b·t₀·(ℓ_p + 5·t₀)²/γ_a1") }
                : []).ToArray(),
            Value = u,
            Books = through ? [new BookReference("packer-sti-2015", "chapa longitudinal passante em tubo circular, carga a 90°")] : [],
            Norm = through ? null : new NormReference("EN 1993-1-8", "2005", circular ? "7.4.2" : "7.5.2", circular ? "Tabela 7.5" : reinforced ? "Tabelas 7.11, 7.12 e 7.14" : "Tabela 7.12"),
            Comment = slender > limit ? "Banzo esbelto demais para receber chapa: fora do domínio da tabela." : null,
            Verdict = new TrailVerdict(u <= 1, u),
        };
    }

    /// <summary>
    /// Pilar sob a cartela em pé da viga de tubo: o corte local e a punção da parede do tubo ou da alma do I pela cortante da viga e, na alma do I,
    /// o escoamento fora do plano pela normal, como na chapa de cisalhamento. Nulo na mesa do pilar I, que a alma dele escora.
    /// </summary>
    private static CalcStep? BeamWall(StructuralModel model, IDesignForces forces, GenericConnection c, Member column, Member beam, double gusset)
    {
        if (c.Operations.OfType<WeldOperation>().FirstOrDefault(w => w.Enabled && w.TargetIsMember && w.Target == column.Id) is not { } weld)
        {
            return null;
        }

        if (BeamWallThickness(column, beam, c.Node) is not { } wall)
        {
            return null;
        }

        var tube = Section(column) is { Tube: true };
        var root = new CalcStep { Id = Prefix + ".pilar-apoio", Title = $"Pilar {column.Id} sob a cartela da viga" };
        var (v, _, outV, _, _) = MinimumForce.Ends(model, forces, beam, c.Node, BracingTemplates.GussetNormal(model, c.Node, beam, column));
        ShearPlateDesign.SupportWall(root, weld.Weld.Length, gusset, ConnectionMaterials.Steel(Steel), wall, ConnectionMaterials.Steel(column.Material), Math.Sqrt(v * v + outV * outV), tube);
        if (!tube && ConnectionChecks.WebPull(model, forces, column, c.Node, gusset, weld.Weld.Length, MinimumForce.EndScale(model, forces, beam, c.Node)) is { } pull)
        {
            root.Add(pull);
        }

        return Parts.Close(root);
    }

    /// <summary>A espessura da parede do pilar em que a cartela da viga é soldada: a do tubo ou a da alma do I; nula na mesa.</summary>
    private static double? BeamWallThickness(Member column, Member beam, int node)
    {
        if (Section(column) is { Tube: true } tube)
        {
            return tube.Thickness;
        }

        return Shape(column) is not null && Math.Abs(Vector3.Dot(BracingTemplates.Away(beam, node), WebNormal(column))) >= 0.5 ? ConnectionChecks.Dimension(column, "tw") : null;
    }

    private static Vector3 WebNormal(Member support)
    {
        var axes = support.LocalAxes();
        var row = support.Section.AxisOnLocalY == SectionAxis.Y ? 2 : 1;
        return new Vector3(axes[row, 0], axes[row, 1], axes[row, 2]);
    }

    /// <summary>A cartela mais grossa que não punciona a parede do pilar sob a viga de tubo; sem limite nas outras.</summary>
    internal static double MaxGusset(StructuralModel model, Member brace, Member? support, int node) =>
        support is not null && BracingTemplates.TubeBeam(brace, node, model) && BeamWallThickness(support, brace, node) is { } wall
            ? ShearPlateDesign.MaxThickness(wall, ConnectionMaterials.Steel(support.Material), ConnectionMaterials.Steel(Steel)) : double.PositiveInfinity;

    /// <summary>
    /// Alma do perfil I de apoio com a cartela das diagonais soldada no meio dela: o escoamento fora do plano pela força que sobra no nó, como na
    /// chapa de cisalhamento (<see cref="ConnectionChecks.WebPull(StructuralModel, IDesignForces, Member, int, double, double, double)"/>). Nulo no nó
    /// apoiado, onde a placa de base escora a alma, e na viga de tubo, que tem a conta dela.
    /// </summary>
    private static CalcStep? OnWeb(StructuralModel model, IDesignForces forces, GenericConnection c, IReadOnlyList<BraceRead> braces) =>
        model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is { } support && Shape(support) is not null && !braces.Any(b => b.Brace.Id == support.Id || BracingTemplates.TubeBeam(b.Brace, c.Node, model))
        && braces.Any(b => BeamWallThickness(support, b.Brace, c.Node) is not null) && !model.Supports.Any(s => s.Node.Id == c.Node)
        && c.Operations.OfType<WeldOperation>().FirstOrDefault(w => w.Enabled && w.TargetIsMember && w.Target == support.Id) is { } weld
            ? ConnectionChecks.WebPull(model, forces, support, c.Node, braces.Max(b => b.Layout.Gusset), weld.Weld.Length,
                // A força mínima só vale quando as barras desta cartela chegam sozinhas: com outra do outro lado (a escora que segue), o que dobra a alma é a
                // diferença entre as duas, e crescer a diferença não tem sentido.
                model.Members.Any(m => (m.Start.Id == c.Node || m.End.Id == c.Node) && !braces.Any(b => b.Brace.Id == m.Id)
                    && Math.Abs(Vector3.Dot(BracingTemplates.Away(m, c.Node), WebNormal(support))) > 0.05)
                    ? 1 : braces.Max(b => MinimumForce.EndScale(model, forces, b.Brace, c.Node))) : null;

    /// <summary>f_b = χ·f_y0 da parede lateral do tubo retangular (EN 1993-1-8, tabela 7.11, β = 1): flambagem na altura da face reta, curva c.</summary>
    internal static double SideWall(double h0, double t0, Material material)
    {
        var steel = ConnectionMaterials.Steel(material);
        var lambda = 3.46 * (h0 / t0 - 2) / (Math.PI * Math.Sqrt(steel.E / steel.Fy));
        var phi = 0.5 * (1 + 0.49 * (lambda - 0.2) + lambda * lambda);
        return Math.Min(1, 1 / (phi + Math.Sqrt(Math.Max(0, phi * phi - lambda * lambda)))) * steel.Fy;
    }

    /// <summary>
    /// A cartela, a emenda e o cruzamento só leem a força normal da diagonal. Na ponta, em alguma combinação última, cortante
    /// acima de 0,2·N_ref (a resultante nos parafusos cresceria mais de 2%), momento acima de 0,5 kN·m e de 0,02 m·N_ref, ou
    /// torção acima de 0,5 kN·m dão um passo que reprova, em vez de "atende" calado (diagonal sem rótula no modelo, ou barra
    /// que trabalha à flexão). N_ref é a maior normal da barra no nó, e não menos que 25 kN: a menor ligação da escada
    /// (dois parafusos de 16 mm) resiste a bem mais, então o peso próprio de uma diagonal pouco carregada não reprova.
    /// </summary>
    /// <param name="planes">Barras cuja ligação na cartela já verifica todos os esforços da ponta (no plano e fora dele, e a
    /// torção): ficam de fora.</param>
    internal static CalcStep? AxialOnly(IDesignForces forces, IEnumerable<Member> braces, int node, IReadOnlyDictionary<int, Vector3>? planes = null)
    {
        var found = new Dictionary<string, (double Value, string Unit, string Combination, int Member)>();
        foreach (var m in braces.Where(b => planes is null || !planes.ContainsKey(b.Id)))
        {
            var ends = forces.Combinations.Where(k => k.Ultimate).Select(k => (k.Name, S: forces.Stations(m.Id, k.Name))).Where(x => x.S.Count > 0)
                .Select(x => (x.Name, F: m.Start.Id == node ? x.S[0] : x.S[^1])).ToList();
            var n = Math.Max(25, ends.Select(x => Math.Abs(x.F.N)).DefaultIfEmpty().Max());
            foreach (var (combination, f) in ends)
            {
                var (v, mo, t) = (Math.Max(Math.Abs(f.Vy), Math.Abs(f.Vz)), Math.Max(Math.Abs(f.My), Math.Abs(f.Mz)), Math.Abs(f.T));
                foreach (var (name, value, unit, relevant) in new[]
                {
                    ("cortante", v, "kN", v > 0.2 * n),
                    ("momento fletor", mo, "kN·m", mo > 0.5 && mo > 0.02 * n),
                    ("torção", t, "kN·m", t > 0.5),
                })
                {
                    if (relevant && (!found.TryGetValue(name, out var y) || value > y.Value))
                    {
                        found[name] = (value, unit, combination, m.Id);
                    }
                }
            }
        }

        return found.Count == 0 ? null : new CalcStep
        {
            Id = "ligacao.nao-verificado",
            Title = "Esforços não verificados",
            Comment = string.Join("; ", found.Select(x => $"{x.Key} = {x.Value.Value:F1} {x.Value.Unit} na barra {x.Value.Member} ({x.Value.Combination})"))
                + ": a ligação da diagonal só confere a força normal. Solte as pontas da diagonal no modelo ou verifique como genérica pelos elementos finitos.",
            Value = found.Values.Max(x => x.Value),
            Verdict = new TrailVerdict(false, 1),
        };
    }

    /// <summary>Cortante e momento fletor da ponta como vetores globais (eixos locais y e z da barra).</summary>
    internal static (Vector3 Shear, Vector3 Moment) Vectors(Member m, SectionForces f)
    {
        var r = m.LocalAxes();
        var (y, z) = (new Vector3(r[1, 0], r[1, 1], r[1, 2]), new Vector3(r[2, 0], r[2, 1], r[2, 2]));
        return (y * f.Vy + z * f.Vz, y * f.My + z * f.Mz);
    }

    /// <summary>Esforços da ponta além da normal, no plano da cartela e fora dele, para o dimensionamento (<see cref="Size"/>).</summary>
    internal static (double Shear, double Moment, double OutShear, double OutMoment, double Torsion) EndForces(IDesignForces forces, Member m, int node, Vector3 normal)
    {
        var ((v, mo), (vn, mn, t)) = (InPlane(forces, m, node, normal), OutPlane(forces, m, node, normal));
        return (v, mo, vn, mn, t);
    }

    /// <summary>Maiores cortante e momento fletor na ponta da barra no nó, no plano da cartela de normal <paramref name="normal"/>, nas combinações últimas.</summary>
    internal static (double Shear, double Moment) InPlane(IDesignForces forces, Member m, int node, Vector3 normal)
    {
        var (v, mo) = (0.0, 0.0);
        foreach (var k in forces.Combinations.Where(k => k.Ultimate))
        {
            var st = forces.Stations(m.Id, k.Name);
            if (st.Count == 0)
            {
                continue;
            }

            var (vv, mm) = Vectors(m, m.Start.Id == node ? st[0] : st[^1]);
            (v, mo) = (Math.Max(v, (vv - normal * Vector3.Dot(vv, normal)).Length), Math.Max(mo, Math.Abs(Vector3.Dot(mm, normal))));
        }

        return (v, mo);
    }

    /// <summary>Maiores cortante normal à cartela, momento que a dobra fora do plano e torção na ponta, nas combinações últimas.</summary>
    internal static (double Shear, double Moment, double Torsion) OutPlane(IDesignForces forces, Member m, int node, Vector3 normal)
    {
        var (v, mo, t) = (0.0, 0.0, 0.0);
        foreach (var k in forces.Combinations.Where(k => k.Ultimate))
        {
            var st = forces.Stations(m.Id, k.Name);
            if (st.Count == 0)
            {
                continue;
            }

            var f = m.Start.Id == node ? st[0] : st[^1];
            var (vv, mm) = Vectors(m, f);
            (v, mo, t) = (Math.Max(v, Math.Abs(Vector3.Dot(vv, normal))), Math.Max(mo, (mm - normal * Vector3.Dot(mm, normal)).Length), Math.Max(t, Math.Abs(f.T)));
        }

        return (v, mo, t);
    }

    /// <summary>Maior tração e maior compressão (kN, positivas) na ponta da barra no nó, nas combinações últimas, e a combinação de maior |N|.</summary>
    /// <summary>
    /// Compressão equivalente no banzo de tubo no nó, para n_p (EN 1993-1-8:2005, tabela 7.2) e n (tabela 7.10): maior
    /// σ = N/A + M/W_el dos dois lados do banzo nas combinações últimas, vezes A. O momento soma |M_y| + |M_z| sobre o menor
    /// W_el da seção (a favor da segurança, sem olhar o eixo); com o banzo tracionado e sem momento, zero.
    /// </summary>
    internal static double ChordCompression(StructuralModel model, IDesignForces forces, Member chord, int node, BraceSection cs, double kink)
    {
        var worst = 0.0;
        foreach (var m in model.Members.Where(m => (m.Start.Id == node || m.End.Id == node) && m.Section.Name == chord.Section.Name
            && BracingTemplates.Angle(m, chord, node) <= kink + 1e-9))
        {
            foreach (var k in forces.Combinations.Where(k => k.Ultimate))
            {
                var st = forces.Stations(m.Id, k.Name);
                if (st.Count == 0)
                {
                    continue;
                }

                var f = m.Start.Id == node ? st[0] : st[^1];
                worst = Math.Max(worst, ChordCompression(f, cs));
            }
        }

        return worst;
    }

    /// <summary>Compressão equivalente na fibra mais comprimida do tubo (kN): a normal e os momentos da seção, por A/W.</summary>
    internal static double ChordCompression(SectionForces f, BraceSection cs)
    {
        var (d, t) = (cs.Width, cs.Thickness);
        var w = cs.Shape == BraceShape.CircularTube
            ? Math.PI * (Math.Pow(d, 4) - Math.Pow(d - 2 * t, 4)) / (32 * d)
            : new[] { (B: cs.Depth, H: cs.Width), (B: cs.Width, H: cs.Depth) }.Min(x => (x.B * Math.Pow(x.H, 3) - (x.B - 2 * t) * Math.Pow(x.H - 2 * t, 3)) / (6 * x.H));
        return -f.N + (Math.Abs(f.My) + Math.Abs(f.Mz)) * cs.Area / w;
    }

    /// <summary>
    /// Maior normal do banzo no afastamento do nó K, em módulo: por combinação, o lado do banzo com a componente das diagonais que
    /// chegam por esse lado (os dois lados dão o mesmo valor; com carga no nó, fica o maior).
    /// </summary>
    internal static double ChordGap(StructuralModel model, IDesignForces forces, Member chord, int node, IReadOnlyList<Member> braces)
    {
        double? N(Member m, string combination) => forces.Stations(m.Id, combination) is { Count: > 0 } s ? (m.Start.Id == node ? s[0] : s[^1]).N : null;
        var worst = 0.0;
        foreach (var m in model.Members.Where(m => (m.Start.Id == node || m.End.Id == node) && (m.Id == chord.Id || BracingTemplates.SameChord(m, chord, node))))
        {
            var axis = BracingTemplates.Direction(m, node);
            var near = braces.Select(b => (Brace: b, Cos: Vector3.Dot(BracingTemplates.Direction(b, node), axis))).Where(b => b.Cos > 1e-6).ToList();
            foreach (var k in forces.Combinations.Where(k => k.Ultimate))
            {
                if (N(m, k.Name) is { } n)
                {
                    worst = Math.Max(worst, Math.Abs(n + near.Sum(b => (N(b.Brace, k.Name) ?? 0) * b.Cos)));
                }
            }
        }

        return worst;
    }

    public static (string Combination, double Tension, double Compression) GoverningAxial(IDesignForces forces, Member m, int node)
    {
        ArgumentNullException.ThrowIfNull(forces);
        ArgumentNullException.ThrowIfNull(m);
        return Axials.GetValue(forces, _ => []).GetOrAdd((m.Id, m.Start.Id == node), _ => FindGoverningAxial(forces, m, node));
    }

    // Por fonte de esforços e ponta: a verificação, a força mínima e o aviso dela percorriam as combinações todas de novo.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IDesignForces, System.Collections.Concurrent.ConcurrentDictionary<(int Member, bool AtStart), (string, double, double)>> Axials = [];

    private static (string Combination, double Tension, double Compression) FindGoverningAxial(IDesignForces forces, Member m, int node)
    {
        var (name, tension, compression, max) = ("", 0.0, 0.0, -1.0);
        foreach (var c in forces.Combinations.Where(c => c.Ultimate))
        {
            var s = forces.Stations(m.Id, c.Name);
            if (s.Count == 0)
            {
                continue;
            }

            var f = (m.Start.Id == node ? s[0] : s[^1]).N;
            (tension, compression) = (Math.Max(tension, f), Math.Max(compression, -f));
            if (Math.Abs(f) > max)
            {
                (name, max) = (c.Name, Math.Abs(f));
            }
        }

        return (name, tension, compression);
    }

    /// <summary>
    /// Escada de dimensionamento da diagonal (ADR 0165): parafusada, para cada diâmetro (16 a 25 mm), de 2 a 8 parafusos
    /// e cartela de 8 a 19 mm (no tubo, também o rasgo de 1,3·D a 1,3·D + 100 mm); soldada, cartela de 8 a 19 mm, cordões de 100 a 400 mm e pernas de 5 a 8 mm (até a perna
    /// máxima da borda). Fica o primeiro degrau que passa; se nenhum passar, o de menor aproveitamento.
    /// </summary>
    public static BraceLayout Size(BraceSection s, Func<BraceLayout, BraceGeometry> geometry, ConnectionSteel braceSteel, double tension, double compression, bool welded,
        (double Shear, double Moment, double OutShear, double OutMoment, double Torsion) end = default, double maxGusset = double.PositiveInfinity)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(geometry);
        BraceLayout? best = null;
        var lowest = double.MaxValue;
        foreach (var l in Ladder(s, welded).Where(l => l.Gusset <= Math.Max(maxGusset, Thicknesses[0]) + 1e-9))
        {
            CalcStep trail;
            try
            {
                trail = Check(s, l, geometry(l), braceSteel, tension, compression, 0, end.Shear, end.Moment, end.OutShear, end.OutMoment, end.Torsion);
            }
            catch (ArgumentException)
            {
                continue;
            }

            if (trail.Verdict!.Ok)
            {
                return l;
            }

            if (trail.Verdict.Utilization < lowest)
            {
                (best, lowest) = (l, trail.Verdict.Utilization);
            }
        }

        return best ?? Ladder(s, welded).First();
    }

    private static readonly double[] Thicknesses = { 0.008, 0.0095, 0.0125, 0.016, 0.019 };

    /// <summary>Os degraus, do mais leve ao mais pesado. O primeiro é o valor inicial (sem esforços).</summary>
    public static IEnumerable<BraceLayout> Ladder(BraceSection s, bool welded)
    {
        ArgumentNullException.ThrowIfNull(s);
        // 2L pelos vértices: só soldada. Parafusada pediria uma linha em cada aba (uma de cada lado do eixo), com dois furos
        // na seção da cartela e dois blocos de rasgamento, que a conta da 2L costas com costas não cobre.
        welded |= s.Vertex || s.Shape == BraceShape.RoundBar;
        // Rasgo do tubo com cerca de 1,3·D (C_t de 5.2.5 perto de 1); chapa no rasgo da espessura da cartela.
        var slot = Math.Ceiling(1.3 * s.Width / 0.01) * 0.01;
        if (s.Shape == BraceShape.ISection)
        {
            // Perfil I: só parafusado, com as chapas de emenda da espessura da cartela.
            foreach (var d in new[] { 0.016, 0.019, 0.022, 0.025 })
            {
                var (pitch, end) = (Math.Ceiling(3 * d / 0.005) * 0.005, Math.Ceiling(2 * d / 0.005) * 0.005);
                for (var n = 2; n <= 8; n++)
                {
                    foreach (var t in Thicknesses)
                    {
                        yield return new BraceLayout(n, d, pitch, end, t, 0, 0, SupportLeg(t), t, true);
                    }
                }
            }

            yield break;
        }

        if (welded)
        {
            var maxLeg = s.Tube || s.Shape == BraceShape.RoundBar ? double.MaxValue : Nbr8800Connections.MaxFilletLeg(s.Thickness);
            foreach (var t in Thicknesses)
            {
                foreach (var length in s.Tube ? new[] { slot, slot + 0.05, slot + 0.1 } : new[] { 0.10, 0.15, 0.20, 0.25, 0.30, 0.40 })
                {
                    var legs = new[] { 0.005, 0.006, 0.008 }.Where(x => x <= maxLeg + 1e-9 && x >= Nbr8800Connections.MinFilletLeg(Math.Min(t, s.Thickness)) - 1e-9).ToList();
                    // Aba fina (perna máxima na borda abaixo da mínima da Tabela 11): fica a máxima da borda.
                    foreach (var leg in legs.Count > 0 ? legs : [Math.Floor(maxLeg * 2000) / 2000])
                    {
                        yield return new BraceLayout(0, 0, 0, 0, t, leg, length, SupportLeg(t));
                    }
                }
            }

            yield break;
        }

        foreach (var d in new[] { 0.016, 0.019, 0.022, 0.025 })
        {
            // Espaçamento 3·d e distância à ponta 2·d, arredondados a 5 mm (acima dos mínimos de 6.3.9 e 6.3.11).
            var pitch = Math.Ceiling(3 * d / 0.005) * 0.005;
            var end = Math.Ceiling(2 * d / 0.005) * 0.005;
            for (var n = 2; n <= 8; n++)
            {
                foreach (var t in Thicknesses)
                {
                    if (!s.Tube)
                    {
                        yield return new BraceLayout(n, d, pitch, end, t, 0, 0, SupportLeg(t));
                        continue;
                    }

                    foreach (var length in new[] { slot, slot + 0.05, slot + 0.1 })
                    {
                        yield return new BraceLayout(n, d, pitch, end, t, Math.Max(0.006, Nbr8800Connections.MinFilletLeg(Math.Min(t, s.Thickness))), length, SupportLeg(t), t);
                    }
                }

                // Com o mesmo número de parafusos, duas chapas (corte duplo, centrada) antes de mais parafusos.
                foreach (var t in s.Tube ? Thicknesses : [])
                {
                    foreach (var length in new[] { slot, slot + 0.05, slot + 0.1 })
                    {
                        yield return new BraceLayout(n, d, pitch, end, t, Math.Max(0.006, Nbr8800Connections.MinFilletLeg(Math.Min(t, s.Thickness))), length, SupportLeg(t), t, true);
                    }
                }
            }
        }
    }

    /// <summary>Filete da cartela no apoio perto da resistência da chapa (0,7·t, ao mm de cima, no mínimo 6 mm), como pede o P358 8.5.</summary>
    private static double SupportLeg(double t) => Math.Max(0.006, Math.Ceiling(0.7 * t * 1000 - 1e-6) / 1000);

    /// <summary>Escada da emenda de tubo: 4 a 12 parafusos de 16 a 25 mm e chapa de 12,5 a 25 mm.</summary>
    public static TubeSpliceLayout SizeSplice(double d, double t, double area, ConnectionSteel tubeSteel, double tension)
    {
        TubeSpliceLayout? best = null;
        var lowest = double.MaxValue;
        foreach (var l in SpliceLadder(d))
        {
            var v = CheckSplice(d, t, area, tubeSteel, l, tension).Verdict!;
            if (v.Ok)
            {
                return l;
            }

            if (v.Utilization < lowest)
            {
                (best, lowest) = (l, v.Utilization);
            }
        }

        return best!;
    }

    /// <summary>Degraus da emenda de tubo. e₁ = 2·d_b + 5 mm (folga da chave e da solda) e e₂ = 2·d_b, arredondados a 5 mm.</summary>
    public static IEnumerable<TubeSpliceLayout> SpliceLadder(double d)
    {
        foreach (var plate in new[] { 0.0125, 0.016, 0.019, 0.0224, 0.025 })
        {
            foreach (var db in new[] { 0.016, 0.019, 0.022, 0.025 })
            {
                var e1 = Math.Ceiling((2 * db + 0.005) / 0.005) * 0.005;
                var e2 = Math.Ceiling(2 * db / 0.005) * 0.005;
                for (var n = 4; n <= 12; n += 2)
                {
                    if (Math.PI * (d + 2 * e1) / n >= Nbr8800Connections.MinSpacing(db))
                    {
                        yield return new TubeSpliceLayout(n, db, plate, e1, e2, 0.008);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Verificação de uma ligação do modelo feita por <see cref="BracingTemplates"/>, na envoltória das combinações
    /// últimas; nula quando a ligação não é de contraventamento nem emenda de tubo.
    /// </summary>
    public static (string? Combination, CalcStep? Trail, string? Problem)? Governing(StructuralModel model, IDesignForces forces, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        ArgumentNullException.ThrowIfNull(c);
        try
        {
            if (PurlinTemplates.ReadSagRod(model, c) is { } sag)
            {
                var axial = sag.Rods.Select(r => GoverningAxial(forces, r, c.Node)).ToList();
                var trail = SagRodDesign.Check(sag.Diameter, sag.Rods[0].Material, sag.Web, sag.Purlin.Material,
                    axial.Select(x => x.Tension).ToList(), c.Id, beam: PurlinDesign.Section(sag.Purlin) is null);
                // No pé do pilar o furo fica na altura da placa de base: a arruela (2·d) e a porca não têm onde assentar.
                if (sag.Purlin.Design?.Role == MemberRole.Column && model.Connections.Any(x => x is ColumnBaseConnection b && b.Node == c.Node && b.Column == sag.Purlin.Id))
                {
                    trail.Add(new CalcStep
                    {
                        Id = "ligacao.corrente.pe-do-pilar",
                        Title = "Barra no pé do pilar, na altura da placa de base",
                        Comment = "O furo da alma fica rente à placa e a barra entra nela: ligue a barra ao pilar num nó acima da placa (uns 5 cm já dão lugar à arruela e à porca, como faz o gerador de galpão).",
                        Verdict = new TrailVerdict(false, 99),
                    });
                    Parts.Close(trail);
                }

                return (axial.MaxBy(x => x.Tension).Combination is { Length: > 0 } name ? name : null, trail, null);
            }

            if (PurlinTemplates.ReadFlyBrace(model, c) is { } fly)
            {
                var (name, moment, cd) = FlyBraceDesign.Hogging(model, forces, fly.Rafter, c.Node);
                var flyTrail = FlyBraceDesign.Check(fly.Layout, fly.Length, fly.Reach, fly.H0, moment, fly.Rafter.Length,
                    fly.Purlins.Select(p => PurlinDesign.Section(p)?.Thickness ?? ConnectionChecks.Dimension(p, "tw") ?? 0.002).Min(), fly.Purlins[0].Material, c.Id,
                    fly.Purlins.Select(p => PurlinDesign.Section(p)?.Depth).Min(), cd, PurlinTemplates.FlyFinEdge(fly.Rafter),
                    FlyBraceDesign.Purlins(model, fly.Purlins, c.Node));
                var bracing = moment < 0 ? Nbr8800.BeamBracing(-moment, fly.H0, fly.Rafter.Length, cd).Force : 0;
                foreach (var step in FlyBraceDesign.PurlinBending(model, fly.Purlins, c.Node, bracing, fly.Reach))
                {
                    flyTrail.Add(step);
                }

                return (name.Length > 0 ? name : null, Parts.Close(flyTrail), null);
            }

            if (BracingTemplates.ReadIStub(model, c) is { } stub)
            {
                // Toco emendado: a emenda com talas leva a força normal (as mesas por N·A_f/A, a alma pelo resto, Pfeil 9.4.2) e o
                // filete em todo o contorno do toco leva N como resultante.
                var (name, tension, compression) = MinimumForce.Axial(model, forces, stub.Brace, c.Node);
                double D(string key) => ConnectionChecks.Dimension(stub.Brace, key) ?? throw new InvalidOperationException($"A barra {stub.Brace.Id} perdeu o perfil I.");
                var (d, bf, tf, tw) = (D("d"), D("bf"), D("tf"), D("tw"));
                var n = Math.Max(tension, compression);
                var k = stub.Layout;
                var root = SpliceDesign.Core(c.Id, d, bf, tf, tw, ConnectionMaterials.Steel(stub.Brace.Material), k.FlangePlate, k.FlangeBolts, k.WebPlate, k.WebBolts, n, 0, 0);
                root.Title = $"Ligação {c.Id}: diagonal I emendada no toco soldado no apoio";
                var perimeter = 4 * bf + 2 * (d - 2 * tf) - 2 * tw;
                root.Add(Nbr8800Connections.FilletWeld(k.WeldLeg, perimeter, Fw, force: n).Trail.Titled("Solda do toco no apoio, em todo o contorno (resultante)"));
                return (name.Length > 0 ? name : null, Flag(Parts.Close(root), forces, stub.Brace, c.Node), null);
            }

            if (BracingTemplates.ReadChannelEnd(model, c) is { } ue)
            {
                var ends = forces.Combinations.Where(k => k.Ultimate).Select(k => (k.Name, S: forces.Stations(ue.Chord.Id, k.Name))).Where(x => x.S.Count > 0)
                    .Select(x => (x.Name, F: ue.Chord.Start.Id == c.Node ? x.S[0] : x.S[^1])).ToList();
                if (ends.Count == 0)
                {
                    return (null, null, $"Ligação {c.Id}: sem esforços no banzo.");
                }

                var k = MinimumForce.Scale(model, forces, ue.Chord, ends.Max(x => Math.Abs(x.F.N)));
                ends = [.. ends.Select(x => (x.Name, x.F with { N = k * x.F.N }))];
                var worst = ends.MaxBy(x => x.F.N * x.F.N + x.F.Vy * x.F.Vy + x.F.Vz * x.F.Vz);
                var r = Math.Sqrt(worst.F.N * worst.F.N + worst.F.Vy * worst.F.Vy + worst.F.Vz * worst.F.Vz);
                // U deitado: alma no y local (cortante V_y na alma), abas no z local (V_z nas abas).
                var trail = ChannelEndDesign.Check(Section(ue.Chord)!, ue.Chord.Material, ue.Leg, ue.Contour, r,
                    ends.Max(x => Math.Abs(x.F.Vy)), ends.Max(x => Math.Abs(x.F.Vz)), c.Id);
                var moment = ends.Max(x => Math.Max(Math.Abs(x.F.My), Math.Max(Math.Abs(x.F.Mz), Math.Abs(x.F.T))));
                if (moment > 0.5)
                {
                    trail.Add(new CalcStep
                    {
                        Id = Prefix + ".esforcos",
                        Title = "Esforços não verificados",
                        Value = moment,
                        Unit = "kN·m",
                        Comment = "A ponta do banzo soldada no pilar só verifica normal e cortantes; momento ou torção na ponta pedem a ponta rotulada no modelo ou outra ligação.",
                        Verdict = new TrailVerdict(false, 99),
                    });
                    Parts.Close(trail);
                }

                return (worst.Name, trail, null);
            }

            if (BracingTemplates.ReadChannelJoint(model, c) is { } uj)
            {
                if (uj.Webs.FirstOrDefault(x => BracingTemplates.ThroughWeb(uj.Chord, x.Brace, c.Node)) is { Brace: { } across })
                {
                    return (null, null, $"Ligação {c.Id}: a barra {across.Id} chega ao banzo {uj.Chord.Id} pelo lado da alma, sem aba onde soldar. "
                        + "Gire o banzo 180° (abas para as barras de alma) e gere a ligação de novo.");
                }

                // Perfil que não se acha no catálogo (trocado depois de gerar, ou do usuário sem o cadastro): sem as cotas, a conta
                // do nó não se aplica, e a verificação das outras ligações segue.
                if (uj.Webs.Select(x => x.Brace).Prepend(uj.Chord).FirstOrDefault(m => Section(m) is null) is { } odd)
                {
                    return (null, null, $"Ligação {c.Id}: a barra {odd.Id} ({odd.Section.Name}) não tem perfil de catálogo aceito no nó soldado de U. "
                        + "Confira o perfil da barra e gere a ligação de novo.");
                }

                var (governing, trail) = ChannelJointTrail(model, c, m => MinimumForce.Axial(model, forces, m, c.Node));
                foreach (var x in uj.Webs)
                {
                    trail = Flag(trail, forces, x.Brace, c.Node);
                }

                return (governing.Length > 0 ? governing : null, trail, null);
            }

            if (BracingTemplates.ReadTensionBolt(model, c) is { } bolt)
            {
                var (name, tension, compression) = MinimumForce.Axial(model, forces, bolt.Brace, c.Node);
                return (name.Length > 0 ? name : null, Flag(TensionBoltDesign.Check(bolt.Layout, bolt.Section.Width, bolt.Section.Thickness, bolt.SupportWeld,
                    bolt.Brace.Material, tension, compression, c.Id), forces, bolt.Brace, c.Node), null);
            }

            if (BracingTemplates.ReadSplice(model, c) is { } splice)
            {
                var (name, tension, _) = MinimumForce.Axial(model, forces, splice.Tube, c.Node);
                return (name.Length > 0 ? name : null, Flag(CheckSplice(splice.Section.Width, splice.Section.Thickness, splice.Section.Area, splice.Tube.Material,
                    splice.Layout, tension, c.Id), forces, splice.Tube, c.Node), null);
            }

            if (BracingTemplates.ReadBoxSplice(model, c) is { } box)
            {
                var (name, tension, _) = MinimumForce.Axial(model, forces, box.Tube, c.Node);
                return (name.Length > 0 ? name : null, Flag(CheckBoxSplice(box.Section.Width, box.Section.Depth, box.Section.Thickness, box.Section.Area,
                    box.Tube.Material, box.Layout, tension, c.Id), forces, box.Tube, c.Node), null);
            }

            if (BracingTemplates.ReadRailPost(model, c) is { } rail)
            {
                var f = RailingDesign.Governing(forces, rail.Post, c.Node);
                var side = c.Template == nameof(BracingTemplates.RailPostSide);
                var plate = side ? BracingTemplates.Channel(rail.Beam)!.Value.Web : ConnectionChecks.Dimension(rail.Beam, "tf")!.Value;
                return (f.Combination.Length > 0 ? f.Combination : null, RailingDesign.Check(rail.Section, rail.Layout, plate,
                    rail.Beam.Material, f.Tension, f.Shear, f.Moment, c.Id, web: side), null);
            }

            if (BracingTemplates.ReadStairBase(model, c) is { } stairBase)
            {
                var f = TubeBaseDesign.Governing(forces, stairBase.Stringer, c.Node);
                return (f.Combination.Length > 0 ? f.Combination : null,
                    StairBaseDesign.Check(stairBase.Depth, stairBase.Width, stairBase.Slope, stairBase.Layout, f.Compression, f.Tension, f.Shear, c.Id), null);
            }

            if (BracingTemplates.ReadAngleBase(model, c) is { } angleBase)
            {
                var f = TubeBaseDesign.AtSupport(model, forces, angleBase.Leg, c.Node);
                return (f.Combination.Length > 0 ? f.Combination : null, AngleBaseDesign.Check(angleBase.Section, angleBase.Layout, f, c.Id), null);
            }

            if (BracingTemplates.ReadTubeBase(model, c) is { } tubeBase)
            {
                var f = TubeBaseDesign.AtSupport(model, forces, tubeBase.Column, c.Node);
                return (f.Combination.Length > 0 ? f.Combination : null, TubeBaseDesign.Check(tubeBase.Section, tubeBase.Layout, f, c.Id), null);
            }

            if (BracingTemplates.ReadTubePurlin(model, c) is { } flat && Section(flat.Chord) is null)
            {
                var f = flat.Purlins.Select(p => PurlinDesign.Governing(forces, p, c.Node)).ToList();
                return (f.OrderByDescending(x => x.VWeb).First().Combination is { Length: > 0 } name ? name : null,
                    TubePurlinDesign.CheckOnFlange(flat.Layout, f.Sum(x => x.VWeb), f.Max(x => x.N), f.Sum(x => x.VLat), c.Id, Shape(flat.Chord), ConnectionMaterials.Steel(flat.Chord.Material),
                        Continues(model, flat.Chord, c.Node) ? double.PositiveInfinity : 0,
                        (Section(flat.Purlins[0])!.Thickness, ConnectionMaterials.Steel(flat.Purlins[0].Material).Fy)), null);
            }

            if (BracingTemplates.ReadTubePurlin(model, c) is { } tp)
            {
                var cs = Section(tp.Chord)!;
                var chordCompression = ChordCompression(model, forces, tp.Chord, c.Node, cs, 0.01);
                var f = tp.Purlins.Select(p => PurlinDesign.Governing(forces, p, c.Node)).ToList();
                return (f.OrderByDescending(x => x.VWeb).First().Combination is { Length: > 0 } name ? name : null,
                    TubePurlinDesign.Check(cs.Width, cs.Thickness, cs.Area, tp.Chord.Material, chordCompression, tp.Layout,
                        f.Sum(x => x.VWeb), f.Max(x => x.N), f.Sum(x => x.VLat), c.Id), null);
            }

            if (BracingTemplates.ReadTubeCap(model, c) is { } cap)
            {
                var f = TubeBaseDesign.Governing(forces, cap.Post, c.Node);
                return (f.Combination.Length > 0 ? f.Combination : null, TubeCapDesign.Check(Footprint(cap.Column)!, Section(cap.Post)!, cap.Layout, f.Tension, f.Compression, f.Shear, c.Id), null);
            }

            if (BracingTemplates.ReadTubeJoint(model, c) is { } joint)
            {
                var (name, trail) = TubeJointTrail(model, forces, c, joint.Chord, joint.Braces, null);
                if (!trail.Verdict!.Ok)
                {
                    trail.Add(TubeJoints.Proposal(TubeJoints.Attempt(model, forces, c, trail.Verdict.Utilization)));
                }

                return (name, trail, null);
            }

            if (PurlinTemplates.ReadLap(model, c) is { } lp)
            {
                var all = new[] { lp.A, lp.B }.SelectMany(m => PurlinDesign.SpliceForces(forces, m, c.Node)).ToList();
                if (all.Count == 0)
                {
                    return (null, null, $"Ligação {c.Id}: sem esforços nas terças.");
                }

                // shortcut: envoltória dos máximos de cada esforço nas duas pontas (a favor da segurança); por combinação se pesar.
                var trail = PurlinDesign.CheckLap(lp.Section, lp.Cleat, lp.Lap, lp.EndBolts, lp.A.Material, all.Max(x => Math.Abs(x.N)), all.Max(x => Math.Abs(x.VWeb)),
                    all.Max(x => Math.Abs(x.VLat)), all.Max(x => Math.Abs(x.M)), c.Id);
                return (all.MaxBy(x => Math.Abs(x.M)).Combination, PurlinDesign.WithWall(model, forces, c, [lp.A, lp.B], lp.Cleat, PurlinLayout.BoltHeight(lp.Section), trail), null);
            }

            if (PurlinTemplates.ReadSplice(model, c) is { } ps)
            {
                // Pior combinação pelo aproveitamento; as duas pontas no nó entram (a segunda confere o mesmo grupo).
                var checks = new[] { ps.A, ps.B }.SelectMany(m => PurlinDesign.SpliceForces(forces, m, c.Node))
                    .Select(f => (f.Combination, Trail: PurlinDesign.CheckSplice(ps.Section, ps.Layout, ps.A.Material, f.N, f.VWeb, f.M, f.VLat, c.Id))).ToList();
                if (checks.Count == 0)
                {
                    return (null, null, $"Ligação {c.Id}: sem esforços nas terças.");
                }

                var worst = checks.MaxBy(x => x.Trail.Verdict!.Utilization);
                return (worst.Combination, worst.Trail, null);
            }

            if (PurlinTemplates.Read(model, c) is { Count: > 0 } purlins)
            {
                // shortcut: a solda e a chapa comuns às duas terças são conferidas com os esforços de cada uma, não com a soma; somar quando as duas puxarem para o mesmo lado.
                var each = purlins.Select(p =>
                {
                    var f = PurlinDesign.Governing(forces, p.Purlin, c.Node);
                    var trail = PurlinDesign.Check(p.Section, p.Layout, p.Purlin.Material, f.N, f.VWeb, f.VLat, c.Id,
                        PurlinTemplates.SeatWidth(model, c.Node, p.Purlin, model.Members.First(m => m.Id == c.SupportingMember)),
                        PurlinDesign.Tension(forces, p.Purlin, c.Node));
                    return (f.Combination, Trail: trail);
                }).ToList();
                var top = each.MaxBy(x => x.Trail.Verdict?.Utilization ?? 0);
                CalcStep Wall(CalcStep trail) => PurlinDesign.WithWall(model, forces, c, [.. purlins.Select(p => p.Purlin)], purlins[0].Layout, PurlinLayout.BoltHeight(purlins[0].Section), trail);
                if (each.Count == 1)
                {
                    return (top.Combination.Length > 0 ? top.Combination : null, Wall(top.Trail), null);
                }

                var both = new CalcStep { Id = "ligacao.terca", Title = $"Ligação {c.Id}: {each.Count} terças na chapa de apoio" };
                foreach (var (x, p) in each.Zip(purlins))
                {
                    (x.Trail.Title, x.Trail.Id) = ($"Terça {p.Purlin.Id}", $"ligacao.terca.{p.Purlin.Id}");
                    both.Add(x.Trail);
                }

                return (top.Combination.Length > 0 ? top.Combination : null, Wall(Parts.Close(both)), null);
            }

            if (PurlinTemplates.ReadSeat(model, c) is { } tee)
            {
                var all = new CalcStep { Id = "ligacao.terca-i", Title = $"Ligação {c.Id}: terça em perfil I no assento em tê sobre o tubo" };
                var worst = (Combination: "", Use: -1.0);
                foreach (var p in tee.Purlins)
                {
                    var f = PurlinDesign.Governing(forces, p, c.Node);
                    var end = FlangePurlinDesign.Check(p, tee.Layout, f.N, f.VWeb, f.VLat, c.Id);
                    (end.Title, end.Id) = ($"Terça {p.Id}", $"ligacao.terca-i.{p.Id}");
                    all.Add(end);
                    worst = end.Verdict is { } v && v.Utilization > worst.Use ? (f.Combination, v.Utilization) : worst;
                }

                all.Add(FlangePurlinDesign.Tee(model, forces, c.Node, tee.Purlins, tee.Chord, tee.Layout));
                return (worst.Combination.Length > 0 ? worst.Combination : null, Parts.Close(all), null);
            }

            var flanged = PurlinTemplates.ReadInfill(model, c) is { } gap
                ? gap.Purlins.Select(p => (Purlin: p, Check: (Func<double, double, double, CalcStep>)((n, v, lat) => FlangePurlinDesign.Check(p, gap.Column, gap.Layout, n, v, lat, c.Id)))).ToList()
                : PurlinTemplates.ReadFlange(model, c).Select(p => (p.Purlin, Check: (Func<double, double, double, CalcStep>)((n, v, lat) => FlangePurlinDesign.Check(p.Purlin, p.Support, p.Layout, n, v, lat, c.Id)))).ToList();
            if (flanged.Count > 0)
            {
                var each = flanged.Select(p =>
                {
                    var f = PurlinDesign.Governing(forces, p.Purlin, c.Node);
                    return (f.Combination, p.Purlin.Id, Trail: p.Check(f.N, f.VWeb, f.VLat));
                }).ToList();
                var top = each.MaxBy(x => x.Trail.Verdict?.Utilization ?? 0);
                if (each.Count == 1)
                {
                    return (top.Combination.Length > 0 ? top.Combination : null, top.Trail, null);
                }

                var both = new CalcStep { Id = "ligacao.terca-i", Title = $"Ligação {c.Id}: {each.Count} terças em perfil I parafusadas pela mesa" };
                foreach (var x in each)
                {
                    (x.Trail.Title, x.Trail.Id) = ($"Terça {x.Id}", $"ligacao.terca-i.{x.Id}");
                    both.Add(x.Trail);
                }

                return (top.Combination.Length > 0 ? top.Combination : null, Parts.Close(both), null);
            }

            if (BracingTemplates.ReadDirect(model, c) is { } direct)
            {
                var (name, tension, compression) = MinimumForce.Axial(model, forces, direct.Brace, c.Node);
                return (name.Length > 0 ? name : null, Flag(CheckDirect(direct.Section, direct.Layout, direct.Layout.Gusset, direct.Support.Material, direct.Brace.Material,
                    tension, compression, c.Id, ThinSupport(direct.Support)), forces, direct.Brace, c.Node), null);
            }

            if (BracingTemplates.OutOfSquare(model, c) is { } skewed)
            {
                return (null, null, skewed);
            }

            if (BracingTemplates.ReadAll(model, c) is { Count: > 0 } braces)
            {
                // Parafusos em linha levam a cortante e o momento no plano da cartela; o resto segue em "Esforços não verificados".
                var supportMember = model.Members.FirstOrDefault(m => m.Id == c.SupportingMember);
                var planes = braces.Where(b => supportMember is not null && b.Brace.Id != supportMember.Id && (b.Layout.Welded ? b.Section.Tube : b.Layout.Bolts >= 2)
                        && b.Section.Shape != BraceShape.ISection)
                    .ToDictionary(b => b.Brace.Id, b => BracingTemplates.GussetNormal(model, c.Node, b.Brace, supportMember!));
                var checks = braces.Select(brace =>
                {
                    var (name, tension, compression) = MinimumForce.Axial(model, forces, brace.Brace, c.Node);
                    var (v, mo, vn, mn, tn) = planes.TryGetValue(brace.Brace.Id, out var normal) ? MinimumForce.Ends(model, forces, brace.Brace, c.Node, normal) : default;
                    return (Name: name, Force: Math.Max(tension, compression),
                        Trail: Check(brace.Section, brace.Layout, brace.Geometry, brace.Brace.Material, tension, compression, c.Id, v, mo, vn, mn, tn, brace.FlangeAngles));
                }).ToList();
                if (braces.All(b => !forces.Combinations.Any(k => k.Ultimate && forces.Stations(b.Brace.Id, k.Name).Count > 0)))
                {
                    return (null, null, $"Ligação {c.Id}: sem esforços nas diagonais.");
                }

                var worst = checks.MaxBy(x => x.Trail.Verdict?.Utilization ?? 0);
                var unread = AxialOnly(forces, braces.Select(b => b.Brace), c.Node, planes);
                var wall = ChordWall(model, forces, c, braces.Select(b => b.Brace).ToList());
                var wallFix = wall is { Verdict.Ok: false } ? TubeJoints.WallProposal(model, forces, c, braces.Select(b => b.Brace).ToList()) : null;
                wall ??= SupportWeb(model, forces, c, braces.Select(b => b.Brace).ToList());
                wall ??= OnWeb(model, forces, c, braces);
                if (supportMember is not null && braces.FirstOrDefault(b => BracingTemplates.TubeBeam(b.Brace, c.Node, model)) is { } tubeBeam
                    && BeamWall(model, forces, c, supportMember, tubeBeam.Brace, tubeBeam.Layout.Gusset) is { } beamWall)
                {
                    if (wall is not null) beamWall.Add(wall);
                    wall = Parts.Close(beamWall);
                }

                // Chapa de nó aparafusada na perna de cantoneira: os parafusos na perna pela resultante das barras.
                var legBolts = BracingTemplates.LegBoltsOf(c) is { } lb && model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is { } legMember
                    ? BracingTemplates.LegLap(model, c.Node, braces[0].Brace, legMember, braces[0].Layout.Gusset) is { } lap
                        ? CheckLegBolts(lb.Layout, braces[0].Layout.Gusset, lap.Thickness, legMember.Material,
                            Resultant(braces.Zip(checks).Select(z => (BracingTemplates.Away(z.First.Brace, c.Node), z.Second.Force)).ToList()))
                        : null
                    : null;
                var legMoment = legBolts is not null && model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is { } legBar
                    ? LegEccentricity(model, forces, c, legBar, braces.Zip(checks).Select(z => (z.First.Brace, z.Second.Force)).ToList(), braces[0].Layout.Gusset,
                        BracingTemplates.LegBoltsOf(c)!.Layout.Diameter)
                    : null;
                legBolts ??= Cleat(model, forces, c, braces[0]);
                if (legMoment is not null)
                {
                    var both = new CalcStep { Id = Prefix + ".perna-chapa", Title = "Chapa de nó na perna" };
                    both.Add(legBolts!);
                    both.Add(legMoment);
                    legBolts = Parts.Close(both);
                }

                if (checks.Count == 1 && legBolts is null)
                {
                    foreach (var extra in new[] { wall, wallFix, unread }.OfType<CalcStep>())
                    {
                        worst.Trail.Add(extra);
                        Parts.Close(worst.Trail);
                    }

                    return (worst.Name.Length > 0 ? worst.Name : null, worst.Trail, null);
                }

                if (checks.Count == 1)
                {
                    var one = new CalcStep { Id = Prefix, Title = $"Ligação {c.Id}: {(legBolts!.Id.EndsWith(".cantoneira", StringComparison.Ordinal) ? "diagonal na cantoneira de apoio" : "chapa de nó na perna")}" };
                    (worst.Trail.Title, worst.Trail.Id) = ($"Diagonal {braces[0].Brace.Id}", $"{Prefix}.diagonal{braces[0].Brace.Id}");
                    one.Add(worst.Trail);
                    one.Add(legBolts!);
                    foreach (var extra in new[] { wall, wallFix }.OfType<CalcStep>())
                    {
                        one.Add(extra);
                    }

                    if (unread is not null)
                    {
                        one.Add(unread);
                    }

                    return (worst.Name.Length > 0 ? worst.Name : null, Parts.Close(one), null);
                }

                // Várias diagonais: cada uma como se só ela chegasse à cartela, mais a solda comum com a soma das forças.
                // shortcut: soma dos máximos de cada diagonal (envoltórias de combinações diferentes, a favor da segurança); somar vetores por combinação se pesar.
                var root = new CalcStep { Id = Prefix, Title = $"Ligação {c.Id}: {(braces.Any(b => b.Brace.Id == c.SupportingMember) ? "cruzamento" : "cartela")} com {checks.Count} diagonais" };
                foreach (var (x, brace) in checks.Zip(braces))
                {
                    (x.Trail.Title, x.Trail.Id) = ($"Diagonal {brace.Brace.Id}", $"{Prefix}.diagonal{brace.Brace.Id}");
                    root.Add(x.Trail);
                }

                if (legBolts is not null)
                {
                    root.Add(legBolts);
                }

                var weld = c.Operations.OfType<WeldOperation>().FirstOrDefault(w => w.Enabled && w.TargetIsMember && w.Target == c.SupportingMember);
                if (weld is not null && braces.All(b => b.Brace.Id != c.SupportingMember))
                {
                    root.Add(Nbr8800Connections.FilletWeld(weld.Weld.Leg, Nbr8800Connections.FilletEffectiveLength(weld.Weld.Length, weld.Weld.Leg), Fw,
                        force: checks.Sum(x => x.Force) / 2).Trail.Titled("Solda da cartela no apoio, todas as diagonais, por cordão"));
                }

                if (braces.Any(b => b.Brace.Id == c.SupportingMember) && PlateSection(model, forces, c, braces.Select(b => b.Brace).ToList()) is { } cut)
                {
                    root.Add(cut);
                }

                foreach (var extra in new[] { wall, wallFix }.OfType<CalcStep>())
                {
                    root.Add(extra);
                }

                if (unread is not null)
                {
                    root.Add(unread);
                }

                return (worst.Name.Length > 0 ? worst.Name : null, Parts.Close(root), null);
            }
        }
        catch (ArgumentException e)
        {
            return (null, null, $"Ligação {c.Id}: {e.Message}");
        }

        return null;
    }
}
