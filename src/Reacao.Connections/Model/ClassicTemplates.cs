using Reacao.Codes.Nbr;
using Reacao.Connections.Design;
using Reacao.Core.Model;

namespace Reacao.Connections.Model;

/// <summary>
/// Modelos prontos das ligações clássicas que não têm registro próprio no arquivo (ADR 0164): saem direto como ligação
/// genérica (peças e operações), que o arquivo, a vista 3D e os elementos finitos já entendem.
/// </summary>
public static class ClassicTemplates
{
    /// <summary>Distância da linha de parafusos à face da mesa da viga, acima e abaixo dela (m).</summary>
    public const double RowFromFlange = 0.045;

    /// <summary>Distância da linha de parafusos de fora à borda da chapa estendida (m).</summary>
    public const double EndDistance = 0.045;

    /// <summary>Filetes da viga soldada no pilar, do mais leve ao mais pesado (m).</summary>
    public static readonly IReadOnlyList<double> WeldLegs = new[] { 0.006, 0.008, 0.010, 0.012, 0.014, 0.016 };

    /// <summary>
    /// Chapa de extremidade estendida (ligação rígida parafusada; disposição típica do SCI P398, seção 2, com quatro linhas
    /// como no exemplo C.1): a chapa passa da mesa de cima da viga e leva uma linha de parafusos fora dela, duas linhas
    /// logo abaixo da mesa tracionada, a 90 mm entre si, e uma junto da mesa de baixo, todas com duas colunas. Viga soldada
    /// na chapa pelas mesas e pela alma; na mesa do pilar, enrijecedores do pilar no nível das mesas da viga (no pilar contínuo, o de
    /// cima fica na continuação, com posição negativa, formato 30). Viga baixa perde as linhas de dentro que ficariam a menos
    /// de 75 mm da vizinha. No topo do pilar, o pilar sobe até a
    /// borda da chapa e fecha com chapa de topo.
    /// </summary>
    /// <param name="thickness">Espessura da chapa (m).</param>
    /// <param name="bolt">Diâmetro dos parafusos (m).</param>
    public static GenericConnection ExtendedEndPlate(StructuralModel model, int id, int node, int supportingMember, int supportedMember, SupportFace face,
        double thickness = 0.019, double bolt = 0.022, string steel = "ASTM A36", string grade = "ASTM F3125 A325")
    {
        ArgumentNullException.ThrowIfNull(model);
        var beam = model.Members.FirstOrDefault(m => m.Id == supportedMember) ?? throw new ArgumentException($"Ligação {id}: barra {supportedMember} fora do modelo.");
        var support = model.Members.FirstOrDefault(m => m.Id == supportingMember) ?? throw new ArgumentException($"Ligação {id}: barra {supportingMember} fora do modelo.");
        double D(Member m, string n) => ConnectionChecks.Dimension(m, n)
            ?? throw new ArgumentException($"Ligação {id}: a barra {m.Id} precisa de perfil I de catálogo.");
        var (h, bf, tf) = (D(beam, "d"), D(beam, "bf"), D(beam, "tf"));
        var at = face == SupportFace.ColumnFlange ? D(support, "d") / 2 : D(support, "tw") / 2;
        var (b, s) = (beam.Id, support.Id);

        var gauge = bf >= 0.250 ? 0.140 : 0.100;
        var width = bf + 0.040;
        var top = h / 2 + RowFromFlange + EndDistance;
        var bottom = h / 2 + 0.025;
        // Viga baixa: a linha de baixo (e depois a segunda de cima) só entra a 75 mm da vizinha, sem encavalar.
        var (upper, lower) = (h / 2 - tf - RowFromFlange, -h / 2 + tf + RowFromFlange);
        double[] rows = upper - 0.090 - lower >= 0.075 ? [h / 2 + RowFromFlange, upper, upper - 0.090, lower]
            : upper - lower >= 0.075 ? [h / 2 + RowFromFlange, upper, lower]
            : [h / 2 + RowFromFlange, upper];
        var layout = new BoltGroup(bolt, grade, 1, 2, 0.090, gauge, (width - gauge) / 2, EndDistance, ThreadsInShearPlane: true);
        var weld = new FilletWeld(thickness > 0.0125 + 1e-9 ? 0.008 : 0.006, bf, 485e3);

        var ops = new List<ConnectionOperation>
        {
            new CutOperation(1, b, at + thickness),
            PlateOperation.Rectangle(2, width, top + bottom, thickness, steel, new PartPlacement(b, at, 0, (top - bottom) / 2, PartPlane.YZ)),
        };
        var next = 3;
        foreach (var z in rows)
        {
            ops.Add(new BoltOperation(next++, layout, new PartPlacement(b, at, 0, z, PartPlane.YZ), new[] { 2, -s }));
        }

        ops.Add(new WeldOperation(next++, 2, b, true, weld with { Length = 2 * bf }));
        ops.Add(new WeldOperation(next++, 2, b, true, weld with { Length = 2 * (h - 2 * tf) }));

        if (face == SupportFace.ColumnFlange)
        {
            // Enrijecedores do pilar nas mesas da viga, medidos da ponta do pilar (o nó, ou a ponta prolongada no topo).
            var columnTop = ConnectionTemplates.ColumnTop(model, node, support);
            var extend = columnTop ? top : 0;
            if (columnTop)
            {
                ops.Add(new ExtendOperation(next++, s, extend));
                ops.Add(new StiffenerOperation(next++, s, thickness / 2, thickness, 0, steel, PartSide.Front, true));
            }

            ColumnStiffeners(model, node, support, ops, next, extend, h, tf, thickness, steel);
        }

        return new GenericConnection(id, node, supportingMember, supportedMember, face, ops) { Template = nameof(ExtendedEndPlate) };
    }

    /// <summary>
    /// Viga soldada direto na mesa do pilar (ligação rígida soldada; SCI P398, apêndice F): a viga cortada na face da mesa
    /// do pilar, filete em volta das mesas e dos dois lados da alma (formato 30, a barra como peça soldada) e enrijecedores
    /// do pilar no nível das mesas da viga. Só com o pilar passando pelo nó; no topo do pilar segue a chapa estendida.
    /// No pilar tubular, a viga vai soldada na parede, sem enrijecedor (<see cref="TubeMomentDesign"/>), também no topo,
    /// com o tubo prolongado até a mesa de cima.
    /// </summary>
    /// <param name="leg">Perna do filete (m).</param>
    public static GenericConnection WeldedBeam(StructuralModel model, int id, int node, int supportingMember, int supportedMember, double leg = 0.008,
        string steel = "ASTM A36")
    {
        ArgumentNullException.ThrowIfNull(model);
        var beam = model.Members.FirstOrDefault(m => m.Id == supportedMember) ?? throw new ArgumentException($"Ligação {id}: barra {supportedMember} fora do modelo.");
        var support = model.Members.FirstOrDefault(m => m.Id == supportingMember) ?? throw new ArgumentException($"Ligação {id}: barra {supportingMember} fora do modelo.");
        double D(Member m, string n) => ConnectionChecks.Dimension(m, n)
            ?? throw new ArgumentException($"Ligação {id}: a barra {m.Id} precisa de perfil I de catálogo.");
        var (h, bf, tf, tw) = (D(beam, "d"), D(beam, "bf"), D(beam, "tf"), D(beam, "tw"));
        var weld = new FilletWeld(leg, 0, 485e3);
        var tube = ConnectionChecks.TubeColumn(support);
        if (tube is not null)
        {
            var direction = BracingTemplates.Direction(beam, node);
            var (w, d) = ConnectionChecks.TubeSide(support, direction);
            if (Skew(beam, support) > MaxSkew || tube.Shape == BraceShape.RectangularTube && Math.Min(w, d) > Math.Sin(2 * Math.PI / 180))
            {
                throw new ArgumentException($"Ligação {id}: a viga {beam.Id} chega inclinada ou fora do esquadro com a face do pilar tubular {support.Id}.");
            }

            var face = ConnectionChecks.TubeFace(support, tube, direction);
            if (bf > (tube.Shape == BraceShape.RectangularTube ? tube.Width + tube.Depth - 2 * face : 2 * face))
            {
                throw new ArgumentException($"Ligação {id}: a mesa da viga {beam.Id} é mais larga que o pilar tubular {support.Id}.");
            }

            // shortcut: no tubo redondo o corte sai reto na geratriz da face; a boca de lobo é da fábrica, trocar se o desenho de fabricação precisar dela.
            var welded = new List<ConnectionOperation>
            {
                new CutOperation(1, beam.Id, face),
                new WeldOperation(2, -beam.Id, support.Id, true, weld with { Length = 4 * bf - 2 * tw }),
                new WeldOperation(3, -beam.Id, support.Id, true, weld with { Length = 2 * (h - 2 * tf) }),
            };
            if (ConnectionTemplates.ColumnTop(model, node, support))
            {
                welded.Add(new ExtendOperation(4, support.Id, Math.Ceiling((h / 2 + leg) / 0.010 - 1e-9) * 0.010));
            }

            return new GenericConnection(id, node, supportingMember, supportedMember, SupportFace.ColumnFlange, welded) { Template = nameof(WeldedBeam) };
        }

        var ops = new List<ConnectionOperation>
        {
            new CutOperation(1, beam.Id, D(support, "d") / 2),
            // Mesas: por fora e por dentro (a parte de dentro menos a alma); alma: dos dois lados, entre as mesas.
            new WeldOperation(2, -beam.Id, support.Id, true, weld with { Length = 4 * bf - 2 * tw }),
            new WeldOperation(3, -beam.Id, support.Id, true, weld with { Length = 2 * (h - 2 * tf) }),
        };
        ColumnStiffeners(model, node, support, ops, 4, 0, h, tf, 0, steel);
        return new GenericConnection(id, node, supportingMember, supportedMember, SupportFace.ColumnFlange, ops) { Template = nameof(WeldedBeam) };
    }

    /// <summary>
    /// Viga rígida na alma do pilar (Tamboli, 2. ed., ligações de momento no eixo fraco do pilar): chapas de continuidade entre
    /// as mesas do pilar, no nível das mesas da viga, e a viga cortada na ponta das mesas dele, com as mesas soldadas de topo
    /// (penetração total) na borda das chapas e a alma parafusada numa chapa de cisalhamento comprida, soldada na alma do
    /// pilar, com os parafusos fora das mesas. As chapas vão dos dois lados da alma e são as mesmas dos enrijecedores das
    /// vigas rígidas nas mesas do pilar de igual altura (<see cref="WebContinuityDesign"/> soma as duas).
    /// </summary>
    /// <param name="thickness">Espessura das chapas de continuidade (m); nula = a primeira da série não mais fina que a mesa da viga.</param>
    public static GenericConnection WebContinuity(StructuralModel model, int id, int node, int supportingMember, int supportedMember,
        double? thickness = null, double bolt = 0.020, string steel = "ASTM A36", string grade = "ASTM F3125 A325")
    {
        var (beam, support, h, bf, tf, tw, at) = Dimensions(model, id, supportingMember, supportedMember, SupportFace.ColumnWeb);
        if (Skew(beam, support) > MaxSkew)
        {
            throw new ArgumentException($"Ligação {id}: a viga {beam.Id} chega inclinada, e as mesas dela não encontram as chapas de continuidade.");
        }

        if (bf > Dim(support, "d") - 2 * Dim(support, "tf"))
        {
            throw new ArgumentException($"Ligação {id}: a mesa da viga {beam.Id} é mais larga que o vão entre as mesas do pilar {support.Id}.");
        }

        var t = thickness ?? ContinuityPlates.First(x => x >= tf - 1e-9 || x == ContinuityPlates[^1]);
        var (b, s) = (beam.Id, support.Id);
        // 3 mm de abertura na raiz da solda de topo (na malha, a mesa e a chapa se ligam por ela).
        var cut = Dim(support, "bf") / 2 + 0.003;
        var shear = ConnectionDefaults.ShearPlate(model, id, node, supportingMember, supportedMember, SupportFace.ColumnWeb);
        var bolts = shear.Bolts with { Diameter = bolt, Grade = grade };
        var length = cut - at + 0.080;
        var ops = new List<ConnectionOperation>
        {
            new CutOperation(1, b, cut),
            PlateOperation.Rectangle(2, length, shear.Plate.Height, shear.Plate.Thickness, steel, new PartPlacement(b, at + length / 2, -tw / 2, 0, PartPlane.XZ)),
            new BoltOperation(3, bolts, new PartPlacement(b, at + length - bolts.EndDistance, 0, 0, PartPlane.XZ), new[] { 2, -b }),
            new WeldOperation(4, 2, s, true, shear.Weld),
        };
        // No topo do pilar, ele sobe até a face de cima da chapa, que fecha a ponta.
        var extend = ConnectionTemplates.ColumnTop(model, node, support) ? h / 2 - tf / 2 + t / 2 : 0;
        if (extend > 0)
        {
            ops.Add(new ExtendOperation(5, s, extend));
        }

        var first = ops.Count + 1;
        ColumnStiffeners(model, node, support, ops, first, extend, h, tf, 0, steel);
        ops = [.. ops.Select(o => o is StiffenerOperation x ? x with { Thickness = t } : o)];
        foreach (var plate in ops.OfType<StiffenerOperation>().Select(x => x.Id).ToList())
        {
            ops.Add(new ContactOperation(ops.Count + 1, -b, plate, ContactKind.Welded) { Name = "Mesa da viga na chapa de continuidade: solda de topo de penetração total" });
        }

        return new GenericConnection(id, node, supportingMember, supportedMember, SupportFace.ColumnWeb, ops) { Template = nameof(WebContinuity) };
    }

    /// <summary>Série de espessuras das chapas de continuidade (m).</summary>
    internal static readonly double[] ContinuityPlates = [0.0095, 0.0125, 0.016, 0.019, 0.0224, 0.025, 0.0315, 0.0375];

    /// <summary>Degraus da rígida na alma do pilar: o parafuso por fora e a espessura das chapas, não mais finas que a mesa da viga, por dentro.</summary>
    internal static IEnumerable<(double Thickness, double Diameter)> ContinuityRungs(Member beam)
    {
        var tf = ConnectionChecks.Dimension(beam, "tf") ?? 0;
        return new[] { 0.020, 0.024 }.SelectMany(d => ContinuityPlates.Where(t => t >= tf - 1e-9).DefaultIfEmpty(ContinuityPlates[^1]).Select(t => (t, d)));
    }

    /// <summary>Folga entre a ponta da viga e a peça do apoio nas ligações de assento e de tê (m).</summary>
    public const double Gap = 0.010;

    /// <summary>
    /// Cantoneira de assento com cantoneira de topo (articulada parafusada; Hogan e Thomas, ASI 4. ed., e Tamboli): a viga,
    /// afastada da face do pilar, apoia a mesa de baixo numa cantoneira de 150 × 100 mm parafusada no pilar e na mesa, e
    /// a mesa de cima fica presa por uma cantoneira de 100 × 100 × 8 mm só para a estabilidade. Cada cantoneira são duas
    /// chapas soldadas entre si (a aba de pé termina na de deitar). Só na mesa do pilar.
    /// </summary>
    /// <param name="thickness">Espessura da cantoneira de assento (m).</param>
    /// <param name="bolt">Diâmetro dos parafusos (m).</param>
    public static GenericConnection SeatedAngle(StructuralModel model, int id, int node, int supportingMember, int supportedMember,
        double thickness = 0.0125, double bolt = 0.020, string steel = "ASTM A36", string grade = "ASTM F3125 A325")
    {
        ArgumentNullException.ThrowIfNull(model);
        var (beam, support) = Members(model, id, supportingMember, supportedMember);
        double D(Member m, string n) => ConnectionChecks.Dimension(m, n)
            ?? throw new ArgumentException($"Ligação {id}: a barra {m.Id} precisa de perfil I de catálogo.");
        var (h, bf) = (D(beam, "d"), D(beam, "bf"));
        var at = D(support, "d") / 2;
        var (b, s) = (beam.Id, support.Id);
        var width = Math.Max(bf, 0.160);
        var gauge = Math.Min(0.100, width - 0.070);
        var flangeGauge = Math.Min(0.100, bf - 0.060);
        BoltGroup Across(double g, double w) => new(bolt, grade, 1, 2, 0, g, 0.035, (w - g) / 2, ThreadsInShearPlane: true);
        BoltGroup Along(double g) => new(bolt, grade, 2, 1, g, 0, (bf - g) / 2, 0.035, ThreadsInShearPlane: true);

        var ops = new List<ConnectionOperation> { new CutOperation(1, b, at + Gap) };
        var next = 2;
        // Assento (aba de pé 150, deitada 100) embaixo e cantoneira de topo (100 × 100 × 8) em cima.
        foreach (var (up, leg, flat, t) in new[] { (-1, 0.150, 0.100, thickness), (1, 0.100, 0.100, 0.008) })
        {
            var face = up * h / 2;
            var (standing, lying) = (next, next + 1);
            ops.Add(PlateOperation.Rectangle(standing, width, leg - t, t, steel,
                new PartPlacement(b, at, 0, face + up * (t + (leg - t) / 2), PartPlane.YZ)));
            // A aba deitada encosta na mesa: embaixo dela no assento, em cima dela no topo.
            ops.Add(PlateOperation.Rectangle(lying, flat, width, t, steel,
                new PartPlacement(b, at + flat / 2, 0, up < 0 ? face - t : face, PartPlane.XY)));
            ops.Add(new ContactOperation(next + 2, standing, lying, ContactKind.Welded));
            ops.Add(new BoltOperation(next + 3, Across(gauge, width), new PartPlacement(b, at, 0, face + up * (t + (leg - t) / 2), PartPlane.YZ), new[] { standing, -s }));
            ops.Add(new BoltOperation(next + 4, Along(flangeGauge), new PartPlacement(b, at + (flat + Gap) / 2, 0, face, PartPlane.XY), new[] { lying, -b }));
            next += 5;
        }

        return new GenericConnection(id, node, supportingMember, supportedMember, SupportFace.ColumnFlange, ops) { Template = nameof(SeatedAngle) };
    }

    /// <summary>
    /// Viga de rolamento biapoiada assentada na ponta do consolo (detalhe usual de galpão com ponte rolante): a mesa de baixo da viga sobre a mesa de cima do consolo, com uma linha de dois parafusos na
    /// largura da mesa, na metade da mesa do consolo do lado desta viga (a outra metade é da viga do módulo vizinho). O
    /// consolo passa do nó meia mesa da viga e ganha um par de enrijecedores sob a alma dela (<paramref name="stiffener"/>,
    /// um só por consolo: no nó com duas vigas, só a primeira leva).
    /// </summary>
    /// <param name="bolt">Diâmetro dos parafusos (m).</param>
    public static GenericConnection RunwaySeat(StructuralModel model, int id, int node, int bracketMember, int runwayMember, bool stiffener = true,
        double bolt = 0.020, string steel = "ASTM A36", string grade = "ASTM F3125 A325")
    {
        ArgumentNullException.ThrowIfNull(model);
        var (runway, bracket) = Members(model, id, bracketMember, runwayMember);
        double D(Member m, string n) => ConnectionChecks.Dimension(m, n)
            ?? throw new ArgumentException($"Ligação {id}: a barra {m.Id} precisa de perfil I de catálogo.");
        var (h, bf) = (D(runway, "d"), D(runway, "bf"));
        var (b, s) = (runway.Id, bracket.Id);
        // Linha de parafusos no meio da metade da mesa do consolo; os dois na largura da mesa da viga.
        var at = Gap + (D(bracket, "bf") / 2 - Gap) / 2;
        var gauge = Math.Min(0.100, bf - 0.060);
        var ops = new List<ConnectionOperation>
        {
            new CutOperation(1, b, Gap),
            new BoltOperation(2, new BoltGroup(bolt, grade, 2, 1, gauge, 0, (bf - gauge) / 2, at - Gap, ThreadsInShearPlane: true),
                new PartPlacement(b, at, 0, -h / 2, PartPlane.XY), new[] { -b, -s }),
            new ExtendOperation(3, s, bf / 2 + Gap),
        };
        if (stiffener)
        {
            ops.Add(new StiffenerOperation(4, s, bf / 2 + Gap, SeatStiffener(bracket), 0.015, steel, PartSide.Front, true));
        }

        return new GenericConnection(id, node, bracketMember, runwayMember, SupportFace.GirderWeb, ops) { Template = nameof(RunwaySeat) };
    }

    /// <summary>Espessura do enrijecedor do consolo: a menor chapa com t_s ≥ max(t_f/2; b_s/16) (NBR 8800, 5.7.9.5), b_s = (b_f − t_w)/2.</summary>
    internal static double SeatStiffener(Member bracket)
    {
        var (bf, tf, tw) = (ConnectionChecks.Dimension(bracket, "bf")!.Value, ConnectionChecks.Dimension(bracket, "tf")!.Value, ConnectionChecks.Dimension(bracket, "tw")!.Value);
        var need = Math.Max(tf / 2, (bf - tw) / 2 / 16);
        return new[] { 0.0063, 0.008, 0.0095, 0.0125, 0.016, 0.019, 0.025 }.FirstOrDefault(t => t >= need - 1e-9, 0.025);
    }

    /// <summary>
    /// Tê parafusado (articulada parafusada; Tamboli, Handbook of Structural Steel Connection Design and Details): a
    /// mesa do tê no apoio com duas colunas de parafusos e a alma do tê de um lado da alma da viga com uma coluna, as
    /// linhas como na chapa de cisalhamento. O tê são duas chapas soldadas entre si.
    /// </summary>
    /// <param name="thickness">Espessura da mesa e da alma do tê (m).</param>
    /// <param name="bolt">Diâmetro dos parafusos (m).</param>
    public static GenericConnection Tee(StructuralModel model, int id, int node, int supportingMember, int supportedMember, SupportFace face,
        double thickness = 0.0095, double bolt = 0.020, string steel = "ASTM A36", string grade = "ASTM F3125 A325")
    {
        ArgumentNullException.ThrowIfNull(model);
        var (beam, support) = Members(model, id, supportingMember, supportedMember);
        double D(Member m, string n) => ConnectionChecks.Dimension(m, n)
            ?? throw new ArgumentException($"Ligação {id}: a barra {m.Id} precisa de perfil I de catálogo.");
        var tw = D(beam, "tw");
        var at = face == SupportFace.ColumnFlange ? D(support, "d") / 2 : D(support, "tw") / 2;
        var (b, s) = (beam.Id, support.Id);
        var rows = ConnectionDefaults.ShearPlate(model, id, node, supportingMember, supportedMember, face).Bolts with { Diameter = bolt, Grade = grade };
        var height = 2 * rows.EdgeDistance + (rows.Rows - 1) * rows.Pitch;
        const double width = 0.150, gauge = 0.090, stem = 0.100;
        var ops = new List<ConnectionOperation>
        {
            new CutOperation(1, b, at + thickness + Gap),
            PlateOperation.Rectangle(2, width, height, thickness, steel, new PartPlacement(b, at, 0, 0, PartPlane.YZ)),
            // Alma do tê encostada na alma da viga, do lado +y (a normal do plano x–z aponta para −y).
            PlateOperation.Rectangle(3, stem, height, thickness, steel, new PartPlacement(b, at + thickness + stem / 2, tw / 2 + thickness, 0, PartPlane.XZ)),
            new ContactOperation(4, 2, 3, ContactKind.Welded),
            new BoltOperation(5, rows with { Columns = 2, Gauge = gauge, EndDistance = (width - gauge) / 2 }, new PartPlacement(b, at, 0, 0, PartPlane.YZ), new[] { 2, -s }),
            new BoltOperation(6, rows with { Columns = 1, Gauge = 0 }, new PartPlacement(b, at + thickness + stem - 0.035, 0, 0, PartPlane.XZ), new[] { 3, -b }),
        };
        return new GenericConnection(id, node, supportingMember, supportedMember, face, ops) { Template = nameof(Tee) };
    }

    /// <summary>
    /// Chapas nas mesas (rígida parafusada; Revit "Moment flange plates", AISC 358 cap. 7): uma chapa por cima da mesa
    /// de cima e outra por baixo da de baixo, soldadas no pilar e parafusadas na mesa da viga (duas linhas na largura,
    /// três parafusos ao longo), chapa de cisalhamento na alma e enrijecedores do pilar no nível das chapas.
    /// </summary>
    /// <param name="thickness">Espessura das chapas das mesas (m).</param>
    /// <param name="bolt">Diâmetro dos parafusos (m).</param>
    public static GenericConnection MomentFlangePlates(StructuralModel model, int id, int node, int supportingMember, int supportedMember,
        double thickness = 0.016, double bolt = 0.020, string steel = "ASTM A36", string grade = "ASTM F3125 A325")
    {
        var (beam, support, h, bf, tf, tw, at) = Dimensions(model, id, supportingMember, supportedMember, SupportFace.ColumnFlange);
        var (b, s) = (beam.Id, support.Id);
        var gauge = Math.Min(0.100, bf - 0.060);
        const int along = 3;
        const double pitch = 0.070, end = 0.040;
        var length = Gap + end + (along - 1) * pitch + end;
        var flangeBolts = new BoltGroup(bolt, grade, 2, along, gauge, pitch, (bf - gauge) / 2, end, ThreadsInShearPlane: true);
        var middle = at + Gap + end + (along - 1) * pitch / 2;
        var weld = new FilletWeld(thickness > 0.0125 + 1e-9 ? 0.008 : 0.006, 2 * bf, 485e3);
        var ops = new List<ConnectionOperation>
        {
            new CutOperation(1, b, at + Gap),
            PlateOperation.Rectangle(2, length, bf, thickness, steel, new PartPlacement(b, at + length / 2, 0, h / 2, PartPlane.XY)),
            PlateOperation.Rectangle(3, length, bf, thickness, steel, new PartPlacement(b, at + length / 2, 0, -h / 2 - thickness, PartPlane.XY)),
            new BoltOperation(4, flangeBolts, new PartPlacement(b, middle, 0, h / 2, PartPlane.XY), new[] { 2, -b }),
            new BoltOperation(5, flangeBolts, new PartPlacement(b, middle, 0, -h / 2, PartPlane.XY), new[] { 3, -b }),
            new WeldOperation(6, 2, s, true, weld),
            new WeldOperation(7, 3, s, true, weld),
        };
        AddShearPlate(model, id, node, supportingMember, supportedMember, ops, at, tw, s, b, bolt, grade, steel);
        ColumnStiffeners(model, node, support, ops, ops.Count + 1, 0, h + thickness, thickness, 0, steel);
        return new GenericConnection(id, node, supportingMember, supportedMember, SupportFace.ColumnFlange, ops) { Template = nameof(MomentFlangePlates) };
    }

    /// <summary>
    /// Tês nas mesas (rígida parafusada; Revit "Moment flange T"): em cada mesa da viga um tê com a mesa parafusada no
    /// pilar (duas linhas, uma de cada lado da alma do tê, duas colunas) e a alma parafusada na mesa da viga, por fora;
    /// chapa de cisalhamento na alma da viga e enrijecedores do pilar no nível das almas dos tês.
    /// </summary>
    /// <param name="thickness">Espessura da mesa e da alma dos tês (m).</param>
    public static GenericConnection MomentFlangeTees(StructuralModel model, int id, int node, int supportingMember, int supportedMember,
        double thickness = 0.019, double bolt = 0.020, string steel = "ASTM A36", string grade = "ASTM F3125 A325")
    {
        var (beam, support, h, bf, tf, tw, at) = Dimensions(model, id, supportingMember, supportedMember, SupportFace.ColumnFlange);
        var (b, s) = (beam.Id, support.Id);
        var gauge = Math.Min(0.100, bf - 0.060);
        const int along = 2;
        const double pitch = 0.070, end = 0.040, edge = 0.045;
        var stem = Gap + end + (along - 1) * pitch + end;
        var width = Math.Max(bf, gauge + 0.080);
        var stemBolts = new BoltGroup(bolt, grade, 2, along, gauge, pitch, (bf - gauge) / 2, end, ThreadsInShearPlane: true);
        var flangeBolts = new BoltGroup(bolt, grade, 2, 2, thickness + 2 * edge, Math.Min(0.100, width - 0.070), 0.035, (width - Math.Min(0.100, width - 0.070)) / 2, ThreadsInShearPlane: true);
        var ops = new List<ConnectionOperation> { new CutOperation(1, b, at + thickness + Gap) };
        var next = 2;
        foreach (var up in new[] { 1, -1 })
        {
            var face = up * h / 2;
            var level = face + up * thickness / 2;
            var (flange, web) = (next, next + 1);
            ops.Add(PlateOperation.Rectangle(flange, width, thickness + 4 * edge, thickness, steel, new PartPlacement(b, at, 0, level, PartPlane.YZ)));
            ops.Add(PlateOperation.Rectangle(web, stem, bf, thickness, steel, new PartPlacement(b, at + thickness + stem / 2, 0, up > 0 ? face : face - thickness, PartPlane.XY)));
            ops.Add(new ContactOperation(next + 2, flange, web, ContactKind.Welded));
            // Grade girada de 90° no plano da mesa do tê: linhas na altura, colunas na largura.
            ops.Add(new BoltOperation(next + 3, flangeBolts, new PartPlacement(b, at, 0, level, PartPlane.YZ), new[] { flange, -s }));
            ops.Add(new BoltOperation(next + 4, stemBolts, new PartPlacement(b, at + thickness + Gap + end + (along - 1) * pitch / 2, 0, face, PartPlane.XY), new[] { web, -b }));
            next += 5;
        }

        AddShearPlate(model, id, node, supportingMember, supportedMember, ops, at, tw, s, b, bolt, grade, steel);
        ColumnStiffeners(model, node, support, ops, ops.Count + 1, 0, h + thickness, thickness, 0, steel);
        return new GenericConnection(id, node, supportingMember, supportedMember, SupportFace.ColumnFlange, ops) { Template = nameof(MomentFlangeTees) };
    }

    /// <summary>
    /// Assento enrijecido (articulada; Revit "Stiffened seated beam connection", Hogan e Thomas): chapa de assento
    /// horizontal sob a mesa de baixo, enrijecedor vertical sob ela no plano da alma da viga e chapa no pilar, tudo
    /// soldado, parafusado no pilar e na mesa da viga, com a cantoneira de topo de 100 × 100 × 8 mm para a estabilidade.
    /// </summary>
    /// <param name="thickness">Espessura das chapas do assento (m).</param>
    public static GenericConnection StiffenedSeat(StructuralModel model, int id, int node, int supportingMember, int supportedMember,
        double thickness = 0.0125, double bolt = 0.020, string steel = "ASTM A36", string grade = "ASTM F3125 A325")
    {
        var (beam, support, h, bf, _, _, at) = Dimensions(model, id, supportingMember, supportedMember, SupportFace.ColumnFlange);
        var (b, s) = (beam.Id, support.Id);
        var width = Math.Max(bf, 0.160);
        const double depth = 0.200, seat = 0.120;
        var gauge = Math.Min(0.100, width - 0.070);
        var flangeGauge = Math.Min(0.100, bf - 0.060);
        var bottom = -h / 2 - thickness;
        var ops = new List<ConnectionOperation>
        {
            new CutOperation(1, b, at + Gap),
            // Chapa no pilar (até a face de baixo do assento), assento e enrijecedor triangular no plano da alma.
            PlateOperation.Rectangle(2, width, depth, thickness, steel, new PartPlacement(b, at, 0, -h / 2 - depth / 2, PartPlane.YZ)),
            PlateOperation.Rectangle(3, seat - thickness, width, thickness, steel, new PartPlacement(b, at + thickness + (seat - thickness) / 2, 0, bottom, PartPlane.XY)),
            new PlateOperation(4, new (double U, double V)[] { (0, 0), (seat - thickness - 0.010, 0), (0, -(depth - thickness)) }, thickness, steel,
                new PartPlacement(b, at + thickness, thickness / 2, bottom, PartPlane.XZ)),
            // O assento fica rente à borda de cima da chapa (a viga apoia nele): só o filete de baixo existe.
            new WeldOperation(5, 3, 2, false, new FilletWeld(0.006, width, 485e3)),
            new WeldOperation(6, 4, 2, false, new FilletWeld(0.006, 2 * depth, 485e3)),
            new WeldOperation(7, 4, 3, false, new FilletWeld(0.006, 2 * (seat - thickness - 0.010), 485e3)),
            new BoltOperation(8, new BoltGroup(bolt, grade, 2, 2, 0.090, gauge, 0.035, (width - gauge) / 2, ThreadsInShearPlane: true),
                new PartPlacement(b, at, 0, -h / 2 - depth / 2, PartPlane.YZ), new[] { 2, -s }),
            new BoltOperation(9, new BoltGroup(bolt, grade, 2, 1, flangeGauge, 0, (bf - flangeGauge) / 2, 0.035, ThreadsInShearPlane: true),
                new PartPlacement(b, at + (seat + Gap) / 2, 0, -h / 2, PartPlane.XY), new[] { 3, -b }),
        };
        AddTopCleat(ops, 10, b, s, h, at, width, gauge, flangeGauge, bf, bolt, grade, steel);
        return new GenericConnection(id, node, supportingMember, supportedMember, SupportFace.ColumnFlange, ops) { Template = nameof(StiffenedSeat) };
    }

    /// <summary>
    /// Tê de assento (articulada; Revit "Column beam seat T"): a mesa do tê parafusada no pilar abaixo da viga, a alma
    /// deitada sob a mesa de baixo da viga e parafusada nela, com a cantoneira de topo de 100 × 100 × 8 mm.
    /// </summary>
    public static GenericConnection SeatTee(StructuralModel model, int id, int node, int supportingMember, int supportedMember,
        double thickness = 0.0125, double bolt = 0.020, string steel = "ASTM A36", string grade = "ASTM F3125 A325")
    {
        var (beam, support, h, bf, _, _, at) = Dimensions(model, id, supportingMember, supportedMember, SupportFace.ColumnFlange);
        var (b, s) = (beam.Id, support.Id);
        var width = Math.Max(bf, 0.160);
        const double stem = 0.110, edge = 0.045;
        var gauge = Math.Min(0.100, width - 0.070);
        var flangeGauge = Math.Min(0.100, bf - 0.060);
        var level = -h / 2 - thickness / 2;
        var ops = new List<ConnectionOperation>
        {
            new CutOperation(1, b, at + thickness + Gap),
            PlateOperation.Rectangle(2, width, thickness + 4 * edge, thickness, steel, new PartPlacement(b, at, 0, level, PartPlane.YZ)),
            PlateOperation.Rectangle(3, stem, width, thickness, steel, new PartPlacement(b, at + thickness + stem / 2, 0, -h / 2 - thickness, PartPlane.XY)),
            new ContactOperation(4, 2, 3, ContactKind.Welded),
            new BoltOperation(5, new BoltGroup(bolt, grade, 2, 2, thickness + 2 * edge, gauge, 0.035, (width - gauge) / 2, ThreadsInShearPlane: true),
                new PartPlacement(b, at, 0, level, PartPlane.YZ), new[] { 2, -s }),
            new BoltOperation(6, new BoltGroup(bolt, grade, 2, 1, flangeGauge, 0, (bf - flangeGauge) / 2, 0.035, ThreadsInShearPlane: true),
                new PartPlacement(b, at + thickness + (stem + Gap) / 2, 0, -h / 2, PartPlane.XY), new[] { 3, -b }),
        };
        AddTopCleat(ops, 7, b, s, h, at, width, gauge, flangeGauge, bf, bolt, grade, steel);
        return new GenericConnection(id, node, supportingMember, supportedMember, SupportFace.ColumnFlange, ops) { Template = nameof(SeatTee) };
    }

    /// <summary>Cantoneira de topo de 100 × 100 × 8 mm (duas chapas soldadas), parafusada no pilar e na mesa de cima.</summary>
    private static void AddTopCleat(List<ConnectionOperation> ops, int next, int b, int s, double h, double at, double width, double gauge,
        double flangeGauge, double bf, double bolt, string grade, string steel)
    {
        const double leg = 0.100, t = 0.008;
        var face = h / 2;
        ops.Add(PlateOperation.Rectangle(next, width, leg - t, t, steel, new PartPlacement(b, at, 0, face + t + (leg - t) / 2, PartPlane.YZ)));
        ops.Add(PlateOperation.Rectangle(next + 1, leg, width, t, steel, new PartPlacement(b, at + leg / 2, 0, face, PartPlane.XY)));
        ops.Add(new ContactOperation(next + 2, next, next + 1, ContactKind.Welded));
        ops.Add(new BoltOperation(next + 3, new BoltGroup(bolt, grade, 1, 2, 0, gauge, 0.035, (width - gauge) / 2, ThreadsInShearPlane: true),
            new PartPlacement(b, at, 0, face + t + (leg - t) / 2, PartPlane.YZ), new[] { next, -s }));
        ops.Add(new BoltOperation(next + 4, new BoltGroup(bolt, grade, 2, 1, flangeGauge, 0, (bf - flangeGauge) / 2, 0.035, ThreadsInShearPlane: true),
            new PartPlacement(b, at + (leg + Gap) / 2, 0, face, PartPlane.XY), new[] { next + 1, -b }));
    }

    /// <summary>Chapa de cisalhamento na alma (valores iniciais da biblioteca), soldada no pilar, para as rígidas de mesa.</summary>
    private static void AddShearPlate(StructuralModel model, int id, int node, int supportingMember, int supportedMember, List<ConnectionOperation> ops,
        double at, double tw, int s, int b, double bolt, string grade, string steel)
    {
        var p = ConnectionDefaults.ShearPlate(model, id, node, supportingMember, supportedMember);
        var bolts = p.Bolts with { Diameter = bolt, Grade = grade };
        var next = ops.Count + 1;
        var width = Gap + 0.080;
        ops.Add(PlateOperation.Rectangle(next, width, p.Plate.Height, p.Plate.Thickness, steel, new PartPlacement(b, at + width / 2, -tw / 2, 0, PartPlane.XZ)));
        ops.Add(new BoltOperation(next + 1, bolts, new PartPlacement(b, at + width - bolts.EndDistance, 0, 0, PartPlane.XZ), new[] { next, -b }));
        ops.Add(new WeldOperation(next + 2, next, s, true, p.Weld));
    }

    private static (Member Beam, Member Support, double H, double Bf, double Tf, double Tw, double At) Dimensions(StructuralModel model, int id,
        int supportingMember, int supportedMember, SupportFace face)
    {
        ArgumentNullException.ThrowIfNull(model);
        var (beam, support) = Members(model, id, supportingMember, supportedMember);
        double D(Member m, string n) => ConnectionChecks.Dimension(m, n)
            ?? throw new ArgumentException($"Ligação {id}: a barra {m.Id} precisa de perfil I de catálogo.");
        return (beam, support, D(beam, "d"), D(beam, "bf"), D(beam, "tf"), D(beam, "tw"),
            face == SupportFace.ColumnFlange ? D(support, "d") / 2 : D(support, "tw") / 2);
    }

    /// <summary>Seno do desvio entre a viga e o plano normal ao pilar até o qual a chapa estendida ainda encosta nele (1°).</summary>
    internal const double MaxSkew = 0.01746;

    /// <summary>Seno do desvio entre a viga e o plano normal ao apoio (0 no esquadro).</summary>
    internal static double Skew(Member beam, Member support) =>
        Math.Abs(Vector3.Dot(BracingTemplates.Direction(beam, beam.Start.Id), BracingTemplates.Direction(support, support.Start.Id)));

    /// <summary>
    /// Os modelos prontos clássicos que servem na face, para a janela de Ligações oferecer (nomes de tela pela chave
    /// <see cref="ClassicKind"/>). Só na mesa do pilar, menos o tê, que também vai na alma, e a rígida da alma; a viga soldada só no pilar
    /// contínuo.
    /// </summary>
    public static IReadOnlyList<ClassicOption> Options(StructuralModel model, int id, int node, int supportingMember, int supportedMember, SupportFace face)
    {
        ArgumentNullException.ThrowIfNull(model);
        var options = new List<ClassicOption>();
        if (model.Members.FirstOrDefault(m => m.Id == supportingMember) is { } column && ConnectionChecks.TubeColumn(column) is not null)
        {
            // Viga rígida no nível e no esquadro com a face: soldada na parede do tubo (as recusas estão no modelo pronto).
            Add(ClassicKind.WeldedBeam, true, true, () => WeldedBeam(model, id, node, supportingMember, supportedMember));
            return options;
        }

        // Os outros são no esquadro em planta: com a viga esconsa entrariam no apoio.
        if (model.Members.FirstOrDefault(m => m.Id == supportingMember) is { } s && model.Members.FirstOrDefault(m => m.Id == supportedMember) is { } b
            && BeamSkew.Of(model, node, s, b, face) is not null)
        {
            Add(ClassicKind.SkewedClipAngle, false, false, () => SkewedClipAngle(model, id, node, supportingMember, supportedMember, face));
            return options;
        }

        void Add(ClassicKind kind, bool rigid, bool welded, Func<GenericConnection> make)
        {
            try
            {
                options.Add(new ClassicOption(kind, rigid, welded, ConnectionTemplates.CoverColumnTop(model, make())));
            }
            catch (ArgumentException)
            {
                // Sem perfil I de catálogo ou barra fora do modelo: o tipo não entra.
            }
        }

        // Pilar que nasce em viga: chapa na mesa dela (a placa da ponta do pilar) ou solda direta; tê e assentos são de viga.
        if (model.Members.FirstOrDefault(m => m.Id == supportedMember) is { } post && Math.Abs(post.End.Z - post.Start.Z) > 0.9 * post.Length)
        {
            Add(ClassicKind.ExtendedEndPlate, true, false, () => ExtendedEndPlate(model, id, node, supportingMember, supportedMember, face));
            Add(ClassicKind.WeldedBeam, true, true, () => WeldedBeam(model, id, node, supportingMember, supportedMember));
            return options;
        }

        if (face is SupportFace.ColumnFlange or SupportFace.ColumnWeb)
        {
            Add(ClassicKind.Tee, false, false, () => Tee(model, id, node, supportingMember, supportedMember, face));
        }

        if (face == SupportFace.ColumnWeb)
        {
            Add(ClassicKind.WebContinuity, true, true, () => WebContinuity(model, id, node, supportingMember, supportedMember));
        }

        if (face != SupportFace.ColumnFlange)
        {
            return options;
        }

        var support = model.Members.FirstOrDefault(m => m.Id == supportingMember);
        Add(ClassicKind.SeatedAngle, false, false, () => SeatedAngle(model, id, node, supportingMember, supportedMember));
        Add(ClassicKind.StiffenedSeat, false, true, () => StiffenedSeat(model, id, node, supportingMember, supportedMember));
        Add(ClassicKind.SeatTee, false, false, () => SeatTee(model, id, node, supportingMember, supportedMember));
        // Viga fora do esquadro com o pilar (pórtico de galpão): a chapa estendida e o corte da viga soldada seguem o eixo da
        // viga e entrariam no pilar; fica o joelho, com a chapa na face dele.
        var square = support is null || model.Members.FirstOrDefault(m => m.Id == supportedMember) is not { } beam || Skew(beam, support) <= MaxSkew;
        if (square)
        {
            Add(ClassicKind.ExtendedEndPlate, true, false, () => ExtendedEndPlate(model, id, node, supportingMember, supportedMember, face));
        }

        if (square && support is not null && !ConnectionTemplates.ColumnTop(model, node, support))
        {
            Add(ClassicKind.WeldedBeam, true, true, () => WeldedBeam(model, id, node, supportingMember, supportedMember));
        }

        Add(ClassicKind.HaunchedKnee, true, false, () => HaunchedKnee(model, id, node, supportingMember, supportedMember));
        Add(ClassicKind.MomentFlangePlates, true, false, () => MomentFlangePlates(model, id, node, supportingMember, supportedMember));
        Add(ClassicKind.MomentFlangeTees, true, false, () => MomentFlangeTees(model, id, node, supportingMember, supportedMember));
        return options;
    }

    /// <summary>
    /// Emenda articulada de viga (Revit "Shear splice plate"): as duas vigas cortadas a meia folga do nó e duas talas na
    /// alma, uma de cada lado, parafusadas nas duas vigas com as linhas da chapa de cisalhamento (duas colunas de cada lado).
    /// Leva cortante e normal, não momento.
    /// </summary>
    /// <param name="thickness">Espessura de cada tala (m).</param>
    public static GenericConnection ShearSplice(StructuralModel model, int id, int node, int memberA, int memberB,
        double thickness = 0.008, double bolt = 0.020, string steel = "ASTM A36", string grade = "ASTM F3125 A325")
    {
        var (a, _, _, _, _, tw, _) = Dimensions(model, id, memberB, memberA, SupportFace.ColumnFlange);
        var rows = ConnectionDefaults.ShearPlate(model, id, node, memberB, memberA).Bolts;
        const double gauge = 0.070, end = 0.040;
        var bolts = rows with { Diameter = bolt, Grade = grade, Columns = 2, Gauge = gauge, EndDistance = end };
        var height = 2 * rows.EdgeDistance + (rows.Rows - 1) * rows.Pitch;
        var half = Gap / 2 + end + gauge + end;
        var center = Gap / 2 + end + gauge / 2;
        var ops = new List<ConnectionOperation>
        {
            new CutOperation(1, memberA, Gap / 2),
            new CutOperation(2, memberB, Gap / 2),
            // No plano x–z a normal é −y: a tala de +y começa em t_w/2 + t, a de −y em −t_w/2.
            PlateOperation.Rectangle(3, 2 * half, height, thickness, steel, new PartPlacement(a.Id, 0, tw / 2 + thickness, 0, PartPlane.XZ)),
            PlateOperation.Rectangle(4, 2 * half, height, thickness, steel, new PartPlacement(a.Id, 0, -tw / 2, 0, PartPlane.XZ)),
            new BoltOperation(5, bolts, new PartPlacement(a.Id, center, 0, 0, PartPlane.XZ), new[] { 3, -memberA, 4 }),
            new BoltOperation(6, bolts, new PartPlacement(a.Id, -center, 0, 0, PartPlane.XZ), new[] { 3, -memberB, 4 }),
        };
        return new GenericConnection(id, node, memberA, memberB, SupportFace.ColumnFlange, ops) { Template = nameof(ShearSplice) };
    }

    /// <summary>
    /// Emenda por chapas de topo (Revit "Front plate splice"; SCI P398, apêndice D): cada viga termina numa chapa
    /// perpendicular a ela, soldada pelas mesas e pela alma, e as duas chapas se parafusam com a furação da chapa de
    /// extremidade (duas colunas, as linhas na altura da alma). Serve também para tesoura ou viga inclinada alinhada.
    /// </summary>
    /// <param name="thickness">Espessura de cada chapa (m).</param>
    public static GenericConnection EndPlateSplice(StructuralModel model, int id, int node, int memberA, int memberB,
        double thickness = 0.019, double bolt = 0.020, string steel = "ASTM A36", string grade = "ASTM F3125 A325")
    {
        var (a, _, h, bf, tf, _, _) = Dimensions(model, id, memberB, memberA, SupportFace.ColumnFlange);
        var bolts = ConnectionDefaults.EndPlate(model, id, node, memberB, memberA).Bolts with { Diameter = bolt, Grade = grade };
        var width = Math.Max(bf + 0.020, 0.180);
        var weld = new FilletWeld(thickness > 0.0125 + 1e-9 ? 0.008 : 0.006, 2 * bf, 485e3);
        var ops = new List<ConnectionOperation>
        {
            new CutOperation(1, memberA, thickness),
            new CutOperation(2, memberB, thickness),
            // Na barra A, x cresce para dentro dela: a chapa de A em [0, t], a de B em [−t, 0].
            PlateOperation.Rectangle(3, width, h, thickness, steel, new PartPlacement(a.Id, 0, 0, 0, PartPlane.YZ)),
            PlateOperation.Rectangle(4, width, h, thickness, steel, new PartPlacement(a.Id, -thickness, 0, 0, PartPlane.YZ)),
            new BoltOperation(5, bolts, new PartPlacement(a.Id, 0, 0, 0, PartPlane.YZ), new[] { 3, 4 }),
            new WeldOperation(6, 3, memberA, true, weld),
            new WeldOperation(7, 3, memberA, true, weld with { Length = 2 * (h - 2 * tf) }),
            new WeldOperation(8, 4, memberB, true, weld),
            new WeldOperation(9, 4, memberB, true, weld with { Length = 2 * (h - 2 * tf) }),
        };
        return new GenericConnection(id, node, memberA, memberB, SupportFace.ColumnFlange, ops) { Template = nameof(EndPlateSplice) };
    }

    /// <summary>
    /// Placa de base com travessas (Revit "Base plate with traverse, welded/bolted"): a base da biblioteca e duas chapas
    /// verticais por fora das mesas do pilar, na largura toda da placa, soldadas na placa e soldadas (ou parafusadas,
    /// duas linhas de dois) nas mesas. As travessas enrijecem a placa e afastam o braço da compressão.
    /// </summary>
    /// <param name="height">Altura das travessas (m).</param>
    /// <param name="thickness">Espessura das travessas (m).</param>
    /// <param name="bolted">Travessas parafusadas nas mesas, no lugar da solda.</param>
    public static GenericConnection BaseWithTraverses(StructuralModel model, ColumnBaseConnection c, double height = 0.200, double thickness = 0.016,
        bool bolted = false, double bolt = 0.020, string grade = "ASTM F3125 A325")
    {
        var g = ConnectionTemplates.ToGeneric(model, c);
        var column = model.Members.First(m => m.Id == c.Column);
        var (d, bf) = (Dim(column, "d"), Dim(column, "bf"));
        var width = (0.5 * c.Anchors - 1) * c.A2 + 2 * c.A1;
        var ops = g.Operations.ToList();
        var next = ops.Max(o => o.Id) + 1;
        // Perfil em pé: as mesas têm a normal no z local; no plano x–y a chapa cresce em +z.
        foreach (var up in new[] { 1, -1 })
        {
            var plate = next;
            ops.Add(PlateOperation.Rectangle(plate, height, width, thickness, c.PlateSteel,
                new PartPlacement(c.Column, height / 2, 0, up > 0 ? d / 2 : -d / 2 - thickness, PartPlane.XY)));
            ops.Add(new WeldOperation(next + 1, plate, 1, false, new FilletWeld(c.WeldLeg, 2 * width, 485e3)));
            ops.Add(bolted
                ? new BoltOperation(next + 2, new BoltGroup(bolt, grade, 2, 2, Math.Min(0.100, bf - 0.060), height / 2, 0.035, height / 4, ThreadsInShearPlane: true),
                    new PartPlacement(c.Column, height / 2, 0, up * d / 2, PartPlane.XY), new[] { plate, -c.Column })
                : new WeldOperation(next + 2, plate, c.Column, true, new FilletWeld(c.WeldLeg, 2 * height, 485e3)));
            next += 3;
        }

        return new GenericConnection(g.Id, g.Node, 0, c.Column, g.Face, ops) { Template = nameof(BaseWithTraverses) };
    }

    /// <summary>
    /// Placa de base de canto (Revit "Corner base plate"): a mesma placa e os mesmos chumbadores, deslocados para o pilar
    /// ficar num canto da placa (encostado em duas divisas), a <paramref name="margin"/> das bordas.
    /// </summary>
    /// <param name="signY">Lado do canto na largura da mesa (+1 ou −1).</param>
    /// <param name="signZ">Lado do canto na altura do perfil (+1 ou −1).</param>
    public static GenericConnection CornerBase(StructuralModel model, ColumnBaseConnection c, int signY = 1, int signZ = 1, double margin = 0.020)
    {
        var g = ConnectionTemplates.ToGeneric(model, c);
        var column = model.Members.First(m => m.Id == c.Column);
        var (d, bf) = (Dim(column, "d"), Dim(column, "bf"));
        var (lx, ly) = (d + 4 * c.A1, (0.5 * c.Anchors - 1) * c.A2 + 2 * c.A1);
        // A placa anda até o pilar ficar a margin da borda nos dois sentidos.
        var (dy, dz) = (-Math.Sign(signY) * Math.Max(ly / 2 - bf / 2 - margin, 0), -Math.Sign(signZ) * Math.Max(lx / 2 - d / 2 - margin, 0));
        PartPlacement Move(PartPlacement p) => p with { Y = p.Y + dy, Z = p.Z + dz };
        var ops = g.Operations.Select(o => o switch
        {
            PlateOperation p when p.Id == 1 => p with { At = Move(p.At) },
            AnchorOperation a => a with { At = Move(a.At) },
            _ => o,
        }).ToList();
        return new GenericConnection(g.Id, g.Node, 0, c.Column, g.Face, ops) { Template = nameof(CornerBase) };
    }

    /// <summary>
    /// Placa de base recortada (Revit "Base plate cut"): a placa da biblioteca com os quatro cantos chanfrados a 45°
    /// (sobra o octógono), sem mudar chumbadores nem soldas.
    /// </summary>
    /// <param name="chamfer">Cateto do chanfro (m).</param>
    public static GenericConnection CutBase(StructuralModel model, ColumnBaseConnection c, double chamfer = 0.040)
    {
        var g = ConnectionTemplates.ToGeneric(model, c);
        var ops = g.Operations.Select(o => o is PlateOperation { Id: 1 } p ? p with
        {
            Outline = Chamfered(p.Width, p.Height, chamfer),
            Shape = PlateShape.Polygon,
        } : o).ToList();
        return new GenericConnection(g.Id, g.Node, 0, c.Column, g.Face, ops) { Template = nameof(CutBase) };
    }

    private static IReadOnlyList<(double U, double V)> Chamfered(double w, double h, double k)
    {
        var (a, b) = (w / 2, h / 2);
        return [(-a + k, -b), (a - k, -b), (a, -b + k), (a, b - k), (a - k, b), (-a + k, b), (-a, b - k), (-a, -b + k)];
    }

    private static double Dim(Member m, string n) => ConnectionChecks.Dimension(m, n)
        ?? throw new ArgumentException($"A barra {m.Id} precisa de perfil I de catálogo.");

    /// <summary>
    /// Joelho de pórtico com mísula e chapa de extremidade (Revit "Knee of frame with plate haunch and end plate"; SCI
    /// P398, seção 2 e apêndice C): a viga (reta ou inclinada) termina numa chapa no plano da mesa do pilar e ganha por
    /// baixo uma mísula de chapas (alma triangular e mesa inclinada) com altura igual à da viga e comprimento 2·h. A chapa
    /// vai do topo da viga ao pé da mísula, com duas colunas de parafusos em linhas a até 120 mm. Enrijecedores do pilar
    /// na altura da mesa de cima da viga e da mesa da mísula; no topo do pilar, o pilar sobe até a borda da chapa e fecha
    /// com chapa de topo.
    /// </summary>
    /// <param name="thickness">Espessura da chapa de extremidade (m).</param>
    /// <param name="face">Mesa do pilar ou alma (Revit "Knee of frame at web with plate haunch and end plate"); na alma a
    /// chapa cabe entre as mesas do pilar.</param>
    public static GenericConnection HaunchedKnee(StructuralModel model, int id, int node, int supportingMember, int supportedMember,
        double thickness = 0.025, double bolt = 0.024, string steel = "ASTM A36", string grade = "ASTM F3125 A325", SupportFace face = SupportFace.ColumnFlange)
    {
        var (beam, support, h, bf, tf, tw, at) = Dimensions(model, id, supportingMember, supportedMember, face);
        var (b, s) = (beam.Id, support.Id);
        var column = ConnectionGeometry.Frame(model, node, new PartPlacement(s, 0, 0, 0, PartPlane.XY));
        var lying = support.Section.AxisOnLocalY == SectionAxis.Y;
        // Mesa: normal no z local do pilar em pé; alma: no y local.
        var normal = face == SupportFace.ColumnWeb ? (lying ? column.N : column.V) : (lying ? column.V * -1 : column.N);
        double? room = face == SupportFace.ColumnWeb ? Dim(support, "d") - 2 * Dim(support, "tf") - 0.010 : null;
        var ops = new List<ConnectionOperation>();
        var plate = Haunched(model, node, beam, normal, at, thickness, h, 2 * h, steel, ops, room);
        ops.AddRange(Rows(ops.Max(o => o.Id) + 1, plate, tf, bolt, grade, bf, new[] { plate.Id, -s }));

        // Pilar: posição ao longo dele, do nó (ou da ponta prolongada no topo), dos pontos da chapa.
        double Along(Vector3 p) => Vector3.Dot(p, column.U);
        var top = Along(plate.Top);
        var columnTop = ConnectionTemplates.ColumnTop(model, node, support);
        var extend = columnTop ? Math.Max(-top, 0) : 0; // a ponta do pilar na borda de cima da chapa
        var next = ops.Max(o => o.Id) + 1;
        if (columnTop && extend > 0)
        {
            ops.Add(new ExtendOperation(next++, s, extend));
            ops.Add(new StiffenerOperation(next++, s, thickness / 2, thickness, 0, steel, PartSide.Front, true));
        }

        foreach (var p in new[] { plate.TopFlange, plate.HaunchFlange })
        {
            var position = extend + Along(p);
            if ((position > thickness || (!columnTop && position < -thickness)) && Math.Abs(position - thickness / 2) > thickness)
            {
                ops.Add(new StiffenerOperation(next++, s, position, Math.Max(tf, 0.008), 0.015, steel, PartSide.Front, true));
            }
        }

        return new GenericConnection(id, node, supportingMember, supportedMember, face, ops) { Template = nameof(HaunchedKnee) };
    }

    /// <summary>
    /// Duas vigas que se encontram em ângulo (Revit "Front plate splice" fora do alinhamento e "Cranked beam to beam"):
    /// o plano da junta é o bissetor. Parafusada: cada viga termina numa chapa encostada no plano, parafusadas entre si.
    /// Soldada: uma chapa só, centrada no plano, com as duas vigas cortadas por ela e soldadas nela.
    /// </summary>
    public static GenericConnection MitredJoint(StructuralModel model, int id, int node, int memberA, int memberB, bool welded = false,
        double thickness = 0.019, double bolt = 0.020, string steel = "ASTM A36", string grade = "ASTM F3125 A325")
    {
        var (a, _, _, bf, tf, _, _) = Dimensions(model, id, memberB, memberA, SupportFace.ColumnFlange);
        var b = model.Members.First(m => m.Id == memberB);
        Vector3 Into(Member m) => ConnectionGeometry.Frame(model, node, new PartPlacement(m.Id, 0, 0, 0, PartPlane.YZ)).N;
        var normal = Into(a) - Into(b);
        if (normal.Length < 0.05)
        {
            throw new ArgumentException($"Ligação {id}: as barras {memberA} e {memberB} voltam uma sobre a outra.");
        }

        normal = normal.Normalized();
        var ops = new List<ConnectionOperation>();
        if (welded)
        {
            var plate = Haunched(model, node, a, normal, -thickness / 2, thickness, 0, 0, steel, ops);
            var next = ops.Max(o => o.Id) + 1;
            var hb = Dim(b, "d");
            var weld = new FilletWeld(thickness > 0.0125 + 1e-9 ? 0.008 : 0.006, 2 * Dim(b, "bf"), 485e3);
            ops.Add(new CutOperation(next, b.Id, 0) { Part = plate.Id });
            ops.Add(new WeldOperation(next + 1, plate.Id, b.Id, true, weld));
            ops.Add(new WeldOperation(next + 2, plate.Id, b.Id, true, weld with { Length = 2 * (hb - 2 * Dim(b, "tf")) }));
        }
        else
        {
            var plateA = Haunched(model, node, a, normal, 0, thickness, 0, 0, steel, ops);
            var plateB = Haunched(model, node, b, normal * -1, 0, thickness, 0, 0, steel, ops);
            ops.AddRange(Rows(ops.Max(o => o.Id) + 1, plateA, tf, bolt, grade, bf, new[] { plateA.Id, plateB.Id }));
        }

        return new GenericConnection(id, node, memberA, memberB, SupportFace.ColumnFlange, ops) { Template = nameof(MitredJoint) };
    }

    /// <summary>
    /// Duas vigas dos dois lados da alma de outra viga (Revit "Double side end plate"; SCI P358, seção 5): cada uma termina
    /// numa chapa de extremidade (a do modelo pronto da viga A) encostada na alma, e os mesmos parafusos atravessam as duas
    /// chapas e a alma. A viga B vai em <see cref="GenericConnection.OtherMembers"/> (formato 31).
    /// </summary>
    public static GenericConnection DoubleSidedEndPlate(StructuralModel model, int id, int node, int supportingMember, int memberA, int memberB)
    {
        var p = Design.ConnectionDefaults.EndPlate(model, id, node, supportingMember, memberA, SupportFace.ColumnWeb);
        var support = model.Members.First(m => m.Id == supportingMember);
        var face = Dim(support, "tw") / 2;
        var t = p.Plate.Thickness;
        var ops = new List<ConnectionOperation>();
        foreach (var (b, plate) in new[] { (memberA, 2), (memberB, 7) })
        {
            ops.Add(new CutOperation(plate - 1, b, face + t));
            ops.Add(PlateOperation.Rectangle(plate, p.Plate.Width, p.Plate.Height, t, p.Plate.Steel, new PartPlacement(b, face, 0, 0, PartPlane.YZ)));
            ops.Add(new WeldOperation(plate + 1, plate, b, true, p.FlangeWeld));
            ops.Add(new WeldOperation(plate + 2, plate, b, true, p.WebWeld));
        }

        ops.Add(new BoltOperation(10, p.Bolts, new PartPlacement(memberA, face, 0, 0, PartPlane.YZ), new[] { 2, -supportingMember, 7 }));
        return new GenericConnection(id, node, supportingMember, memberA, SupportFace.ColumnWeb, ops, new[] { memberB }) { Template = nameof(DoubleSidedEndPlate) };
    }

    /// <summary>
    /// Duas vigas dos dois lados da alma de outra viga com cantoneiras duplas (Revit "Double side clip angle"; SCI P358,
    /// seção 6): as cantoneiras de cada viga são as do modelo pronto dela, e cada grupo de parafusos da alma atravessa a
    /// aba da viga A, a alma e a aba da viga B que fica em frente. A viga B vai em <see cref="GenericConnection.OtherMembers"/>.
    /// </summary>
    public static GenericConnection DoubleSidedClipAngles(StructuralModel model, int id, int node, int supportingMember, int memberA, int memberB)
    {
        GenericConnection Side(int b) => ConnectionTemplates.ToGeneric(model,
            Design.ConnectionDefaults.DoubleAngle(model, id, node, supportingMember, b, SupportFace.ColumnWeb));
        var a = Side(memberA).Operations.ToList();
        const int shift = 20;
        int Shift(int part) => part > 0 ? part + shift : part;
        var b = Side(memberB).Operations.Select(o => o switch
        {
            CutOperation x => (ConnectionOperation)(x with { Id = x.Id + shift }),
            PlateOperation x => x with { Id = x.Id + shift },
            BoltOperation x => x with { Id = x.Id + shift, Parts = x.Parts.Select(Shift).ToList() },
            ContactOperation x => x with { Id = x.Id + shift, PartA = Shift(x.PartA), PartB = Shift(x.PartB) },
            _ => throw new InvalidOperationException($"Operação {o.GetType().Name} fora do modelo pronto das cantoneiras."),
        }).ToList();

        // Os grupos da alma da viga B somem: cada um vai para o grupo da viga A mais perto, com a aba dele.
        Vector3 Center(BoltOperation x) => ConnectionGeometry.Frame(model, node, x.At).Origin;
        bool OnWeb(BoltOperation x) => x.Parts.Contains(-supportingMember);
        var bWeb = b.OfType<BoltOperation>().Where(OnWeb).ToList();
        var ops = a.Select(o => o is BoltOperation x && OnWeb(x)
            ? x with { Parts = x.Parts.Append(bWeb.MinBy(y => (Center(y) - Center(x)).Length)!.Parts[0]).ToList() }
            : o).Concat(b.Where(o => o is not BoltOperation x || !OnWeb(x)))
            .OrderBy(o => o is BoltOperation or ContactOperation) // depois de todas as peças
            .ToList();
        return new GenericConnection(id, node, supportingMember, memberA, SupportFace.ColumnWeb, ops, new[] { memberB }) { Template = nameof(DoubleSidedClipAngles) };
    }

    /// <summary>
    /// Chapa passante (Revit "Through plate"): duas vigas dos dois lados da alma de outra viga, articuladas por uma chapa de
    /// cisalhamento que atravessa a alma da principal (num rasgo) e fica soldada nela, parafusada na alma das duas vigas.
    /// A chapa vai em duas metades que começam nas faces da alma, cada uma soldada nela (malhas separadas, presas à alma
    /// pela borda); com a alma no meio, são a chapa única do detalhe. A viga B vai em <see cref="GenericConnection.OtherMembers"/>.
    /// </summary>
    public static GenericConnection ThroughPlate(StructuralModel model, int id, int node, int supportingMember, int memberA, int memberB,
        double bolt = 0.020, string steel = "ASTM A36", string grade = "ASTM F3125 A325") =>
        Through(model, id, node, supportingMember, memberA, memberB, false, 0.016, bolt, steel, grade);

    /// <summary>
    /// Ligação rígida viga–viga (Revit "Moment connection beam to beam"): a chapa passante na alma e, nas mesas, chapas que
    /// atravessam a alma da principal e ligam as mesas das duas vigas (por cima da mesa de cima e por baixo da de baixo,
    /// duas linhas de três parafusos em cada viga), como em <see cref="MomentFlangePlates"/>. A viga B precisa caber entre
    /// as mesas da principal com as chapas. A mesa rente à da principal (até 2 mm), como na viga com o topo no nível dela, é
    /// recortada, e a chapa desse lado vai inteiriça por fora, de uma viga à outra, encostada na mesa da principal.
    /// </summary>
    /// <param name="thickness">Espessura das chapas das mesas (m).</param>
    public static GenericConnection MomentBeamToBeam(StructuralModel model, int id, int node, int supportingMember, int memberA, int memberB,
        double thickness = 0.016, double bolt = 0.020, string steel = "ASTM A36", string grade = "ASTM F3125 A325") =>
        Through(model, id, node, supportingMember, memberA, memberB, true, thickness, bolt, steel, grade);

    private static GenericConnection Through(StructuralModel model, int id, int node, int supportingMember, int memberA, int memberB, bool moment,
        double thickness, double bolt, string steel, string grade)
    {
        var (beam, girder, h, bf, tf, tw, at) = Dimensions(model, id, supportingMember, memberA, SupportFace.ColumnWeb);
        if (Dim(model.Members.First(m => m.Id == memberB), "d") is var hb && Math.Abs(hb - h) > 1e-6)
        {
            throw new ArgumentException($"Ligação {id}: as vigas {memberA} e {memberB} precisam ter a mesma altura.");
        }

        // Centro das vigas acima do da principal (topo no nível, pela disposição da seção), e, em cada mesa, quanto falta para a face de fora dela.
        var (rise, hg, tfg) = (BeamNotch.Level(beam, node) - BeamNotch.Level(girder, node), Dim(girder, "d"), Dim(girder, "tf"));
        double Short(bool top) => hg / 2 - h / 2 - (top ? rise : -rise);
        bool Over(bool top) => moment && Math.Abs(Short(top)) <= 0.002;
        if (new[] { true, false }.Any(top => !Over(top) && Short(top) < tfg + (moment ? thickness : 0)))
        {
            throw new ArgumentException($"Ligação {id}: a viga {memberA} não cabe entre as mesas da viga {supportingMember}.");
        }

        var shear = ConnectionDefaults.ShearPlate(model, id, node, supportingMember, memberA, SupportFace.ColumnWeb);
        var webBolts = shear.Bolts with { Diameter = bolt, Grade = grade };
        // Mesa rente à da principal: recortada como na articulada (BeamNotch), e recomeça 10 mm depois da mesa dela.
        double Notch(bool top) => Math.Max(tfg - Short(top), tf) + 0.010;
        var start = Dim(girder, "bf") / 2 + 0.010;
        if (new[] { true, false }.Any(top => Over(top) && shear.Plate.Height / 2 > h / 2 - Notch(top)))
        {
            throw new ArgumentException($"Ligação {id}: a chapa da alma não cabe entre os recortes das mesas da viga {memberA}.");
        }

        // y local de cada viga: as duas metades da chapa da alma ficam do mesmo lado no espaço.
        Vector3 Y(int m) => ConnectionGeometry.Frame(model, node, new PartPlacement(m, 0, 0, 0, PartPlane.XY)).V;
        var same = Vector3.Dot(Y(memberA), Y(memberB)) > 0;
        var gauge = Math.Min(0.100, bf - 2 * Nbr8800Connections.MinEdgeDistance(bolt));
        const int along = 3;
        const double pitch = 0.070, end = 0.040;
        var flangeBolts = new BoltGroup(bolt, grade, 2, along, gauge, pitch, (bf - gauge) / 2, end, ThreadsInShearPlane: true);
        var weld = new FilletWeld(thickness > 0.0125 + 1e-9 ? 0.008 : 0.006, 2 * bf, 485e3);
        var ops = new List<ConnectionOperation>();
        var plates = new List<int>();
        var bolts = new List<ConnectionOperation>();
        foreach (var b in new[] { memberA, memberB })
        {
            var next = ops.Count + 1;
            ops.Add(new CutOperation(next++, b, at + Gap));
            var length = Gap + 0.080;
            var y = b == memberA || same ? -tw / 2 : tw / 2 + shear.Plate.Thickness;
            var web = next++;
            ops.Add(PlateOperation.Rectangle(web, length, shear.Plate.Height, shear.Plate.Thickness, steel, new PartPlacement(b, at + length / 2, y, 0, PartPlane.XZ)));
            ops.Add(new WeldOperation(next++, web, supportingMember, true, shear.Weld));
            bolts.Add(new BoltOperation(-1, webBolts, new PartPlacement(b, at + length - webBolts.EndDistance, 0, 0, PartPlane.XZ), new[] { web, -b }));
            foreach (var top in new[] { true, false }.Where(Over))
            {
                ops.Add(new CopeOperation(next++, b, start - at - Gap, Notch(top), top));
            }

            if (moment)
            {
                var flange = Gap + 2 * end + (along - 1) * pitch;
                foreach (var z in new[] { true, false }.Where(top => !Over(top)).Select(top => top ? h / 2 : -h / 2 - thickness))
                {
                    var plate = next++;
                    ops.Add(PlateOperation.Rectangle(plate, flange, bf, thickness, steel, new PartPlacement(b, at + flange / 2, 0, z, PartPlane.XY)));
                    ops.Add(new WeldOperation(next++, plate, supportingMember, true, weld));
                    bolts.Add(new BoltOperation(-1, flangeBolts, new PartPlacement(b, at + Gap + end + (along - 1) * pitch / 2, 0, z < 0 ? -h / 2 : h / 2, PartPlane.XY),
                        new[] { plate, -b }));
                }
            }
        }

        // Por fora da mesa da principal: uma chapa só, de uma viga à outra.
        var reach = start + 2 * end + (along - 1) * pitch;
        foreach (var top in new[] { true, false }.Where(Over))
        {
            var plate = ops.Count + 1;
            var z = h / 2 + Math.Max(Short(top), 0);
            ops.Add(PlateOperation.Rectangle(plate, 2 * reach, bf, thickness, steel, new PartPlacement(memberA, 0, 0, top ? z : -z - thickness, PartPlane.XY)));
            foreach (var b in new[] { memberA, memberB })
            {
                bolts.Add(new BoltOperation(-1, flangeBolts, new PartPlacement(b, start + end + (along - 1) * pitch / 2, 0, top ? h / 2 : -h / 2, PartPlane.XY), new[] { plate, -b }));
            }
        }

        // Rasgos na alma da principal por onde as chapas passam (formato 32), com 2 mm de folga em volta; u ao longo da
        // principal a partir do nó, v na altura. shortcut: o rasgo é só dado (relatório, IFC); a vista e a malha da alma não o
        // recortam, porque as metades da chapa param nas faces da alma.
        var girderAxis = ConnectionGeometry.Frame(model, node, new PartPlacement(supportingMember, 0, 0, 0, PartPlane.XY)).U;
        double U(double y) => Vector3.Dot(Y(memberA) * y, girderAxis);
        const double clear = 0.002;
        ops.Add(new HoleOperation(ops.Count + 1, -supportingMember, U(-tw / 2 - shear.Plate.Thickness / 2), rise, 0)
            { Width = shear.Plate.Thickness + 2 * clear, Height = shear.Plate.Height + 2 * clear });
        if (moment)
        {
            foreach (var z in new[] { true, false }.Where(top => !Over(top)).Select(top => rise + (top ? 1 : -1) * (h / 2 + thickness / 2)))
            {
                ops.Add(new HoleOperation(ops.Count + 1, -supportingMember, 0, z, 0) { Width = bf + 2 * clear, Height = thickness + 2 * clear });
            }
        }

        // Parafusos depois de todas as peças, numerados em seguida.
        ops.AddRange(bolts.Cast<BoltOperation>().Select((x, i) => x with { Id = ops.Count + i + 1 }));
        return new GenericConnection(id, node, supportingMember, memberA, SupportFace.ColumnWeb, ops, new[] { memberB }) { Template = moment ? nameof(MomentBeamToBeam) : nameof(ThroughPlate) };
    }

    /// <summary>Degraus da cantoneira dobrada: espessura e diâmetro (m).</summary>
    internal static readonly (double Thickness, double Diameter)[] SkewedRungs = [(0.008, 0.016), (0.0095, 0.016), (0.0095, 0.020), (0.0125, 0.020), (0.016, 0.022)];

    /// <summary>
    /// Cantoneira dobrada para viga oblíqua em planta (Revit "Clip angle - skewed"; AISC Manual, parte 10, cantoneiras
    /// dobradas): uma aba encostada na alma da viga e a outra na alma (ou mesa) do apoio, unidas no canto com o ângulo da
    /// obliquidade, do lado obtuso. Uma coluna de parafusos em cada aba, na altura da cantoneira dupla dos valores
    /// iniciais. A viga é cortada reto, afastada do apoio o bastante para a quina da mesa não encostar nele.
    /// </summary>
    public static GenericConnection SkewedClipAngle(StructuralModel model, int id, int node, int supportingMember, int supportedMember,
        SupportFace face = SupportFace.ColumnWeb, double thickness = 0.008, double leg = 0.090, string steel = "ASTM A36", double diameter = 0.016)
    {
        var (beam, support, h, bf, tf, tw, at) = Dimensions(model, id, supportingMember, supportedMember, face);
        var (b, s) = (beam.Id, support.Id);
        var bolts = ConnectionDefaults.DoubleAngle(model, id, node, s, b, face).BeamBolts with { Diameter = diameter };
        var height = (bolts.Rows - 1) * bolts.Pitch + 2 * bolts.EndDistance;
        var bf0 = ConnectionGeometry.Frame(model, node, new PartPlacement(b, 0, 0, 0, PartPlane.XY));
        var sf = ConnectionGeometry.Frame(model, node, new PartPlacement(s, 0, 0, 0, PartPlane.XY));
        // Normal da face de apoio (y local na alma do perfil em pé, z local na mesa), apontando para a viga.
        var lying = support.Section.AxisOnLocalY == SectionAxis.Y;
        var web = face != SupportFace.ColumnFlange;
        var n = web == !lying ? sf.V : sf.N;
        var sideN = Vector3.Dot(n, bf0.U) >= 0 ? 1 : -1;
        n *= sideN;
        // A horizontal no plano da face: o eixo da viga principal, ou a largura da face do pilar.
        var column = Math.Abs(sf.U.Z) > 0.5;
        var g = column ? Vector3.Cross(sf.U, n) : sf.U;
        var cos = Vector3.Dot(bf0.U, n);
        if (cos < Math.Cos(60 * Math.PI / 180))
        {
            throw new ArgumentException($"Ligação {id}: a viga {b} chega com obliquidade de mais de 60° na face do apoio.");
        }

        // Lado obtuso: a aba no apoio sai para o lado em que a viga se afasta do apoio.
        var sigma = Vector3.Dot(bf0.V, g) * Vector3.Dot(bf0.U, g) > 0 ? -1 : 1;
        var y = bf0.V * sigma;
        // Canto: face de fora da aba no apoio com a face de dentro da aba na viga (na alma da viga).
        var alpha = at + thickness;
        var beta = (tw / 2 - alpha * Vector3.Dot(n, y)) / Vector3.Dot(g, y);
        var corner = n * alpha + g * beta;
        var xc = Vector3.Dot(corner, bf0.U);
        var cut = BeamSkew.Of(model, node, support, beam, column ? face : SupportFace.GirderWeb) is { } skew ? at / cos + skew.Gap
            : (at + Gap + bf / 2 * Math.Abs(Vector3.Dot(bf0.V, n))) / cos;
        var onBeam = Math.Max(leg, cut - xc + 2 * bolts.EndDistance);
        var e = Math.Sign(Vector3.Dot(y, g));
        // Aba no apoio no plano x–z do perfil em pé (normal −y local): do lado +y a placa fica em at + t, crescendo para at.
        var supportY = Vector3.Dot(n, sf.V) > 0 ? at + thickness : -at;
        var beamY = sigma > 0 ? tw / 2 + thickness : -tw / 2;
        var ops = new List<ConnectionOperation>
        {
            new CutOperation(1, b, cut),
            PlateOperation.Rectangle(2, onBeam, height, thickness, steel, new PartPlacement(b, xc + onBeam / 2, beamY, 0, PartPlane.XZ)),
            PlateOperation.Rectangle(3, column ? height : leg, column ? leg : height, thickness, steel, OnSupport(leg / 2)),
            new ContactOperation(4, 2, 3, ContactKind.Welded),
            new BoltOperation(5, bolts, new PartPlacement(b, xc + onBeam - bolts.EndDistance, 0, 0, PartPlane.XZ), new[] { 2, -b }),
        };
        ops.Add(new BoltOperation(6, bolts, OnSupport(leg - bolts.EndDistance) with { Rotation = column ? Math.PI / 2 : 0 }, new[] { 3, -s }));
        return ConnectionTemplates.CoverColumnTop(model, new GenericConnection(id, node, s, b, face, ops) { Template = nameof(SkewedClipAngle) });

        // Ponto da aba do apoio a uma distância do canto, no plano da face em que ela encosta.
        PartPlacement OnSupport(double distance)
        {
            var p = g * (beta + e * distance);
            var x = Vector3.Dot(p, sf.U);
            return web == !lying ? new PartPlacement(s, x, supportY, Vector3.Dot(p, sf.N), PartPlane.XZ)
                : new PartPlacement(s, x, Vector3.Dot(p, sf.V), Vector3.Dot(n, sf.N) > 0 ? at : -at - thickness, PartPlane.XY);
        }
    }

    /// <summary>
    /// Banzo de escada na alma de viga (Revit "Stair end plate with cope"): o banzo inclinado termina numa chapa de
    /// extremidade encostada na alma da viga, centrada onde o eixo dele a fura, com a altura do banzo cortado na vertical
    /// (h/cos φ); o banzo é cortado pela chapa e recortado onde passaria pelas mesas da viga (até 10 mm além da ponta da
    /// mesa e 10 mm abaixo dela). Chapa e parafusos dos valores iniciais da chapa de extremidade.
    /// </summary>
    public static GenericConnection StairEndPlate(StructuralModel model, int id, int node, int supportingMember, int supportedMember)
    {
        var (beam, girder, h, _, _, _, at) = Dimensions(model, id, supportingMember, supportedMember, SupportFace.ColumnWeb);
        var (b, s) = (beam.Id, girder.Id);
        if (girder.Section.AxisOnLocalY == SectionAxis.Y)
        {
            throw new ArgumentException($"Ligação {id}: a viga {s} precisa estar em pé.");
        }

        var p = ConnectionDefaults.EndPlate(model, id, node, s, b);
        var gf = ConnectionGeometry.Frame(model, node, new PartPlacement(s, 0, 0, 0, PartPlane.XY));
        var bf0 = ConnectionGeometry.Frame(model, node, new PartPlacement(b, 0, 0, 0, PartPlane.XY));
        var (axis, zs) = (bf0.U, bf0.N);
        var n = Vector3.Dot(axis, gf.V) >= 0 ? gf.V : gf.V * -1;
        var cos = Vector3.Dot(axis, n);
        var vertical = Math.Abs(Vector3.Dot(zs, gf.N));
        if (cos < 0.1 || vertical < 0.3)
        {
            throw new ArgumentException($"Ligação {id}: o banzo {b} chega quase paralelo à alma ou inclinado demais.");
        }

        var t = p.Plate.Thickness;
        var hit = axis * (at / cos);
        var (x, z) = (Vector3.Dot(hit, gf.U), Vector3.Dot(hit, gf.N));
        // Plano x–z da viga (normal −y local): do lado +y a chapa fica em at + t, crescendo para at.
        var y = Vector3.Dot(n, gf.V) > 0 ? at + t : -at;
        var height = p.Plate.Height / vertical;
        var ops = new List<ConnectionOperation>
        {
            PlateOperation.Rectangle(1, p.Plate.Width, height, t, p.Plate.Steel, new PartPlacement(s, x, y, z, PartPlane.XZ)),
            new CutOperation(2, b, 0) { Part = 1 },
            new BoltOperation(3, p.Bolts with { Pitch = p.Bolts.Pitch / vertical }, new PartPlacement(s, x, y, z, PartPlane.XZ), new[] { 1, -s }),
            new WeldOperation(4, 1, b, true, p.FlangeWeld),
            new WeldOperation(5, 1, b, true, p.WebWeld),
        };

        StairCopes(ops, id, beam, girder, axis, zs, n, gf.N, (at + t) / cos);
        return new GenericConnection(id, node, s, b, SupportFace.ColumnWeb, ops) { Template = nameof(StairEndPlate) };
    }

    /// <summary>
    /// Recortes do banzo de escada: cada face (±h/2 no z local), entre a ponta (<paramref name="tip"/>, medida no eixo) e o
    /// ponto 10 mm além da ponta da mesa da viga, contra a face de dentro da mesa do mesmo lado (10 mm de folga).
    /// </summary>
    private static void StairCopes(List<ConnectionOperation> ops, int id, Member beam, Member girder, Vector3 axis, Vector3 zs, Vector3 n, Vector3 up0, double tip)
    {
        var (b, s, h) = (beam.Id, girder.Id, Dim(beam, "d"));
        var cos = Vector3.Dot(axis, n);
        var vertical = Math.Abs(Vector3.Dot(zs, up0));
        var (gd, gbf, gtf) = (Dim(girder, "d"), Dim(girder, "bf"), Dim(girder, "tf"));
        var limit = gd / 2 - gtf - 0.010;
        foreach (var side in new[] { 1, -1 })
        {
            var face = zs * (side * h / 2);
            var end = (gbf / 2 + 0.010 - Vector3.Dot(face, n)) / cos;
            if (end <= tip)
            {
                continue;
            }

            double Z(double along) => Vector3.Dot(axis * along + face, up0);
            var up = Math.Sign(Vector3.Dot(zs, up0) * side);
            var excess = Math.Max(up * Z(tip), up * Z(end)) - limit;
            if (excess <= 0)
            {
                continue;
            }

            var depth = excess / vertical;
            if (depth >= h - 2 * Dim(beam, "tf"))
            {
                throw new ArgumentException($"Ligação {id}: o banzo {b} passaria por inteiro pela mesa da viga {s}.");
            }

            ops.Add(new CopeOperation(ops.Count + 1, b, end - tip, depth, side > 0));
        }
    }

    /// <summary>
    /// Banzo de escada na alma de viga por cantoneira (Revit "Stair angle at the top"): o banzo é cortado reto, afastado
    /// da alma o bastante para a quina não encostar nela, e uma cantoneira liga as almas: a aba na viga é retangular, a aba
    /// no banzo é um paralelogramo no plano da alma dele, com os lados verticais e a altura acompanhando a inclinação.
    /// Uma coluna de parafusos em cada aba, dos valores iniciais da cantoneira dupla; recortes nas mesas como na chapa.
    /// </summary>
    public static GenericConnection StairClipAngle(StructuralModel model, int id, int node, int supportingMember, int supportedMember,
        double thickness = 0.008, double leg = 0.090, string steel = "ASTM A36")
    {
        var (beam, girder, h, _, tf, tw, at) = Dimensions(model, id, supportingMember, supportedMember, SupportFace.ColumnWeb);
        var (b, s) = (beam.Id, girder.Id);
        if (girder.Section.AxisOnLocalY == SectionAxis.Y)
        {
            throw new ArgumentException($"Ligação {id}: a viga {s} precisa estar em pé.");
        }

        var bolts = ConnectionDefaults.DoubleAngle(model, id, node, s, b, SupportFace.ColumnWeb).BeamBolts;
        var height = (bolts.Rows - 1) * bolts.Pitch + 2 * bolts.EndDistance;
        var gf = ConnectionGeometry.Frame(model, node, new PartPlacement(s, 0, 0, 0, PartPlane.XY));
        var bf0 = ConnectionGeometry.Frame(model, node, new PartPlacement(b, 0, 0, 0, PartPlane.XY));
        var (axis, zs) = (bf0.U, bf0.N);
        var sn = Vector3.Dot(axis, gf.V) >= 0 ? 1 : -1;
        var n = gf.V * sn;
        var cos = Vector3.Dot(axis, n);
        var vertical = Math.Abs(Vector3.Dot(zs, gf.N));
        if (cos < 0.1 || vertical < 0.3 || Math.Abs(Vector3.Dot(bf0.V, n)) > 0.05)
        {
            throw new ArgumentException($"Ligação {id}: o banzo {b} precisa chegar à alma sem obliquidade em planta e não inclinado demais.");
        }

        // Altura do eixo do banzo a cada distância d da alma da viga (medida na normal da alma).
        var slope = Vector3.Dot(axis, gf.N) / cos;
        var (gd, gbf, gtf) = (Dim(girder, "d"), Dim(girder, "bf"), Dim(girder, "tf"));
        var cut = (at + Gap + h / 2 * Math.Abs(Vector3.Dot(zs, n))) / cos;
        var d0 = at + thickness;
        var length = Math.Max(leg, cut * cos + 2 * bolts.EndDistance - d0);
        var (d1, db) = (d0 + length, d0 + length - bolts.EndDistance);
        var reach = Math.Max(Math.Abs(slope * d0), Math.Abs(slope * Math.Min(d1, gbf / 2 + 0.010)));
        if (height > (h - 2 * tf) / vertical - 0.010 || reach + height / 2 > gd / 2 - gtf - 0.005)
        {
            throw new ArgumentException($"Ligação {id}: a cantoneira não cabe entre as mesas do banzo {b} e da viga {s}.");
        }

        // Aba no banzo no plano y–z da viga (normal x local, cresce para +x), encostada na face +x da alma do banzo.
        var outline = new[] { (d0, -1), (d1, -1), (d1, 1), (d0, 1) }
            .Select(q => (U: sn * q.Item1, V: slope * q.Item1 + q.Item2 * height / 2)).ToList();
        if (sn < 0)
        {
            outline.Reverse();
        }

        var supportY = sn > 0 ? at + thickness : -at;
        var ops = new List<ConnectionOperation>
        {
            new CutOperation(1, b, cut),
            new PlateOperation(2, outline, thickness, steel, new PartPlacement(s, tw / 2, 0, 0, PartPlane.YZ)),
            PlateOperation.Rectangle(3, leg, height, thickness, steel, new PartPlacement(s, tw / 2 + leg / 2, supportY, slope * d0, PartPlane.XZ)),
            new ContactOperation(4, 2, 3, ContactKind.Welded),
            new BoltOperation(5, bolts, new PartPlacement(s, tw / 2, sn * db, slope * db, PartPlane.YZ), new[] { 2, -b }),
            new BoltOperation(6, bolts, new PartPlacement(s, tw / 2 + leg - bolts.EndDistance, supportY, slope * d0, PartPlane.XZ), new[] { 3, -s }),
        };
        StairCopes(ops, id, beam, girder, axis, zs, n, gf.N, cut);
        return new GenericConnection(id, node, s, b, SupportFace.ColumnWeb, ops) { Template = nameof(StairClipAngle) };
    }

    /// <summary>
    /// Chapa de plataforma (Revit "Platform plate"): uma chapa ajustada entre as mesas da viga de apoio, soldada na alma e
    /// nas mesas como um enrijecedor, sai além da ponta da mesa e recebe a viga secundária parafusada na alma, cortada reta
    /// além da mesa (sem recorte). Parafusos, espessura e solda dos valores iniciais da chapa de cisalhamento.
    /// </summary>
    public static GenericConnection PlatformPlate(StructuralModel model, int id, int node, int supportingMember, int supportedMember)
    {
        var (beam, girder, h, _, tf, tw, at) = Dimensions(model, id, supportingMember, supportedMember, SupportFace.ColumnWeb);
        var (b, s) = (beam.Id, girder.Id);
        if (girder.Section.AxisOnLocalY == SectionAxis.Y)
        {
            throw new ArgumentException($"Ligação {id}: a viga {s} precisa estar em pé.");
        }

        var shear = ConnectionDefaults.ShearPlate(model, id, node, s, b, SupportFace.ColumnWeb);
        var bolts = shear.Bolts;
        var gf = ConnectionGeometry.Frame(model, node, new PartPlacement(s, 0, 0, 0, PartPlane.XY));
        var axis = ConnectionGeometry.Frame(model, node, new PartPlacement(b, 0, 0, 0, PartPlane.XY)).U;
        var sn = Vector3.Dot(axis, gf.V) >= 0 ? 1 : -1;
        if (sn * Vector3.Dot(axis, gf.V) < 0.99)
        {
            throw new ArgumentException($"Ligação {id}: a viga {b} precisa chegar reta e horizontal na alma da viga {s}.");
        }

        var (gd, gbf, gtf) = (Dim(girder, "d"), Dim(girder, "bf"), Dim(girder, "tf"));
        var clear = gd / 2 - gtf;
        var hp = Math.Max(shear.Plate.Height, (bolts.Rows - 1) * bolts.Pitch + 2 * bolts.EndDistance);
        if (hp > Math.Min(2 * clear, h - 2 * tf - 0.010))
        {
            throw new ArgumentException($"Ligação {id}: a chapa não cabe entre as mesas da viga {b}.");
        }

        var cut = gbf / 2 + Gap;
        var (tip, end) = (gbf / 2, cut + 2 * bolts.EndDistance);
        // Plano y–z da viga de apoio (normal x local, cresce para +x), encostada na face +x da alma da viga secundária.
        var outline = new[] { (at, -clear), (tip, -clear), (tip, -hp / 2), (end, -hp / 2), (end, hp / 2), (tip, hp / 2), (tip, clear), (at, clear) }
            .Select(q => (U: sn * q.Item1, V: q.Item2)).ToList();
        if (sn < 0)
        {
            outline.Reverse();
        }

        var t = shear.Plate.Thickness;
        var ops = new List<ConnectionOperation>
        {
            new CutOperation(1, b, cut),
            new PlateOperation(2, outline, t, shear.Plate.Steel, new PartPlacement(s, tw / 2, 0, 0, PartPlane.YZ)),
            new WeldOperation(3, 2, s, true, shear.Weld with { Length = 2 * clear + 2 * (tip - at) }),
            new BoltOperation(4, bolts, new PartPlacement(s, tw / 2, sn * (cut + bolts.EndDistance), 0, PartPlane.YZ), new[] { 2, -b }),
        };
        return new GenericConnection(id, node, s, b, SupportFace.ColumnWeb, ops) { Template = nameof(PlatformPlate) };
    }

    /// <summary>
    /// Cumeeira com mísulas (Revit "Apex haunch"): as duas vigas inclinadas terminam em chapas verticais encostadas no
    /// nó, cada uma com mísula de chapas por baixo (altura h/2, comprimento 1,5·h), parafusadas entre si.
    /// </summary>
    public static GenericConnection ApexHaunch(StructuralModel model, int id, int node, int memberA, int memberB,
        double thickness = 0.020, double bolt = 0.020, string steel = "ASTM A36", string grade = "ASTM F3125 A325")
    {
        var (a, _, h, bf, tf, _, _) = Dimensions(model, id, memberB, memberA, SupportFace.ColumnFlange);
        var b = model.Members.First(m => m.Id == memberB);
        // Plano vertical pelo nó, normal à direção horizontal da viga A (para dentro dela).
        var x = ConnectionGeometry.Frame(model, node, new PartPlacement(a.Id, 0, 0, 0, PartPlane.YZ)).N;
        var m = new Vector3(x.X, x.Y, 0).Normalized();
        var ops = new List<ConnectionOperation>();
        var plateA = Haunched(model, node, a, m, 0, thickness, h / 2, 1.5 * h, steel, ops);
        var plateB = Haunched(model, node, b, m * -1, 0, thickness, h / 2, 1.5 * h, steel, ops);
        ops.AddRange(Rows(ops.Max(o => o.Id) + 1, plateA, tf, bolt, grade, bf, new[] { plateA.Id, plateB.Id }));
        return new GenericConnection(id, node, memberA, memberB, SupportFace.ColumnFlange, ops) { Template = nameof(ApexHaunch) };
    }

    /// <summary>Chapa de extremidade com mísula: número, posição no plano da chapa (u na largura, v na altura) e pontos de referência (relativos ao nó).</summary>
    private sealed record HaunchPlate(int Id, PartPlacement Placement, double VTop, double VBottom, Vector3 Top, Vector3 TopFlange, Vector3 HaunchFlange,
        double VFlange = double.NaN, double Web = 0);

    /// <summary>
    /// Monta numa viga a chapa de extremidade no plano de normal <paramref name="m"/> (a face do lado do apoio a
    /// <paramref name="face"/> do nó, a chapa crescendo para a viga) e a mísula embaixo dela: corte da viga pela chapa,
    /// chapa, alma e mesa da mísula e as soldas. A chapa é posta na própria viga, no plano y–z inclinado (formato 31).
    /// </summary>
    private static HaunchPlate Haunched(StructuralModel model, int node, Member beam, Vector3 m, double face, double t, double depth, double length,
        string steel, List<ConnectionOperation> ops, double? maxWidth = null)
    {
        double D(string n) => ConnectionChecks.Dimension(beam, n) ?? throw new ArgumentException($"A barra {beam.Id} precisa de perfil I de catálogo.");
        var (h, bf, tf, tw) = (D("d"), D("bf"), D("tf"), D("tw"));
        var f = ConnectionGeometry.Frame(model, node, new PartPlacement(beam.Id, 0, 0, 0, PartPlane.XZ));
        var (X, Z) = (f.U, f.V);
        if (Vector3.Dot(m, X) < 0)
        {
            m = m * -1;
        }

        var (ca, cc) = (Vector3.Dot(m, X), Vector3.Dot(m, Z));
        if (ca < 0.1)
        {
            throw new ArgumentException($"A barra {beam.Id} fica quase paralela ao plano da chapa.");
        }

        // No plano y–z da viga, girar em torno de y por γ leva a normal de x para m (cos γ = m·x, sen γ = −m·z).
        var tilt = Math.Atan2(-cc, ca);
        var x0 = face / ca;
        var v = Z * Math.Cos(tilt) + X * Math.Sin(tilt);
        double Face(double z, double plane) => (plane - z * cc) / ca; // x do ponto da viga na altura z sobre o plano
        double V(double x, double z) => Vector3.Dot(X * (x - x0) + Z * z, v);
        var bottom = -h / 2 - depth;
        var (vTop, vBottom) = (V(Face(h / 2, face), h / 2) + 0.025, V(Face(bottom, face), bottom) - 0.025);
        var next = ops.Select(o => o.Id).DefaultIfEmpty(0).Max() + 1;
        var (plate, web, flange) = (next, next + 1, next + 2);
        var at = new PartPlacement(beam.Id, x0, 0, 0, PartPlane.YZ) { Tilt = tilt };
        var width = Math.Min(Math.Max(bf + 0.020, 0.180), maxWidth ?? double.MaxValue);
        ops.Add(new PlateOperation(plate, PlateOperation.RectangleOutline(width, vTop - vBottom).Select(q => (q.U, q.V + (vTop + vBottom) / 2)).ToList(), t, steel, at));
        ops.Add(new CutOperation(next + 3, beam.Id, 0) { Part = plate });
        // Filete e mesa da mísula sobem com a chapa: no degrau mais alto da escada a mísula e as soldas dela passavam a
        // governar (galpão com ponte rolante, 22/12), e a escada só engrossava chapa e parafuso.
        var weld = new FilletWeld(t switch { <= 0.0125 + 1e-9 => 0.006, <= 0.019 + 1e-9 => 0.008, <= 0.025 + 1e-9 => 0.010, _ => 0.012 }, 2 * bf, 485e3);
        Vector3 P(double x, double z) => X * x + Z * z;
        // Perna até o máximo da parte mais fina (NBR 8800, 6.2.6.2), sem descer da de sempre.
        FilletWeld Cap(FilletWeld x, double thinner) => x with { Leg = Math.Max(Math.Min(x.Leg, Codes.Nbr.Nbr8800Connections.MaxFilletLeg(thinner)), t > 0.0125 + 1e-9 ? 0.008 : 0.006) };
        var webLeg = Cap(weld, Math.Min(t, tw)).Leg;
        if (depth <= 0)
        {
            // Sem mísula: só a chapa soldada na viga.
            ops.Add(new WeldOperation(next + 4, plate, beam.Id, true, Cap(weld, Math.Min(t, tf))));
            ops.Add(new WeldOperation(next + 5, plate, beam.Id, true, Cap(weld, Math.Min(t, tw)) with { Length = 2 * (h - 2 * tf) }));
            return new HaunchPlate(plate, at, vTop, vBottom, X * x0 + v * vTop, P(Face(h / 2 - tf / 2, face), h / 2 - tf / 2), P(Face(-h / 2 + tf / 2, face), -h / 2 + tf / 2),
                Web: tw + 2 * webLeg);
        }

        // Mísula no plano da alma: alma triangular e mesa inclinada do pé da chapa até a mesa de baixo, a 'length' da chapa.
        var xb = Face(-h / 2, face + t);
        var cFoot = (X: Face(bottom + tf, face + t), Z: bottom + tf);
        // A mesa da mísula tem de chegar à chapa a pelo menos 60° (filete; NBR 8800 6.2.6): com a viga inclinada em relação
        // à chapa, a mísula de 2·h ficava a 57° e a solda da ponta não tinha ângulo de filete. Alonga-se de 5 em 5 cm.
        while (((xb + length - cFoot.X) * ca + (-h / 2 - cFoot.Z) * cc) / Math.Sqrt(Math.Pow(xb + length - cFoot.X, 2) + Math.Pow(-h / 2 - cFoot.Z, 2)) < Math.Cos(Math.PI / 6) - 1e-9
            && length < 4 * depth)
        {
            length += 0.050;
        }

        var (A, B, C) = ((xb, -h / 2), (xb + length, -h / 2), cFoot);
        double Up(double x) => new[] { 0.0063, 0.008, 0.0095, 0.0125, 0.016, 0.019, 0.0224, 0.025 }.FirstOrDefault(p => p >= x - 1e-9, x);
        var (tm, twh) = (Up(Math.Max(tf, t / 2)), Up(Math.Max(tw, t / 2)));
        // Perna no máximo que a borda soldada permite (NBR 8800, 6.2.6.2), em mm inteiro, sem descer da de sempre.
        FilletWeld Edge(double edge) => weld with { Leg = Math.Max(Cap(weld, edge).Leg, Math.Floor(Codes.Nbr.Nbr8800Connections.MaxFilletLeg(edge) * 1000 + 1e-6) / 1000) };
        ops.Add(new PlateOperation(web, new[] { A, C, B }, twh, steel, new PartPlacement(beam.Id, 0, twh / 2, 0, PartPlane.XZ)));
        // Mesa: no plano x–y girado de 90° (u na largura) e inclinado para seguir C–B, com a face de cima na linha C–B.
        var (dx, dz) = (B.Item1 - C.Item1, B.Item2 - C.Item2);
        var len = Math.Sqrt(dx * dx + dz * dz);
        var beta = -Math.Atan2(dz, dx);
        var n2 = (X: Math.Sin(beta), Z: Math.Cos(beta));
        ops.Add(PlateOperation.Rectangle(flange, bf, len, tm, steel,
            new PartPlacement(beam.Id, (B.Item1 + C.Item1) / 2 - n2.X * tm, 0, (B.Item2 + C.Item2) / 2 - n2.Z * tm, PartPlane.XY, Math.PI / 2) { Tilt = beta }));

        var w = next + 4;
        ops.Add(new WeldOperation(w, plate, beam.Id, true, Cap(weld, Math.Min(t, tf))));
        ops.Add(new WeldOperation(w + 1, plate, beam.Id, true, Cap(weld, Math.Min(t, tw)) with { Length = 2 * (h - 2 * tf) }));
        // A alma da mísula leva a força de tração da mesa para a chapa: perna no máximo da borda dela (galpão de 40 m, 25/12).
        ops.Add(new WeldOperation(w + 2, web, plate, false, Edge(twh) with { Length = 2 * depth }));
        // A mesa da mísula chega inclinada à chapa e à mesa da viga com a ponta cortada reta: só o filete do lado da face da
        // ponta tem ângulo de filete; do outro lado a mesa abre em cunha (na viga, a 18–26°). Conta-se uma linha, b_f.
        ops.Add(new WeldOperation(w + 3, flange, plate, false, Cap(weld, Math.Min(t, tm)) with { Length = bf }));
        // A alma da mísula é a borda nessas duas (a mesa da viga e a da mísula recebem a solda na face).
        ops.Add(new WeldOperation(w + 4, web, beam.Id, true, Cap(weld, twh) with { Length = 2 * length }));
        ops.Add(new WeldOperation(w + 5, flange, web, false, Cap(weld, twh) with { Length = 2 * len }));
        // Ponta da mesa da mísula na mesa de baixo da viga: sem ela, a força da mesa descia toda pela alma da mísula e
        // a solda 9 recebia um pico na ponta (galpões de 30 e 40 m, 22/12). A ponta concentra a força: perna no máximo que
        // a borda da mesa da mísula permite (NBR 8800, 6.2.6.2), em mm inteiro; sem isso a escada acabava nela (galpão de 40 m, 25/12).
        ops.Add(new WeldOperation(w + 6, flange, beam.Id, true, Edge(tm) with { Length = bf }));
        // A mesa de baixo da viga continua dentro da mísula: as linhas de parafusos pulam a faixa dela.
        return new HaunchPlate(plate, at, vTop, vBottom, X * x0 + v * vTop, P(Face(h / 2 - tf / 2, face), h / 2 - tf / 2), P(Face(bottom + tf / 2, face), bottom + tf / 2),
            V(Face(-h / 2 + tf / 2, face), -h / 2 + tf / 2), tw + 2 * webLeg);
    }

    /// <summary>
    /// Duas colunas de parafusos na chapa com mísula: da linha logo abaixo da mesa de cima até o pé, a até 120 mm. Com a
    /// mesa de baixo da viga dentro da mísula, dois grupos (acima e abaixo dela), cada um a 50 mm da mesa, para a arruela
    /// não bater na solda.
    /// </summary>
    private static IEnumerable<BoltOperation> Rows(int id, HaunchPlate p, double tf, double bolt, string grade, double bf, IReadOnlyList<int> parts)
    {
        // A chapa passa 25 mm das mesas de cima e de baixo (ou da mísula); as linhas ficam a 50 mm de dentro delas.
        var (first, last) = (p.VTop - 0.025 - tf - 0.050, p.VBottom + 0.025 + tf + 0.050);
        // Viga de mesa estreita: o gabarito abre até 2,7·d (NBR 8800, 6.3.9) e até a arruela passar do pé das soldas da alma.
        var gauge = Math.Min(0.140, Math.Max(bf - 0.050, Math.Ceiling(Math.Max(2.7 * bolt, p.Web + EndPlateMomentDesign.Washer(bolt)) / 0.005 - 1e-9) * 0.005));
        BoltOperation Group(int at, double top, double bottom, int minimum)
        {
            // Até 120 mm entre linhas e pelo menos 3·d (NBR 8800, 6.3.9 pede 2,7·d).
            var rows = Math.Min(Math.Max(minimum, (int)Math.Ceiling((top - bottom) / 0.120 - 1e-9) + 1), (int)Math.Floor((top - bottom) / (3 * bolt) + 1e-9) + 1);
            var pitch = rows > 1 ? (top - bottom) / (rows - 1) : 0.090;
            // O grupo fica centrado na origem do plano: anda em v (na barra, v = z·cos γ + x·sen γ) até o meio das linhas.
            var dv = (top + bottom) / 2;
            var place = p.Placement with { X = p.Placement.X + dv * Math.Sin(p.Placement.Tilt), Z = p.Placement.Z + dv * Math.Cos(p.Placement.Tilt) };
            return new BoltOperation(at, new BoltGroup(bolt, grade, rows, 2, pitch, gauge, 0.050, 0.040, ThreadsInShearPlane: true), place, parts);
        }

        var (above, below) = (p.VFlange + tf / 2 + 0.050, p.VFlange - tf / 2 - 0.050);
        if (double.IsNaN(p.VFlange) || above > first || below < last)
        {
            yield return Group(id, first, last, 3);
            yield break;
        }

        yield return Group(id, first, above, 2);
        yield return Group(id + 1, below, last, 1);
    }

    private static (Member Beam, Member Support) Members(StructuralModel model, int id, int supportingMember, int supportedMember) =>
        (model.Members.FirstOrDefault(m => m.Id == supportedMember) ?? throw new ArgumentException($"Ligação {id}: barra {supportedMember} fora do modelo."),
         model.Members.FirstOrDefault(m => m.Id == supportingMember) ?? throw new ArgumentException($"Ligação {id}: barra {supportingMember} fora do modelo."));

    /// <summary>
    /// Enrijecedores do pilar no nível das mesas da viga, com a posição medida da ponta do pilar (o nó, ou a ponta
    /// prolongada em <paramref name="extend"/> no topo) ao longo dele; do outro lado do nó, na continuação, a posição fica
    /// negativa (formato 30). Os que cairiam na chapa da ponta ficam de fora.
    /// </summary>
    private static void ColumnStiffeners(StructuralModel model, int node, Member support, List<ConnectionOperation> ops, int next, double extend,
        double h, double tf, double clear, string steel)
    {
        var columnTop = ConnectionTemplates.ColumnTop(model, node, support);
        var far = support.Start.Id == node ? support.End : support.Start;
        var here = model.Nodes.First(n => n.Id == node);
        var down = far.Z < here.Z ? 1 : -1; // a barra de apoio desce do nó: a posição cresce para baixo
        foreach (var level in new[] { h / 2 - tf / 2, -h / 2 + tf / 2 })
        {
            var position = extend - down * level;
            if (position > clear + 1e-9 || (!columnTop && position < -clear - 1e-9))
            {
                ops.Add(new StiffenerOperation(next++, support.Id, position, Math.Max(tf, 0.008), 0.015, steel, PartSide.Front, true));
            }
        }
    }
}

/// <summary>Modelos prontos clássicos montados como genérica (ADR 0164).</summary>
public enum ClassicKind
{
    /// <summary>Chapa de extremidade estendida.</summary>
    ExtendedEndPlate,

    /// <summary>Viga soldada direto no pilar.</summary>
    WeldedBeam,

    /// <summary>Chapas nas mesas.</summary>
    MomentFlangePlates,

    /// <summary>Tês nas mesas.</summary>
    MomentFlangeTees,

    /// <summary>Cantoneira de assento com cantoneira de topo.</summary>
    SeatedAngle,

    /// <summary>Assento enrijecido.</summary>
    StiffenedSeat,

    /// <summary>Tê de assento.</summary>
    SeatTee,

    /// <summary>Tê parafusado na alma da viga.</summary>
    Tee,

    /// <summary>Joelho de pórtico com mísula e chapa de extremidade.</summary>
    HaunchedKnee,

    /// <summary>Viga rígida na alma do pilar, pelas chapas de continuidade.</summary>
    WebContinuity,

    /// <summary>Cantoneira dobrada no ângulo da viga esconsa.</summary>
    SkewedClipAngle,
}

/// <summary>Um modelo pronto clássico para a ligação.</summary>
/// <param name="Kind">Tipo (chave dos textos de tela).</param>
/// <param name="Rigid">Rígida (transmite momento).</param>
/// <param name="Welded">Tem solda na obra entre as peças principais (a escolha "solda" do usuário).</param>
/// <param name="Connection">A ligação com os valores iniciais.</param>
public sealed record ClassicOption(ClassicKind Kind, bool Rigid, bool Welded, GenericConnection Connection);
