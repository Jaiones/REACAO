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

        if (face == SupportFace.GirderWeb && this is EndPlateConnection)
        {
            throw new ArgumentException($"Ligação {id}: chapa de extremidade só em pilar.");
        }

        (Id, Node, SupportingMember, SupportedMember, Face) = (id, node, supportingMember, supportedMember, face);
    }

    /// <summary>Número da ligação.</summary>
    public int Id { get; }

    /// <summary>Nó onde fica.</summary>
    public int Node { get; }

    /// <summary>Barra que apoia.</summary>
    public int SupportingMember { get; }

    /// <summary>Barra apoiada.</summary>
    public int SupportedMember { get; }

    /// <summary>Face do apoio.</summary>
    public SupportFace Face { get; }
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
