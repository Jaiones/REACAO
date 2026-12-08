using Reacao.Catalogs.Sections;

namespace Reacao.Catalogs.Profiles;

/// <summary>Disposição das peças de uma seção composta (documento "Perfis compostos e disposições" do consolidador).</summary>
public enum CompositeArrangement
{
    /// <summary>Perfil sozinho.</summary>
    Single,

    /// <summary>Duas peças formando caixão: I lado a lado com as mesas encostadas, U com as abas para dentro, duas cantoneiras formando um retângulo.</summary>
    DoubleBox,

    /// <summary>Dois U costas com costas, formando um I.</summary>
    DoubleI,

    /// <summary>Dois I em cruz: o segundo girado 90° e cortado na alma, soldado dos dois lados da alma do primeiro.</summary>
    DoubleCross,

    /// <summary>I com chapas laterais fechando as mesas.</summary>
    SidePlates,

    /// <summary>I com chapas de reforço sobre as mesas.</summary>
    FlangePlates,

    /// <summary>Meio perfil: I cortado na alma, vira T.</summary>
    HalfSection,

    /// <summary>Duas cantoneiras costas com costas, formando um T.</summary>
    DoubleTee,

    /// <summary>Duas cantoneiras com as abas verticais para fora, formando um U.</summary>
    DoubleChannel,

    /// <summary>Duas cantoneiras opostas pelos vértices (cantoneiras em estrela; "em cruz" nos formados a frio).</summary>
    DoubleStar,

    /// <summary>Quatro cantoneiras com os vértices no centro, em cruz.</summary>
    QuadrupleCross,

    /// <summary>Quatro cantoneiras nos cantos de um retângulo, com os vértices para fora.</summary>
    QuadrupleBox,

    /// <summary>Quatro cantoneiras formando um I: duas em cima e duas embaixo, costas com costas.</summary>
    QuadrupleI,

    /// <summary>Dois tubos lado a lado.</summary>
    Double,

    /// <summary>Quatro tubos, dois a dois.</summary>
    Quadruple,
}

/// <summary>Forma de ligação entre as peças.</summary>
public enum CompositeConnection
{
    /// <summary>Sem ligação (perfil simples ou meio perfil).</summary>
    None,

    /// <summary>Soldada contínua.</summary>
    Welded,

    /// <summary>Presilhas: chapas discretas ao longo da barra.</summary>
    BattenPlates,

    /// <summary>Chapas contínuas fechando o caixão.</summary>
    ContinuousPlates,

    /// <summary>União genérica: parafusos ou solda descontínua, sem trabalho conjunto na torção.</summary>
    Generic,
}

/// <summary>
/// Dados adicionais da disposição, em milímetros como as cotas do catálogo. Cada disposição usa só os seus
/// (<see cref="CompositeOption.Data"/>); os demais ficam em zero.
/// </summary>
public sealed record CompositeData
{
    /// <summary>Separação entre as peças (chapa de ligação, folga entre as abas); na horizontal nas quádruplas.</summary>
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

    /// <summary>Presilhas: largura, altura, espessura e espaçamento. Não entram nas propriedades da seção.</summary>
    public double BattenWidth { get; init; }

    public double BattenHeight { get; init; }

    public double BattenThickness { get; init; }

    public double BattenSpacing { get; init; }

    /// <summary>Cantoneira com a outra aba encostada (troca a aba vertical pela horizontal).</summary>
    public bool SwapLegs { get; init; }
}

/// <summary>Disposição oferecida para um formato de perfil: as ligações aceitas e os dados adicionais que ela usa.</summary>
public sealed record CompositeOption(CompositeArrangement Arrangement, string Label, IReadOnlyList<CompositeConnection> Connections,
    IReadOnlyList<string> Data);

/// <summary>
/// Seção composta: perfil-base + disposição + forma de ligação + dados adicionais. A área, o centroide, as inércias,
/// os módulos elásticos e plásticos e o contorno saem do contorno montado (as mesmas fórmulas de polígono dos perfis).
/// <para>
/// Torção e empenamento dependem da ligação. Caixão soldado contínuo (ou fechado por chapas contínuas) é seção
/// fechada: J pela fórmula de Bredt na célula formada, pela linha média das paredes, e Cw = 0. Nas demais, J e Cw são
/// a soma das peças abertas, e o centro de cisalhamento fica no centro de simetria do conjunto. Casos com fórmula
/// própria: I com chapas nas mesas (I monossimétrico) e meio perfil (T).
/// </para>
/// <para>
/// shortcut: as disposições abertas soldadas (U em I, cantoneiras em T) também somam J e Cw das peças, o que subestima
/// a rigidez ao empenamento do conjunto soldado; trocar pelo solver setorial de seções ramificadas quando a v0.4 pedir.
/// </para>
/// </summary>
public sealed class CompositeSection : ISectionShape
{
    private SectionProperties? _properties;

    public CompositeSection(CatalogProfile profile, CompositeArrangement arrangement, CompositeConnection connection, CompositeData? data = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        Profile = profile;
        Arrangement = arrangement;
        Connection = connection;
        Data = data ?? new CompositeData();
        var option = OptionsFor(profile.Shape).FirstOrDefault(o => o.Arrangement == arrangement)
            ?? throw new ArgumentException($"A disposição {arrangement} não serve para o perfil {profile.Designation}.", nameof(arrangement));
        if (!option.Connections.Contains(connection))
            throw new ArgumentException($"A ligação {connection} não serve para a disposição {option.Label}.", nameof(connection));
        Option = option;
        _ = Properties; // valida a geometria agora
    }

    public CatalogProfile Profile { get; }
    public CompositeArrangement Arrangement { get; }
    public CompositeConnection Connection { get; }
    public CompositeData Data { get; }
    public CompositeOption Option { get; }

    public string Name => Arrangement == CompositeArrangement.Single
        ? Profile.Designation
        : $"{Option.Label} ({ConnectionLabel(Connection)}) — {Profile.Designation}";

    public SectionProperties Properties => _properties ??= Compute();

    /// <summary>Propriedades de uma peça isolada (o perfil-base), que a norma usa para a esbeltez entre presilhas.</summary>
    public SectionProperties Piece => Arrangement == CompositeArrangement.HalfSection ? Properties : Profile.Properties;

    /// <summary>Indica se a ligação forma seção fechada (J de Bredt, Cw = 0).</summary>
    public bool IsClosed => Arrangement switch
    {
        CompositeArrangement.SidePlates => true,
        CompositeArrangement.DoubleBox => Connection == CompositeConnection.ContinuousPlates
            || (Connection == CompositeConnection.Welded && Data.Separation == 0),
        _ => false,
    };

    /// <summary>Disposições válidas para o formato de perfil, na ordem em que a tela as mostra. A primeira é sempre a simples.</summary>
    public static IReadOnlyList<CompositeOption> OptionsFor(ProfileShape shape)
    {
        const CompositeConnection W = CompositeConnection.Welded, B = CompositeConnection.BattenPlates,
            C = CompositeConnection.ContinuousPlates, G = CompositeConnection.Generic;
        string[] battens = [nameof(CompositeData.BattenWidth), nameof(CompositeData.BattenHeight), nameof(CompositeData.BattenThickness), nameof(CompositeData.BattenSpacing)];
        string[] sep = [nameof(CompositeData.Separation)];
        string[] sep2 = [nameof(CompositeData.Separation), nameof(CompositeData.SeparationY)];
        CompositeOption Opt(CompositeArrangement a, string label, CompositeConnection[] c, params string[][] data) =>
            new(a, label, c, data.SelectMany(d => d).Distinct().ToArray());

        var single = Opt(CompositeArrangement.Single, "Simples", [CompositeConnection.None]);
        return shape switch
        {
            ProfileShape.ParallelFlangeI or ProfileShape.TaperedFlangeI =>
            [
                single,
                Opt(CompositeArrangement.DoubleBox, "Duplo em caixão", [W, B, G], sep, battens),
                Opt(CompositeArrangement.DoubleCross, "Duplo em cruz", [W]),
                Opt(CompositeArrangement.SidePlates, "Com chapas laterais", [W], [nameof(CompositeData.PlateWidth), nameof(CompositeData.PlateThickness)]),
                Opt(CompositeArrangement.FlangePlates, "Com chapas nas mesas", [W],
                    [nameof(CompositeData.PlateWidth), nameof(CompositeData.PlateThickness), nameof(CompositeData.BottomPlateWidth), nameof(CompositeData.BottomPlateThickness)]),
                Opt(CompositeArrangement.HalfSection, "Meio perfil", [CompositeConnection.None], [nameof(CompositeData.CutHeight)]),
            ],
            ProfileShape.TaperedFlangeChannel or ProfileShape.ColdFormedChannel or ProfileShape.ColdFormedLippedChannel =>
            [
                single,
                Opt(CompositeArrangement.DoubleBox, "Duplo em caixão", [W, B, C, G], sep, [nameof(CompositeData.PlateThickness)], battens),
                Opt(CompositeArrangement.DoubleI, "Duplo em I", [W, B, G], sep, battens),
            ],
            ProfileShape.Angle =>
            [
                single,
                Opt(CompositeArrangement.DoubleTee, "Dupla em T", [W, B, G], sep, [nameof(CompositeData.SwapLegs)], battens),
                Opt(CompositeArrangement.DoubleChannel, "Dupla em U", [W, G], sep, [nameof(CompositeData.SwapLegs)]),
                Opt(CompositeArrangement.DoubleStar, "Dupla pelos vértices", [W, B], sep, [nameof(CompositeData.SwapLegs)], battens),
                Opt(CompositeArrangement.DoubleBox, "Dupla em caixa", [W], [nameof(CompositeData.SwapLegs)]),
                Opt(CompositeArrangement.QuadrupleCross, "Quádrupla em cruz", [G, B], sep2, battens),
                Opt(CompositeArrangement.QuadrupleBox, "Quádrupla em caixão", [G, B], sep2, battens),
                Opt(CompositeArrangement.QuadrupleI, "Quádrupla em I", [G, B], sep2, battens),
            ],
            ProfileShape.ColdFormedAngle or ProfileShape.ColdFormedLippedAngle =>
            [
                single,
                Opt(CompositeArrangement.DoubleTee, "Dupla em T", [W, G], sep, [nameof(CompositeData.SwapLegs)]),
                Opt(CompositeArrangement.DoubleChannel, "Dupla em U", [W, G], sep, [nameof(CompositeData.SwapLegs)]),
                Opt(CompositeArrangement.DoubleStar, "Dupla em cruz", [W, G], sep, [nameof(CompositeData.SwapLegs)]),
            ],
            ProfileShape.RectangularTube or ProfileShape.CircularTube =>
            [
                single,
                Opt(CompositeArrangement.Double, "Duplo", [G], sep),
                Opt(CompositeArrangement.Quadruple, "Quádruplo", [G], sep2),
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
        _ => "sem ligação",
    };

    public override string ToString() => Name;

    // ------------------------------------------------------------------ montagem

    /// <summary>Peça posicionada: o perfil, a matriz de giro ou espelho e a posição do centroide.</summary>
    private sealed record Part(ISectionShape Shape, Mat Q, double X, double Y, bool IsPiece)
    {
        public IEnumerable<((double X, double Y)[] Points, bool IsHole)> Loops =>
            Shape.Properties.Contour!.Loops.Select(l => (l.Points.Select(p => Q.Apply(p.X, p.Y, X, Y)).ToArray(), l.IsHole));

        public (double X, double Y) ShearCenter
        {
            get
            {
                var p = Shape.Properties;
                return Q.Apply((p.ShearCenterX ?? p.CentroidX) - p.CentroidX, (p.ShearCenterY ?? p.CentroidY) - p.CentroidY, X, Y);
            }
        }
    }

    /// <summary>Matriz 2 × 2 de giro ou espelho (entradas −1, 0, 1).</summary>
    private readonly record struct Mat(int A, int B, int C, int D)
    {
        public static readonly Mat Identity = new(1, 0, 0, 1), MirrorX = new(-1, 0, 0, 1), MirrorY = new(1, 0, 0, -1),
            Rot180 = new(-1, 0, 0, -1), Rot90 = new(0, -1, 1, 0), Swap = new(0, 1, 1, 0);

        public (double X, double Y) Apply(double x, double y, double tx = 0, double ty = 0) => (A * x + B * y + tx, C * x + D * y + ty);

        public static Mat operator *(Mat m, Mat n) => new(m.A * n.A + m.B * n.C, m.A * n.B + m.B * n.D, m.C * n.A + m.D * n.C, m.C * n.B + m.D * n.D);
    }

    /// <summary>
    /// Posiciona a peça: cada borda informada da envolvente vai para a coordenada dada; sem borda numa direção, a
    /// envolvente fica centrada no zero.
    /// </summary>
    private static Part Place(ISectionShape s, Mat q, double? left = null, double? right = null, double? bottom = null, double? top = null,
        bool piece = true)
    {
        var pts = s.Properties.Contour!.Loops.SelectMany(l => l.Points).Select(p => q.Apply(p.X, p.Y)).ToArray();
        double x0 = pts.Min(p => p.X), x1 = pts.Max(p => p.X), y0 = pts.Min(p => p.Y), y1 = pts.Max(p => p.Y);
        var x = left is { } l ? l - x0 : right is { } r ? r - x1 : -(x0 + x1) / 2;
        var y = bottom is { } b ? b - y0 : top is { } t ? t - y1 : -(y0 + y1) / 2;
        return new Part(s, q, x, y, piece);
    }

    private static Part Plate(double width, double height, double cx, double cy) =>
        new(new RectangleSection(width, height), Mat.Identity, cx, cy, IsPiece: false);

    private SectionProperties Compute()
    {
        if (Arrangement == CompositeArrangement.Single)
            return Profile.Properties;
        Require(Data.Separation >= 0 && Data.SeparationY >= 0, "A separação não pode ser negativa.");

        var s = Profile.Section;
        var p = Profile.Properties;
        double g = Data.Separation * 1e-3, gy = Data.SeparationY * 1e-3;
        var legs = Data.SwapLegs ? Mat.Swap : Mat.Identity;
        var (w, h) = Size(s, Arrangement is CompositeArrangement.DoubleTee or CompositeArrangement.DoubleChannel
            or CompositeArrangement.DoubleStar or CompositeArrangement.DoubleBox && IsAngle ? legs : Mat.Identity);
        List<Part> parts;
        List<(double X, double Y)[]>? clippedLoops = null;

        switch (Arrangement)
        {
            case CompositeArrangement.DoubleBox when IsAngle:
            {
                var t = Mm("t");
                parts = [Place(s, legs, left: 0, bottom: 0), Place(s, Mat.Rot180 * legs, right: w + t, top: h + t)];
                break;
            }
            case CompositeArrangement.DoubleBox when IsChannel:
                Require(Connection != CompositeConnection.Welded || g == 0, "Caixão soldado contínuo pede as peças encostadas (separação zero).");
                parts = [Place(s, Mat.Identity, right: -g / 2), Place(s, Mat.MirrorX, left: g / 2)];
                if (Connection == CompositeConnection.ContinuousPlates)
                {
                    var tp = Mm(nameof(CompositeData.PlateThickness), Data.PlateThickness);
                    var width = 2 * w + g;
                    parts.Add(Plate(width, tp, 0, h / 2 + tp / 2));
                    parts.Add(Plate(width, tp, 0, -h / 2 - tp / 2));
                }
                break;
            case CompositeArrangement.DoubleBox:
                Require(Connection != CompositeConnection.Welded || g == 0, "Caixão soldado contínuo pede as mesas encostadas (separação zero).");
                parts = [Place(s, Mat.Identity, right: -g / 2), Place(s, Mat.Identity, left: g / 2)];
                break;
            case CompositeArrangement.DoubleI:
                parts = [Place(s, Mat.MirrorX, right: -g / 2), Place(s, Mat.Identity, left: g / 2)];
                break;
            case CompositeArrangement.DoubleCross:
            {
                var (d, bf, tw, tf) = (Mm("d"), Mm("bf"), Mm("tw"), Mm("tf"));
                Require(bf <= d - 2 * tf, "O perfil girado não cabe entre as mesas do outro (a mesa é larga demais para a cruz).");
                parts = [Place(s, Mat.Identity)];
                var turned = Place(s, Mat.Rot90);
                clippedLoops = [];
                foreach (var (loop, _) in turned.Loops)
                {
                    clippedLoops.Add(Clip(loop, x => x - tw / 2));
                    clippedLoops.Add(Clip(loop, x => -x - tw / 2));
                }
                break;
            }
            case CompositeArrangement.SidePlates:
            {
                var (d, bf) = (Mm("d"), Mm("bf"));
                var tp = Mm(nameof(CompositeData.PlateThickness), Data.PlateThickness);
                var hp = Data.PlateWidth > 0 ? Data.PlateWidth * 1e-3 : d;
                Require(hp >= d - Mm("tf"), "As chapas laterais precisam cobrir as duas mesas para fechar o caixão.");
                parts = [Place(s, Mat.Identity), Plate(tp, hp, -bf / 2 - tp / 2, 0), Plate(tp, hp, bf / 2 + tp / 2, 0)];
                break;
            }
            case CompositeArrangement.FlangePlates:
            {
                var d = Mm("d");
                double bs = Data.PlateWidth * 1e-3, ts = Data.PlateThickness * 1e-3, bi = Data.BottomPlateWidth * 1e-3, ti = Data.BottomPlateThickness * 1e-3;
                Require(bs >= 0 && ts >= 0 && bi >= 0 && ti >= 0 && (bs * ts > 0 || bi * ti > 0), "Informe a largura e a espessura de pelo menos uma chapa.");
                Require(bs * ts > 0 == (bs > 0 && ts > 0) && bi * ti > 0 == (bi > 0 && ti > 0), "Cada chapa precisa de largura e espessura.");
                parts = [Place(s, Mat.Identity)];
                if (bs * ts > 0) parts.Add(Plate(bs, ts, 0, d / 2 + ts / 2));
                if (bi * ti > 0) parts.Add(Plate(bi, ti, 0, -d / 2 - ti / 2));
                break;
            }
            case CompositeArrangement.HalfSection:
            {
                var (d, tf) = (Mm("d"), Mm("tf"));
                var hc = Mm(nameof(CompositeData.CutHeight), Data.CutHeight);
                Require(hc > tf && hc < d, "O corte precisa ficar na alma, entre a mesa e a outra mesa.");
                parts = [];
                clippedLoops = Place(s, Mat.Identity).Loops.Select(l => Clip(l.Points, y => y - (d / 2 - hc), alongY: true)).ToList();
                break;
            }
            case CompositeArrangement.DoubleTee:
                parts = [Place(s, Mat.MirrorX * legs, right: -g / 2), Place(s, legs, left: g / 2)];
                break;
            case CompositeArrangement.DoubleChannel:
                parts = [Place(s, legs, right: -g / 2), Place(s, Mat.MirrorX * legs, left: g / 2)];
                break;
            case CompositeArrangement.DoubleStar:
                parts = [Place(s, Mat.Rot180 * legs, right: -g / 2), Place(s, legs, left: g / 2)];
                break;
            case CompositeArrangement.QuadrupleCross:
                parts =
                [
                    Place(s, Mat.Identity, left: g / 2, bottom: gy / 2), Place(s, Mat.MirrorX, right: -g / 2, bottom: gy / 2),
                    Place(s, Mat.Rot180, right: -g / 2, top: -gy / 2), Place(s, Mat.MirrorY, left: g / 2, top: -gy / 2),
                ];
                break;
            case CompositeArrangement.QuadrupleBox:
            {
                double W = 2 * w + g, H = 2 * h + gy;
                parts =
                [
                    Place(s, Mat.Rot180, right: W / 2, top: H / 2), Place(s, Mat.MirrorY, left: -W / 2, top: H / 2),
                    Place(s, Mat.Identity, left: -W / 2, bottom: -H / 2), Place(s, Mat.MirrorX, right: W / 2, bottom: -H / 2),
                ];
                break;
            }
            case CompositeArrangement.QuadrupleI:
            {
                var H = 2 * h + gy;
                parts =
                [
                    Place(s, Mat.MirrorY, left: g / 2, top: H / 2), Place(s, Mat.Rot180, right: -g / 2, top: H / 2),
                    Place(s, Mat.Identity, left: g / 2, bottom: -H / 2), Place(s, Mat.MirrorX, right: -g / 2, bottom: -H / 2),
                ];
                break;
            }
            case CompositeArrangement.Double:
                parts = [Place(s, Mat.Identity, right: -g / 2), Place(s, Mat.Identity, left: g / 2)];
                break;
            case CompositeArrangement.Quadruple:
                parts =
                [
                    Place(s, Mat.Identity, right: -g / 2, bottom: gy / 2), Place(s, Mat.Identity, left: g / 2, bottom: gy / 2),
                    Place(s, Mat.Identity, right: -g / 2, top: -gy / 2), Place(s, Mat.Identity, left: g / 2, top: -gy / 2),
                ];
                break;
            default:
                throw new InvalidOperationException($"Disposição sem montagem: {Arrangement}.");
        }

        var outline = new Outline();
        foreach (var part in parts)
            foreach (var (loop, hole) in part.Loops)
                outline.Add(loop.Select(q => new Outline.Corner(q.X, q.Y)).ToArray(), hole);
        foreach (var loop in clippedLoops ?? [])
            outline.Add(loop.Select(q => new Outline.Corner(q.X, q.Y)).ToArray());

        var pieces = parts.Where(x => x.IsPiece).ToList();
        var plates = parts.Where(x => !x.IsPiece).ToList();
        double j, cw;
        (double X, double Y)? sc;
        if (IsClosed)
        {
            j = BredtTorsion(g);
            cw = 0;
            sc = null; // seções fechadas desta lista são simétricas: o centro de cisalhamento é o centroide
        }
        else if (Arrangement == CompositeArrangement.FlangePlates)
            (j, cw, sc) = FlangePlatesTorsion(plates);
        else if (Arrangement == CompositeArrangement.HalfSection)
            (j, cw, sc) = TeeTorsion();
        else
        {
            j = pieces.Sum(x => x.Shape.Properties.J) + plates.Sum(x => x.Shape.Properties.J);
            cw = pieces.Sum(x => x.Shape.Properties.Cw ?? 0);
            sc = (pieces.Average(x => x.ShearCenter.X), pieces.Average(x => x.ShearCenter.Y));
            if (Arrangement == CompositeArrangement.DoubleCross)
            {
                j = 2 * p.J - Math.Pow(Mm("tw"), 4) / 3; // o trecho da alma girada que sai para a cruz
                cw = 2 * (p.Cw ?? 0); // almas pelo centro: cada I empena como sozinho
                sc = (0, 0);
            }
        }

        var built = outline.Build(j, cw, sc);
        return sc is null ? built with { ShearCenterX = built.CentroidX, ShearCenterY = built.CentroidY } : built;
    }

    // ------------------------------------------------------------------ torção

    /// <summary>J de Bredt da célula fechada, pela linha média: 4·Am² / ∮ ds/t.</summary>
    private double BredtTorsion(double g)
    {
        double bc, hc, perimeter;
        if (Arrangement == CompositeArrangement.SidePlates)
        {
            var (d, bf, tf) = (Mm("d"), Mm("bf"), Mm("tf"));
            var tp = Data.PlateThickness * 1e-3;
            (bc, hc) = (bf + tp, d - tf);
            perimeter = 2 * hc / tp + 2 * bc / tf;
        }
        else if (IsAngle)
        {
            var t = Mm("t");
            var (a, b) = AngleLegs();
            (bc, hc) = (b, a);
            perimeter = 2 * (a + b) / t;
        }
        else if (IsChannel)
        {
            var (d, bf, tw, tf) = ChannelDims();
            if (Connection == CompositeConnection.ContinuousPlates)
            {
                var tp = Data.PlateThickness * 1e-3;
                (bc, hc) = (2 * bf + g - tw, d + tp);
                perimeter = 2 * hc / tw + 2 * bc / tp;
            }
            else
            {
                (bc, hc) = (2 * bf - tw, d - tf);
                perimeter = 2 * hc / tw + 2 * bc / tf;
            }
        }
        else
        {
            var (d, bf, tw, tf) = (Mm("d"), Mm("bf"), Mm("tw"), Mm("tf"));
            (bc, hc) = (bf, d - tf); // entre as almas dos dois I encostados
            perimeter = 2 * hc / tw + 2 * bc / tf;
        }
        var am = bc * hc;
        return 4 * am * am / perimeter;
    }

    /// <summary>
    /// I com chapas nas mesas como I monossimétrico de paredes finas: cada mesa com a sua chapa é um grupo de inércia
    /// Iyk em torno da alma; Cw = h0²·I1·I2/(I1 + I2) e o centro de cisalhamento a h0·I1/(I1 + I2) do grupo de baixo.
    /// J soma o perfil e as chapas.
    /// </summary>
    private (double J, double Cw, (double X, double Y) Sc) FlangePlatesTorsion(List<Part> plates)
    {
        var (d, bf, tf) = (Mm("d"), Mm("bf"), Mm("tf"));
        double bs = Data.PlateWidth * 1e-3, ts = Data.PlateThickness * 1e-3, bi = Data.BottomPlateWidth * 1e-3, ti = Data.BottomPlateThickness * 1e-3;
        double If = tf * bf * bf * bf / 12, af = bf * tf;
        // Grupo de cima: mesa (centro em d/2 − tf/2) e chapa (centro em d/2 + ts/2); de baixo, simétrico.
        double i1 = If + ts * bs * bs * bs / 12, i2 = If + ti * bi * bi * bi / 12;
        double a1 = af + bs * ts, a2 = af + bi * ti;
        var y1 = (af * (d / 2 - tf / 2) + bs * ts * (d / 2 + ts / 2)) / a1;
        var y2 = -(af * (d / 2 - tf / 2) + bi * ti * (d / 2 + ti / 2)) / a2;
        var h0 = y1 - y2;
        var j = Profile.Properties.J + plates.Sum(x => x.Shape.Properties.J);
        return (j, h0 * h0 * i1 * i2 / (i1 + i2), (0, y2 + h0 * i1 / (i1 + i2)));
    }

    /// <summary>
    /// Meio perfil (T) de paredes finas: J = (bf·tf³ + h'·tw³)/3, Cw = (bf³·tf³/4 + h'³·tw³)/36 com h' do meio da
    /// mesa à ponta da alma, e o centro de cisalhamento no cruzamento da mesa com a alma.
    /// </summary>
    private (double J, double Cw, (double X, double Y) Sc) TeeTorsion()
    {
        var (d, bf, tw, tf) = (Mm("d"), Mm("bf"), Mm("tw"), Mm("tf"));
        var hc = Data.CutHeight * 1e-3;
        var stem = hc - tf / 2;
        var j = (bf * tf * tf * tf + (hc - tf) * tw * tw * tw) / 3;
        var cw = (Math.Pow(bf * tf, 3) / 4 + Math.Pow(stem * tw, 3)) / 36;
        return (j, cw, (0, d / 2 - tf / 2));
    }

    // ------------------------------------------------------------------ apoio

    private bool IsAngle => Profile.Shape is ProfileShape.Angle or ProfileShape.ColdFormedAngle or ProfileShape.ColdFormedLippedAngle;

    private bool IsChannel => Profile.Shape is ProfileShape.TaperedFlangeChannel or ProfileShape.ColdFormedChannel or ProfileShape.ColdFormedLippedChannel;

    private double Mm(string dimension) => Profile[dimension] * 1e-3;

    private static double Mm(string name, double valueMm)
    {
        Require(valueMm > 0, $"Informe {name} (positivo).");
        return valueMm * 1e-3;
    }

    /// <summary>Aba vertical e aba horizontal da cantoneira, já com a troca de abas.</summary>
    private (double Vertical, double Horizontal) AngleLegs()
    {
        var b = Mm("b");
        var a = Profile.Dimensions.ContainsKey("a") ? Mm("a") : b;
        return Data.SwapLegs ? (b, a) : (a, b);
    }

    /// <summary>Altura, mesa, alma e espessura da mesa do U (formado a frio: bw e t).</summary>
    private (double D, double Bf, double Tw, double Tf) ChannelDims() => Profile.Shape == ProfileShape.TaperedFlangeChannel
        ? (Mm("d"), Mm("bf"), Mm("tw"), Mm("tf"))
        : (Mm("bw"), Mm("bf"), Mm("t"), Mm("t"));

    private static (double W, double H) Size(ISectionShape s, Mat q)
    {
        var pts = s.Properties.Contour!.Loops.SelectMany(l => l.Points).Select(p => q.Apply(p.X, p.Y)).ToArray();
        return (pts.Max(p => p.X) - pts.Min(p => p.X), pts.Max(p => p.Y) - pts.Min(p => p.Y));
    }

    /// <summary>Recorte de um laço pelo semiplano f ≥ 0 (Sutherland-Hodgman), com f linear em x (ou em y).</summary>
    private static (double X, double Y)[] Clip((double X, double Y)[] loop, Func<double, double> f, bool alongY = false)
    {
        var result = new List<(double X, double Y)>();
        for (var i = 0; i < loop.Length; i++)
        {
            var p = loop[i];
            var q = loop[(i + 1) % loop.Length];
            double fp = f(alongY ? p.Y : p.X), fq = f(alongY ? q.Y : q.X);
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
