namespace Reacao.Core.Model;

/// <summary>Onde a ligação se apoia.</summary>
public enum SupportFace
{
    /// <summary>Mesa do pilar.</summary>
    ColumnFlange,

    /// <summary>Alma do pilar.</summary>
    ColumnWeb,

    /// <summary>Alma de outra viga.</summary>
    GirderWeb,
}

/// <summary>
/// Chapa de ligação (m). O aço vai pelo nome do catálogo (catálogo de aços do <c>Reacao.Catalogs</c>).
/// </summary>
/// <param name="Thickness">Espessura.</param>
/// <param name="Width">Largura, na direção da viga apoiada.</param>
/// <param name="Height">Altura, na direção da alma da viga.</param>
/// <param name="Steel">Nome do aço.</param>
public sealed record ConnectionPlate(double Thickness, double Width, double Height, string Steel)
{
    internal void Validate(string what)
    {
        Positive(what, ("espessura", Thickness), ("largura", Width), ("altura", Height));
        Named(what, Steel);
    }

    internal static void Positive(string what, params (string Name, double Value)[] values)
    {
        foreach (var (name, value) in values)
        {
            if (!(value > 0) || double.IsInfinity(value))
            {
                throw new ArgumentException($"{what}: {name} precisa ser positiva e finita ({value}).");
            }
        }
    }

    internal static void Named(string what, string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException($"{what}: falta o nome do material.");
        }
    }
}

/// <summary>
/// Cantoneira de abas iguais ou desiguais (m), na altura <paramref name="Length"/>.
/// </summary>
/// <param name="LegOnBeam">Aba encostada na alma da viga apoiada.</param>
/// <param name="LegOnSupport">Aba encostada no apoio.</param>
/// <param name="Thickness">Espessura das abas.</param>
/// <param name="Length">Comprimento da cantoneira, ao longo da alma da viga.</param>
/// <param name="Steel">Nome do aço.</param>
public sealed record AngleCleat(double LegOnBeam, double LegOnSupport, double Thickness, double Length, string Steel)
{
    internal void Validate(string what)
    {
        ConnectionPlate.Positive(what, ("aba na viga", LegOnBeam), ("aba no apoio", LegOnSupport), ("espessura", Thickness), ("comprimento", Length));
        if (Thickness >= Math.Min(LegOnBeam, LegOnSupport))
        {
            throw new ArgumentException($"{what}: espessura maior que a aba.");
        }

        ConnectionPlate.Named(what, Steel);
    }
}

/// <summary>
/// Grupo retangular de parafusos (m), com furos-padrão (Tabela 14 da NBR 8800:2024).
/// </summary>
/// <param name="Diameter">d_b.</param>
/// <param name="Grade">Nome do material (<c>Reacao.Connections.Model.ConnectionMaterials.Bolt</c>).</param>
/// <param name="Rows">Linhas, ao longo da altura.</param>
/// <param name="Columns">Colunas, na direção da viga (ou, no apoio, de cada lado da alma da viga).</param>
/// <param name="Pitch">Espaçamento entre linhas.</param>
/// <param name="Gauge">Espaçamento entre colunas (ou gabarito no apoio).</param>
/// <param name="EdgeDistance">Do centro do furo extremo à borda, ao longo da altura.</param>
/// <param name="EndDistance">Do centro do furo à borda, na direção da viga.</param>
/// <param name="ThreadsInShearPlane">O plano de corte passa pela rosca.</param>
public sealed record BoltGroup(
    double Diameter,
    string Grade,
    int Rows,
    int Columns,
    double Pitch,
    double Gauge,
    double EdgeDistance,
    double EndDistance,
    bool ThreadsInShearPlane = true)
{
    /// <summary>Número de parafusos.</summary>
    public int Count => Rows * Columns;

    internal void Validate(string what)
    {
        if (Rows < 1 || Columns < 1)
        {
            throw new ArgumentException($"{what}: o grupo precisa de ao menos uma linha e uma coluna.");
        }

        ConnectionPlate.Positive(what, ("diâmetro", Diameter), ("distância à borda", EdgeDistance), ("distância à extremidade", EndDistance));
        if (Rows > 1)
        {
            ConnectionPlate.Positive(what, ("espaçamento", Pitch));
        }

        if (Columns > 1)
        {
            ConnectionPlate.Positive(what, ("gabarito", Gauge));
        }

        ConnectionPlate.Named(what, Grade);
    }
}

/// <summary>Solda de filete (m), em cada lado quando a ligação diz que é dupla.</summary>
/// <param name="Leg">Perna.</param>
/// <param name="Length">Comprimento de cada cordão.</param>
/// <param name="ElectrodeStrength">f_w do metal da solda (kN/m²), por exemplo 485 MPa no E70XX.</param>
public sealed record FilletWeld(double Leg, double Length, double ElectrodeStrength)
{
    internal void Validate(string what) =>
        ConnectionPlate.Positive(what, ("perna", Leg), ("comprimento", Length), ("f_w", ElectrodeStrength));
}

/// <summary>
/// Ligação de aço entre duas barras, no nó <see cref="Node"/> (ADR 0160; no arquivo desde o formato 18). As barras e o nó são os ids do modelo.
/// </summary>
public abstract record SteelConnection
{
    /// <summary>Cria a ligação.</summary>
    /// <param name="id">Número da ligação.</param>
    /// <param name="node">Nó onde fica.</param>
    /// <param name="supportingMember">Barra que apoia (pilar ou viga principal).</param>
    /// <param name="supportedMember">Barra apoiada (a viga).</param>
    /// <param name="face">Face do apoio.</param>
    protected SteelConnection(int id, int node, int supportingMember, int supportedMember, SupportFace face)
    {
        if (supportingMember == supportedMember)
        {
            throw new ArgumentException($"Ligação {id}: a barra apoiada e a que apoia são a mesma ({supportedMember}).");
        }

        if (supportingMember == 0 && this is not (ColumnBaseConnection or GenericConnection))
        {
            throw new ArgumentException($"Ligação {id}: falta a barra que apoia.");
        }

        if (face == SupportFace.GirderWeb && this is EndPlateConnection)
        {
            throw new ArgumentException($"Ligação {id}: chapa de extremidade só em pilar.");
        }

        (Id, Node, SupportingMember, SupportedMember, Face) = (id, node, supportingMember, supportedMember, face);
    }

    /// <summary>Número da ligação.</summary>
    public int Id { get; private init; }

    /// <summary>A mesma ligação com outro número (cópia de barras com a ligação).</summary>
    public SteelConnection WithId(int id) => this with { Id = id };

    /// <summary>Nó onde fica.</summary>
    public int Node { get; private init; }

    /// <summary>A ligação num outro nó (nós fundidos: as barras passaram para ele).</summary>
    public SteelConnection AtNode(int node) => this with { Node = node };

    /// <summary>Barra que apoia.</summary>
    public int SupportingMember { get; private init; }

    /// <summary>Barra apoiada.</summary>
    public int SupportedMember { get; private init; }

    /// <summary>Face do apoio.</summary>
    public SupportFace Face { get; }

    /// <summary>
    /// A ligação com os números das barras trocados por <paramref name="map"/> (barra dividida: a ligação passa ao trecho
    /// que chega ao nó dela). A fundação (0) fica como está.
    /// </summary>
    public virtual SteelConnection WithMembers(Func<int, int> map) =>
        this with { SupportingMember = SupportingMember == 0 ? 0 : map(SupportingMember), SupportedMember = map(SupportedMember), Generated = MapGenerated(map) };

    /// <summary>
    /// Direção e giro de cada barra da ligação quando ela foi gerada ou refeita (formato 53, ADR 0277); nula = ligação de
    /// arquivo antigo ou montada sem a marca. A verificação compara com as barras de agora (<see cref="ConnectionStamp"/>).
    /// </summary>
    public IReadOnlyList<GeneratedMember>? Generated { get; init; }

    /// <summary>A marca com os números das barras trocados por <paramref name="map"/>.</summary>
    protected IReadOnlyList<GeneratedMember>? MapGenerated(Func<int, int> map) => Generated?.Select(g => g with { Member = map(g.Member) }).ToList();
}

/// <summary>Uma barra da ligação na geração (formato 53): direção saindo do nó (unitária) e giro em torno do eixo (rad).</summary>
public sealed record GeneratedMember(int Member, double X, double Y, double Z, double Roll);

/// <summary>
/// Marca da geometria na geração e a conferência depois (pedido do coordenador, 26/12): ligação gerada guardava a
/// geometria antiga quando o usuário movia nós, e nada avisava. A conferência usa só os ângulos entre as barras da
/// ligação e o giro de cada uma, que não mudam ao mover, copiar, girar ou espelhar a estrutura inteira.
/// </summary>
public static class ConnectionStamp
{
    /// <summary>Tolerância do ângulo entre duas barras e do giro (graus).</summary>
    public const double Tolerance = 0.5;

    /// <summary>A ligação com a marca da geometria de agora.</summary>
    public static SteelConnection Stamp(StructuralModel model, SteelConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var marks = Members(c).Select(id => Current(model, c.Node, id)).OfType<GeneratedMember>().ToList();
        return marks.Count == 0 ? c : c with { Generated = marks };
    }

    /// <summary>O que mudou desde a geração, em português, ou nulo se nada mudou (ou se a ligação não tem marca).</summary>
    public static string? Changed(StructuralModel model, SteelConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        if (c.Generated is not { Count: > 0 } then)
        {
            return null;
        }

        var now = then.Select(g => (Then: g, Now: Current(model, c.Node, g.Member))).Where(x => x.Now is not null).ToList();
        static double Angle(GeneratedMember a, GeneratedMember b) =>
            Math.Acos(Math.Clamp(a.X * b.X + a.Y * b.Y + a.Z * b.Z, -1, 1)) * 180 / Math.PI;
        for (var i = 0; i < now.Count; i++)
        {
            for (var j = i + 1; j < now.Count; j++)
            {
                var (before, after) = (Angle(now[i].Then, now[j].Then), Angle(now[i].Now!, now[j].Now!));
                if (Math.Abs(before - after) > Tolerance)
                {
                    return string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                        $"o ângulo entre as barras {now[i].Then.Member} e {now[j].Then.Member} passou de {before:F1}° para {after:F1}°");
                }
            }
        }

        foreach (var (a, b) in now)
        {
            // Espelhar a estrutura pode trocar o sinal do giro: só conta a mudança que não é isso.
            double Turn(double x) => Math.Abs(Math.IEEERemainder(x, 2 * Math.PI)) * 180 / Math.PI;
            if (Math.Min(Turn(b!.Roll - a.Roll), Turn(b.Roll + a.Roll)) > Tolerance)
            {
                return string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                    $"a barra {a.Member} girou em torno do eixo ({a.Roll * 180 / Math.PI:F1}° para {b.Roll * 180 / Math.PI:F1}°)");
            }
        }

        return null;
    }

    private static IEnumerable<int> Members(SteelConnection c) => c switch
    {
        ColumnBaseConnection b => [b.Column],
        SpliceConnection s => [s.MemberA, s.MemberB],
        GenericConnection g => new[] { g.SupportingMember, g.SupportedMember }.Concat(g.OtherMembers ?? []).Where(x => x != 0).Distinct(),
        _ => [c.SupportingMember, c.SupportedMember],
    };

    private static GeneratedMember? Current(StructuralModel model, int node, int id)
    {
        if (model.Members.FirstOrDefault(m => m.Id == id) is not { } m || (m.Start.Id != node && m.End.Id != node))
        {
            return null;
        }

        var (a, b) = m.Start.Id == node ? (m.Start, m.End) : (m.End, m.Start);
        var (x, y, z) = (b.X - a.X, b.Y - a.Y, b.Z - a.Z);
        var l = Math.Sqrt(x * x + y * y + z * z);
        return l < 1e-12 ? null : new GeneratedMember(id, x / l, y / l, z / l, m.RollAngle);
    }
}

/// <summary>
/// Chapa de cisalhamento: chapa soldada no apoio (filete dos dois lados) e parafusada na alma da viga.
/// </summary>
public sealed record ShearPlateConnection : SteelConnection
{
    /// <summary>Cria a ligação.</summary>
    public ShearPlateConnection(int id, int node, int supportingMember, int supportedMember, SupportFace face, ConnectionPlate plate, BoltGroup bolts, FilletWeld weld)
        : base(id, node, supportingMember, supportedMember, face)
    {
        plate.Validate($"Ligação {id}, chapa");
        bolts.Validate($"Ligação {id}, parafusos");
        weld.Validate($"Ligação {id}, solda");
        (Plate, Bolts, Weld) = (plate, bolts, weld);
    }

    /// <summary>A chapa.</summary>
    public ConnectionPlate Plate { get; }

    /// <summary>Parafusos na alma da viga.</summary>
    public BoltGroup Bolts { get; }

    /// <summary>Solda da chapa no apoio (dois cordões).</summary>
    public FilletWeld Weld { get; }
}

/// <summary>Duas cantoneiras de alma, parafusadas na alma da viga e no apoio.</summary>
public sealed record DoubleAngleConnection : SteelConnection
{
    /// <summary>Cria a ligação.</summary>
    public DoubleAngleConnection(int id, int node, int supportingMember, int supportedMember, SupportFace face, AngleCleat angles, BoltGroup beamBolts, BoltGroup supportBolts)
        : base(id, node, supportingMember, supportedMember, face)
    {
        angles.Validate($"Ligação {id}, cantoneiras");
        beamBolts.Validate($"Ligação {id}, parafusos na viga");
        supportBolts.Validate($"Ligação {id}, parafusos no apoio");
        (Angles, BeamBolts, SupportBolts) = (angles, beamBolts, supportBolts);
    }

    /// <summary>Cada uma das duas cantoneiras.</summary>
    public AngleCleat Angles { get; }

    /// <summary>Parafusos na alma da viga (atravessam as duas cantoneiras).</summary>
    public BoltGroup BeamBolts { get; }

    /// <summary>Parafusos no apoio, em cada cantoneira.</summary>
    public BoltGroup SupportBolts { get; }
}

/// <summary>Chapa de extremidade soldada na viga (mesas e alma) e parafusada no pilar.</summary>
public sealed record EndPlateConnection : SteelConnection
{
    /// <summary>Cria a ligação.</summary>
    public EndPlateConnection(int id, int node, int supportingMember, int supportedMember, SupportFace face, ConnectionPlate plate, BoltGroup bolts, FilletWeld flangeWeld, FilletWeld webWeld)
        : base(id, node, supportingMember, supportedMember, face)
    {
        plate.Validate($"Ligação {id}, chapa");
        bolts.Validate($"Ligação {id}, parafusos");
        flangeWeld.Validate($"Ligação {id}, solda das mesas");
        webWeld.Validate($"Ligação {id}, solda da alma");
        (Plate, Bolts, FlangeWeld, WebWeld) = (plate, bolts, flangeWeld, webWeld);
    }

    /// <summary>A chapa de extremidade.</summary>
    public ConnectionPlate Plate { get; }

    /// <summary>Parafusos no pilar.</summary>
    public BoltGroup Bolts { get; }

    /// <summary>Solda de cada mesa da viga na chapa.</summary>
    public FilletWeld FlangeWeld { get; }

    /// <summary>Solda da alma da viga na chapa (dois cordões).</summary>
    public FilletWeld WebWeld { get; }
}

/// <summary>Dente de cisalhamento sob a placa de base (m).</summary>
/// <param name="Depth">Altura, para dentro do bloco.</param>
/// <param name="Width">Largura.</param>
/// <param name="Thickness">Espessura.</param>
public sealed record ShearLug(double Depth, double Width, double Thickness);

/// <summary>
/// Base de pilar de perfil I ou H com placa e chumbadores (formato 23, ADR 0247), para o cálculo da NBR 8800 (6.7) no
/// <c>Reacao.Codes</c>. Só tem uma barra: a que apoia é a fundação (<see cref="SteelConnection.SupportingMember"/> = 0) e
/// a face não se aplica.
/// </summary>
public sealed record ColumnBaseConnection : SteelConnection
{
    /// <summary>Cria a base.</summary>
    /// <param name="type">1 (chumbadores externos) ou 2 (internos).</param>
    /// <param name="anchors">n_b: 4 a 8 na tipo 1, 4 na tipo 2.</param>
    /// <param name="anchorDiameter">d_b (m).</param>
    /// <param name="a1">a_1 (m).</param>
    /// <param name="a2">a_2 (m).</param>
    /// <param name="plateThickness">t_p (m).</param>
    /// <param name="plateSteel">Nome do aço da placa no catálogo.</param>
    /// <param name="anchorSteel">Nome do aço do chumbador no catálogo.</param>
    /// <param name="fck">f_ck do bloco (kN/m²).</param>
    /// <param name="concreteAreaRatio">A_2/A_1 (1 a 4).</param>
    public ColumnBaseConnection(int id, int node, int column, int type, int anchors, double anchorDiameter, double a1, double a2,
        double plateThickness, string plateSteel, string anchorSteel, double fck, double concreteAreaRatio = 1)
        : base(id, node, 0, column, SupportFace.ColumnFlange)
    {
        var what = $"Ligação {id}, base de pilar";
        if (type is not (1 or 2))
            throw new ArgumentException($"{what}: o tipo é 1 (chumbadores externos) ou 2 (internos).");
        if (type == 1 ? anchors is < 4 or > 8 : anchors != 4)
            throw new ArgumentException($"{what}: {anchors} chumbadores; use 4 a 8 na tipo 1 e 4 na tipo 2.");
        ConnectionPlate.Positive(what, ("diâmetro do chumbador", anchorDiameter), ("a_1", a1), ("a_2", a2), ("espessura da placa", plateThickness), ("f_ck", fck));
        if (concreteAreaRatio is < 1 or > 4)
            throw new ArgumentException($"{what}: A_2/A_1 vai de 1 a 4.");
        ConnectionPlate.Named(what, plateSteel);
        ConnectionPlate.Named(what, anchorSteel);
        (Type, Anchors, AnchorDiameter, A1, A2, PlateThickness, PlateSteel, AnchorSteel, Fck, ConcreteAreaRatio) =
            (type, anchors, anchorDiameter, a1, a2, plateThickness, plateSteel, anchorSteel, fck, concreteAreaRatio);
    }

    /// <summary>Pilar apoiado na base.</summary>
    public int Column => SupportedMember;

    /// <summary>1 (chumbadores externos) ou 2 (internos).</summary>
    public int Type { get; }

    /// <summary>n_b.</summary>
    public int Anchors { get; }

    /// <summary>d_b (m).</summary>
    public double AnchorDiameter { get; }

    /// <summary>a_1 (m).</summary>
    public double A1 { get; }

    /// <summary>a_2 (m).</summary>
    public double A2 { get; }

    /// <summary>t_p (m).</summary>
    public double PlateThickness { get; }

    /// <summary>Aço da placa.</summary>
    public string PlateSteel { get; }

    /// <summary>Aço do chumbador.</summary>
    public string AnchorSteel { get; }

    /// <summary>f_ck do bloco (kN/m²).</summary>
    public double Fck { get; }

    /// <summary>A_2/A_1.</summary>
    public double ConcreteAreaRatio { get; }

    /// <summary>a, da linha de chumbadores mais externa ao eixo da placa (m); nulo = o cálculo deduz da geometria.</summary>
    public double? AnchorArm { get; init => field = value is null or > 0 ? value : throw new ArgumentException($"Ligação {Id}, base de pilar: o braço a precisa ser positivo."); }

    /// <summary>Perna do filete do pilar na placa, todo o contorno (m, formato 66).</summary>
    public double WeldLeg { get; init => field = value > 0 ? value : throw new ArgumentException($"Ligação {Id}, base de pilar: a perna da solda precisa ser positiva."); } = DefaultWeldLeg;

    /// <summary>6 mm: o filete de todas as bases até o formato 65.</summary>
    public const double DefaultWeldLeg = 0.006;

    /// <summary>Dente de cisalhamento; nulo = sem dente.</summary>
    public ShearLug? ShearLug
    {
        get;
        init
        {
            if (value is not null)
                ConnectionPlate.Positive($"Ligação {Id}, dente", ("altura", value.Depth), ("largura", value.Width), ("espessura", value.Thickness));
            field = value;
        }
    }
}

/// <summary>
/// Emenda de viga ou pilar entre duas barras alinhadas no nó (formato 23, ADR 0247): uma chapa por fora de cada mesa e
/// duas chapas na alma, uma de cada lado, todas parafusadas dos dois lados da junta. A face não se aplica.
/// </summary>
public sealed record SpliceConnection : SteelConnection
{
    /// <summary>Cria a emenda.</summary>
    public SpliceConnection(int id, int node, int memberA, int memberB, ConnectionPlate flangePlate, BoltGroup flangeBolts, ConnectionPlate webPlate, BoltGroup webBolts)
        : base(id, node, memberA, memberB, SupportFace.ColumnFlange)
    {
        flangePlate.Validate($"Ligação {id}, chapa da mesa");
        flangeBolts.Validate($"Ligação {id}, parafusos da mesa");
        webPlate.Validate($"Ligação {id}, chapa da alma");
        webBolts.Validate($"Ligação {id}, parafusos da alma");
        (FlangePlate, FlangeBolts, WebPlate, WebBolts) = (flangePlate, flangeBolts, webPlate, webBolts);
    }

    /// <summary>Uma das barras.</summary>
    public int MemberA => SupportingMember;

    /// <summary>A outra barra.</summary>
    public int MemberB => SupportedMember;

    /// <summary>Chapa de cada mesa, por fora.</summary>
    public ConnectionPlate FlangePlate { get; }

    /// <summary>Parafusos de cada mesa, de cada lado da junta.</summary>
    public BoltGroup FlangeBolts { get; }

    /// <summary>Cada uma das duas chapas da alma.</summary>
    public ConnectionPlate WebPlate { get; }

    /// <summary>Parafusos da alma, de cada lado da junta.</summary>
    public BoltGroup WebBolts { get; }
}
