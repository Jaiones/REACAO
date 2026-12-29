namespace Reacao.Editor.Scene;

/// <summary>
/// Faixa da vista: o que está entre <see cref="Min"/> e <see cref="Max"/> ao longo de <see cref="Normal"/> é desenhado
/// normalmente; o resto vira "fantasma" (linha apagada) ou some. Planta usa Z; elevação, Y; corte, X.
/// </summary>
public sealed record ViewRange(Vec3 Normal, double Min, double Max)
{
    public const double Tolerance = 1e-4;

    public bool Contains(Vec3 p)
    {
        var d = Vec3.Dot(p, Normal);
        return d >= Min - Tolerance && d <= Max + Tolerance;
    }

    /// <summary>Faixa de um único plano (um nível, um pórtico).</summary>
    public static ViewRange At(Vec3 normal, double value) => new(normal, value, value);
}

/// <summary>Plano de trabalho para a grade: origem e dois eixos unitários no plano.</summary>
public sealed record WorkPlane(Vec3 Origin, Vec3 AxisA, Vec3 AxisB)
{
    public Vec3 Normal => Vec3.Cross(AxisA, AxisB).Normalized();

    public static WorkPlane Horizontal(double z) => new(new Vec3(0, 0, z), Vec3.UnitX, Vec3.UnitY);

    /// <summary>Plano vertical X–Z em Y dado (elevação).</summary>
    public static WorkPlane FrontAt(double y) => new(new Vec3(0, y, 0), Vec3.UnitX, Vec3.UnitZ);

    /// <summary>Plano vertical Y–Z em X dado (corte).</summary>
    public static WorkPlane SideAt(double x) => new(new Vec3(x, 0, 0), Vec3.UnitY, Vec3.UnitZ);
}

/// <summary>O que entra no desenho (estado só de tela).</summary>
public sealed record DisplayOptions
{
    /// <summary>Mapa de Cp do túnel virtual sobre os panos (<see cref="Results.WindCpMap"/>); vale quando não há mapa de resultados.</summary>
    public Results.ShellMap? WindMap { get; init; }

    /// <summary>Barras cujos diagramas aparecem; nulo, todas (com seleção, só as selecionadas).</summary>
    public IReadOnlySet<int>? DiagramMembers { get; init; }

    /// <summary>Barras em perfil real (extrudadas); desligado, só o eixo.</summary>
    public bool ShowProfiles { get; init; } = true;

    public bool ShowSupports { get; init; } = true;

    public bool ShowNodeNumbers { get; init; }

    /// <summary>Nomes, seções e cargas das vigas e nomes dos pilares, na planta de um nível.</summary>
    public bool ShowPieceNames { get; init; }

    /// <summary>Pontos dos nós; desligado pelo olho do painel Projeto.</summary>
    public bool ShowNodes { get; init; } = true;

    /// <summary>Símbolos das ligações nas pontas das barras: quadrado engastada, bolinha rotulada, triângulo semirrígida.</summary>
    public bool ShowJoints { get; init; } = true;

    public bool ShowGrid { get; init; } = true;

    /// <summary>Setas das cargas do caso da cena.</summary>
    public bool ShowLoads { get; init; }

    /// <summary>Elementos fora da faixa da vista aparecem apagados (senão somem).</summary>
    public bool ShowGhosts { get; init; } = true;

    public ViewRange? Range { get; init; }

    /// <summary>Resultados por cima do modelo (deformada, diagramas e reações), ou nulo.</summary>
    public Results.ResultOverlay? Results { get; init; }

    /// <summary>Barras com a cor da camada (as sem camada ficam com a cor do tema).</summary>
    public bool ShowLayerColors { get; init; } = true;

    /// <summary>Cor de cada barra no lugar da cor da camada (aproveitamento das verificações); nulo: cores normais.</summary>
    public IReadOnlyDictionary<int, uint>? MemberColorOverride { get; init; }

    /// <summary>Plano da grade; nulo usa o horizontal na cota mais baixa do modelo.</summary>
    public WorkPlane? GridPlane { get; init; }

    /// <summary>Elementos da malha das lajes a desenhar por cima (vazio = não mostra a malha).</summary>
    public IReadOnlyList<IReadOnlyList<Vec3>> PlateMesh { get; init; } = [];

    /// <summary>Cortes guardados a marcar, como no Revit: na planta a linha e a faixa, no 3D o plano (ADR 0038).</summary>
    public IReadOnlyList<SectionMark> SectionMarks { get; init; } = [];

    /// <summary>Máscaras de lançamento (DWG) a desenhar por baixo do modelo e a usar no snap, no modelo.</summary>
    public UnderlayGeometry Underlay { get; init; } = UnderlayGeometry.Empty;

    /// <summary>Marcas como na planta (linha e faixa); falso = como no 3D (o plano).</summary>
    public bool SectionMarksInPlan { get; init; }

    /// <summary>
    /// A placa de vídeo desenha os corpos (vista OpenGL, <see cref="SceneMesh"/>): o quadro não monta as faces das
    /// barras em perfil, a parte mais pesada do pintor.
    /// </summary>
    public bool GpuBodies { get; init; }
}

/// <summary>
/// Corte guardado, em planta: linha de <see cref="A"/> a <see cref="B"/> (z ignorado) e profundidade (m). Olha-se para a
/// esquerda de A→B (o primeiro ponto fica à esquerda na vista do corte), e a faixa vai até a profundidade desse lado.
/// </summary>
public sealed record SectionMark(string Name, Vec3 A, Vec3 B, double Depth)
{
    /// <summary>Sentido em que se olha (unitário, horizontal): a esquerda de A→B.</summary>
    public Vec3 Look
    {
        get
        {
            var d = new Vec3(B.X - A.X, B.Y - A.Y, 0).Normalized();
            return new Vec3(-d.Y, d.X, 0);
        }
    }
}

/// <summary>
/// Marca de corte na tela: linha, sentido em que se olha (na tela), faixa da profundidade (planta) e plano (3D).
/// </summary>
/// <summary>Linha da máscara DWG no modelo, com a cor do desenho (0xRRGGBB).</summary>
public sealed record UnderlayLine(Vec3 A, Vec3 B, uint Color);

/// <summary>Texto da máscara DWG no modelo: inserção, altura (m), ângulo no plano (rad), conteúdo e cor.</summary>
public sealed record UnderlayText(Vec3 At, double Height, double Rotation, string Value, uint Color);

/// <summary>Tudo o que as máscaras visíveis desenham.</summary>
public sealed record UnderlayGeometry(IReadOnlyList<UnderlayLine> Lines, IReadOnlyList<UnderlayText> Texts)
{
    public static UnderlayGeometry Empty { get; } = new([], []);

    /// <summary>Arcos e círculos da máscara no modelo (horizontais), para os snaps de centro e tangente (5.4e).</summary>
    public IReadOnlyList<UnderlayCircle> Circles { get; init; } = [];

    /// <summary>Faces do IFC de fundo (só na vista 3D), transparentes.</summary>
    public IReadOnlyList<UnderlayFace> Faces { get; init; } = [];

    /// <summary>Opacidade das faces, de 0 (some) a 1 (cheia).</summary>
    public double FaceOpacity { get; init; } = 0.25;
}

/// <summary>Face do IFC de fundo no modelo: contorno plano e cor 0xRRGGBB.</summary>
public sealed record UnderlayFace(IReadOnlyList<Vec3> Points, uint Color);

/// <summary>Face do IFC de fundo na tela (desenho sem placa de vídeo), com a cor já com a opacidade (0xAARRGGBB).</summary>
public sealed record UnderlayFacePrim(Vec2[] Points, uint Argb);

/// <summary>Arco ou círculo da máscara no modelo: centro e raio (m), no plano horizontal do centro.</summary>
public sealed record UnderlayCircle(Vec3 Center, double Radius);

/// <summary>Trecho da máscara DWG: na tela e no modelo, com a cor.</summary>
public sealed record UnderlayPrim(Vec2 A, Vec2 B, Vec3 WA, Vec3 WB, uint Color = 0x8A94A6);

/// <summary>Texto da máscara na tela: ponto, altura em pixels, ângulo na tela (rad) e cor.</summary>
public sealed record UnderlayTextPrim(Vec2 At, double Size, double Angle, string Value, uint Color);

public sealed record SectionMarkPrim(string Name, Vec2 A, Vec2 B, Vec2 Look, Vec2[] Box, Vec2[]? Plane);

public enum LineKind
{
    Member,

    /// <summary>Barra só à tração (tirante), tracejada no modo de linhas (tela de 07/12).</summary>
    Tie,
    Ghost,
    Grid,
    GridMajor,
}

public enum FaceKind
{
    Member,
    Shell,

    /// <summary>Face externa de um sólido.</summary>
    Solid,

    /// <summary>Face de uma fundação gravada (sapata, bloco ou estaca), só desenho: não responde ao clique.</summary>
    Foundation,

    /// <summary>Nervura ou região maciça da laje; o clique vale para a laje.</summary>
    Slab,

    /// <summary>Face de um lance de escada.</summary>
    Stair,
}

/// <summary>Lance de escada na planta, na tela.</summary>
public sealed record StairPrim(int Id, Vec2[] Outline, IReadOnlyList<(Vec2 A, Vec2 B)> Lines, Vec2 From, Vec2 To, string Label);

/// <summary>Primitiva do corpo do desenho, ordenada pela profundidade (pintor: de trás para a frente).</summary>
public abstract record BodyPrim(double Depth);

/// <summary>Face plana sombreada (0 = escura, 1 = clara). <see cref="Holes"/> usa a regra par-ímpar.</summary>
public sealed record FacePrim(Vec2[] Points, double Shade, FaceKind Kind, int Id, double Depth, IReadOnlyList<Vec2[]>? Holes = null) : BodyPrim(Depth)
{
    /// <summary>Lados com aresta desenhada (lado i vai do ponto i ao i+1); nulo desenha todos. Os trechos de uma face longa só mostram as arestas de fora.</summary>
    public bool[]? Edges { get; init; }

    /// <summary>Face de barra de concreto (cor própria na vista).</summary>
    public bool Concrete { get; init; }
}

/// <summary>Casca pintada pelo mapa de resultados, com a cor já tirada da escala.</summary>
public sealed record MapFacePrim(Vec2[] Points, uint Color, int Id, double Depth) : BodyPrim(Depth);

public sealed record LinePrim(Vec2 A, Vec2 B, LineKind Kind, int Id, double Depth) : BodyPrim(Depth)
{
    /// <summary>Pontas no mundo (linhas da grade), para a vista OpenGL.</summary>
    public (Vec3 A, Vec3 B)? World { get; init; }
}

public sealed record NodePrim(Vec2 P, int Id, bool InRange);

/// <summary>Deformada de uma barra na tela, com o deslocamento real |u| (m) em cada ponto.</summary>
public sealed record DeformedPrim(int MemberId, Vec2[] Points, double[] Magnitudes);

/// <summary>Eixo estrutural na tela: linha tracejada e o nome nas duas pontas (bolinha).</summary>
public sealed record GridAxisPrim(Vec2 A, Vec2 B, string Name);

/// <summary>Nível de referência visto de lado (elevações e cortes): linha horizontal na cota, com nome e cota.</summary>
public sealed record LevelPrim(Vec2 A, Vec2 B, string Name, double Elevation);

/// <summary>Símbolo da ligação de uma ponta de barra, um pouco para dentro da barra a partir do nó.</summary>
public sealed record JointPrim(Vec2 P, Editing.JointKind Kind, int MemberId, int NodeId);

/// <summary>Símbolo de apoio; <see cref="Down"/> é a direção de −Z na tela (zero quando Z aponta para o olho).</summary>
public sealed record SupportPrim(Vec2 P, SupportKind Kind, Vec2 Down, int NodeId);

public sealed record LabelPrim(Vec2 P, string Text);

/// <summary>
/// Viga na planta: nome e seção acima dela e a carga lançada embaixo, no meio e ao longo do eixo. <see cref="Angle"/> (rad)
/// deixa o texto de pé ou lido de baixo para cima; <see cref="Length"/> e <see cref="Half"/> são o comprimento e a
/// meia largura na tela.
/// </summary>
public sealed record BeamLabelPrim(int MemberId, Vec2 P, double Angle, double Length, double Half, string Name, string Section, double Permanent, double Variable);

/// <summary>Pilar cortado na planta: nome, contorno da seção na tela e se morre ou nasce no pavimento.</summary>
public sealed record ColumnLabelPrim(int MemberId, Vec2[] Outline, string Name, ColumnState State);

/// <summary>Seta de carga na tela, com a ponta em <see cref="Head"/>; o rótulo vai perto da cauda.</summary>
/// <summary>Seta de carga; <see cref="Load"/> é a carga do documento (nula nas que os panos mandam às barras).</summary>
public sealed record ArrowPrim(Vec2 Tail, Vec2 Head, int ElementId, bool IsNodal, object? Load = null)
{
    /// <summary>Momento: seta de ponta dupla na direção do vetor do momento.</summary>
    public bool IsMoment { get; init; }
}

/// <summary>Polígono de diagrama (entre o eixo e a curva), com o sinal do trecho para a cor.</summary>
public sealed record DiagramPrim(Vec2[] Points, bool Positive, int MemberId);

/// <summary>Valor de resultado escrito na tela (esforço do diagrama ou reação), com a unidade.</summary>
public sealed record ResultLabelPrim(Vec2 P, double Value, string Unit);

/// <summary>Valor de carga escrito na tela (kN ou kN/m, já com sinal pelo sentido da seta).</summary>
public sealed record LoadLabelPrim(Vec2 P, double Value, bool IsNodal)
{
    /// <summary>Valor de momento (kN·m), para a unidade de exibição.</summary>
    public bool IsMoment { get; init; }

    /// <summary>Ação imposta (temperatura, alongamento, recalque): escrita como "símbolo = valor unidade", sem conversão.</summary>
    public (string Symbol, string Unit)? Imposed { get; init; }

    /// <summary>Linha no mesmo ponto, de cima para baixo.</summary>
    public int Row { get; init; }
}

/// <summary>Elemento atingido por um clique.</summary>
public enum PickKind
{
    Node,
    Member,

    /// <summary>Pano de carga: clique dentro do contorno, quando não há nó nem barra perto.</summary>
    Panel,

    /// <summary>Laje: clique dentro do contorno, quando não há nó, barra nem pano perto.</summary>
    Plate,

    /// <summary>Apoio, pelo número do nó: clique no símbolo (no 3D e nas elevações, abaixo do nó).</summary>
    Support,

    /// <summary>Casca: clique dentro da face, quando não há nó nem barra perto.</summary>
    Shell,

    /// <summary>Carga do caso mostrado: clique numa seta, quando não há nó, apoio nem barra perto.</summary>
    Load,

    /// <summary>Sólido: clique numa face externa, quando não há nó nem barra perto.</summary>
    Solid,

    /// <summary>Lance de escada: clique no símbolo da planta ou numa face, quando não há nó nem barra perto.</summary>
    Stair,
}

/// <summary>Elemento sob o ponto; nas cargas, <see cref="Load"/> é a carga do documento e <see cref="Id"/> o nó ou a barra dela.</summary>
public readonly record struct PickHit(PickKind Kind, int Id, object? Load = null);

/// <summary>
/// Um quadro pronto para pintar: grade de fundo, corpo ordenado de trás para a frente, nós, apoios e rótulos,
/// tudo em pixels. Também responde a cliques (<see cref="Pick"/>).
/// </summary>
public sealed class Frame
{
    public required double Width { get; init; }

    public required double Height { get; init; }

    public required DisplayOptions Options { get; init; }

    public IReadOnlyList<LinePrim> Grid { get; init; } = [];

    public IReadOnlyList<BodyPrim> Body { get; init; } = [];

    public IReadOnlyList<NodePrim> Nodes { get; init; } = [];

    public IReadOnlyList<JointPrim> Joints { get; init; } = [];

    public IReadOnlyList<GridAxisPrim> GridAxes { get; init; } = [];

    public IReadOnlyList<LevelPrim> Levels { get; init; } = [];

    /// <summary>Cruzamentos dos eixos na tela, com o ponto no mundo (atração do cursor).</summary>
    public IReadOnlyList<(Vec2 Screen, Vec3 World)> AxisCrossings { get; init; } = [];

    public IReadOnlyList<SupportPrim> Supports { get; init; } = [];

    public IReadOnlyList<LabelPrim> Labels { get; init; } = [];

    /// <summary>Nomes das vigas e dos pilares na planta (<see cref="DisplayOptions.ShowPieceNames"/>).</summary>
    public IReadOnlyList<BeamLabelPrim> BeamLabels { get; init; } = [];

    /// <inheritdoc cref="BeamLabels"/>
    public IReadOnlyList<ColumnLabelPrim> ColumnLabels { get; init; } = [];

    /// <summary>Sentido de cada laje: setas de duas pontas no meio dela (uma na unidirecional, duas nas demais).</summary>
    public IReadOnlyList<(Vec2 A, Vec2 B, int Id)> PlateSpans { get; init; } = [];

    /// <summary>Cabos de protensão das lajes na tela.</summary>
    public IReadOnlyList<Vec2[]> PlateTendons { get; init; } = [];

    public IReadOnlyList<ArrowPrim> Arrows { get; init; } = [];

    /// <summary>Linhas que unem as caudas das setas das cargas distribuídas.</summary>
    public IReadOnlyList<(Vec2 A, Vec2 B)> LoadLines { get; init; } = [];

    public IReadOnlyList<LoadLabelPrim> LoadLabels { get; init; } = [];

    /// <summary>Panos de carga na tela: contorno, número e carga do caso mostrado (kN/m²).</summary>
    public IReadOnlyList<(Vec2[] Points, int Id, double Load)> Panels { get; init; } = [];

    /// <summary>Lajes na tela: contorno projetado, número e a carga no caso mostrado (kN/m²).</summary>
    public IReadOnlyList<(Vec2[] Points, int Id, double Load, double Thickness, Vec2[][] Openings)> Plates { get; init; } = [];

    /// <summary>Escadas na planta: contorno, espelhos e a linha de subida.</summary>
    public IReadOnlyList<StairPrim> Stairs { get; init; } = [];

    /// <summary>Contornos dos elementos da malha que o cálculo gera (só com "mostrar malha").</summary>
    public IReadOnlyList<Vec2[]> PlateMesh { get; init; } = [];

    /// <summary>Setas de duas pontas no meio de cada pano: para onde a carga caminha (uma direção ou as duas).</summary>
    public IReadOnlyList<(Vec2 A, Vec2 B, int Id)> PanelSpans { get; init; } = [];

    /// <summary>Setas das cargas dos panos no caso mostrado: direção e sentido da força.</summary>
    public IReadOnlyList<ArrowPrim> PanelForces { get; init; } = [];

    /// <summary>Deformada: uma linha por barra.</summary>
    public IReadOnlyList<Vec2[]> DeformedLines { get; init; } = [];

    /// <summary>Deformada com a barra e o |u| real (m) em cada ponto: escala de cores e sonda ao passar o mouse.</summary>
    public IReadOnlyList<DeformedPrim> DeformedTraces { get; init; } = [];

    /// <summary>Topo da escala de cores da deformada (m).</summary>
    public double DeformedMax { get; init; }

    /// <summary>Mapa de cores das cascas desenhado (para a legenda); nulo sem mapa.</summary>
    public Results.ShellMap? Map { get; init; }

    public IReadOnlyList<DiagramPrim> DiagramFills { get; init; } = [];

    /// <summary>Contorno dos diagramas (a curva dos valores).</summary>
    public IReadOnlyList<Vec2[]> DiagramLines { get; init; } = [];

    /// <summary>Setas das reações (força), com a ponta no apoio.</summary>
    public IReadOnlyList<ArrowPrim> ReactionArrows { get; init; } = [];

    public IReadOnlyList<ResultLabelPrim> ResultLabels { get; init; } = [];

    /// <summary>Eixos das barras na tela (para o clique), só os dentro da faixa.</summary>
    public IReadOnlyList<(Vec2 A, Vec2 B, int Id)> MemberAxes { get; init; } = [];

    /// <summary>Cor (ARGB) de cada barra pela camada, quando a opção está ligada; vazio senão.</summary>
    public IReadOnlyDictionary<int, uint> MemberColors { get; init; } = new Dictionary<int, uint>();

    /// <summary>Passo da grade em metros (zero sem grade).</summary>
    public double GridStep { get; init; }

    /// <summary>
    /// Face sob o ponto da tela pela malha 3D (vista OpenGL): a que a placa de vídeo mostra na frente. Nula: as faces do
    /// pintor respondem.
    /// </summary>
    public Func<Vec2, PickHit?>? SurfacePick { get; set; }

    /// <summary>
    /// Seleção por retângulo, só o que está dentro da faixa da vista. Janela (<paramref name="crossing"/> falso, arrasto
    /// da esquerda para a direita): entra o que está inteiro dentro. Cruzada (da direita para a esquerda): entra também
    /// o que só toca o retângulo.
    /// </summary>
    public Editing.SelectionSet SelectInRect(Vec2 a, Vec2 b, bool crossing, Editing.ElementKinds kinds = Editing.ElementKinds.All)
    {
        double x0 = Math.Min(a.X, b.X), x1 = Math.Max(a.X, b.X), y0 = Math.Min(a.Y, b.Y), y1 = Math.Max(a.Y, b.Y);
        bool Inside(Vec2 p) => p.X >= x0 && p.X <= x1 && p.Y >= y0 && p.Y <= y1;

        var nodes = kinds.HasFlag(Editing.ElementKinds.Nodes)
            ? Nodes.Where(n => n.InRange && Inside(n.P)).Select(n => n.Id)
            : [];
        var members = kinds.HasFlag(Editing.ElementKinds.Members)
            ? MemberAxes.Where(m => crossing
                    ? Inside(m.A) || Inside(m.B) || SegmentHitsRect(m.A, m.B, x0, y0, x1, y1)
                    : Inside(m.A) && Inside(m.B))
                .Select(m => m.Id)
            : [];
        // Panos e lajes: na janela, o contorno inteiro dentro; na cruzada, basta tocar (canto dentro, lado cortando o
        // retângulo ou o retângulo dentro do contorno).
        bool Polygon(Vec2[] poly) => crossing
            ? poly.Any(Inside) || poly.Select((q, i) => SegmentHitsRect(q, poly[(i + 1) % poly.Length], x0, y0, x1, y1)).Any(h => h)
                || Contains(poly, new Vec2((x0 + x1) / 2, (y0 + y1) / 2))
            : poly.All(Inside);
        var panels = kinds.HasFlag(Editing.ElementKinds.Panels) ? Panels.Where(x => Polygon(x.Points)).Select(x => x.Id) : [];
        var plates = kinds.HasFlag(Editing.ElementKinds.Plates) ? Plates.Where(x => Polygon(x.Points)).Select(x => x.Id) : [];
        var supports = kinds.HasFlag(Editing.ElementKinds.Supports) ? Supports.Where(x => Inside(x.P)).Select(x => x.NodeId) : [];
        // Cargas: na janela, todas as setas dentro; na cruzada, basta uma tocar.
        var loads = kinds.HasFlag(Editing.ElementKinds.Loads)
            ? Arrows.Where(x => x.Load is not null).GroupBy(x => x.Load!, ReferenceEqualityComparer.Instance)
                .Where(g => crossing
                    ? g.Any(x => Inside(x.Tail) || Inside(x.Head) || SegmentHitsRect(x.Tail, x.Head, x0, y0, x1, y1))
                    : g.All(x => Inside(x.Tail) && Inside(x.Head)))
                .Select(g => g.Key)
            : [];
        var shells = kinds.HasFlag(Editing.ElementKinds.Shells)
            ? Body.OfType<FacePrim>().Where(f => f.Kind == FaceKind.Shell && Polygon(f.Points)).Select(f => f.Id).Distinct()
            : [];
        // Sólido: na janela, todas as faces visíveis dentro; na cruzada, basta uma.
        var solids = kinds.HasFlag(Editing.ElementKinds.Solids)
            ? Body.OfType<FacePrim>().Where(f => f.Kind == FaceKind.Solid).GroupBy(f => f.Id)
                .Where(g => crossing ? g.Any(f => Polygon(f.Points)) : g.All(f => Polygon(f.Points))).Select(g => g.Key)
            : [];
        var stairs = kinds.HasFlag(Editing.ElementKinds.Stairs)
            ? Stairs.Where(s => Polygon(s.Outline)).Select(s => s.Id).Concat(Body.OfType<FacePrim>().Where(f => f.Kind == FaceKind.Stair).GroupBy(f => f.Id)
                .Where(g => crossing ? g.Any(f => Polygon(f.Points)) : g.All(f => Polygon(f.Points))).Select(g => g.Key))
            : [];
        return Editing.SelectionSet.Of(nodes, members, panels, plates, supports, shells, solids, stairs) with { Loads = Editing.SelectionSet.LoadSet(loads) };
    }

    /// <summary>O segmento corta o retângulo (recorte de Liang–Barsky).</summary>
    public static bool SegmentHitsRect(Vec2 a, Vec2 b, double x0, double y0, double x1, double y1)
    {
        double t0 = 0, t1 = 1, dx = b.X - a.X, dy = b.Y - a.Y;
        foreach (var (p, q) in new[] { (-dx, a.X - x0), (dx, x1 - a.X), (-dy, a.Y - y0), (dy, y1 - a.Y) })
        {
            if (Math.Abs(p) < 1e-12)
            {
                if (q < 0)
                    return false;
                continue;
            }

            var r = q / p;
            if (p < 0)
                t0 = Math.Max(t0, r);
            else
                t1 = Math.Min(t1, r);
            if (t0 > t1)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Elemento sob o ponto: o nó mais próximo dentro da tolerância e, se não houver, a barra mais próxima.
    /// Só o que está dentro da faixa da vista responde.
    /// </summary>
    /// <summary>Trechos visíveis da máscara DWG (por baixo do modelo; snap de ponto final, interseção e mais próximo).</summary>
    public IReadOnlyList<UnderlayPrim> Underlay { get; init; } = [];

    /// <summary>Textos visíveis da máscara DWG (só os que dão para ler: pelo menos 4 px de altura).</summary>
    public IReadOnlyList<UnderlayTextPrim> UnderlayTexts { get; init; } = [];

    /// <summary>Faces do IFC de fundo na tela, de trás para a frente.</summary>
    public IReadOnlyList<UnderlayFacePrim> UnderlayFaces { get; init; } = [];

    /// <summary>Marcas de corte guardadas (ADR 0038).</summary>
    public IReadOnlyList<SectionMarkPrim> SectionMarks { get; init; } = [];

    /// <summary>Nome do corte cuja marca está sob o ponto (linha na planta, borda do plano no 3D), ou nulo.</summary>
    public string? PickSectionMark(Vec2 p, double tolerance = 7)
    {
        foreach (var m in SectionMarks)
        {
            if (Vec2.DistanceToSegment(p, m.A, m.B) <= tolerance)
                return m.Name;
            if (m.Plane is { } pl && pl.Select((q, i) => Vec2.DistanceToSegment(p, q, pl[(i + 1) % pl.Length])).Min() <= tolerance)
                return m.Name;
        }

        return null;
    }

    /// <summary>Distância do nó ao meio do símbolo do apoio, em pixels (o desenho tem 13,5 px de altura).</summary>
    public const double SupportSymbolOffset = 9;

    public PickHit? Pick(Vec2 p, double tolerance = 6)
    {
        NodePrim? bestNode = null;
        var bestD = tolerance;
        foreach (var n in Nodes)
        {
            if (!n.InRange)
                continue;
            var d = (n.P - p).Length;
            if (d <= bestD)
            {
                bestD = d;
                bestNode = n;
            }
        }

        if (bestNode is not null)
            return new PickHit(PickKind.Node, bestNode.Id);

        // Apoio: o meio do símbolo fica 9 px abaixo do nó, no sentido de −Z na tela (na planta, no próprio nó).
        SupportPrim? bestSupport = null;
        bestD = SupportSymbolOffset;
        foreach (var s in Supports)
        {
            var d = (s.P + s.Down * SupportSymbolOffset - p).Length;
            if (d <= bestD)
            {
                bestD = d;
                bestSupport = s;
            }
        }

        if (bestSupport is not null)
            return new PickHit(PickKind.Support, bestSupport.NodeId);

        int? bestMember = null;
        bestD = tolerance;
        foreach (var (a, b, id) in MemberAxes)
        {
            var d = Vec2.DistanceToSegment(p, a, b);
            if (d <= bestD)
            {
                bestD = d;
                bestMember = id;
            }
        }

        if (bestMember is { } m)
            return new PickHit(PickKind.Member, m);

        // Seta de carga (a ponta encosta no nó ou na barra, que já responderam acima).
        ArrowPrim? bestArrow = null;
        bestD = tolerance;
        foreach (var a in Arrows)
        {
            var d = a.Load is null ? double.MaxValue : Vec2.DistanceToSegment(p, a.Tail, a.Head);
            if (d <= bestD)
            {
                bestD = d;
                bestArrow = a;
            }
        }

        if (bestArrow is not null)
            return new PickHit(PickKind.Load, bestArrow.ElementId, bestArrow.Load);

        // Escada na planta: o símbolo fica por cima da laje.
        if (Stairs.FirstOrDefault(s => Contains(s.Outline, p)) is { } stair)
            return new PickHit(PickKind.Stair, stair.Id);

        // Face do perfil ou da casca: pela malha 3D na vista OpenGL; senão a da frente, que o pintor desenha por último.
        if (SurfacePick is { } surface)
        {
            if (surface(p) is { } hit)
                return hit;
        }
        else
        {
            for (var i = Body.Count - 1; i >= 0; i--)
            {
                if (Body[i] is FacePrim face && face.Kind != FaceKind.Foundation && Contains(face.Points, p))
                    return new PickHit(face.Kind switch { FaceKind.Member => PickKind.Member, FaceKind.Shell => PickKind.Shell, FaceKind.Slab => PickKind.Plate, FaceKind.Stair => PickKind.Stair, _ => PickKind.Solid }, face.Id);
            }
        }

        // Pano: o menor que contém o ponto (panos sobrepostos, como as águas de um telhado vistas de cima).
        var panel = Panels.Where(x => Contains(x.Points, p)).OrderBy(x => Math.Abs(Area(x.Points))).FirstOrDefault();
        if (panel.Points is not null)
            return new PickHit(PickKind.Panel, panel.Id);
        var plate = Plates.Where(x => Contains(x.Points, p)).OrderBy(x => Math.Abs(Area(x.Points))).FirstOrDefault();
        return plate.Points is null ? null : new PickHit(PickKind.Plate, plate.Id);
    }

    private static bool Contains(Vec2[] poly, Vec2 p)
    {
        var inside = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
        {
            if ((poly[i].Y > p.Y) != (poly[j].Y > p.Y)
                && p.X < (poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X)
                inside = !inside;
        }

        return inside;
    }

    private static double Area(Vec2[] poly)
    {
        var a = 0.0;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            a += poly[j].X * poly[i].Y - poly[i].X * poly[j].Y;
        return a / 2;
    }
}
