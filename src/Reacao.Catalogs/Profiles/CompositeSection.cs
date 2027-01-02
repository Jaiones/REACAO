using Reacao.Catalogs.Sections;

namespace Reacao.Catalogs.Profiles;

/// <summary>
/// Disposição das peças de uma seção composta (documento "Perfis compostos e disposições" do consolidador, com as
/// disposições do CYPE 3D, do mCalc e do AISC Steel Construction Manual).
/// </summary>
public enum CompositeArrangement
{
    /// <summary>Perfil sozinho.</summary>
    Single,

    /// <summary>Duas peças em caixão: I lado a lado com as mesas encostadas, U com as abas para dentro, cantoneiras em retângulo.</summary>
    DoubleBox,

    /// <summary>Dois U costas com costas, formando um I.</summary>
    DoubleI,

    /// <summary>Dois I em cruz: o segundo girado 90°, com a alma passando pela alma do primeiro.</summary>
    DoubleCross,

    /// <summary>I com chapas laterais fechando as mesas (caixão).</summary>
    SidePlates,

    /// <summary>I com chapas de reforço sobre as mesas (platabandas).</summary>
    FlangePlates,

    /// <summary>Meio perfil: I cortado na alma, vira T.</summary>
    HalfSection,

    /// <summary>I com U sobre a mesa superior (viga de rolamento com U de capa).</summary>
    CapChannel,

    /// <summary>I com mísula: T cortado do mesmo perfil soldado sob a mesa inferior (seção num ponto da mísula).</summary>
    Haunch,

    /// <summary>Viga alveolar castelada (furos hexagonais), seção no centro do furo.</summary>
    Castellated,

    /// <summary>Viga alveolar celular (furos circulares), seção no centro do furo.</summary>
    Cellular,

    /// <summary>I com laje de concreto, seção homogeneizada em aço (momento positivo, interação completa).</summary>
    CompositeSlab,

    /// <summary>Duas cantoneiras costas com costas, formando um T.</summary>
    DoubleTee,

    /// <summary>Duas cantoneiras com as abas verticais para fora, formando um U.</summary>
    DoubleChannel,

    /// <summary>Duas cantoneiras em Z (em estrela): costas com costas, abas horizontais em sentidos opostos. "Em cruz" nos formados a frio.</summary>
    DoubleStar,

    /// <summary>Duas cantoneiras opostas pelos vértices.</summary>
    DoubleVertex,

    /// <summary>Quatro cantoneiras com os vértices no centro, em cruz.</summary>
    QuadrupleCross,

    /// <summary>Quatro cantoneiras nos cantos de um retângulo, vértices para fora.</summary>
    QuadrupleBox,

    /// <summary>Quatro cantoneiras formando um I.</summary>
    QuadrupleI,

    /// <summary>Dois T pelas mesas (mesas encostadas, almas para fora).</summary>
    DoubleTeeFlanges,

    /// <summary>Dois T pelas almas (almas uma contra a outra).</summary>
    DoubleTeeStems,

    /// <summary>Duas peças lado a lado (tubos, peças de madeira com espaçadores).</summary>
    Double,

    /// <summary>Três peças lado a lado (madeira com espaçadores).</summary>
    Triple,

    /// <summary>Quatro peças, duas a duas.</summary>
    Quadruple,

    /// <summary>Madeira: T com a alma (perfil-base) sob a mesa (segundo perfil).</summary>
    TimberTee,

    /// <summary>Madeira: I com a alma (perfil-base) e duas mesas (segundo perfil).</summary>
    TimberI,

    /// <summary>Madeira: caixão com duas almas (perfil-base) e duas mesas (segundo perfil).</summary>
    TimberBox,
}

/// <summary>Forma de ligação entre as peças.</summary>
public enum CompositeConnection
{
    /// <summary>Sem ligação (perfil simples, meio perfil, alveolar).</summary>
    None,

    /// <summary>Soldada contínua: as peças trabalham juntas na torção e no empenamento.</summary>
    Welded,

    /// <summary>Presilhas: chapas discretas ao longo da barra.</summary>
    BattenPlates,

    /// <summary>Chapas contínuas fechando o caixão.</summary>
    ContinuousPlates,

    /// <summary>União genérica: parafusos, pregos ou espaçadores, sem trabalho conjunto na torção.</summary>
    Generic,

    /// <summary>Colada (madeira): as peças trabalham juntas.</summary>
    Glued,

    /// <summary>Conectores de cisalhamento (viga mista).</summary>
    ShearConnectors,

    /// <summary>
    /// Soldada descontínua: trechos de filete com os dados do cordão (<see cref="CompositeData.WeldLength"/>,
    /// <see cref="CompositeData.WeldSpacing"/>, <see cref="CompositeData.WeldLeg"/>). Entre os trechos não há fluxo de
    /// cisalhamento contínuo, então as peças trabalham separadas na torção e no empenamento, como na união genérica.
    /// </summary>
    IntermittentWeld,
}

/// <summary>
/// Dados adicionais da disposição, em milímetros como as cotas do catálogo. Cada disposição usa só os seus
/// (<see cref="CompositeOption.Data"/>); os demais ficam em zero.
/// </summary>
public sealed record CompositeData
{
    /// <summary>Separação entre as peças (chapa de ligação, espaçador, folga entre as abas); na horizontal nas quádruplas.</summary>
    public double Separation { get; init; }

    /// <summary>Separação na vertical, nas quádruplas.</summary>
    public double SeparationY { get; init; }

    /// <summary>Largura da chapa: altura das chapas laterais, largura da chapa de cima nas mesas.</summary>
    public double PlateWidth { get; init; }

    /// <summary>Espessura da chapa: laterais, contínuas do caixão ou de cima nas mesas.</summary>
    public double PlateThickness { get; init; }

    /// <summary>Largura da chapa de baixo, nas chapas das mesas.</summary>
    public double BottomPlateWidth { get; init; }

    /// <summary>Espessura da chapa de baixo, nas chapas das mesas.</summary>
    public double BottomPlateThickness { get; init; }

    /// <summary>Altura do meio perfil, medida do topo da mesa até o corte.</summary>
    public double CutHeight { get; init; }

    /// <summary>Altura da mísula no ponto: do fundo da mesa inferior do perfil ao fundo da mesa do T.</summary>
    public double HaunchDepth { get; init; }

    /// <summary>Altura do furo (castelada) ou diâmetro do furo (celular).</summary>
    public double OpeningHeight { get; init; }

    /// <summary>Altura final da viga celular (na castelada é d + altura do furo/2).</summary>
    public double FinalDepth { get; init; }

    /// <summary>Passo das aberturas das alveolares, de centro a centro; zero = não informado (a verificação adota um).</summary>
    public double OpeningPitch { get; init; }

    /// <summary>Trecho reto (a_0) do furo hexagonal da castelada, em cima e embaixo; zero = não informado.</summary>
    public double OpeningTopLength { get; init; }

    /// <summary>Laje: largura efetiva, espessura de concreto, altura das nervuras da fôrma (zero na laje maciça) e razão modular n = Es/Ec.</summary>
    public double SlabWidth { get; init; }

    public double SlabThickness { get; init; }

    public double RibHeight { get; init; }

    public double ModularRatio { get; init; }

    /// <summary>Presilhas: largura, altura, espessura e espaçamento. Não entram nas propriedades da seção.</summary>
    public double BattenWidth { get; init; }

    public double BattenHeight { get; init; }

    public double BattenThickness { get; init; }

    public double BattenSpacing { get; init; }

    /// <summary>Solda descontínua: comprimento de cada trecho, espaçamento entre os trechos (centro a centro) e perna do filete. Não entram nas propriedades da seção.</summary>
    public double WeldLength { get; init; }

    public double WeldSpacing { get; init; }

    public double WeldLeg { get; init; }

    /// <summary>Cantoneira com a outra aba encostada (troca a aba vertical pela horizontal).</summary>
    public bool SwapLegs { get; init; }
}

/// <summary>
/// Disposição oferecida para um formato de perfil: as ligações aceitas, os dados adicionais que ela usa e se aceita
/// (ou exige) um segundo perfil.
/// </summary>
public sealed record CompositeOption(CompositeArrangement Arrangement, string Label, IReadOnlyList<CompositeConnection> Connections,
    IReadOnlyList<string> Data, SecondProfile Second = SecondProfile.None);

/// <summary>Uso do segundo perfil numa disposição.</summary>
public enum SecondProfile
{
    /// <summary>Todas as peças com o perfil-base.</summary>
    None,

    /// <summary>A segunda peça pode ser de outro perfil do mesmo formato (perfis diferentes na mesma seção).</summary>
    Optional,

    /// <summary>A disposição pede o segundo perfil (U de capa, mesas de madeira).</summary>
    Required,
}

/// <summary>
/// Seção composta: perfil-base + disposição + forma de ligação + dados adicionais (+ segundo perfil, quando as peças
/// são diferentes). A área, o centroide, as inércias, os módulos elásticos e plásticos e o contorno saem do contorno
/// montado, com as mesmas fórmulas de polígono dos perfis.
/// <para>
/// Torção e empenamento dependem da ligação. Peças soldadas, coladas ou ligadas por chapas contínuas trabalham juntas:
/// a seção vira uma seção de parede fina única pela linha média (<see cref="ThinWalledGraph"/>), com células fechadas
/// pela fórmula de Bredt de várias células, centro de cisalhamento pelo fluxo de cisalhamento e Cw pela área setorial
/// (Cw = 0 nas fechadas). Com presilhas, união genérica ou espaçadores as peças trabalham separadas na torção: J e Cw
/// somam as peças, e o centro de cisalhamento é a média das peças ponderada pelas inércias.
/// </para>
/// </summary>
public sealed class CompositeSection : ISectionShape
{
    private SectionProperties? _properties;
    private SectionProperties? _gross;

    public CompositeSection(CatalogProfile profile, CompositeArrangement arrangement, CompositeConnection connection,
        CompositeData? data = null, CatalogProfile? second = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        Profile = profile;
        Arrangement = arrangement;
        Connection = connection;
        Data = data ?? new CompositeData();
        var option = OptionsFor(profile.Shape).FirstOrDefault(o => o.Arrangement == arrangement)
            ?? throw new ArgumentException($"A disposição {arrangement} não serve para o perfil {profile.Designation}.", nameof(arrangement));
        if (!option.Connections.Contains(connection))
            throw new ArgumentException($"A ligação {ConnectionLabel(connection)} não serve para a disposição {option.Label}.", nameof(connection));
        switch (option.Second)
        {
            case SecondProfile.None when second is not null:
                throw new ArgumentException($"A disposição {option.Label} usa um único perfil.", nameof(second));
            case SecondProfile.Required when second is null:
                throw new ArgumentException($"A disposição {option.Label} pede o segundo perfil.", nameof(second));
        }
        if (second is not null && option.Second == SecondProfile.Optional && !OptionsFor(second.Shape).Any(o => o.Arrangement == arrangement))
            throw new ArgumentException($"O perfil {second.Designation} não serve para a disposição {option.Label}.", nameof(second));
        Second = second;
        Option = option;
        _ = Properties; // valida a geometria agora
    }

    public CatalogProfile Profile { get; }

    /// <summary>Segundo perfil (segunda peça, U de capa, mesas de madeira), ou nulo.</summary>
    public CatalogProfile? Second { get; }

    public CompositeArrangement Arrangement { get; }
    public CompositeConnection Connection { get; }
    public CompositeData Data { get; }
    public CompositeOption Option { get; }

    public string Name => Arrangement == CompositeArrangement.Single
        ? Profile.Designation
        : $"{Option.Label} ({ConnectionLabel(Connection)}) — {Profile.Designation}{(Second is null ? "" : " + " + Second.Designation)}";

    public SectionProperties Properties => _properties ??= Compute();

    /// <summary>
    /// Alveolares: seção cheia no montante de alma (alma inteira na altura final). Nas demais, a própria seção.
    /// <see cref="Properties"/> é a seção no centro do furo; J, Cw e centro de cisalhamento são os da seção cheia.
    /// </summary>
    public SectionProperties Gross => _gross ??= Arrangement is CompositeArrangement.Castellated or CompositeArrangement.Cellular
        ? ComputeGross()
        : Properties;

    /// <summary>Propriedades de uma peça isolada (o perfil-base), que a norma usa para a esbeltez entre presilhas.</summary>
    public SectionProperties Piece => Arrangement == CompositeArrangement.HalfSection ? Properties : Profile.Properties;

    /// <summary>
    /// Indica se as peças trabalham juntas na torção e no empenamento. Falso com presilhas, união genérica e solda
    /// descontínua: aí J e Cw somam as peças.
    /// </summary>
    public bool ActsTogether => Connection is not (CompositeConnection.BattenPlates or CompositeConnection.Generic or CompositeConnection.IntermittentWeld);

    /// <summary>Indica se a seção tem célula fechada (J de Bredt, Cw = 0).</summary>
    public bool IsClosed { get; private set; }

    /// <summary>
    /// τ máxima por unidade de torque (1/m³): t_máx/J nas paredes abertas (a da região soldada leva a soma das
    /// espessuras, como o J) e o fluxo de Bredt sobre a espessura, q/(t·T), nas células. Nula quando as peças trabalham
    /// separadas.
    /// </summary>
    public double? ShearPerTorque { get; private set; }

    /// <summary>Maior |ω_n| da área setorial normalizada (m²); zero na seção fechada, nula com as peças separadas.</summary>
    public double? WarpingOrdinate { get; private set; }

    private static readonly System.Reflection.PropertyInfo[] DataProperties = typeof(CompositeData)
        .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).Where(p => p.CanWrite).ToArray();

    /// <summary>Dados da disposição a partir do que foi gravado na seção (nomes desconhecidos ficam de fora).</summary>
    public static CompositeData DataFrom(IReadOnlyDictionary<string, double>? values)
    {
        var data = new CompositeData();
        foreach (var p in DataProperties)
            if (values is not null && values.TryGetValue(p.Name, out var v))
                p.SetValue(data, p.PropertyType == typeof(bool) ? v != 0 : v);
        return data;
    }

    /// <summary>Reabre a composta gravada na seção; nulo se ela não é composta, se um perfil não é achado ou se a geometria não fecha.</summary>
    public static CompositeSection? From(Reacao.Core.Model.CatalogReference? reference, Func<string, CatalogProfile?> find)
    {
        ArgumentNullException.ThrowIfNull(find);
        if (reference is not { Arrangement: { } a, Connection: { } c }
            || !Enum.TryParse<CompositeArrangement>(a, out var arrangement) || !Enum.TryParse<CompositeConnection>(c, out var connection)
            || find(reference.Designation) is not { } profile)
            return null;
        var second = reference.Second is { } d ? find(d) : null;
        if (reference.Second is not null && second is null)
            return null;
        try
        {
            return new CompositeSection(profile, arrangement, connection, DataFrom(reference.Data), second);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Disposições válidas para o formato de perfil, na ordem em que a tela as mostra. A primeira é sempre a simples.</summary>
    public static IReadOnlyList<CompositeOption> OptionsFor(ProfileShape shape)
    {
        const CompositeConnection W = CompositeConnection.Welded, B = CompositeConnection.BattenPlates,
            C = CompositeConnection.ContinuousPlates, G = CompositeConnection.Generic, N = CompositeConnection.None,
            L = CompositeConnection.Glued, I = CompositeConnection.IntermittentWeld;
        const SecondProfile Opt2 = SecondProfile.Optional, Req2 = SecondProfile.Required;
        string[] battens = [nameof(CompositeData.BattenWidth), nameof(CompositeData.BattenHeight), nameof(CompositeData.BattenThickness), nameof(CompositeData.BattenSpacing)];
        string[] welds = [nameof(CompositeData.WeldLength), nameof(CompositeData.WeldSpacing), nameof(CompositeData.WeldLeg)];
        string[] sep = [nameof(CompositeData.Separation)];
        string[] sep2 = [nameof(CompositeData.Separation), nameof(CompositeData.SeparationY)];
        string[] legs = [nameof(CompositeData.SwapLegs)];
        static CompositeOption O(CompositeArrangement a, string label, CompositeConnection[] c, SecondProfile second, params string[][] data) =>
            new(a, label, c, data.SelectMany(d => d).Distinct().ToArray(), second);

        var single = O(CompositeArrangement.Single, "Simples", [N], SecondProfile.None);
        return shape switch
        {
            ProfileShape.ParallelFlangeI or ProfileShape.TaperedFlangeI or ProfileShape.MonosymmetricI =>
            [
                single,
                O(CompositeArrangement.DoubleBox, "Duplo em caixão", [W, I, B, G], Opt2, sep, welds, battens),
                O(CompositeArrangement.DoubleCross, "Duplo em cruz", [W], Opt2),
                O(CompositeArrangement.SidePlates, "Com chapas laterais", [W], SecondProfile.None, [nameof(CompositeData.PlateWidth), nameof(CompositeData.PlateThickness)]),
                O(CompositeArrangement.FlangePlates, "Com chapas nas mesas", [W], SecondProfile.None,
                    [nameof(CompositeData.PlateWidth), nameof(CompositeData.PlateThickness), nameof(CompositeData.BottomPlateWidth), nameof(CompositeData.BottomPlateThickness)]),
                O(CompositeArrangement.HalfSection, "Meio perfil", [N], SecondProfile.None, [nameof(CompositeData.CutHeight)]),
                O(CompositeArrangement.CapChannel, "Com U na mesa superior", [W], Req2),
                O(CompositeArrangement.Haunch, "Com mísula", [W], SecondProfile.None, [nameof(CompositeData.HaunchDepth)]),
                O(CompositeArrangement.Castellated, "Alveolar castelada", [N], SecondProfile.None,
                    [nameof(CompositeData.OpeningHeight), nameof(CompositeData.OpeningPitch), nameof(CompositeData.OpeningTopLength)]),
                O(CompositeArrangement.Cellular, "Alveolar celular", [N], SecondProfile.None,
                    [nameof(CompositeData.OpeningHeight), nameof(CompositeData.FinalDepth), nameof(CompositeData.OpeningPitch)]),
                O(CompositeArrangement.CompositeSlab, "Com laje de concreto", [CompositeConnection.ShearConnectors], SecondProfile.None,
                    [nameof(CompositeData.SlabWidth), nameof(CompositeData.SlabThickness), nameof(CompositeData.RibHeight), nameof(CompositeData.ModularRatio)]),
            ],
            ProfileShape.TaperedFlangeChannel or ProfileShape.ColdFormedChannel or ProfileShape.ColdFormedLippedChannel =>
            [
                single,
                O(CompositeArrangement.DoubleBox, "Duplo em caixão", [W, I, B, C, G], Opt2, sep, welds, [nameof(CompositeData.PlateThickness)], battens),
                O(CompositeArrangement.DoubleI, "Duplo em I", [W, I, B, G], Opt2, sep, welds, battens),
            ],
            ProfileShape.Angle =>
            [
                single,
                O(CompositeArrangement.DoubleTee, "Dupla em T", [W, I, B, G], Opt2, sep, legs, welds, battens),
                O(CompositeArrangement.DoubleChannel, "Dupla em U", [W, I, G], Opt2, sep, legs, welds),
                O(CompositeArrangement.DoubleStar, "Dupla em Z (estrela)", [W, I, B, G], Opt2, sep, legs, welds, battens),
                O(CompositeArrangement.DoubleVertex, "Dupla pelos vértices", [W, I, B, G], Opt2, sep, legs, welds, battens),
                O(CompositeArrangement.DoubleBox, "Dupla em caixa", [W], SecondProfile.None, legs),
                O(CompositeArrangement.QuadrupleCross, "Quádrupla em cruz", [G, B], SecondProfile.None, sep2, battens),
                O(CompositeArrangement.QuadrupleBox, "Quádrupla em caixão", [G, B], SecondProfile.None, sep2, battens),
                O(CompositeArrangement.QuadrupleI, "Quádrupla em I", [G, B], SecondProfile.None, sep2, battens),
            ],
            ProfileShape.ColdFormedAngle =>
            [
                single,
                O(CompositeArrangement.DoubleTee, "Dupla em T", [W, I, G], Opt2, sep, legs, welds),
                O(CompositeArrangement.DoubleChannel, "Dupla em U", [W, I, G], Opt2, sep, legs, welds),
                O(CompositeArrangement.DoubleStar, "Dupla em cruz", [W, I, G], Opt2, sep, legs, welds),
                O(CompositeArrangement.DoubleVertex, "Dupla pelos vértices", [W, I, G], Opt2, sep, legs, welds),
                O(CompositeArrangement.DoubleBox, "Dupla em caixa", [W, I, G], SecondProfile.None, legs, welds),
            ],
            ProfileShape.ColdFormedLippedAngle =>
            [
                single,
                O(CompositeArrangement.DoubleTee, "Dupla em T", [W, I, G], Opt2, sep, legs, welds),
                O(CompositeArrangement.DoubleChannel, "Dupla em U", [W, I, G], Opt2, sep, legs, welds),
                O(CompositeArrangement.DoubleStar, "Dupla em cruz", [W, I, G], Opt2, sep, legs, welds),
            ],
            ProfileShape.Tee =>
            [
                single,
                O(CompositeArrangement.DoubleTeeFlanges, "Dupla pelas mesas", [W, I, B, G], Opt2, sep, welds, battens),
                O(CompositeArrangement.DoubleTeeStems, "Dupla pelas almas", [W, I, B, G], Opt2, sep, welds, battens),
            ],
            ProfileShape.RectangularTube or ProfileShape.CircularTube =>
            [
                single,
                O(CompositeArrangement.Double, "Duplo", [G], Opt2, sep),
                O(CompositeArrangement.Quadruple, "Quádruplo", [G], SecondProfile.None, sep2),
            ],
            ProfileShape.TimberRectangle =>
            [
                single,
                O(CompositeArrangement.Double, "Dupla (com espaçadores)", [G, L], Opt2, sep),
                O(CompositeArrangement.Triple, "Tripla (com espaçadores)", [G, L], Opt2, sep),
                O(CompositeArrangement.TimberTee, "T", [G, L], Req2),
                O(CompositeArrangement.TimberI, "I", [G, L], Req2),
                O(CompositeArrangement.TimberBox, "Caixão", [G, L], Req2),
            ],
            _ => [single],
        };
    }

    public static string ConnectionLabel(CompositeConnection c) => c switch
    {
        CompositeConnection.Welded => "soldada contínua",
        CompositeConnection.BattenPlates => "presilhas",
        CompositeConnection.ContinuousPlates => "chapas contínuas",
        CompositeConnection.Generic => "união genérica",
        CompositeConnection.Glued => "colada",
        CompositeConnection.ShearConnectors => "conectores de cisalhamento",
        CompositeConnection.IntermittentWeld => "soldada descontínua",
        _ => "sem ligação",
    };

    public override string ToString() => Name;

    // ------------------------------------------------------------------ montagem

    private sealed record Part(ISectionShape Shape, Mat Q, double X, double Y, CatalogProfile? Profile)
    {
        public IEnumerable<((double X, double Y)[] Points, bool IsHole)> Loops =>
            Shape.Properties.Contour!.Loops.Select(l => (l.Points.Select(p => Q.Apply(p.X, p.Y, X, Y)).ToArray(), l.IsHole));

        public (double X, double Y) Map(double xBox, double yBox) =>
            Q.Apply(xBox - Shape.Properties.CentroidX, yBox - Shape.Properties.CentroidY, X, Y);

        public (double X, double Y) ShearCenter
        {
            get
            {
                var p = Shape.Properties;
                return Q.Apply((p.ShearCenterX ?? p.CentroidX) - p.CentroidX, (p.ShearCenterY ?? p.CentroidY) - p.CentroidY, X, Y);
            }
        }

        /// <summary>Ix e Iy da peça nos eixos do conjunto (giro ou espelho da matriz).</summary>
        public (double Ix, double Iy) Inertia
        {
            get
            {
                var p = Shape.Properties;
                // Tensor [[∫x², ∫xy], [∫xy, ∫y²]] transformado: Q·M·Qᵀ.
                double m00 = p.Iy, m01 = p.Ixy, m11 = p.Ix;
                var iy = Q.A * Q.A * m00 + 2 * Q.A * Q.B * m01 + Q.B * Q.B * m11;
                var ix = Q.C * Q.C * m00 + 2 * Q.C * Q.D * m01 + Q.D * Q.D * m11;
                return (ix, iy);
            }
        }
    }

    private readonly record struct Mat(int A, int B, int C, int D)
    {
        public static readonly Mat Identity = new(1, 0, 0, 1), MirrorX = new(-1, 0, 0, 1), MirrorY = new(1, 0, 0, -1),
            Rot180 = new(-1, 0, 0, -1), Rot90 = new(0, -1, 1, 0), Rot270 = new(0, 1, -1, 0), Swap = new(0, 1, 1, 0);

        public (double X, double Y) Apply(double x, double y, double tx = 0, double ty = 0) => (A * x + B * y + tx, C * x + D * y + ty);

        public static Mat operator *(Mat m, Mat n) => new(m.A * n.A + m.B * n.C, m.A * n.B + m.B * n.D, m.C * n.A + m.D * n.C, m.C * n.B + m.D * n.D);
    }

    /// <summary>Envolvente da seção girada, a partir do centroide.</summary>
    private static (double X0, double X1, double Y0, double Y1) Box(ISectionShape s, Mat q)
    {
        var pts = s.Properties.Contour!.Loops.SelectMany(l => l.Points).Select(p => q.Apply(p.X, p.Y)).ToArray();
        return (pts.Min(p => p.X), pts.Max(p => p.X), pts.Min(p => p.Y), pts.Max(p => p.Y));
    }

    /// <summary>Posiciona a peça: cada borda informada vai para a coordenada dada; sem borda numa direção, fica centrada no zero.</summary>
    private static Part Place(ISectionShape s, Mat q, double? left = null, double? right = null, double? bottom = null, double? top = null)
    {
        var (x0, x1, y0, y1) = Box(s, q);
        var x = left is { } l ? l - x0 : right is { } r ? r - x1 : -(x0 + x1) / 2;
        var y = bottom is { } b ? b - y0 : top is { } t ? t - y1 : -(y0 + y1) / 2;
        return new Part(s, q, x, y, s as CatalogProfile);
    }

    private static Part Plate(double width, double height, double cx, double cy) =>
        new(new RectangleSection(width, height), Mat.Identity, cx, cy, null);

    /// <summary>Montagem: peças, laços avulsos (peças recortadas), linha média e regra de torção.</summary>
    private sealed class Assembly
    {
        public readonly List<Part> Parts = [];
        public readonly List<(double X, double Y)[]> Loops = [];
        public readonly List<((double X, double Y) A, (double X, double Y) B, double T)> Mid = [];
        public bool Together; // peças trabalham juntas (linha média única)
        public double ExtraJ; // contato face a face soldado ou J fora da linha média
        public double? J, Cw;

        public void Segment((double X, double Y) a, (double X, double Y) b, double t) => Mid.Add((a, b, t));

        public void Polyline(double t, params (double X, double Y)[] points)
        {
            for (var i = 0; i + 1 < points.Length; i++) Segment(points[i], points[i + 1], t);
        }
    }

    private SectionProperties Compute()
    {
        if (Arrangement == CompositeArrangement.Single)
            return Profile.Properties;
        var a = Assemble();

        var outline = new Outline();
        foreach (var part in a.Parts)
            foreach (var (loop, hole) in part.Loops)
                outline.Add(loop.Select(q => new Outline.Corner(q.X, q.Y)).ToArray(), hole);
        foreach (var loop in a.Loops)
            outline.Add(loop.Select(q => new Outline.Corner(q.X, q.Y)).ToArray());

        double j, cw;
        (double X, double Y) sc;
        if (a.Together)
        {
            var g = new ThinWalledGraph();
            foreach (var (p, q, t) in a.Mid) g.Add(p, q, t);
            var r = g.Solve();
            IsClosed = r.Cells > 0;
            // Aberta: J das peças (com as concordâncias do catálogo) mais o contato; fechada: Bredt da linha média.
            j = a.J ?? (IsClosed ? r.J : a.Parts.Sum(x => x.Shape.Properties.J) + a.ExtraJ);
            cw = a.Cw ?? (IsClosed ? 0 : r.Cw);
            sc = r.ShearCenter;
            ShearPerTorque = Math.Max(r.OpenThickness, r.CellShear) / j;
            WarpingOrdinate = r.WarpingOrdinate;
        }
        else
        {
            var pieces = a.Parts;
            j = a.J ?? pieces.Sum(x => x.Shape.Properties.J) + a.ExtraJ;
            cw = a.Cw ?? pieces.Sum(x => x.Shape.Properties.Cw ?? 0);
            // Peças independentes: cada uma leva a parcela da força proporcional à sua inércia.
            var w = pieces.Select(x => (x.ShearCenter, x.Inertia)).ToList();
            sc = (w.Sum(x => x.Inertia.Ix * x.ShearCenter.X) / w.Sum(x => x.Inertia.Ix),
                  w.Sum(x => x.Inertia.Iy * x.ShearCenter.Y) / w.Sum(x => x.Inertia.Iy));
        }
        return outline.Build(j, cw, sc);
    }

    private Assembly Assemble()
    {
        Require(Data.Separation >= 0 && Data.SeparationY >= 0, "A separação não pode ser negativa.");
        var s = Profile;
        var s2 = Second ?? Profile;
        double g = Data.Separation * 1e-3, gy = Data.SeparationY * 1e-3;
        var legs = Data.SwapLegs ? Mat.Swap : Mat.Identity;
        var together = Connection is CompositeConnection.Welded or CompositeConnection.Glued or CompositeConnection.ContinuousPlates
            or CompositeConnection.ShearConnectors;
        var a = new Assembly { Together = together };
        if (Connection == CompositeConnection.IntermittentWeld)
        {
            var length = Positive(nameof(CompositeData.WeldLength), Data.WeldLength);
            Require(Positive(nameof(CompositeData.WeldSpacing), Data.WeldSpacing) >= length,
                "O espaçamento dos trechos de solda (centro a centro) não pode ser menor que o comprimento do trecho.");
            Positive(nameof(CompositeData.WeldLeg), Data.WeldLeg);
        }

        switch (Arrangement)
        {
            // ---------------- I e H
            case CompositeArrangement.DoubleBox when IsI(s):
            {
                Require(!together && Connection != CompositeConnection.IntermittentWeld || g == 0, "Caixão soldado pede as mesas encostadas (separação zero).");
                Require(!together || SameHeight(s, s2), "Os dois perfis precisam ter a mesma altura para fechar o caixão.");
                var p1 = Add(a, Place(s, Mat.Identity, right: -g / 2));
                var p2 = Add(a, Place(s2, Mat.Identity, left: g / 2));
                if (together) CloseBetween(a, p1, p2, 0); // mesas com as pontas encostadas
                break;
            }
            case CompositeArrangement.DoubleCross:
            {
                var p1 = Add(a, Place(s, Mat.Identity));
                var turned = Place(s2, Mat.Rot90);
                var (d1, bf1, tw1, tf1) = IDims(s);
                var (d2, bf2, tw2, tf2) = IDims(s2);
                Require(bf1 <= d2 - 2 * tf2 && bf2 <= d1 - 2 * tf1, "O perfil girado não cabe entre as mesas do outro (mesa larga demais para a cruz).");
                // A alma do girado é cortada onde cruza a alma do primeiro; cada metade vira um T.
                foreach (var (loop, _) in turned.Loops)
                {
                    a.Loops.Add(Clip(loop, (x, _) => x - tw1 / 2));
                    a.Loops.Add(Clip(loop, (x, _) => -x - tw1 / 2));
                }
                AddMid(a, turned);
                a.Segment(NearestOn(a, p1, 0, 0), NearestOn(a, turned, 0, 0), 0);
                a.J = s.Properties.J + s2.Properties.J - tw1 * Math.Pow(tw2, 3) / 3;
                break;
            }
            case CompositeArrangement.SidePlates:
            {
                var (d, _, _, _) = IDims(s);
                var (x0, x1, _, _) = Box(s, Mat.Identity);
                var w = x1 - x0;
                var tp = Positive(nameof(CompositeData.PlateThickness), Data.PlateThickness);
                var hp = Data.PlateWidth > 0 ? Data.PlateWidth * 1e-3 : d;
                var (_, _, tfs, tfi) = IFlanges(s);
                Require(hp >= d - Math.Min(tfs, tfi), "As chapas laterais precisam cobrir as duas mesas para fechar o caixão.");
                var p = Add(a, Place(s, Mat.Identity));
                a.Together = true;
                foreach (var side in new[] { -1, 1 })
                {
                    var plate = Plate(tp, hp, side * (w / 2 + tp / 2), 0);
                    a.Parts.Add(plate);
                    double x = side * (w / 2 + tp / 2), yt = d / 2 - tfs / 2, yb = -d / 2 + tfi / 2;
                    a.Polyline(tp, (x, -hp / 2), (x, yb), (x, 0), (x, yt), (x, hp / 2));
                    a.Segment(NearestOn(a, p, side * w / 2, yt), (x, yt), tfs);
                    a.Segment(NearestOn(a, p, side * w / 2, yb), (x, yb), tfi);
                }
                break;
            }
            case CompositeArrangement.FlangePlates:
            {
                var (d, _, _, _) = IDims(s);
                var (_, _, tfs, tfi) = IFlanges(s);
                double bs = Data.PlateWidth * 1e-3, ts = Data.PlateThickness * 1e-3, bi = Data.BottomPlateWidth * 1e-3, ti = Data.BottomPlateThickness * 1e-3;
                Require(bs >= 0 && ts >= 0 && bi >= 0 && ti >= 0 && (bs > 0 && ts > 0 || bi > 0 && ti > 0), "Informe a largura e a espessura de pelo menos uma chapa.");
                Require((bs > 0) == (ts > 0) && (bi > 0) == (ti > 0), "Cada chapa precisa de largura e espessura.");
                var p = Add(a, Place(s, Mat.Identity));
                a.Together = true;
                var (bfs, bfi, _, _) = IFlanges(s);
                // Chapa soldada sobre a mesa: na linha média, as duas viram uma mesa só.
                if (bs > 0)
                {
                    AddPlate(a, bs, ts, 0, d / 2 + ts / 2, d / 2 - tfs / 2, NearestOn(a, p, 0, d / 2));
                    a.ExtraJ += Contact(tfs, ts, Math.Min(bs, bfs));
                }
                if (bi > 0)
                {
                    AddPlate(a, bi, ti, 0, -d / 2 - ti / 2, -d / 2 + tfi / 2, NearestOn(a, p, 0, -d / 2));
                    a.ExtraJ += Contact(tfi, ti, Math.Min(bi, bfi));
                }
                break;
            }
            case CompositeArrangement.HalfSection:
            {
                var (d, _, tw, _) = IDims(s);
                var (bfs, _, tfs, _) = IFlanges(s);
                var hc = Positive(nameof(CompositeData.CutHeight), Data.CutHeight);
                Require(hc > tfs && hc < d, "O corte precisa ficar na alma, abaixo da mesa superior.");
                a.Loops.AddRange(Place(s, Mat.Identity).Loops.Select(l => Clip(l.Points, (_, y) => y - (d / 2 - hc))));
                a.Together = true;
                var yf = d / 2 - tfs / 2;
                a.Polyline(tfs, (-bfs / 2, yf), (0, yf), (bfs / 2, yf));
                a.Segment((0, d / 2 - hc), (0, yf), tw);
                a.J = (bfs * Math.Pow(tfs, 3) + (hc - tfs) * Math.Pow(tw, 3)) / 3;
                break;
            }
            case CompositeArrangement.CapChannel:
            {
                Require(IsChannel(s2), "O U de capa precisa ser um perfil U.");
                var (d, _, _, _) = IDims(s);
                var (bfs, _, tfs, _) = IFlanges(s);
                var (dc, _, twc, tfc) = ChannelDims(s2);
                Require(dc - 2 * tfc >= bfs, "O U de capa precisa ser mais largo que a mesa do perfil.");
                var p = Add(a, Place(s, Mat.Identity));
                // Alma do U deitada sobre a mesa, abas para baixo; na linha média, alma e mesa ficam na mesma parede.
                var c = Add(a, Place(s2, Mat.Rot270, top: d / 2 + twc), wallY: d / 2 + twc / 2, contact: d / 2 - tfs / 2);
                a.Segment(NearestOn(a, p, 0, d / 2), (0, d / 2 - tfs / 2), 0);
                a.ExtraJ += Contact(tfs, twc, bfs);
                break;
            }
            case CompositeArrangement.Haunch:
            {
                var (d, _, tw, _) = IDims(s);
                var (_, bfi, _, tfi) = IFlanges(s);
                var hm = Positive(nameof(CompositeData.HaunchDepth), Data.HaunchDepth);
                Require(hm > tfi && hm < d, "A mísula precisa ser mais alta que a mesa e mais baixa que o perfil.");
                var p = Add(a, Place(s, Mat.Identity));
                // T cortado da parte de baixo do mesmo perfil, descido para baixo da mesa inferior.
                a.Loops.AddRange(Place(s, Mat.Identity).Loops
                    .Select(l => Clip(l.Points, (_, y) => -d / 2 + hm - y).Select(q => (q.X, q.Y - hm)).ToArray()));
                var yf = -d / 2 - hm + tfi / 2;
                a.Polyline(tfi, (-bfi / 2, yf), (0, yf), (bfi / 2, yf));
                a.Polyline(tw, (0, yf), (0, -d / 2), NearestOn(a, p, 0, -d / 2));
                a.J = s.Properties.J + (bfi * Math.Pow(tfi, 3) + (hm - tfi) * Math.Pow(tw, 3)) / 3;
                break;
            }
            case CompositeArrangement.Castellated or CompositeArrangement.Cellular:
            {
                var (d, _, tw, _) = IDims(s);
                var (_, _, tfs, tfi) = IFlanges(s);
                var ho = Positive(nameof(CompositeData.OpeningHeight), Data.OpeningHeight);
                var dg = Arrangement == CompositeArrangement.Castellated ? d + ho / 2 : Positive(nameof(CompositeData.FinalDepth), Data.FinalDepth);
                var ht = (dg - ho) / 2; // altura de cada T no centro do furo
                Require(ht > Math.Max(tfs, tfi) && dg >= d && ht <= d / 2 + 1e-9, "Furo grande demais para a altura final (os T ficam sem alma).");
                // Passo informado: maior que a largura do furo (D na celular, trecho reto a_0 na castelada, h_o/√3 se não dado).
                var a0 = Data.OpeningTopLength > 0 ? Data.OpeningTopLength * 1e-3 : ho / Math.Sqrt(3);
                Require(Data.OpeningPitch == 0 || Data.OpeningPitch * 1e-3 > (Arrangement == CompositeArrangement.Castellated ? a0 : ho),
                    "O passo das aberturas precisa ser maior que a largura do furo.");
                var placed = Place(s, Mat.Identity);
                var lift = (dg - d) / 2;
                foreach (var (loop, _) in placed.Loops)
                {
                    a.Loops.Add(Clip(loop, (_, y) => y - (d / 2 - ht)).Select(q => (q.X, q.Y + lift)).ToArray());
                    a.Loops.Add(Clip(loop, (_, y) => -d / 2 + ht - y).Select(q => (q.X, q.Y - lift)).ToArray());
                }
                // Torção e centro de cisalhamento da seção cheia (montante de alma).
                a.Together = true;
                GrossMidLine(a, s, dg);
                a.J = s.Properties.J + (dg - d) * Math.Pow(tw, 3) / 3;
                break;
            }
            case CompositeArrangement.CompositeSlab:
            {
                var (d, _, _, _) = IDims(s);
                double b = Positive(nameof(CompositeData.SlabWidth), Data.SlabWidth), tc = Positive(nameof(CompositeData.SlabThickness), Data.SlabThickness);
                var n = Data.ModularRatio;
                Require(n >= 1, "Informe a razão modular n = Es/Ec (maior que 1).");
                Require(Data.RibHeight >= 0, "A altura das nervuras não pode ser negativa.");
                var hr = Data.RibHeight * 1e-3;
                var p = Add(a, Place(s, Mat.Identity));
                // Concreto homogeneizado em aço pela largura: b/n × tc, acima das nervuras (sem o concreto entre elas).
                var y = d / 2 + hr + tc / 2;
                AddPlate(a, b / n, tc, 0, y, y, NearestOn(a, p, 0, d / 2));
                a.J = s.Properties.J + b * Math.Pow(tc, 3) / 3 / n * (2.6 / 2.4); // Gc/Gs = (Ec/2,4)/(Es/2,6)
                a.Cw = s.Properties.Cw ?? 0;
                break;
            }

            // ---------------- U
            case CompositeArrangement.DoubleBox when IsChannel(s):
            {
                Require(Connection is not (CompositeConnection.Welded or CompositeConnection.IntermittentWeld) || g == 0, "Caixão soldado pede as peças encostadas (separação zero).");
                Require(!together || SameHeight(s, s2), "Os dois perfis precisam ter a mesma altura para fechar o caixão.");
                var p1 = Add(a, Place(s, Mat.Identity, right: -g / 2));
                var p2 = Add(a, Place(s2, Mat.MirrorX, left: g / 2));
                var (_, _, _, y1) = Box(s, Mat.Identity);
                var h = 2 * y1;
                if (Connection == CompositeConnection.Welded)
                    CloseBetween(a, p1, p2, ChannelDims(s).Tf);
                else if (Connection == CompositeConnection.ContinuousPlates)
                {
                    var tp = Positive(nameof(CompositeData.PlateThickness), Data.PlateThickness);
                    var (x0, _, _, _) = Box(s, Mat.Identity);
                    var (_, x1b, _, _) = Box(s2, Mat.MirrorX);
                    double left = p1.X + x0, right = p2.X + x1b;
                    foreach (var side in new[] { -1, 1 })
                    {
                        var yp = side * (h / 2 + tp / 2);
                        a.Parts.Add(Plate(right - left, tp, (left + right) / 2, yp));
                        var c1 = NearestOn(a, p1, left, side * h / 2);
                        var c2 = NearestOn(a, p2, right, side * h / 2);
                        a.Polyline(tp, (left, yp), (c1.X, yp), ((left + right) / 2, yp), (c2.X, yp), (right, yp));
                        a.Segment(c1, (c1.X, yp), ChannelDims(s).Tw);
                        a.Segment(c2, (c2.X, yp), ChannelDims(s2).Tw);
                    }
                }
                break;
            }
            case CompositeArrangement.DoubleI:
            {
                var face = together && g == 0;
                var p1 = Add(a, Place(s, Mat.MirrorX, right: -g / 2), face ? -ChannelDims(s).Tw / 2 : null);
                var p2 = Add(a, Place(s2, Mat.Identity, left: g / 2), face ? ChannelDims(s2).Tw / 2 : null);
                if (together)
                {
                    if (!face) a.Segment(NearestOn(a, p1, -g / 2, 0), NearestOn(a, p2, g / 2, 0), 0);
                    else
                    {
                        var (d1, _, tw1, tf1) = ChannelDims(s);
                        var (d2, _, tw2, tf2) = ChannelDims(s2);
                        a.ExtraJ += Contact(tw1, tw2, Math.Min(d1 - 2 * tf1, d2 - 2 * tf2));
                    }
                }
                break;
            }

            // ---------------- cantoneiras
            case CompositeArrangement.DoubleTee:
            {
                var face = together && g == 0;
                var p1 = Add(a, Place(s, Mat.MirrorX * legs, right: -g / 2), face ? -AngleT(s) / 2 : null);
                var p2 = Add(a, Place(s2, legs, left: g / 2), face ? AngleT(s2) / 2 : null);
                if (together)
                {
                    if (!face) a.Segment(NearestOn(a, p1, -g / 2, 0), NearestOn(a, p2, g / 2, 0), 0);
                    else a.ExtraJ += Contact(AngleT(s), AngleT(s2), Math.Min(AngleLegs(s).Vertical, AngleLegs(s2).Vertical));
                }
                break;
            }
            case CompositeArrangement.DoubleChannel:
            {
                var p1 = Add(a, Place(s, legs, right: -g / 2, bottom: 0));
                var p2 = Add(a, Place(s2, Mat.MirrorX * legs, left: g / 2, bottom: 0));
                if (together) a.Segment(NearestOn(a, p1, -g / 2, 0), NearestOn(a, p2, g / 2, 0), 0);
                break;
            }
            case CompositeArrangement.DoubleStar:
            {
                var face = together && g == 0;
                var p1 = Add(a, Place(s, Mat.Rot180 * legs, right: -g / 2), face ? -AngleT(s) / 2 : null);
                var p2 = Add(a, Place(s2, legs, left: g / 2), face ? AngleT(s2) / 2 : null);
                if (together)
                {
                    if (!face) a.Segment(NearestOn(a, p1, -g / 2, 0), NearestOn(a, p2, g / 2, 0), 0);
                    else a.ExtraJ += Contact(AngleT(s), AngleT(s2), Math.Min(AngleLegs(s).Vertical, AngleLegs(s2).Vertical));
                }
                break;
            }
            case CompositeArrangement.DoubleVertex:
            {
                var p1 = Add(a, Place(s, Mat.Rot180 * legs, right: -g / 2, top: -g / 2));
                var p2 = Add(a, Place(s2, legs, left: g / 2, bottom: g / 2));
                if (together) a.Segment(NearestOn(a, p1, -g / 2, -g / 2), NearestOn(a, p2, g / 2, g / 2), 0);
                break;
            }
            case CompositeArrangement.DoubleBox when IsAngle(s):
            {
                var t = AngleT(s);
                var (x0, x1, y0, y1) = Box(s, legs);
                double w = x1 - x0, h = y1 - y0;
                var p1 = Add(a, Place(s, legs, left: 0, bottom: 0));
                var p2 = Add(a, Place(s, Mat.Rot180 * legs, right: w + t, top: h + t));
                if (together)
                {
                    a.Segment(NearestOn(a, p1, w, 0), NearestOn(a, p2, w + t, 0), t);
                    a.Segment(NearestOn(a, p1, 0, h), NearestOn(a, p2, 0, h + t), t);
                }
                break;
            }
            case CompositeArrangement.QuadrupleCross:
                Add(a, Place(s, Mat.Identity, left: g / 2, bottom: gy / 2));
                Add(a, Place(s, Mat.MirrorX, right: -g / 2, bottom: gy / 2));
                Add(a, Place(s, Mat.Rot180, right: -g / 2, top: -gy / 2));
                Add(a, Place(s, Mat.MirrorY, left: g / 2, top: -gy / 2));
                break;
            case CompositeArrangement.QuadrupleBox:
            {
                var (x0, x1, y0, y1) = Box(s, Mat.Identity);
                double W = 2 * (x1 - x0) + g, H = 2 * (y1 - y0) + gy;
                Add(a, Place(s, Mat.Rot180, right: W / 2, top: H / 2));
                Add(a, Place(s, Mat.MirrorY, left: -W / 2, top: H / 2));
                Add(a, Place(s, Mat.Identity, left: -W / 2, bottom: -H / 2));
                Add(a, Place(s, Mat.MirrorX, right: W / 2, bottom: -H / 2));
                break;
            }
            case CompositeArrangement.QuadrupleI:
            {
                var (_, _, y0, y1) = Box(s, Mat.Identity);
                var H = 2 * (y1 - y0) + gy;
                Add(a, Place(s, Mat.MirrorY, left: g / 2, top: H / 2));
                Add(a, Place(s, Mat.Rot180, right: -g / 2, top: H / 2));
                Add(a, Place(s, Mat.Identity, left: g / 2, bottom: -H / 2));
                Add(a, Place(s, Mat.MirrorX, right: -g / 2, bottom: -H / 2));
                break;
            }

            // ---------------- T
            case CompositeArrangement.DoubleTeeFlanges:
            {
                var face = together && g == 0;
                var p1 = Add(a, Place(s, Mat.MirrorY, bottom: g / 2), wallY: face ? s["tf"] * 1e-3 / 2 : null); // mesa embaixo, alma para cima
                var p2 = Add(a, Place(s2, Mat.Identity, top: -g / 2), wallY: face ? -s2["tf"] * 1e-3 / 2 : null);
                if (together)
                {
                    if (!face) a.Segment(NearestOn(a, p1, 0, g / 2), NearestOn(a, p2, 0, -g / 2), 0);
                    else a.ExtraJ += Contact(s["tf"] * 1e-3, s2["tf"] * 1e-3, Math.Min(s["bf"], s2["bf"]) * 1e-3);
                }
                break;
            }
            case CompositeArrangement.DoubleTeeStems:
            {
                var p1 = Add(a, Place(s, Mat.Identity, bottom: g / 2)); // mesa em cima, alma para baixo
                var p2 = Add(a, Place(s2, Mat.MirrorY, top: -g / 2));
                if (together) a.Segment(NearestOn(a, p1, 0, g / 2), NearestOn(a, p2, 0, -g / 2), 0);
                break;
            }

            // ---------------- tubos e madeira lado a lado
            case CompositeArrangement.Double:
            {
                Require(Connection != CompositeConnection.Glued || g == 0, "Peças coladas ficam encostadas (separação zero).");
                var p1 = Add(a, Place(s, Mat.Identity, right: -g / 2));
                var p2 = Add(a, Place(s2, Mat.Identity, left: g / 2));
                Join(a, [p1, p2]);
                break;
            }
            case CompositeArrangement.Triple:
            {
                Require(Connection != CompositeConnection.Glued || g == 0, "Peças coladas ficam encostadas (separação zero).");
                var (x0, x1, _, _) = Box(s2, Mat.Identity);
                var mid = Add(a, Place(s2, Mat.Identity));
                var p1 = Add(a, Place(s, Mat.Identity, right: x0 - g));
                var p2 = Add(a, Place(s, Mat.Identity, left: x1 + g));
                Join(a, [p1, mid, p2]);
                break;
            }
            case CompositeArrangement.Quadruple:
            {
                Add(a, Place(s, Mat.Identity, right: -g / 2, bottom: gy / 2));
                Add(a, Place(s, Mat.Identity, left: g / 2, bottom: gy / 2));
                Add(a, Place(s, Mat.Identity, right: -g / 2, top: -gy / 2));
                Add(a, Place(s, Mat.Identity, left: g / 2, top: -gy / 2));
                break;
            }

            // ---------------- madeira: alma = perfil-base, mesa = segundo perfil
            case CompositeArrangement.TimberTee or CompositeArrangement.TimberI or CompositeArrangement.TimberBox:
            {
                Require(s2.Shape == ProfileShape.TimberRectangle, "A mesa precisa ser uma peça retangular de madeira.");
                double bw = s["b"] * 1e-3, hw = s["h"] * 1e-3, bf = s2["b"] * 1e-3, hf = s2["h"] * 1e-3;
                var box = Arrangement == CompositeArrangement.TimberBox;
                Require(bf >= (box ? 2 * bw : bw), box ? "A mesa precisa cobrir as duas almas." : "A mesa precisa ser mais larga que a alma.");
                var webs = box ? new[] { -(bf / 2 - bw / 2), bf / 2 - bw / 2 } : [0.0];
                var bottomFlange = Arrangement != CompositeArrangement.TimberTee;
                foreach (var x in webs) Add(a, Place(s, Mat.Identity, left: x - bw / 2, top: 0));
                Add(a, Place(s2, Mat.Identity, bottom: 0));
                if (bottomFlange) Add(a, Place(s2, Mat.Identity, top: -hw));
                // Peças maciças: J pela soma dos retângulos de Saint-Venant, colados ou não; o caixão colado é célula.
                a.J = box && together ? null : a.Parts.Sum(x => x.Shape.Properties.J);
                if (!together) break;
                a.Mid.Clear();
                double yt = hf / 2, yb = -hw - hf / 2;
                foreach (var x in webs) a.Polyline(bw, (x, bottomFlange ? yb : -hw), (x, -hw / 2), (x, yt));
                a.Polyline(hf, new[] { (-bf / 2, yt), (bf / 2, yt) }.Concat(webs.Select(x => (x, yt))).Append((0, yt)).Distinct().OrderBy(q => q.Item1).ToArray());
                if (bottomFlange)
                    a.Polyline(hf, new[] { (-bf / 2, yb), (bf / 2, yb) }.Concat(webs.Select(x => (x, yb))).Append((0, yb)).Distinct().OrderBy(q => q.Item1).ToArray());
                break;
            }
            default:
                throw new InvalidOperationException($"Disposição sem montagem: {Arrangement}.");
        }
        return a;
    }

    /// <summary>Madeira colada lado a lado: um retângulo só, na torção. Com espaçadores, as peças somam.</summary>
    private static void Join(Assembly a, Part[] parts)
    {
        if (!a.Together) return;
        var boxes = parts.Select(p => (p, b: Box(p.Shape, p.Q))).ToList();
        double x0 = boxes.Min(q => q.p.X + q.b.X0), x1 = boxes.Max(q => q.p.X + q.b.X1);
        double y0 = boxes.Min(q => q.p.Y + q.b.Y0), y1 = boxes.Max(q => q.p.Y + q.b.Y1);
        a.Together = false;
        a.J = RectangleSection.TorsionConstant(x1 - x0, y1 - y0);
        a.Cw = 0;
    }

    /// <summary>Fecha o caixão entre duas peças: liga as pontas que se tocam em cima e embaixo.</summary>
    private static void CloseBetween(Assembly a, Part p1, Part p2, double t)
    {
        var (_, _, y0, y1) = Box(p1.Shape, p1.Q);
        foreach (var y in new[] { p1.Y + y0, p1.Y + y1 })
        {
            var c1 = NearestOn(a, p1, p2.X, y);
            var c2 = NearestOn(a, p2, p1.X, y);
            var gap = double.Hypot(c1.X - c2.X, c1.Y - c2.Y);
            if (gap < 1e-7) continue;
            Require(t > 0, "As peças não se tocam: o caixão não fecha.");
            a.Segment(c1, c2, t);
        }
    }

    /// <summary>
    /// Acrescenta a peça. Com a parede de contato (x ou y da linha média da parede encostada), os nós dessa parede vão
    /// para o plano de contato <paramref name="contact"/>: duas peças soldadas face a face ficam com as paredes na mesma
    /// linha, que vira uma parede com a soma das espessuras; as pontas das abas não saem do lugar.
    /// </summary>
    private static Part Add(Assembly a, Part p, double? wallX = null, double? wallY = null, double contact = 0)
    {
        a.Parts.Add(p);
        AddMid(a, p, q => (wallX is { } x && Math.Abs(q.X - x) < 1e-9 ? contact : q.X, wallY is { } y && Math.Abs(q.Y - y) < 1e-9 ? contact : q.Y));
        return p;
    }

    /// <summary>Chapa horizontal centrada em (cx, cy); a linha média vai para a altura midY e liga-se ao nó attach.</summary>
    private static void AddPlate(Assembly a, double width, double thickness, double cx, double cy, double midY, (double X, double Y) attach)
    {
        a.Parts.Add(Plate(width, thickness, cx, cy));
        a.Polyline(thickness, (cx - width / 2, midY), (cx - width / 4, midY), (cx, midY), (cx + width / 4, midY), (cx + width / 2, midY));
        a.Segment((cx, midY), attach, 0);
    }

    /// <summary>Linha média da peça (cantos vivos) no sistema do conjunto, com cada trecho dividido ao meio.</summary>
    private static void AddMid(Assembly a, Part p, Func<(double X, double Y), (double X, double Y)>? snap = null)
    {
        foreach (var (u, v, t) in MidLineOf(p.Shape))
        {
            var (pu, pv) = (p.Map(u.X, u.Y), p.Map(v.X, v.Y));
            if (snap is not null) (pu, pv) = (snap(pu), snap(pv));
            var m = ((pu.X + pv.X) / 2, (pu.Y + pv.Y) / 2);
            a.Segment(pu, m, t);
            a.Segment(m, pv, t);
        }
    }

    /// <summary>Nó da linha média da peça mais próximo de um ponto.</summary>
    private static (double X, double Y) NearestOn(Assembly a, Part p, double x, double y) =>
        MidLineOf(p.Shape)
            .SelectMany(e => new[] { e.A, e.B, ((e.A.X + e.B.X) / 2, (e.A.Y + e.B.Y) / 2) })
            .Select(q => p.Map(q.Item1, q.Item2))
            .MinBy(q => (q.X - x) * (q.X - x) + (q.Y - y) * (q.Y - y));

    /// <summary>Linha média em metros, no sistema da envolvente da seção (origem no canto inferior esquerdo).</summary>
    internal static IEnumerable<((double X, double Y) A, (double X, double Y) B, double T)> MidLineOf(ISectionShape shape)
    {
        if (shape is RectangleSection r)
        {
            var thin = Math.Min(r.B, r.H);
            if (r.B >= r.H) yield return ((0, r.H / 2), (r.B, r.H / 2), thin);
            else yield return ((r.B / 2, 0), (r.B / 2, r.H), thin);
            yield break;
        }
        var p = (CatalogProfile)shape;
        double M(string k) => p[k] * 1e-3;
        switch (p.Shape)
        {
            case ProfileShape.ParallelFlangeI or ProfileShape.TaperedFlangeI or ProfileShape.MonosymmetricI:
            {
                var (d, _, tw, _) = IDims(p);
                var (bfs, bfi, tfs, tfi) = IFlanges(p);
                var cx = Math.Max(bfs, bfi) / 2;
                yield return ((cx - bfi / 2, tfi / 2), (cx, tfi / 2), tfi);
                yield return ((cx, tfi / 2), (cx + bfi / 2, tfi / 2), tfi);
                yield return ((cx - bfs / 2, d - tfs / 2), (cx, d - tfs / 2), tfs);
                yield return ((cx, d - tfs / 2), (cx + bfs / 2, d - tfs / 2), tfs);
                yield return ((cx, tfi / 2), (cx, d - tfs / 2), tw);
                break;
            }
            case ProfileShape.TaperedFlangeChannel:
            {
                var (d, bf, tw, tf) = ChannelDims(p);
                yield return ((bf, tf / 2), (tw / 2, tf / 2), tf);
                yield return ((tw / 2, tf / 2), (tw / 2, d - tf / 2), tw);
                yield return ((tw / 2, d - tf / 2), (bf, d - tf / 2), tf);
                break;
            }
            case ProfileShape.Angle:
            {
                var (a, b) = AngleLegs(p, swap: false);
                var t = M("t");
                yield return ((t / 2, a), (t / 2, t / 2), t);
                yield return ((t / 2, t / 2), (b, t / 2), t);
                break;
            }
            case ProfileShape.Tee:
            {
                double d = M("d"), bf = M("bf"), tw = M("tw"), tf = M("tf");
                yield return ((0, d - tf / 2), (bf / 2, d - tf / 2), tf);
                yield return ((bf / 2, d - tf / 2), (bf, d - tf / 2), tf);
                yield return ((bf / 2, 0), (bf / 2, d - tf / 2), tw);
                break;
            }
            case ProfileShape.RectangularTube:
            {
                double b = M("b"), h = M("h"), t = M("t");
                (double, double)[] c = [(t / 2, t / 2), (b - t / 2, t / 2), (b - t / 2, h - t / 2), (t / 2, h - t / 2)];
                for (var i = 0; i < 4; i++) yield return (c[i], c[(i + 1) % 4], t);
                break;
            }
            case ProfileShape.CircularTube:
            {
                double d = M("d"), t = M("t"), rm = (d - t) / 2;
                const int n = 36;
                for (var i = 0; i < n; i++)
                {
                    double a0 = 2 * Math.PI * i / n, a1 = 2 * Math.PI * (i + 1) / n;
                    yield return ((d / 2 + rm * Math.Cos(a0), d / 2 + rm * Math.Sin(a0)), (d / 2 + rm * Math.Cos(a1), d / 2 + rm * Math.Sin(a1)), t);
                }
                break;
            }
            case ProfileShape.TimberRectangle:
            {
                double b = M("b"), h = M("h");
                if (b >= h) yield return ((0, h / 2), (b, h / 2), h);
                else yield return ((b / 2, 0), (b / 2, h), b);
                break;
            }
            default:
                if (p.Section is ColdFormedSectionBase cf)
                {
                    var line = cf.MidLine;
                    for (var i = 0; i + 1 < line.Length; i++) yield return (line[i], line[i + 1], cf.T);
                    break;
                }
                throw new NotSupportedException($"Formato sem linha média para seção composta: {p.Shape}.");
        }
    }

    /// <summary>Linha média da seção cheia de uma viga alveolar (I com a alma estendida até a altura final).</summary>
    private static void GrossMidLine(Assembly a, CatalogProfile s, double dg)
    {
        var (_, _, tw, _) = IDims(s);
        var (bfs, bfi, tfs, tfi) = IFlanges(s);
        double yt = dg / 2 - tfs / 2, yb = -dg / 2 + tfi / 2;
        a.Polyline(tfs, (-bfs / 2, yt), (0, yt), (bfs / 2, yt));
        a.Polyline(tfi, (-bfi / 2, yb), (0, yb), (bfi / 2, yb));
        a.Polyline(tw, (0, yb), (0, 0), (0, yt));
    }

    private SectionProperties ComputeGross()
    {
        var net = Properties;
        var (d, _, tw, _) = IDims(Profile);
        var ho = Data.OpeningHeight * 1e-3;
        var dg = Arrangement == CompositeArrangement.Castellated ? d + ho / 2 : Data.FinalDepth * 1e-3;
        var ht = (dg - ho) / 2;
        var lift = (dg - d) / 2;
        var outline = new Outline();
        foreach (var (loop, _) in Place(Profile, Mat.Identity).Loops)
        {
            outline.Add(Clip(loop, (_, y) => y - (d / 2 - ht)).Select(q => new Outline.Corner(q.X, q.Y + lift)).ToArray());
            outline.Add(Clip(loop, (_, y) => -d / 2 + ht - y).Select(q => new Outline.Corner(q.X, q.Y - lift)).ToArray());
        }
        outline.AddRectangle(-tw / 2, -ho / 2, tw / 2, ho / 2);
        var g = outline.Build(net.J, net.Cw);
        return g with { ShearCenterX = net.ShearCenterX, ShearCenterY = net.ShearCenterY };
    }

    // ------------------------------------------------------------------ cotas das peças

    private static bool IsI(CatalogProfile p) => p.Shape is ProfileShape.ParallelFlangeI or ProfileShape.TaperedFlangeI or ProfileShape.MonosymmetricI;

    private static bool IsChannel(CatalogProfile p) =>
        p.Shape is ProfileShape.TaperedFlangeChannel or ProfileShape.ColdFormedChannel or ProfileShape.ColdFormedLippedChannel;

    private static bool IsAngle(CatalogProfile p) => p.Shape is ProfileShape.Angle or ProfileShape.ColdFormedAngle or ProfileShape.ColdFormedLippedAngle;

    /// <summary>Altura, maior mesa, alma e maior espessura de mesa do I.</summary>
    private static (double D, double Bf, double Tw, double Tf) IDims(CatalogProfile p)
    {
        var (bfs, bfi, tfs, tfi) = IFlanges(p);
        return (p["d"] * 1e-3, Math.Max(bfs, bfi), p["tw"] * 1e-3, Math.Max(tfs, tfi));
    }

    /// <summary>Mesas do I: larguras e espessuras de cima e de baixo (iguais no I simétrico).</summary>
    private static (double Bfs, double Bfi, double Tfs, double Tfi) IFlanges(CatalogProfile p)
    {
        double M(string k) => p[k] * 1e-3;
        if (p.Shape != ProfileShape.MonosymmetricI) return (M("bf"), M("bf"), M("tf"), M("tf"));
        return p.Dimensions.ContainsKey("bf") ? (M("bf"), M("bf"), M("tfs"), M("tfi")) : (M("bfs"), M("bfi"), M("tfs"), M("tfi"));
    }

    /// <summary>Altura, mesa, alma e espessura da mesa do U (formado a frio: bw e t).</summary>
    private static (double D, double Bf, double Tw, double Tf) ChannelDims(CatalogProfile p) => p.Shape == ProfileShape.TaperedFlangeChannel
        ? (p["d"] * 1e-3, p["bf"] * 1e-3, p["tw"] * 1e-3, p["tf"] * 1e-3)
        : (p["bw"] * 1e-3, p["bf"] * 1e-3, p["t"] * 1e-3, p["t"] * 1e-3);

    private static double AngleT(CatalogProfile p) => p["t"] * 1e-3;

    /// <summary>Aba vertical e aba horizontal da cantoneira (sem a troca de abas).</summary>
    private static (double Vertical, double Horizontal) AngleLegs(CatalogProfile p, bool swap = false)
    {
        var b = p["b"] * 1e-3;
        var a = p.Dimensions.ContainsKey("a") ? p["a"] * 1e-3 : b;
        return swap ? (b, a) : (a, b);
    }

    private static bool SameHeight(CatalogProfile a, CatalogProfile b) =>
        Math.Abs(a.Properties.Height - b.Properties.Height) < 1e-6;

    /// <summary>Acréscimo de J de duas chapas soldadas face a face, que trabalham como uma de espessura t1 + t2.</summary>
    private static double Contact(double t1, double t2, double length) =>
        (Math.Pow(t1 + t2, 3) - Math.Pow(t1, 3) - Math.Pow(t2, 3)) * length / 3;

    private static double Positive(string name, double valueMm)
    {
        Require(valueMm > 0, $"Informe {name} (positivo).");
        return valueMm * 1e-3;
    }

    /// <summary>Recorte de um laço pelo semiplano f(x, y) ≥ 0, com f linear (Sutherland-Hodgman).</summary>
    private static (double X, double Y)[] Clip((double X, double Y)[] loop, Func<double, double, double> f)
    {
        var result = new List<(double X, double Y)>();
        for (var i = 0; i < loop.Length; i++)
        {
            var p = loop[i];
            var q = loop[(i + 1) % loop.Length];
            double fp = f(p.X, p.Y), fq = f(q.X, q.Y);
            if (fp >= 0) result.Add(p);
            if (fp >= 0 != fq >= 0)
            {
                var k = fp / (fp - fq);
                result.Add((p.X + k * (q.X - p.X), p.Y + k * (q.Y - p.Y)));
            }
        }
        return result.ToArray();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new ArgumentException(message);
    }
}
