using System.Text.Json.Serialization;

namespace Reacao.Core.Model;

/// <summary>Comportamento estrutural da barra.</summary>
public enum MemberBehavior
{
    /// <summary>Barra de pórtico: normal, cortantes, torção e momentos fletores.</summary>
    Frame,

    /// <summary>Barra de treliça: rotulada nas duas extremidades e sem torção (só esforço normal sob cargas nodais).</summary>
    Truss,
}

/// <summary>Seção numa posição da barra deformável (distância ao início, na unidade do modelo).</summary>
public sealed record SectionStation(double Position, Section Section);

/// <summary>Forma do furo na alma (formato 47, ADR 0271).</summary>
public enum WebOpeningShape
{
    /// <summary>Furo redondo: largura = altura = diâmetro.</summary>
    Circle,

    /// <summary>Furo retangular, com raio opcional nos cantos.</summary>
    Rectangle,
}

/// <summary>
/// Reforço do furo na alma por barras chatas horizontais acima e abaixo dele (formato 47, ADR 0271). Medidas em m.
/// </summary>
/// <param name="Width">Largura da barra chata (na altura da seção).</param>
/// <param name="Thickness">Espessura da barra chata (na espessura da alma).</param>
/// <param name="Extension">Quanto a barra passa da borda do furo, de cada lado, ao longo da barra.</param>
/// <param name="BothSides">Barras dos dois lados da alma; falso = de um lado só.</param>
public sealed record WebOpeningReinforcement(double Width, double Thickness, double Extension, bool BothSides);

/// <summary>
/// Furo que atravessa a alma da barra (formato 47, ADR 0271): na viga de concreto, na direção da largura. Medidas em m.
/// Não muda a rigidez nem o peso na análise: quem usa é a verificação.
/// </summary>
/// <param name="Position">Distância do início da barra deformável ao centro do furo, ao longo do eixo.</param>
/// <param name="Offset">Centro do furo em relação ao eixo da barra, no z local (positivo para cima na viga em pé).</param>
/// <param name="Width">Medida ao longo da barra (diâmetro no furo redondo).</param>
/// <param name="Height">Medida na altura da seção, no z local (diâmetro no furo redondo).</param>
/// <param name="Shape">Redondo ou retangular.</param>
/// <param name="CornerRadius">Raio dos cantos do furo retangular; 0 = canto vivo.</param>
/// <param name="Reinforcement">Barras de reforço acima e abaixo; nulo = sem reforço.</param>
public sealed record MemberWebOpening(double Position, double Offset, double Width, double Height, WebOpeningShape Shape,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double CornerRadius = 0,
    WebOpeningReinforcement? Reinforcement = null)
{
    /// <summary>Problema nas medidas para uma barra de comprimento <paramref name="length"/> (nulo quando estão certas).</summary>
    public string? Problem(double length, SectionBounds? bounds)
    {
        static bool Pos(double v) => v > 0 && double.IsFinite(v);
        if (!Pos(Width) || !Pos(Height) || !double.IsFinite(Position) || !double.IsFinite(Offset))
            return "as medidas do furo precisam ser maiores que zero";
        if (Shape == WebOpeningShape.Circle && Math.Abs(Width - Height) > 1e-9)
            return "o furo redondo tem largura igual à altura (o diâmetro)";
        if (!(CornerRadius >= 0 && CornerRadius <= Math.Min(Width, Height) / 2) || (Shape == WebOpeningShape.Circle && CornerRadius != 0))
            return "o raio do canto vai de 0 à metade da menor medida do furo retangular";
        if (Position - Width / 2 < -1e-9 || Position + Width / 2 > length + 1e-9)
            return "o furo sai da barra";
        if (bounds is { } b && (Offset + Height / 2 >= b.ZMax || Offset - Height / 2 <= b.ZMin))
            return "o furo é mais alto que a seção";
        if (Reinforcement is { } r && (!Pos(r.Width) || !Pos(r.Thickness) || !(r.Extension >= 0 && double.IsFinite(r.Extension))))
            return "as medidas do reforço precisam ser maiores que zero";
        return null;
    }
}

/// <summary>Lei de variação do momento de inércia numa barra de seção variável.</summary>
public enum InertiaVariation
{
    /// <summary>I varia linearmente entre as extremidades.</summary>
    Linear = 1,

    /// <summary>A raiz quadrada de I varia linearmente (altura variável com largura constante em I, T ou caixão).</summary>
    Parabolic = 2,

    /// <summary>A raiz cúbica de I varia linearmente (seção retangular de altura variável).</summary>
    Cubic = 3,
}

/// <summary>Limite de esforço normal da barra (análise não linear por tentativas).</summary>
public enum AxialLimit
{
    /// <summary>A barra resiste a tração e a compressão.</summary>
    None,

    /// <summary>A barra só resiste a tração (tirante, contraventamento em cabo ou barra esbelta).</summary>
    TensionOnly,

    /// <summary>A barra só resiste a compressão (escora, apoio de contato).</summary>
    CompressionOnly,
}

/// <summary>Extremidades da barra em que o empenamento da seção está impedido (torção não uniforme).</summary>
public enum WarpingRestraint
{
    /// <summary>Empenamento livre nas duas pontas: torção uniforme de Saint-Venant (rigidez G·J/L).</summary>
    None,

    /// <summary>Empenamento impedido só no nó inicial.</summary>
    Start,

    /// <summary>Empenamento impedido só no nó final.</summary>
    End,

    /// <summary>Empenamento impedido nas duas pontas.</summary>
    Both,
}

/// <summary>
/// Ligação de uma extremidade da barra ao nó, por grau de liberdade local.
/// Cada valor é a rigidez da ligação: <see cref="Rigid"/> (infinita) transmite o esforço integralmente,
/// zero libera o esforço (rótula, apoio deslizante) e um valor positivo é uma ligação semirrígida
/// (força/comprimento para Fx, Fy, Fz; momento/radiano para Mx, My, Mz).
/// </summary>
public sealed record EndConnection(
    double Fx = double.PositiveInfinity,
    double Fy = double.PositiveInfinity,
    double Fz = double.PositiveInfinity,
    double Mx = double.PositiveInfinity,
    double My = double.PositiveInfinity,
    double Mz = double.PositiveInfinity)
{
    /// <summary>Valor de rigidez de uma ligação que transmite o esforço integralmente.</summary>
    public const double RigidStiffness = double.PositiveInfinity;

    /// <summary>Extremidade contínua: transmite todos os esforços.</summary>
    public static EndConnection Rigid { get; } = new();

    /// <summary>Rótula de flexão: libera os dois momentos fletores e mantém a torção.</summary>
    public static EndConnection Pinned { get; } = new(My: 0, Mz: 0);

    /// <summary>Rigidezes na ordem Fx, Fy, Fz, Mx, My, Mz.</summary>
    public IReadOnlyList<double> Stiffnesses => new[] { Fx, Fy, Fz, Mx, My, Mz };
}

/// <summary>
/// Fatores que multiplicam as rigidezes da barra (1 = sem mudança): consideração aproximada da fissuração do
/// concreto na análise global (por exemplo, 0,4·E·I nas vigas e 0,8·E·I nos pilares), ligações que só transmitem
/// parte da rigidez, estudos de sensibilidade. Não mudam o peso nem a massa.
/// </summary>
public sealed record StiffnessModifiers(
    double Axial = 1.0, double BendingY = 1.0, double BendingZ = 1.0, double Torsion = 1.0, double ShearY = 1.0, double ShearZ = 1.0)
{
    /// <summary>O mesmo fator nas duas flexões.</summary>
    public static StiffnessModifiers Bending(double factor) => new(BendingY: factor, BendingZ: factor);

    public IReadOnlyList<double> Values => new[] { Axial, BendingY, BendingZ, Torsion, ShearY, ShearZ };
}

/// <summary>Contato entre a barra e a base elástica na direção z local.</summary>
public enum FoundationContact
{
    /// <summary>A base age nos dois sentidos (não descola).</summary>
    Both,

    /// <summary>Base do lado −z: só reage quando a barra se desloca para −z (viga apoiada no solo, com z para cima).</summary>
    BelowOnly,

    /// <summary>Base do lado +z: só reage quando a barra se desloca para +z.</summary>
    AboveOnly,
}

/// <summary>
/// Base elástica de Winkler ao longo da barra: reação distribuída proporcional ao deslocamento, nos eixos locais
/// (força por unidade de comprimento, por unidade de deslocamento). Age nos dois sentidos (não desliga à tração).
/// </summary>
/// <param name="Ky">Rigidez na direção y local.</param>
/// <param name="Kz">Rigidez na direção z local (numa viga horizontal, a vertical).</param>
/// <param name="Kx">Rigidez ao longo do eixo da barra (atrito lateral).</param>
/// <param name="KyEnd">Rigidez em y na extremidade final; nulo = constante. Com valor, varia linearmente ao longo da barra
/// (por exemplo, solo com rigidez crescente com a profundidade numa estaca).</param>
/// <param name="KzEnd">Rigidez em z na extremidade final; nulo = constante.</param>
/// <param name="KxEnd">Rigidez em x na extremidade final; nulo = constante.</param>
public sealed record ElasticFoundation(
    double Ky = 0.0,
    double Kz = 0.0,
    double Kx = 0.0,
    double? KyEnd = null,
    double? KzEnd = null,
    double? KxEnd = null)
{
    /// <summary>Rigidezes [Kx, Ky, Kz] na posição relativa <paramref name="t"/> (0 = início, 1 = fim da barra).</summary>
    public double[] At(double t) => new[]
    {
        Kx + ((KxEnd ?? Kx) - Kx) * t,
        Ky + ((KyEnd ?? Ky) - Ky) * t,
        Kz + ((KzEnd ?? Kz) - Kz) * t,
    };

    /// <summary>Lado em que a base encosta na barra (só para a rigidez em z local). Padrão: age nos dois sentidos.</summary>
    public FoundationContact Contact { get; init; } = FoundationContact.Both;

    /// <summary>Verdadeiro quando há alguma rigidez de base.</summary>
    public bool IsActive => Kx > 0 || Ky > 0 || Kz > 0 || KxEnd > 0 || KyEnd > 0 || KzEnd > 0;

    /// <summary>Verdadeiro quando alguma rigidez é negativa.</summary>
    public bool HasNegative => Kx < 0 || Ky < 0 || Kz < 0 || KxEnd < 0 || KyEnd < 0 || KzEnd < 0;
}

/// <summary>
/// Barra entre dois nós.
/// <para>
/// Eixos locais (Logan, seção 5.5): x vai da extremidade inicial (I) para a final (J); y = Z global × x
/// (horizontal); z = x × y. Para barra vertical (x paralelo ao Z global), y é o Y global.
/// O ângulo <see cref="RollAngle"/> gira y e z em torno de x (regra da mão direita).
/// </para>
/// <para>
/// Com trechos rígidos (<see cref="OffsetAtStart"/>, <see cref="OffsetAtEnd"/>), a barra deformável vai de
/// nó I + offset até nó J + offset; comprimento, eixos locais, posições de carga e esforços referem-se a esse trecho.
/// </para>
/// </summary>
public sealed class Member
{
    /// <summary>Abaixo deste valor da projeção horizontal do eixo x (unitário), a barra é tratada como vertical.</summary>
    public const double VerticalTolerance = 1e-9;

    public Member(
        int id,
        Node start,
        Node end,
        Section section,
        Material material,
        MemberBehavior behavior = MemberBehavior.Frame)
    {
        Id = id;
        Start = start;
        End = end;
        Section = section;
        Material = material;
        Behavior = behavior;
    }

    public int Id { get; }
    public Node Start { get; }
    public Node End { get; }
    public Section Section { get; private set; }
    public Material Material { get; }
    public MemberBehavior Behavior { get; }

    /// <summary>A mesma barra com outra seção, sem mexer nesta.</summary>
    public Member WithSection(Section section)
    {
        var copy = (Member)MemberwiseClone();
        copy.Section = section;
        return copy;
    }

    /// <summary>Giro da seção em torno do eixo local x, em radianos.</summary>
    public double RollAngle { get; init; }

    /// <summary>Ligação da extremidade inicial ao nó (liberações e ligações semirrígidas).</summary>
    public EndConnection ConnectionAtStart { get; init; } = EndConnection.Rigid;

    /// <summary>Ligação da extremidade final ao nó.</summary>
    public EndConnection ConnectionAtEnd { get; init; } = EndConnection.Rigid;

    /// <summary>Trecho rígido do nó inicial até o começo da barra deformável (componentes globais).</summary>
    public Vector3 OffsetAtStart { get; init; } = Vector3.Zero;

    /// <summary>Trecho rígido do nó final até o fim da barra deformável (componentes globais).</summary>
    public Vector3 OffsetAtEnd { get; init; } = Vector3.Zero;

    /// <summary>Extremidades com empenamento impedido. Exige constante de empenamento Cw na seção.</summary>
    public WarpingRestraint WarpingRestraint { get; init; } = WarpingRestraint.None;

    /// <summary>
    /// Seção na extremidade final, para barra de seção variável; nulo = barra prismática.
    /// A área, a constante de torção e as áreas de cisalhamento variam linearmente da seção inicial à final;
    /// os momentos de inércia seguem <see cref="InertiaVariation"/>.
    /// </summary>
    public Section? SectionAtEnd { get; init; }

    /// <summary>
    /// Seções em pontos intermediários da barra deformável, em ordem (ADR 00192): mísulas nas pontas e altura
    /// variável por trechos. Entre duas seções vizinhas (contando a inicial e a final) as propriedades variam como
    /// em <see cref="SectionAtEnd"/>; duas vizinhas iguais dão um trecho prismático. Com seções intermediárias e
    /// <see cref="SectionAtEnd"/> nulo, a seção final é a inicial (mísulas iguais nas duas pontas). Nulo ou vazio =
    /// sem trechos.
    /// </summary>
    public IReadOnlyList<SectionStation>? SectionStations { get; init; }

    /// <summary>Lei de variação dos momentos de inércia em cada trecho de seção variável.</summary>
    public InertiaVariation InertiaVariation { get; init; } = InertiaVariation.Linear;

    /// <summary>Verdadeiro quando a seção é a mesma em toda a barra.</summary>
    public bool IsPrismatic => SectionAtEnd is null && SectionStations is not { Count: > 0 };

    /// <summary>
    /// As seções ao longo da barra deformável, do início (posição 0) ao fim (posição <see cref="Length"/>), com as
    /// intermediárias de <see cref="SectionStations"/>.
    /// </summary>
    public IReadOnlyList<SectionStation> SectionProfile()
    {
        var profile = new List<SectionStation> { new(0, Section) };
        profile.AddRange(SectionStations ?? Array.Empty<SectionStation>());
        profile.Add(new SectionStation(Length, SectionAtEnd ?? Section));
        return profile;
    }

    /// <summary>
    /// Fator que multiplica G·J/L quando o empenamento está impedido nas extremidades (torção não uniforme de Vlasov,
    /// torque constante na barra). Com λ = √(GJ/ECw):
    /// duas pontas impedidas: 1 / (1 − tanh(λL/2)/(λL/2)); uma ponta: 1 / (1 − tanh(λL)/(λL)).
    /// </summary>
    public static double WarpingFactor(Member m, double length)
    {
        var cw = m.Section.WarpingConstant;
        var gj = m.Material.ShearModulus * m.Section.TorsionConstant;
        if (m.WarpingRestraint == WarpingRestraint.None || cw <= 0 || gj <= 0)
        {
            return 1.0;
        }

        var lambda = Math.Sqrt(gj / (m.Material.ElasticModulus * cw));
        var a = m.WarpingRestraint == WarpingRestraint.Both ? lambda * length / 2 : lambda * length;

        // 1 − tanh(a)/a perde precisão para a pequeno: usa a série a²/3 − 2a⁴/15 + 17a⁶/315.
        var reduction = a < 1e-2
            ? a * a / 3 - 2 * Math.Pow(a, 4) / 15 + 17 * Math.Pow(a, 6) / 315
            : 1 - Math.Tanh(a) / a;
        return 1 / reduction;
    }

    /// <summary>
    /// Seção na posição <paramref name="x"/> da barra deformável: área, torção, empenamento e áreas de cisalhamento
    /// lineares entre as seções vizinhas do <see cref="SectionProfile"/>, inércias pela <see cref="InertiaVariation"/>
    /// (I^(1/n) linear), como o solver integra a barra de seção variável.
    /// </summary>
    public Section SectionAt(double x)
    {
        if (IsPrismatic)
        {
            return Section;
        }

        var profile = SectionProfile();
        var i = 0;
        while (i + 2 < profile.Count && x > profile[i + 1].Position)
        {
            i++;
        }

        var (a, b) = (profile[i], profile[i + 1]);
        var span = b.Position - a.Position;
        var t = span > 0 ? Math.Clamp((x - a.Position) / span, 0, 1) : 0;
        if (t == 0)
        {
            return a.Section;
        }

        if (t == 1)
        {
            return b.Section;
        }

        var n = (int)InertiaVariation;
        double Linear(double u, double v) => u + t * (v - u);
        double Inertia(double u, double v) => Math.Pow(Linear(Math.Pow(u, 1.0 / n), Math.Pow(v, 1.0 / n)), n);
        var (sa, sb) = (a.Section, b.Section);
        return new Section(
            $"{sa.Name}~{sb.Name}", Linear(sa.Area, sb.Area), Inertia(sa.InertiaY, sb.InertiaY), Inertia(sa.InertiaZ, sb.InertiaZ),
            Linear(sa.TorsionConstant, sb.TorsionConstant), Linear(sa.ShearAreaY, sb.ShearAreaY), Linear(sa.ShearAreaZ, sb.ShearAreaZ),
            Linear(sa.WarpingConstant, sb.WarpingConstant)) { AxisOnLocalY = sa.AxisOnLocalY };
    }

    /// <summary>Limite de esforço normal: barra só de tração ou só de compressão.</summary>
    public AxialLimit AxialLimit { get; init; } = AxialLimit.None;

    /// <summary>Fatores de rigidez da barra; nulo = rigidez integral.</summary>
    public StiffnessModifiers? Modifiers { get; init; }

    /// <summary>Base elástica de Winkler ao longo da barra deformável; nulo = sem base elástica.</summary>
    public ElasticFoundation? Foundation { get; init; }

    /// <summary>
    /// Propriedades de projeto para as normas de dimensionamento (flambagem, travamentos, flechas, tipo); nulo = as
    /// padrão. O solver as ignora (formato 7, ADR 0050).
    /// </summary>
    public MemberDesign? Design { get; init; }

    /// <summary>
    /// Critério de projeto de que a barra herda (formato 14, ADR 0058); nulo = a barra guarda tudo em <see cref="Design"/>.
    /// Os valores que valem para a norma saem de <see cref="StructuralModel.EffectiveDesign"/>.
    /// </summary>
    public CriterionLink? Criterion { get; init; }

    /// <summary>
    /// Disposição da seção (ponto de inserção e deslocamentos); nulo = centroide sobre a linha entre os nós. Só muda
    /// a análise quando <see cref="SectionPlacement.AffectsAnalysis"/>, pelo modelo de análise (ADR 0050).
    /// </summary>
    public SectionPlacement? Placement { get; init; }

    /// <summary>
    /// Largura somada à da seção só na área exposta ao vento (m, ≥ 0; formato 45, ADR 0269): cordão de luzes, cabos
    /// presos, revestimento. Não muda rigidez nem peso.
    /// </summary>
    public double WindExtraWidth { get; init; }

    /// <summary>Furos na alma (formato 47, ADR 0271), pela posição ao longo da barra; vazio = sem furos.</summary>
    public IReadOnlyList<MemberWebOpening> WebOpenings { get; init; } = [];

    /// <summary>
    /// Furos com o centro entre <paramref name="x0"/> e <paramref name="x1"/> (o último trecho leva também o da ponta),
    /// com a posição medida a partir de <paramref name="x0"/>: o que fica num trecho quando a barra é dividida.
    /// </summary>
    public IReadOnlyList<MemberWebOpening> WebOpeningsBetween(double x0, double x1, bool last) =>
        WebOpenings.Count == 0 ? [] : WebOpenings.Where(o => o.Position >= x0 && (o.Position < x1 || last))
            .Select(o => o with { Position = o.Position - x0 }).ToList();

    /// <summary>Cópia da barra com outras ligações nas pontas (o resto igual).</summary>
    public Member WithConnections(EndConnection atStart, EndConnection atEnd) => Copy(atStart, atEnd, Modifiers);

    /// <summary>Cópia da barra com outros fatores de rigidez (o resto igual).</summary>
    public Member WithModifiers(StiffnessModifiers? modifiers) => Copy(ConnectionAtStart, ConnectionAtEnd, modifiers);

    /// <summary>Cópia da barra com outros furos na alma (o resto igual).</summary>
    public Member WithWebOpenings(IReadOnlyList<MemberWebOpening> openings) => Copy(ConnectionAtStart, ConnectionAtEnd, Modifiers, openings);

    private Member Copy(EndConnection atStart, EndConnection atEnd, StiffnessModifiers? modifiers, IReadOnlyList<MemberWebOpening>? openings = null) =>
        new(Id, Start, End, Section, Material, Behavior)
        {
            RollAngle = RollAngle,
            ConnectionAtStart = atStart,
            ConnectionAtEnd = atEnd,
            OffsetAtStart = OffsetAtStart,
            OffsetAtEnd = OffsetAtEnd,
            WarpingRestraint = WarpingRestraint,
            SectionAtEnd = SectionAtEnd,
            SectionStations = SectionStations,
            InertiaVariation = InertiaVariation,
            AxialLimit = AxialLimit,
            Modifiers = modifiers,
            Foundation = Foundation,
            Design = Design,
            Criterion = Criterion,
            Placement = Placement,
            WindExtraWidth = WindExtraWidth,
            WebOpenings = openings ?? WebOpenings,
        };

    /// <summary>Posição da extremidade inicial da barra deformável (nó + trecho rígido).</summary>
    public Vector3 StartPoint => new(Start.X + OffsetAtStart.X, Start.Y + OffsetAtStart.Y, Start.Z + OffsetAtStart.Z);

    /// <summary>Posição da extremidade final da barra deformável (nó + trecho rígido).</summary>
    public Vector3 EndPoint => new(End.X + OffsetAtEnd.X, End.Y + OffsetAtEnd.Y, End.Z + OffsetAtEnd.Z);

    /// <summary>Comprimento da barra deformável.</summary>
    public double Length
    {
        get
        {
            var a = StartPoint;
            var b = EndPoint;
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var dz = b.Z - a.Z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
    }

    /// <summary>
    /// Matriz de rotação 3×3 (global → local). Cada linha traz os cossenos diretores de um eixo local
    /// (x, y, z) em relação aos eixos globais.
    /// Guardada na barra (que não muda depois de criada) e compartilhada: só para leitura.
    /// </summary>
    public double[,] LocalAxes() => _axes ??= ComputeLocalAxes();

    private double[,]? _axes;

    private double[,] ComputeLocalAxes()
    {
        var a = StartPoint;
        var b = EndPoint;
        var length = Length;
        var l = (b.X - a.X) / length;
        var m = (b.Y - a.Y) / length;
        var n = (b.Z - a.Z) / length;
        var d = Math.Sqrt(l * l + m * m);

        double[] y, z;
        if (d < VerticalTolerance)
        {
            // Barra vertical: y local = Y global; z = x × y.
            var sign = n >= 0 ? 1.0 : -1.0;
            l = 0;
            m = 0;
            n = sign;
            y = new[] { 0.0, 1.0, 0.0 };
            z = new[] { -sign, 0.0, 0.0 };
        }
        else
        {
            y = new[] { -m / d, l / d, 0.0 };
            z = new[] { -l * n / d, -m * n / d, d };
        }

        if (RollAngle != 0.0)
        {
            var c = Math.Cos(RollAngle);
            var s = Math.Sin(RollAngle);
            var yr = new[] { c * y[0] + s * z[0], c * y[1] + s * z[1], c * y[2] + s * z[2] };
            var zr = new[] { -s * y[0] + c * z[0], -s * y[1] + c * z[1], -s * y[2] + c * z[2] };
            y = yr;
            z = zr;
        }

        return new[,]
        {
            { l, m, n },
            { y[0], y[1], y[2] },
            { z[0], z[1], z[2] },
        };
    }

    public override string ToString() => $"B{Id} (N{Start.Id} → N{End.Id})";
}
