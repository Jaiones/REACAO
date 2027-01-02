using Reacao.Connections.Design;
using Reacao.Core.Model;

namespace Reacao.Connections.Model;

/// <summary>
/// A ligação do Reação como ligação padrão do Revit (biblioteca de ligações de aço que vem do Advance Steel), para o
/// add-in criar a ligação de forma nativa. Sem API do Revit: o add-in traduz as chaves neutras para os parâmetros dele.
/// </summary>
/// <param name="Connection">Número da ligação no Reação.</param>
/// <param name="Node">Nó da ligação (distingue duas ligações iguais nas mesmas barras).</param>
/// <param name="RevitType">Nome da ligação padrão do Revit, em inglês; nulo quando não há correspondente.</param>
/// <param name="Members">Barras do Reação na ordem do Revit: a principal (apoio) primeiro, depois as secundárias. Sem a fundação (0).</param>
/// <param name="Values">Medidas em unidades SI (m), com chaves neutras: plate.*, bolt.*, weld.*, anchor.*.</param>
/// <param name="Texts">Textos: bolt.grade, plate.steel.</param>
/// <param name="Missing">Por que não há correspondente; nulo quando há.</param>
public sealed record RevitConnectionSpec(int Connection, int Node, string? RevitType, IReadOnlyList<int> Members,
    IReadOnlyDictionary<string, double> Values, IReadOnlyDictionary<string, string> Texts, string? Missing);

/// <summary>
/// Tabela das ligações do Reação para as ligações padrão do Revit (lista em ligacoes/ligacoes-padrao-revit.md no projeto).
/// Os nomes são os do catálogo em inglês do Revit 2026, e <see cref="Guids"/> tem o identificador de cada um.
/// </summary>
public static partial class RevitConnections
{
    // Conferido no Revit 2026 em 26/12, com as peças de cada arranjo.
    private const string TopSplice = "o tipo do Revit (Shear splice plate) só monta com a viga chegando em T numa outra; na emenda de topo ele sai sem chapa nem parafuso";

    /// <summary>
    /// Modelo do Reação (nome da ligação clássica ou <see cref="GenericConnection.Template"/>) → tipo do Revit, ou o motivo
    /// de não haver correspondente. Quando a escolha depende da ligação (número de diagonais, apoio), vale o primeiro tipo
    /// e <see cref="Map"/> escolhe.
    /// </summary>
    public static IReadOnlyList<(string Reacao, string? Revit, string? Missing)> Table { get; } = new (string, string?, string?)[]
    {
        (nameof(ShearPlateConnection), "Shear plate", null),
        (nameof(DoubleAngleConnection), "Clip angle", null),
        (nameof(EndPlateConnection), "Single side end plate", null),
        (nameof(ColumnBaseConnection), "Base plate", null),
        (nameof(SpliceConnection), "Splice joint", null),
        (nameof(BracingTemplates.Brace), "Gusset plate at one diagonal", null),
        (nameof(BracingTemplates.Gusset), "Gusset plate for 2 diagonals", null),
        (nameof(BracingTemplates.AngleCleat), "Tube angle bracing", null),
        (nameof(BracingTemplates.TensionBolt), "Flat bracing with tension bolt", null),
        (nameof(BracingTemplates.IStub), "I bracing splice full gusset simple", null),
        (nameof(BracingTemplates.Crossing), "Four diagonals - middle gusset plate", null),
        (nameof(BracingTemplates.Direct), null, "o tipo do Revit (Direct bolt) sai sem parafuso ou com ele fora da diagonal em todos os arranjos testados; as barras vão, o parafuso não"),
        (nameof(BracingTemplates.TubeSplice), "Tube end to end", null),
        (nameof(BracingTemplates.BoxSplice), "Tube end to end", null),
        (nameof(BracingTemplates.TubeBase), "Tube base plate", null),
        (nameof(BracingTemplates.AngleBase), "Base plate", null),
        (nameof(BracingTemplates.RailPost), "Railing post connection", null),
        (nameof(BracingTemplates.ChannelJoint), null, "nó de treliça soldado, e o Revit não tem ligação padrão dele; as barras e as chapas que prolongam a aba do banzo vão, a solda não"),
        (nameof(BracingTemplates.ChannelEnd), null, "banzo U soldado direto no pilar, sem chapa nem parafuso, e o Revit não tem ligação padrão dele; as barras vão"),
        (nameof(PurlinTemplates.Cleat), "Single purlin plate", null),
        (nameof(PurlinTemplates.Lap), "Lap purlin plate", null),
        (nameof(PurlinTemplates.FlangePurlin), null, "o Revit não tem ligação padrão de terça em perfil I parafusada pela mesa; as barras vão, os parafusos não"),
        (nameof(PurlinTemplates.FlangeSeat), null, "o Revit não tem ligação padrão de terça em perfil I no assento em tê sobre tubo; as barras vão, as chapas e os parafusos não"),
        (nameof(PurlinTemplates.FlangeInfill), null, "o Revit não tem ligação padrão de longarina em perfil I na chapa entre as mesas do pilar; as barras vão, as chapas e os parafusos não"),
        (nameof(PurlinTemplates.Splice), null, TopSplice),
        (nameof(PurlinTemplates.SagRod), null, "o Revit não tem ligação padrão de corrente de terça; a barra vai, a porca e o furo da terça não"),
        (nameof(ClassicTemplates.ExtendedEndPlate), "Single side end plate", null),
        (nameof(ClassicTemplates.WeldedBeam), "Moment connection", null),
        (nameof(ClassicTemplates.WebContinuity), null, "o Revit não tem ligação padrão de viga rígida na alma do pilar; as barras vão, as chapas de continuidade e a da alma não"),
        (nameof(ClassicTemplates.SeatedAngle), "Column beam seat angle", null),
        (nameof(ClassicTemplates.Tee), null, "o Revit não tem tê de cisalhamento na alma; só o tê de assento"),
        (nameof(ClassicTemplates.MomentFlangePlates), "Moment flange plates", null),
        (nameof(ClassicTemplates.MomentFlangeTees), "Moment flange T", null),
        (nameof(ClassicTemplates.StiffenedSeat), "Stiffened seated beam connection", null),
        (nameof(ClassicTemplates.SeatTee), "Column beam seat T", null),
        (nameof(ClassicTemplates.ShearSplice), null, TopSplice),
        (nameof(ClassicTemplates.EndPlateSplice), "Front plate splice", null),
        (nameof(ClassicTemplates.BaseWithTraverses), "Base plate with traverse, welded", null),
        (nameof(ClassicTemplates.CornerBase), "Corner base plate", null),
        (nameof(ClassicTemplates.CutBase), "Base plate cut", null),
        (nameof(ClassicTemplates.HaunchedKnee), "Knee of frame with plate haunch and end plate", null),
        (nameof(ClassicTemplates.MitredJoint), "Cranked beam to beam", null),
        (nameof(ClassicTemplates.DoubleSidedEndPlate), "Double side end plate with safety bolt", null),
        (nameof(ClassicTemplates.DoubleSidedClipAngles), "Double side clip angle", null),
        (nameof(ClassicTemplates.ThroughPlate), "Through plate", null),
        (nameof(ClassicTemplates.MomentBeamToBeam), "Moment connection beam to beam", null),
        (nameof(ClassicTemplates.ApexHaunch), "Apex haunch", null),
        (nameof(ClassicTemplates.SkewedClipAngle), "Clip angle - skewed", null),
        ("WeldedShearPlate", "Shear plate", null),
        (nameof(ClassicTemplates.StairEndPlate), "Stair end plate with cope", null),
        ("StairClipAngle", "Stair angle at the top", null),
        ("PlatformPlate", "Platform plate", null),
        ("FlatBracingTensionBolt", null, "arranjo do Revit ainda não conferido (Flat bracing with tension bolt)"),
        ("FoldedCleat", null, "arranjo do Revit ainda não conferido (Tube connection with folded cleat)"),
    };

    /// <summary>
    /// Quantas barras o tipo pede no catálogo do Revit 2026. Com outra quantidade ele cria a ligação sem chapa nem parafuso,
    /// e não avisa.
    /// </summary>
    public static int BarsOf(string revitType) => revitType switch
    {
        "Base plate" or "Tube base plate" or "Corner base plate" or "Base plate cut" or "Base plate with traverse, bolted" or "Base plate with traverse, welded" => 1,
        "Double side clip angle" or "Double side end plate with safety bolt" or "Through plate" or "Gusset plate for 2 diagonals" or "Gusset plate in center"
            or "Two purlins with bolts" or "Two purlins with welds" or "Lap purlin plate"
            or "Double purlin splice angle connection" or "Double purlin splice folded plate connection" or "Double purlin splice tee connection" or "Double tube brace gusset" => 3,
        "Gusset plate for 3 diagonals" or "Four diagonals - middle gusset plate" or "Triple tube brace gusset" => 4,
        _ => 2,
    };

    /// <summary>Barras do nó em volta dele, no plano das duas primeiras não paralelas: o Revit pede as quatro diagonais nessa ordem.</summary>
    private static List<int> Around(StructuralModel model, int node, List<int> members)
    {
        var away = members.ConvertAll(id =>
        {
            var m = model.GetMember(id);
            var (a, b) = m.Start.Id == node ? (m.Start, m.End) : (m.End, m.Start);
            return new Vector3(b.X - a.X, b.Y - a.Y, b.Z - a.Z).Normalized();
        });
        var x = away[0];
        var normal = away.Select(d => Vector3.Cross(x, d)).MaxBy(n => n.Length);
        var y = Vector3.Cross(normal.Normalized(), x);
        return members.Zip(away).OrderBy(p => Math.Atan2(Vector3.Dot(p.Second, y), Vector3.Dot(p.Second, x))).Select(p => p.First).ToList();
    }

    /// <summary>A ligação como ligação padrão do Revit: tipo, barras na ordem, medidas; ou o motivo de não haver.</summary>
    public static RevitConnectionSpec Map(StructuralModel model, SteelConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var values = new Dictionary<string, double>();
        var texts = new Dictionary<string, string>();
        var key = c is GenericConnection g ? g.Template : c.GetType().Name;
        var row = Table.FirstOrDefault(r => r.Reacao == key);
        var (type, missing) = key is null ? (null, "ligação genérica montada à mão, sem modelo pronto")
            : row.Reacao is null ? (null, $"modelo {key} sem ligação padrão do Revit na tabela")
            : (row.Revit, row.Missing);
        var members = new[] { c.SupportingMember, c.SupportedMember }.Concat((c as GenericConnection)?.OtherMembers ?? []).Where(m => m != 0).ToList();

        switch (c)
        {
            case ShearPlateConnection p:
                Plate(values, texts, p.Plate);
                Bolts(values, texts, "bolt", p.Bolts);
                values["weld.leg"] = p.Weld.Leg;
                break;
            case DoubleAngleConnection a:
                (values["angle.legOnBeam"], values["angle.legOnSupport"], values["angle.thickness"], values["angle.length"]) =
                    (a.Angles.LegOnBeam, a.Angles.LegOnSupport, a.Angles.Thickness, a.Angles.Length);
                texts["angle.steel"] = a.Angles.Steel;
                Bolts(values, texts, "bolt", a.BeamBolts);
                Bolts(values, texts, "supportBolt", a.SupportBolts);
                break;
            case EndPlateConnection e:
                Plate(values, texts, e.Plate);
                Bolts(values, texts, "bolt", e.Bolts);
                (values["weld.flangeLeg"], values["weld.webLeg"]) = (e.FlangeWeld.Leg, e.WebWeld.Leg);
                break;
            // Altura da placa ao longo da alma do pilar; os chumbadores em duas linhas, uma de cada lado do eixo dela.
            case ColumnBaseConnection b when ColumnBaseDesign.Build(model, b).Base is { } plate:
                Plate(values, texts, new ConnectionPlate(plate.PlateThickness, plate.Ly, plate.Lx, b.PlateSteel));
                (values["anchor.diameter"], values["anchor.rows"], values["anchor.columns"]) = (plate.AnchorDiameter, 2, plate.Anchors / 2);
                (values["anchor.pitch"], values["anchor.gauge"]) = (2 * plate.AnchorArm, plate.A2);
                (values["anchor.edge"], values["anchor.end"]) = (plate.A1, plate.Lx / 2 - plate.AnchorArm);
                texts["anchor.grade"] = b.AnchorSteel;
                values["weld.leg"] = b.WeldLeg;
                if (b.ShearLug is { } lug)
                    (values["lug.depth"], values["lug.width"], values["lug.thickness"], values["lug.weld"]) = (lug.Depth, lug.Width, lug.Thickness, ColumnBaseDesign.LugWeldLeg(lug, plate.PlateThickness));
                break;
            case GenericConnection gc:
                (type, missing) = Refine(model, gc, type, missing);
                Generic(values, texts, gc);
                // Quanto a chapa de topo passa da face de cima da viga: é por ela que o Revit põe a altura do conjunto.
                if (gc.Template == nameof(ClassicTemplates.ExtendedEndPlate) && gc.Operations.OfType<PlateOperation>().FirstOrDefault(o => o.Enabled) is { } end
                    && model.Members.FirstOrDefault(m => m.Id == gc.SupportedMember) is { } beam && ConnectionChecks.Dimension(beam, "d") is { } depth)
                    values["plate.above"] = end.At.Z + end.Outline.Max(q => q.V) - depth / 2;
                break;
        }

        if (type == "Four diagonals - middle gusset plate")
        {
            members = Around(model, c.Node, members);
        }

        return new RevitConnectionSpec(c.Id, c.Node, type, members, values, texts, type is null ? missing ?? "sem correspondente" : null);
    }

    /// <summary>O tipo que depende da ligação: número de diagonais, pé do pilar, apoio vertical, solda, face.</summary>
    private static (string? Type, string? Missing) Refine(StructuralModel model, GenericConnection c, string? type, string? missing)
    {
        Member? M(int id) => model.Members.FirstOrDefault(m => m.Id == id);
        bool Vertical(int id) => M(id) is { } m && Math.Abs(m.End.Z - m.Start.Z) >= 0.9 * m.Length;
        switch (c.Template)
        {
            case nameof(BracingTemplates.Brace) or nameof(BracingTemplates.Gusset):
            {
                var reads = BracingTemplates.ReadAll(model, c);
                if (reads.Any(r => r.Section.Shape == BraceShape.ISection))
                {
                    return (reads.Any(r => r.FlangeAngles is not null) ? "Bracing I splice angle single" : "Bracing I splice plates single", null);
                }

                if (reads.Any(r => r.Layout.Sandwich))
                {
                    return ("Tube connection with sandwich plates", null);
                }

                var braces = 1 + (c.OtherMembers?.Count ?? 0);
                // Tubo encaixado na cartela pelo rasgo da ponta. As variantes "& kidney hole" (furo oval) têm a mesma ordem de
                // barras nas capturas do Revit 2026 (25/12): viga e depois as diagonais.
                if (reads.Count > 0 && reads.All(r => r.Section.Tube))
                {
                    return braces switch
                    {
                        1 => ("Single tube brace gusset", null),
                        2 => ("Double tube brace gusset", null),
                        3 => ("Triple tube brace gusset", null),
                        _ => (null, $"{braces} diagonais numa cartela: o Revit vai até três"),
                    };
                }

                return braces switch
                {
                    1 => ("Gusset plate at one diagonal", null),
                    2 => ("Gusset plate for 2 diagonals", null),
                    3 => ("Gusset plate for 3 diagonals", null),
                    _ => (null, $"{braces} diagonais numa cartela: o Revit vai até três"),
                };
            }

            case nameof(BracingTemplates.Crossing):
                return 2 + (c.OtherMembers?.Count ?? 0) == 4 ? ("Four diagonals - middle gusset plate", null) : ("Gusset plate in center", null);
            // "Purlin connection" é cantoneira ou chapa dobrada, com os parafusos lado a lado: a chapa em pé soldada é "Single purlin plate" (conferido no Revit 2026 em 26/12).
            case nameof(PurlinTemplates.Cleat):
            {
                var reads = PurlinTemplates.Read(model, c);
                if (Vertical(c.SupportingMember))
                {
                    return ("Side rail connection bolts", null);
                }

                // Cantoneira ou chapa dobrada parafusada na mesa: "Single purlin ..." com uma terça, "Double purlin splice ... connection" com duas (leitura dos nomes; conferir no Revit 2026).
                if (reads.Count > 0 && reads[0].Layout.Tee)
                {
                    return (reads.Count == 2 ? "Double purlin splice tee connection" : "Single purlin tee", null);
                }

                if (reads.Count > 0 && reads[0].Layout.BoltedSeat)
                {
                    var what = reads[0].Layout.Seat == PurlinSeat.Folded ? "folded plate" : "angle";
                    return (reads.Count == 2 ? $"Double purlin splice {what} connection" : $"Single purlin {what}", null);
                }

                return reads.Count == 2 ? (reads[0].Layout.Welded ? "Two purlins with welds" : "Two purlins with bolts", null) : ("Single purlin plate", null);
            }

            // Conferido no Revit 2026 em 26/12: entre vigas a ligação nasce sem peças.
            case nameof(ClassicTemplates.ThroughPlate) when !Vertical(c.SupportingMember):
                return (null, "a chapa passante do Revit (Through plate) só monta com o apoio em pilar");
            case nameof(ClassicTemplates.SeatedAngle):
                return Vertical(c.SupportingMember) ? ("Column beam seat angle", null) : ("Seated beam connection", null);
            case nameof(ClassicTemplates.SeatTee):
                return Vertical(c.SupportingMember) ? ("Column beam seat T", null) : ("Beam seat T", null);
            case nameof(ClassicTemplates.BaseWithTraverses) when c.Operations.OfType<BoltOperation>().Any():
                return ("Base plate with traverse, bolted", null);
            case nameof(ClassicTemplates.HaunchedKnee) when c.Face == SupportFace.ColumnWeb:
                return ("Knee of frame at web with plate haunch and end plate", null);
            default:
                return (type, missing);
        }
    }

    /// <summary>Primeira chapa, primeiro grupo de parafusos (e a posição de cada grupo), primeira solda e chumbadores, mais as contagens.</summary>
    private static void Generic(Dictionary<string, double> values, Dictionary<string, string> texts, GenericConnection c)
    {
        var ops = c.Operations.Where(o => o.Enabled).ToList();
        var plates = ops.OfType<PlateOperation>().ToList();
        if (plates.Count > 0)
        {
            var p = plates[0];
            var (us, vs) = (p.Outline.Select(q => q.U).ToList(), p.Outline.Select(q => q.V).ToList());
            Plate(values, texts, new ConnectionPlate(p.Thickness, us.Max() - us.Min(), vs.Max() - vs.Min(), p.Steel));
        }

        var bolts = ops.OfType<BoltOperation>().ToList();
        if (bolts.Count > 0)
        {
            Bolts(values, texts, "bolt", bolts[0].Layout);
            for (var i = 0; i < bolts.Count; i++)
                (values[$"bolt.{i + 1}.x"], values[$"bolt.{i + 1}.z"]) = (bolts[i].At.X, bolts[i].At.Z);
        }

        if (ops.OfType<WeldOperation>().FirstOrDefault() is { } w)
        {
            values["weld.leg"] = w.Weld.Leg;
        }

        if (ops.OfType<AnchorOperation>().FirstOrDefault() is { } a)
        {
            Bolts(values, texts, "anchor", a.Layout);
            values["anchor.embedment"] = a.Embedment;
        }

        (values["count.plates"], values["count.boltGroups"], values["count.bolts"]) = (plates.Count, bolts.Count, bolts.Sum(b => b.Layout.Count));
    }

    private static void Plate(Dictionary<string, double> values, Dictionary<string, string> texts, ConnectionPlate p)
    {
        (values["plate.thickness"], values["plate.width"], values["plate.height"]) = (p.Thickness, p.Width, p.Height);
        texts["plate.steel"] = p.Steel;
    }

    private static void Bolts(Dictionary<string, double> values, Dictionary<string, string> texts, string prefix, BoltGroup g)
    {
        values[$"{prefix}.diameter"] = g.Diameter;
        values[$"{prefix}.rows"] = g.Rows;
        values[$"{prefix}.columns"] = g.Columns;
        values[$"{prefix}.pitch"] = g.Pitch;
        values[$"{prefix}.gauge"] = g.Gauge;
        values[$"{prefix}.edge"] = g.EdgeDistance;
        values[$"{prefix}.end"] = g.EndDistance;
        texts[$"{prefix}.grade"] = g.Grade;
    }
}
