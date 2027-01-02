namespace Reacao.Core.Model;

/// <summary>Plano de uma peça nos eixos locais da barra de referência (8.5, ADR 0160 revisada).</summary>
public enum PartPlane
{
    /// <summary>Plano x–y local (normal em z): a chapa deita ao longo da barra.</summary>
    XY,

    /// <summary>Plano x–z local (normal em y): a chapa fica no plano da alma do perfil em pé.</summary>
    XZ,

    /// <summary>Plano y–z local (normal em x): a chapa corta a barra, como chapa de extremidade ou de base.</summary>
    YZ,
}

/// <summary>
/// Onde fica uma peça ou operação: nos eixos locais da barra <paramref name="Member"/>, com x medido a partir do nó da
/// ligação para dentro da barra (m).
/// </summary>
/// <param name="Member">Barra de referência.</param>
/// <param name="X">Ao longo da barra, a partir do nó.</param>
/// <param name="Y">No y local.</param>
/// <param name="Z">No z local.</param>
/// <param name="Plane">Plano da peça.</param>
/// <param name="Rotation">Giro no próprio plano (rad), em torno da normal.</param>
public sealed record PartPlacement(int Member, double X, double Y, double Z, PartPlane Plane, double Rotation = 0)
{
    /// <summary>Em que a peça encosta (o "Encostada a" do CYPE Connect; formato 25, ADR 0249).</summary>
    public PartContact Against { get; init; }

    /// <summary>Peça em que encosta, quando <see cref="Against"/> = <see cref="PartContact.Part"/>.</summary>
    public int? Part { get; init; }

    /// <summary>Face da barra em que encosta; nula = livre.</summary>
    public PartFace? Face { get; init; }

    /// <summary>Lado da face em que a peça fica (a "Localização").</summary>
    public PartSide Side { get; init; }

    /// <summary>Inclinação do plano da peça (rad) em torno do eixo u, depois do giro no plano (formato 31, ADR 0255).</summary>
    public double Tilt { get; init; }
}

/// <summary>Em que a peça encosta (formato 25).</summary>
public enum PartContact
{
    /// <summary>Solta, só pelos deslocamentos.</summary>
    Free,

    /// <summary>Numa face da barra de referência.</summary>
    Member,

    /// <summary>Noutra peça da ligação.</summary>
    Part,
}

/// <summary>Face da barra (formato 25).</summary>
public enum PartFace
{
    /// <summary>Mesa de cima.</summary>
    TopFlange,

    /// <summary>Mesa de baixo.</summary>
    BottomFlange,

    /// <summary>Alma.</summary>
    Web,

    /// <summary>Topo da barra (a seção na ponta).</summary>
    End,
}

/// <summary>Lado da face (formato 25).</summary>
public enum PartSide
{
    /// <summary>Face anterior (lado positivo da normal).</summary>
    Front,

    /// <summary>Face posterior.</summary>
    Back,
}

/// <summary>Forma da chapa (formato 25).</summary>
public enum PlateShape
{
    /// <summary>Contorno qualquer.</summary>
    Polygon,

    /// <summary>Retângulo centrado na origem do plano, dado por largura e altura.</summary>
    Rectangular,
}

/// <summary>Como o canto da chapa é modificado.</summary>
public enum CornerKind
{
    /// <summary>Chanfro reto.</summary>
    Chamfer,

    /// <summary>Arredondado.</summary>
    Fillet,
}

/// <summary>Canto modificado: vértice do contorno (a partir de 0), tipo e medida (m).</summary>
public sealed record PlateCorner(int Vertex, CornerKind Kind, double Size);

/// <summary>Relação de contato entre duas peças (formato 25).</summary>
public enum ContactKind
{
    /// <summary>Encostam e transmitem compressão.</summary>
    Contact,

    /// <summary>Não se tocam no cálculo.</summary>
    NoContact,

    /// <summary>Soldadas.</summary>
    Welded,
}

/// <summary>Esforços da barra que entram no cálculo da ligação (formato 25).</summary>
[Flags]
public enum ForceComponents
{
    /// <summary>Nenhum.</summary>
    None = 0,

    /// <summary>Normal.</summary>
    N = 1,

    /// <summary>Cortante em y.</summary>
    Vy = 2,

    /// <summary>Cortante em z.</summary>
    Vz = 4,

    /// <summary>Torção.</summary>
    Mx = 8,

    /// <summary>Momento em y.</summary>
    My = 16,

    /// <summary>Momento em z.</summary>
    Mz = 32,

    /// <summary>Todos.</summary>
    All = N | Vy | Vz | Mx | My | Mz,
}

/// <summary>
/// Modelo de cálculo de uma barra da ligação (formato 25): os esforços que entram e a distância do ponto de aplicação
/// da carga até o nó (m; 0 = no nó).
/// </summary>
public sealed record ConnectionMemberModel(int Member, ForceComponents Forces, double LoadDistance = 0);

/// <summary>Uma operação da ligação genérica, aplicada na ordem da lista.</summary>
/// <param name="Id">Número, único na ligação.</param>
public abstract record ConnectionOperation(int Id)
{
    /// <summary>Nome na árvore de operações (formato 25); nulo = a tela gera.</summary>
    public string? Name { get; init; }

    /// <summary>Ligada; desligada fica no arquivo mas sai do 3D e do cálculo (formato 25).</summary>
    public bool Enabled { get; init; } = true;
}

/// <summary>
/// Chapa (ou enrijecedor) de contorno poligonal, nas coordenadas (u, v) do seu plano (m), com espessura para o lado
/// positivo da normal.
/// </summary>
public sealed record PlateOperation(int Id, IReadOnlyList<(double U, double V)> Outline, double Thickness, string Steel, PartPlacement At)
    : ConnectionOperation(Id)
{
    /// <summary>Forma (formato 25). Na retangular o contorno é o de <see cref="Rectangle"/>.</summary>
    public PlateShape Shape { get; init; }

    /// <summary>Cantos modificados (formato 25).</summary>
    public IReadOnlyList<PlateCorner>? Corners { get; init; }

    /// <summary>Largura (extensão em u do contorno, m).</summary>
    public double Width => Outline.Max(p => p.U) - Outline.Min(p => p.U);

    /// <summary>Altura (extensão em v do contorno, m).</summary>
    public double Height => Outline.Max(p => p.V) - Outline.Min(p => p.V);

    /// <summary>Chapa retangular de <paramref name="width"/> × <paramref name="height"/> centrada na origem do plano.</summary>
    public static PlateOperation Rectangle(int id, double width, double height, double thickness, string steel, PartPlacement at) =>
        new(id, RectangleOutline(width, height), thickness, steel, at) { Shape = PlateShape.Rectangular };

    /// <summary>Contorno do retângulo centrado.</summary>
    public static IReadOnlyList<(double U, double V)> RectangleOutline(double width, double height) =>
        [(-width / 2, -height / 2), (width / 2, -height / 2), (width / 2, height / 2), (-width / 2, height / 2)];
}

/// <summary>
/// Enrijecedor na alma da barra (formato 25): posição a partir da ponta junto ao nó (m), espessura, chanfro dos cantos
/// junto às mesas e aço; num lado (<paramref name="Side"/>) ou nos dois. Na barra que apoia, posição negativa passa do
/// nó para a continuação do pilar, a barra alinhada do outro lado (formato 30, ADR 0254).
/// </summary>
public sealed record StiffenerOperation(int Id, int Member, double Position, double Thickness, double Chamfer, string Steel, PartSide Side, bool BothSides)
    : ConnectionOperation(Id);

/// <summary>Relação de contato entre duas peças ou barras da ligação (formato 25; barra como −id desde o 27).</summary>
public sealed record ContactOperation(int Id, int PartA, int PartB, ContactKind Kind) : ConnectionOperation(Id);

/// <summary>Bloco de concreto sob a base (formato 25): planta a × b, altura e f_ck (kN/m²), centrado no nó.</summary>
public sealed record ConcreteBlockOperation(int Id, double A, double B, double H, double Fck) : ConnectionOperation(Id);

/// <summary>Grupo de parafusos perpendicular ao plano de <paramref name="At"/>, atravessando as peças listadas (chapa pelo número; barra como −id, formato 27).</summary>
public sealed record BoltOperation(int Id, BoltGroup Layout, PartPlacement At, IReadOnlyList<int> Parts) : ConnectionOperation(Id);

/// <summary>Solda de filete da peça <paramref name="Part"/> na peça ou barra <paramref name="Target"/>.</summary>
/// <param name="Id">Número.</param>
/// <param name="Part">Peça soldada: número de uma <see cref="PlateOperation"/> ou barra da ligação como −id (formato 30, ADR 0254).</param>
/// <param name="Target">Peça ou barra onde a peça é soldada.</param>
/// <param name="TargetIsMember">O alvo é uma barra do modelo.</param>
/// <param name="Weld">O cordão.</param>
public sealed record WeldOperation(int Id, int Part, int Target, bool TargetIsMember, FilletWeld Weld) : ConnectionOperation(Id);

/// <summary>
/// Furo de diâmetro <paramref name="Diameter"/> (m) na peça <paramref name="Part"/>, no ponto (u, v) do plano dela. Na
/// barra da ligação (−id, abertura no perfil; formato 32, ADR 0256) u é a distância ao nó ao longo da barra e v a
/// medida a partir do eixo na face do <see cref="Face"/>: a altura na alma ou a largura na mesa.
/// </summary>
public sealed record HoleOperation(int Id, int Part, double U, double V, double Diameter) : ConnectionOperation(Id)
{
    /// <summary>Face do perfil onde fica a abertura na barra (formato 32): alma (padrão, nula) ou uma das mesas.</summary>
    public PartFace? Face { get; init; }

    /// <summary>Largura em u da abertura retangular (formato 32); nula = furo circular.</summary>
    public double? Width { get; init; }

    /// <summary>Altura em v da abertura retangular (formato 32); nula = furo circular.</summary>
    public double? Height { get; init; }
}

/// <summary>
/// Perfil adicional (formato 32, ADR 0256): trecho de <paramref name="Length"/> (m) do perfil <paramref name="Profile"/>
/// (designação do catálogo), com o eixo ao longo de u do plano de <paramref name="At"/> e a alma no plano. Peça com
/// número positivo, como a chapa: mísula, console, perfil de enrijecimento.
/// </summary>
public sealed record ProfileOperation(int Id, string Profile, string Steel, double Length, PartPlacement At) : ConnectionOperation(Id);

/// <summary>
/// Plano de referência (formato 32, ADR 0256): o plano de <paramref name="At"/>, sem espessura nem material. Só serve de
/// face para <see cref="CutOperation.Part"/> e <see cref="ExtendOperation.Part"/>.
/// </summary>
public sealed record ReferencePlaneOperation(int Id, PartPlacement At) : ConnectionOperation(Id);

/// <summary>Chumbadores (formato 23): grupo perpendicular ao plano de <paramref name="At"/>, atravessando as peças, com o comprimento de ancoragem no concreto (m).</summary>
public sealed record AnchorOperation(int Id, BoltGroup Layout, PartPlacement At, IReadOnlyList<int> Parts, double Embedment) : ConnectionOperation(Id);

/// <summary>Recorte da mesa de cima (<paramref name="Top"/>) ou de baixo da barra, junto ao nó: comprimento e altura (m).</summary>
public sealed record CopeOperation(int Id, int Member, double Length, double Depth, bool Top) : ConnectionOperation(Id);

/// <summary>
/// Corte reto da barra a <paramref name="Distance"/> do nó (m): o trecho entre o nó e o corte sai. Com
/// <see cref="Part"/>, a barra termina na face dessa peça voltada para ela e <paramref name="Distance"/> é a folga a
/// partir da face (0 = encostada).
/// </summary>
public sealed record CutOperation(int Id, int Member, double Distance) : ConnectionOperation(Id)
{
    /// <summary>Peça que define o plano do corte: chapa pelo número ou barra como −id (formato 29, ADR 0253); nula = corte reto.</summary>
    public int? Part { get; init; }
}

/// <summary>
/// Prolonga a barra <paramref name="Distance"/> (m) além do nó, no sentido contrário ao do <see cref="CutOperation"/>
/// (o "Ajustar barra": por exemplo, o pilar sobe até a mesa de cima da viga; formato 28, ADR 0252).
/// </summary>
public sealed record ExtendOperation(int Id, int Member, double Distance) : ConnectionOperation(Id)
{
    /// <summary>
    /// Peça ou plano de referência até cuja face a barra vai (formato 32, ADR 0256); <see cref="Distance"/> passa a ser a
    /// folga (0 = encostada). Nula = prolongamento pela distância.
    /// </summary>
    public int? Part { get; init; }
}

/// <summary>
/// Ligação genérica (8.5): as barras que chegam ao nó e a lista ordenada de operações. Os modelos prontos (chapa de
/// cisalhamento, cantoneiras, chapa de extremidade) geram estas operações. No arquivo desde o formato 20 (ADR 0244).
/// </summary>
public sealed record GenericConnection : SteelConnection
{
    /// <summary>
    /// Cria a ligação, conferindo as referências das operações. <paramref name="otherMembers"/> são as demais barras que
    /// chegam ao nó (diagonais na cartela, terças no traspasse; formato 31, ADR 0255) e valem nas operações como as duas
    /// principais.
    /// </summary>
    public GenericConnection(int id, int node, int supportingMember, int supportedMember, SupportFace face, IReadOnlyList<ConnectionOperation> operations,
        IReadOnlyList<int>? otherMembers = null)
        : base(id, node, supportingMember, supportedMember, face)
    {
        ArgumentNullException.ThrowIfNull(operations);
        var members = new HashSet<int> { supportingMember, supportedMember };
        if (otherMembers?.Any(m => m <= 0 || !members.Add(m)) == true)
        {
            throw new ArgumentException($"Ligação {id}: barra adicional inválida ou repetida.");
        }

        OtherMembers = otherMembers is { Count: > 0 } ? otherMembers : null;
        members.Remove(0); // apoio na fundação (base como genérica): peças só no pilar
        var seen = new HashSet<int>();
        var plates = new HashSet<int>(); // peças com número: chapas e perfis adicionais
        var planes = new HashSet<int>();
        var stiffeners = new HashSet<int>(); // só o contato soldado chega neles (mesa da viga na chapa de continuidade)
        foreach (var op in operations)
        {
            string Where() => $"Ligação {id}, operação {op.Id}";
            if (!seen.Add(op.Id))
            {
                throw new ArgumentException($"{Where()}: número repetido.");
            }

            switch (op)
            {
                case PlateOperation p:
                    Placement(p.At, Where());
                    if (p.Outline.Count < 3 || !(p.Thickness > 0) || string.IsNullOrWhiteSpace(p.Steel))
                    {
                        throw new ArgumentException($"{Where()}: chapa precisa de três vértices, espessura positiva e aço.");
                    }

                    if (p.Shape == PlateShape.Rectangular && !p.Outline.SequenceEqual(PlateOperation.RectangleOutline(p.Width, p.Height)))
                    {
                        throw new ArgumentException($"{Where()}: chapa retangular com contorno que não é o retângulo centrado.");
                    }

                    if (p.Corners?.Any(c => c.Vertex < 0 || c.Vertex >= p.Outline.Count || !(c.Size > 0)) == true)
                    {
                        throw new ArgumentException($"{Where()}: canto modificado fora do contorno ou sem medida.");
                    }

                    plates.Add(p.Id);
                    break;
                case ProfileOperation pr:
                    Placement(pr.At, Where());
                    if (string.IsNullOrWhiteSpace(pr.Profile) || string.IsNullOrWhiteSpace(pr.Steel) || !(pr.Length > 0) || double.IsInfinity(pr.Length))
                    {
                        throw new ArgumentException($"{Where()}: perfil adicional sem designação, aço ou comprimento.");
                    }

                    plates.Add(pr.Id);
                    break;
                case ReferencePlaneOperation rp:
                    Placement(rp.At, Where());
                    planes.Add(rp.Id);
                    break;
                case StiffenerOperation st:
                    // Posição negativa só na barra que apoia: passa do nó para a continuação do pilar (formato 30).
                    if (!members.Contains(st.Member) || !(st.Thickness > 0) || !double.IsFinite(st.Position) || (st.Position < 0 && st.Member != supportingMember)
                        || !(st.Chamfer >= 0) || string.IsNullOrWhiteSpace(st.Steel))
                    {
                        throw new ArgumentException($"{Where()}: enrijecedor fora das barras da ligação ou sem espessura, posição, chanfro ou aço.");
                    }

                    stiffeners.Add(st.Id);
                    break;
                case ContactOperation ct:
                    if (ct.PartA == ct.PartB || !(Known(ct.PartA) || stiffeners.Contains(ct.PartA)) || !(Known(ct.PartB) || stiffeners.Contains(ct.PartB)))
                    {
                        throw new ArgumentException($"{Where()}: o contato é entre duas peças já criadas ou barras da ligação.");
                    }

                    break;
                case ConcreteBlockOperation cb:
                    if (!(cb.A > 0) || !(cb.B > 0) || !(cb.H > 0) || !(cb.Fck > 0))
                    {
                        throw new ArgumentException($"{Where()}: bloco de concreto sem dimensões ou f_ck.");
                    }

                    break;
                case BoltOperation b:
                    Placement(b.At, Where());
                    if (b.Parts.Count == 0 || !b.Parts.All(Known))
                    {
                        throw new ArgumentException($"{Where()}: os parafusos precisam atravessar peças já criadas ou as barras da ligação.");
                    }

                    if (b.Layout.Rows < 1 || b.Layout.Columns < 1 || !(b.Layout.Diameter > 0))
                    {
                        throw new ArgumentException($"{Where()}: grupo de parafusos sem linhas, colunas ou diâmetro.");
                    }

                    break;
                case WeldOperation w:
                    // Peça: chapa já criada ou barra como −id (formato 30); não pode ser o próprio alvo.
                    if (!Known(w.Part) || (w.TargetIsMember ? !members.Contains(w.Target) || w.Part == -w.Target : !plates.Contains(w.Target) || w.Part == w.Target))
                    {
                        throw new ArgumentException($"{Where()}: a solda precisa ligar uma peça já criada a outra peça ou a uma barra da ligação.");
                    }

                    break;
                case HoleOperation h:
                    if (!Known(h.Part) || !double.IsFinite(h.U) || !double.IsFinite(h.V) || (h.Face is { } holeFace && (h.Part > 0 || holeFace == PartFace.End))
                        || (h.Width is null && h.Height is null ? !(h.Diameter > 0) : !(h.Width > 0) || !(h.Height > 0) || double.IsInfinity(h.Width!.Value + h.Height!.Value)))
                    {
                        throw new ArgumentException($"{Where()}: o furo precisa de uma peça já criada ou barra da ligação e de diâmetro, ou largura e altura, positivos; a face só vale na barra (alma ou mesa).");
                    }

                    break;
                case AnchorOperation a:
                    Placement(a.At, Where());
                    if (a.Parts.Count == 0 || !a.Parts.All(Known))
                    {
                        throw new ArgumentException($"{Where()}: os chumbadores precisam atravessar peças já criadas ou as barras da ligação.");
                    }

                    if (a.Layout.Rows < 1 || a.Layout.Columns < 1 || !(a.Layout.Diameter > 0) || !(a.Embedment > 0))
                    {
                        throw new ArgumentException($"{Where()}: chumbadores sem linhas, colunas, diâmetro ou ancoragem.");
                    }

                    break;
                case CopeOperation r:
                    if (!members.Contains(r.Member) || !(r.Length > 0) || !(r.Depth > 0))
                    {
                        throw new ArgumentException($"{Where()}: recorte fora das barras da ligação ou sem comprimento e altura.");
                    }

                    break;
                case ExtendOperation e:
                    if (!members.Contains(e.Member) || !(e.Part is null ? e.Distance > 0 : e.Distance >= 0) || double.IsInfinity(e.Distance))
                    {
                        throw new ArgumentException($"{Where()}: prolongamento fora das barras da ligação ou sem comprimento.");
                    }

                    if (e.Part is { } upTo && (upTo == -e.Member || !(Known(upTo) || planes.Contains(upTo))))
                    {
                        throw new ArgumentException($"{Where()}: o prolongamento até a peça precisa de uma peça, plano de referência ou outra barra da ligação.");
                    }

                    break;
                case CutOperation c:
                    if (!members.Contains(c.Member) || !(c.Distance >= 0))
                    {
                        throw new ArgumentException($"{Where()}: corte fora das barras da ligação ou com distância negativa.");
                    }

                    if (c.Part is { } by && (by == -c.Member || !(Known(by) || planes.Contains(by))))
                    {
                        throw new ArgumentException($"{Where()}: o corte pela peça precisa de uma peça, plano de referência ou outra barra da ligação.");
                    }

                    break;
            }
        }

        Operations = operations;

        // Peça: chapa já criada pelo número da operação; barra da ligação como −id (formato 27, ADR 0251).
        bool Known(int part) => part > 0 ? plates.Contains(part) : members.Contains(-part);

        void Placement(PartPlacement at, string where)
        {
            if (!members.Contains(at.Member))
            {
                throw new ArgumentException($"{where}: a barra {at.Member} não é da ligação.");
            }

            if (!double.IsFinite(at.Tilt))
            {
                throw new ArgumentException($"{where}: inclinação da peça inválida.");
            }

            if (at.Against == PartContact.Part ? at.Part is not { } part || !plates.Contains(part) : at.Part is not null)
            {
                throw new ArgumentException($"{where}: a peça encosta numa chapa já criada, e só quando \"encostada a\" é peça.");
            }
        }
    }

    /// <summary>Modelo de cálculo por barra (formato 25); barra sem entrada = todos os esforços, no nó.</summary>
    public IReadOnlyList<ConnectionMemberModel>? MemberModels
    {
        get => memberModels;
        init
        {
            if (value?.Any(m => !(m.LoadDistance >= 0) || (m.Member != SupportingMember && m.Member != SupportedMember && OtherMembers?.Contains(m.Member) != true)) == true
                || value?.Select(m => m.Member).Distinct().Count() != value?.Count)
            {
                throw new ArgumentException($"Ligação {Id}: modelo de cálculo de barra fora da ligação, repetido ou com distância negativa.");
            }

            memberModels = value;
        }
    }

    private readonly IReadOnlyList<ConnectionMemberModel>? memberModels;

    /// <inheritdoc/>
    public override SteelConnection WithMembers(Func<int, int> map)
    {
        // Barra como −id nas peças (formato 27); número positivo de peça é uma operação.
        int P(int part) => part < 0 ? -map(-part) : part;
        int? Q(int? part) => part is { } p ? P(p) : null;
        PartPlacement At(PartPlacement a) => a with { Member = map(a.Member), Part = Q(a.Part) };
        ConnectionOperation Op(ConnectionOperation o) => o switch
        {
            PlateOperation x => x with { At = At(x.At) },
            StiffenerOperation x => x with { Member = map(x.Member) },
            ContactOperation x => x with { PartA = P(x.PartA), PartB = P(x.PartB) },
            BoltOperation x => x with { At = At(x.At), Parts = x.Parts.Select(P).ToList() },
            WeldOperation x => x with { Part = P(x.Part), Target = x.TargetIsMember && x.Target > 0 ? map(x.Target) : P(x.Target) },
            HoleOperation x => x with { Part = P(x.Part) },
            ProfileOperation x => x with { At = At(x.At) },
            ReferencePlaneOperation x => x with { At = At(x.At) },
            AnchorOperation x => x with { At = At(x.At), Parts = x.Parts.Select(P).ToList() },
            CopeOperation x => x with { Member = map(x.Member) },
            CutOperation x => x with { Member = map(x.Member), Part = Q(x.Part) },
            ExtendOperation x => x with { Member = map(x.Member), Part = Q(x.Part) },
            _ => o,
        };
        return new GenericConnection(Id, Node, SupportingMember == 0 ? 0 : map(SupportingMember), map(SupportedMember), Face,
            Operations.Select(Op).ToList(), OtherMembers?.Select(map).ToList())
        {
            MemberModels = MemberModels?.Select(m => m with { Member = map(m.Member) }).ToList(),
            Template = Template,
            Generated = MapGenerated(map),
        };
    }

    /// <summary>
    /// Chave do modelo pronto de onde a ligação veio, para a janela dar nome e desenho (formato 32, ADR 0256); nula =
    /// montada à mão. Valores livres, preenchidos pelos geradores.
    /// </summary>
    public string? Template { get; init; }

    /// <summary>Demais barras que chegam ao nó, além da apoiada e da que apoia (formato 31, ADR 0255); nula = nenhuma.</summary>
    public IReadOnlyList<int>? OtherMembers { get; }

    /// <summary>As operações, na ordem em que se aplicam.</summary>
    public IReadOnlyList<ConnectionOperation> Operations { get; }

    /// <summary>A ligação com a operação acrescentada no fim.</summary>
    public GenericConnection With(ConnectionOperation op) =>
        new(Id, Node, SupportingMember, SupportedMember, Face, Operations.Append(op).ToList(), OtherMembers) { MemberModels = MemberModels, Template = Template };

    /// <summary>
    /// A ligação sem a operação <paramref name="id"/>. Recusa (pelo construtor) se outra operação depende dela.
    /// </summary>
    public GenericConnection Without(int id) =>
        new(Id, Node, SupportingMember, SupportedMember, Face, Operations.Where(o => o.Id != id).ToList(), OtherMembers) { MemberModels = MemberModels, Template = Template };
}
