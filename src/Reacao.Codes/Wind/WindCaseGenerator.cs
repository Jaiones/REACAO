using Reacao.Codes.Nbr;
using Reacao.Core.Model;

namespace Reacao.Codes.Wind;

/// <summary>Um caso de vento gerado, com a direção (graus a partir de +X, anti-horário visto de +Z) e o Cpi usado.</summary>
public sealed record WindCase(LoadCase Case, double Direction, double Cpi);

/// <summary>Resultado da geração: casos, maior pressão dinâmica no topo entre as direções (kN/m²) e avisos para o memorial.</summary>
/// <summary>
/// Edificação vizinha alta (6.4): <paramref name="Side"/> é a direção horizontal, a partir da edificação em estudo, em que
/// ela está (±X ou ±Y), <paramref name="Gap"/> o afastamento s entre as faces confrontantes (m) e
/// <paramref name="Height"/> a altura do topo dela acima da base da edificação em estudo (m).
/// </summary>
public sealed record WindNeighbor(Vector3 Side, double Gap, double Height);

// A abertura dominante (6.3.2.2) é a WindDominantOpening do Core (formato 36, ADR 0260).

public sealed record WindGeneration(IReadOnlyList<WindCase> Cases, double DynamicPressure, IReadOnlyList<string> Warnings, WindMemorial? Memorial = null,
    IReadOnlyList<WindLocalPressure>? LocalPressures = null);

/// <summary>
/// Pressão local de um pano para telhas, vedações e fixações (Cpe médio das Tabelas 6 e 7), separada dos casos do pórtico.
/// <paramref name="Zone"/> é a faixa que governa ("geral" fora das faixas: o menor Ce do pano nas duas direções),
/// <paramref name="Suction"/> a sucção q·(Cpe − Cpi máximo), negativa (para fora), e <paramref name="Pressure"/> a
/// sobrepressão q·(Ce máximo − Cpi mínimo), positiva quando empurra para dentro; q com 0,92·S3 (Nota da Tabela 4) no
/// topo do pano. Valores em kN/m².
/// </summary>
public sealed record WindLocalPressure(int Panel, string Zone, double Cpe, double Suction, double Pressure);

/// <summary>Uma cota do perfil de velocidades: z acima da base (m), S2, Vk (m/s) e q (kN/m²).</summary>
public sealed record WindProfilePoint(double Z, double S2, double Vk, double Q);

/// <summary>
/// Um pano numa direção: tipo (parede, telhado...), tabela de onde veio o coeficiente, zonas que o pano toca, Ce médio na
/// área (já com o fv da vizinhança; na platibanda é o Cf de muro) e q médio na área (kN/m²). Pressão líquida = q·(Ce − Cpi).
/// </summary>
public sealed record WindPanelTrace(double Direction, int Panel, string Kind, string Source, string Zones, double Ce, double Q);

/// <summary>
/// Memorial rastreável do vento (pedido para conferir um caso inteiro à mão): dados de entrada, fatores e perfil de q,
/// coeficientes de cada pano com a tabela de origem. <see cref="ToText"/> monta o texto em PT-BR.
/// </summary>
public sealed record WindMemorial(
    string Code, double V0, double S1, string Category, string Class, int S3Group, double S3, double Eave, double Height,
    double PlanA, double PlanB, IReadOnlyList<double> Cpi, IReadOnlyList<WindProfilePoint> Profile, IReadOnlyList<WindPanelTrace> Panels)
{
    public string ToText()
    {
        var c = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
        var sb = new System.Text.StringBuilder();
        void L(FormattableString f) => sb.AppendLine(f.ToString(c));
        L($"Vento: {Code}");
        L($"V0 = {V0:0.##} m/s; S1 = {S1:0.###}; categoria {Category}, classe {Class}; S3 = {S3:0.##} (grupo {S3Group}).");
        L($"Planta {PlanA:0.##} × {PlanB:0.##} m (a × b), h = {Eave:0.##} m na parede, topo a {Height:0.##} m. Cpi: {string.Join("; ", Cpi.Select(x => x.ToString("0.0#", c)))}.");
        L($"Vk = V0·S1·S2·S3; q = 0,613·Vk² (5.4):");
        foreach (var p in Profile) L($"  z = {p.Z:0.##} m: S2 = {p.S2:0.###}, Vk = {p.Vk:0.##} m/s, q = {p.Q:0.###} kN/m²");
        foreach (var d in Panels.GroupBy(t => t.Direction))
        {
            L($"Vento a {d.Key:0}°:");
            foreach (var t in d) L($"  pano {t.Panel} ({t.Kind}): {t.Source}, zona {t.Zones}, Ce médio = {t.Ce:0.###}, q médio = {t.Q:0.###} kN/m²");
        }
        return sb.ToString();
    }
}

/// <summary>
/// Gera os casos de vento da NBR 6123 sobre os panos de carga (5.1c do roteiro, ADR 0120) para uma edificação de planta
/// retangular alinhada aos eixos X e Y, com paredes verticais e telhado plano, de uma água (inclinada na direção do lado
/// menor, Tabela 8) ou de duas águas com cumeeira paralela ao lado maior. Cada pano recebe uma pressão uniforme na normal (<see cref="LoadDirection.LocalZ"/>): a média de q(z)·(Ce − Cpi)
/// na sua área, com q pela cota nas paredes e no topo no telhado e Ce pela zona de cada ponto. O modelo não é alterado: quem chama decide se acrescenta os casos.
/// </summary>
// Avisos do gerador com vírgula decimal (pt-BR), qualquer que seja a cultura da máquina.
internal static class PtBrWarnings
{
    private static readonly System.Globalization.CultureInfo PtBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");

    public static void AddPt(this List<string> list, FormattableString text) => list.Add(text.ToString(PtBr));
}

// A força de arrasto global (6.1.2) é a WindGlobalDrag do Core (formato 57, ADR 0121).

public static class WindCaseGenerator
{
    private const double Tolerance = 1e-6;

    /// <summary>
    /// Ce mínimo das águas do galpão de duas águas com a/b ≥ 4 e vento perpendicular à cumeeira (túnel virtual, decisão do
    /// João em 26/12): sotavento −0,60 com θ abaixo de 10° e −0,50 a partir de 10°; barlavento −0,50 com θ a partir de 15°.
    /// Só aumenta a sucção: valor da Tabela 7 mais forte fica.
    /// </summary>
    public static (double Leeward, double? Windward) LongShedRoof(double theta) =>
        (theta < 10 - 1e-6 ? -0.60 : -0.50, theta >= 15 - 1e-6 ? -0.50 : null);

    /// <summary>
    /// Coeficiente de atrito (6.1.5) padrão da geração pelos dados do modelo (WindSettings.Friction nulo): 0,04, o de nervuras retangulares transversais
    /// ao vento, a favor da segurança. Na chamada com parâmetros, o atrito só entra
    /// quando quem chama passa o Cf: 0,01 sem nervuras transversais, 0,02 com ondulações, 0,04 com nervuras retangulares.
    /// </summary>
    public const double DefaultFriction = 0.04;

    /// <summary>Gera os casos com os dados de vento gravados no modelo (<see cref="StructuralModel.Wind"/>, formato 15).</summary>
    public static WindGeneration Generate(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var w = model.Wind ?? throw new InvalidOperationException("O modelo não tem dados de vento.");
        var errors = w.Validate();
        if (errors.Count > 0) throw new InvalidOperationException(string.Join(" ", errors));
        var code = w.Edition switch
        {
            "NBR6123:2023" => Nbr6123.Edition2023,
            "NBR6123:1988" => Nbr6123.Edition1988,
            _ => throw new InvalidOperationException($"Edição \"{w.Edition}\" da NBR 6123 não cadastrada."),
        };
        var (neighbors, skipped) = Neighbors(model, w.Panels);
        var g = Generate(
            model, code, w.V0, w.S1, Enum.Parse<TerrainCategory>(w.Category),
            w.BuildingClass is null ? null : Enum.Parse<BuildingClass>(w.BuildingClass), w.S3Group, w.Cpi, w.Directions, w.Panels,
            neighbors: neighbors, friction: w.Friction ?? DefaultFriction, eccentric: w.Eccentric, opening: w.DominantOpening, isolatedFriction: w.IsolatedFriction, globalDrag: w.GlobalDrag);
        return skipped.Count == 0 ? g : g with { Warnings = [.. g.Warnings, .. skipped] };
    }

    /// <summary>
    /// Edificações vizinhas do arquivo (formato 41) como vizinhos da 6.4.4: lado ±X ou ±Y pelo afastamento entre o
    /// retângulo envolvente dos panos e o do contorno da vizinha, que precisam se confrontar (projeções sobrepostas no
    /// outro eixo); altura do topo dela medida da base dos panos. Vizinha de canto (sem face confrontante) fica de fora, com aviso.
    /// </summary>
    /// <summary>
    /// Cpi de abertura dominante na faixa de alta sucção com razão ≥ 6 (face praticamente aberta). A tabela de 6.3.2.2
    /// para em −0,9; no túnel virtual (galpão com o oitão aberto, vento a 90°, malhas grossa e média) a sucção interna
    /// ficou entre −1,0 e −1,1. Ajuste a favor da segurança, decidido pelo João (ADR 0120, decisão 21).
    /// </summary>
    public const double OpenFaceSuctionCpi = -1.1;

    // Descrições dos casos com vírgula decimal, como o resto do memorial; o nome do caso fica com ponto (entra nas
    // combinações e nos arquivos gravados).
    private static readonly System.Globalization.CultureInfo PtBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");

    private static double HighSuctionCpi(Nbr6123 code, double ratio) =>
        ratio >= 6 ? OpenFaceSuctionCpi : code.Coefficients.InternalPressure(Permeability.DominantOpeningHighSuction, ratio)[0];

    /// <summary>Vizinhos do arquivo (formato 41) como <see cref="WindNeighbor"/> da 6.4.4, e os que ficam de fora, com o motivo.</summary>
    public static (List<WindNeighbor> Neighbors, List<string> Skipped) Neighbors(StructuralModel model, IReadOnlyList<int>? panels)
    {
        var (list, skipped) = (new List<WindNeighbor>(), new List<string>());
        var pts = model.LoadPanels.Where(p => panels is null || panels.Contains(p.Id)).SelectMany(p => p.Outline).ToList();
        if (pts.Count == 0) return (list, skipped);
        var (x0, x1, y0, y1, z0) = (pts.Min(p => p.X), pts.Max(p => p.X), pts.Min(p => p.Y), pts.Max(p => p.Y), pts.Min(p => p.Z));
        var k = 0;
        foreach (var n in model.NeighborBuildings)
        {
            k++;
            var f = n.Footprint;
            var (nx0, nx1, ny0, ny1) = (f.Min(p => p.X), f.Max(p => p.X), f.Min(p => p.Y), f.Max(p => p.Y));
            var top = f[0].Z + n.Height - z0;
            // afastamento por lado; positivo = livre entre as faces
            var gaps = new (Vector3 Side, double Gap, bool Faces)[]
            {
                (new Vector3(1, 0, 0), nx0 - x1, ny0 < y1 && ny1 > y0),
                (new Vector3(-1, 0, 0), x0 - nx1, ny0 < y1 && ny1 > y0),
                (new Vector3(0, 1, 0), ny0 - y1, nx0 < x1 && nx1 > x0),
                (new Vector3(0, -1, 0), y0 - ny1, nx0 < x1 && nx1 > x0),
            };
            var side = gaps.Where(g => g.Gap >= 0 && g.Faces).OrderBy(g => g.Gap).FirstOrDefault();
            if (side.Faces) list.Add(new WindNeighbor(side.Side, side.Gap, top));
            else skipped.Add($"Edificação vizinha {k}: sem face confrontante com a edificação (de canto ou sobreposta), fica fora do fator de vizinhança (6.4.4).");
        }
        return (list, skipped);
    }

    public static WindGeneration Generate(
        StructuralModel model, Nbr6123 code, double v0, double s1, TerrainCategory category, BuildingClass? buildingClass,
        int s3Group, IReadOnlyList<double> cpi, IReadOnlyList<double>? directions = null, IReadOnlyList<int>? panels = null,
        IReadOnlyList<WindNeighbor>? neighbors = null, double friction = 0, bool eccentric = false,
        WindDominantOpening? opening = null, double? isolatedFriction = null, WindGlobalDrag? globalDrag = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(code);
        if (!(friction >= 0)) throw new ArgumentOutOfRangeException(nameof(friction), "O coeficiente de atrito não pode ser negativo.");
        if (isolatedFriction is { } fi && !(fi >= 0 && fi < 1))
            throw new ArgumentOutOfRangeException(nameof(isolatedFriction), "O coeficiente de atrito da cobertura isolada deve ficar entre 0 e 1.");
        if (cpi is null || cpi.Count == 0) throw new ArgumentException("Informe ao menos um Cpi.", nameof(cpi));
        if (globalDrag is not null && (globalDrag.AlongX is { } gx && !(gx > 0) || globalDrag.AlongY is { } gy && !(gy > 0)))
            throw new ArgumentOutOfRangeException(nameof(globalDrag), "O coeficiente de arrasto informado deve ser positivo.");
        if (opening is not null && !(opening.Ratio > 0)) throw new ArgumentOutOfRangeException(nameof(opening), "A razão de áreas da abertura dominante deve ser positiva.");
        directions ??= [0, 90, 180, 270];
        if (directions.Any(d => Math.Abs(Math.IEEERemainder(d, 90)) > Tolerance))
            throw new ArgumentException("Só direções múltiplas de 90°: a planta retangular segue as Tabelas 6 e 7.", nameof(directions));

        var selected = model.LoadPanels.Where(p => panels is null || panels.Contains(p.Id)).OrderBy(p => p.Id).ToList();
        if (selected.Count == 0) throw new ArgumentException("Nenhum pano de carga para receber o vento.", nameof(panels));

        var warnings = new List<string>();
        // Piso interno (laje de pavimento com outra cobertura em cima): não é cobertura e não pega vento. Com todos os panos
        // no vento, as lajes dos andares recebiam a sucção do telhado e as paredes acima do 1º piso viravam platibanda.
        var interior = InteriorPanels(selected);
        if (interior.Count > 0 && interior.Count < selected.Count)
        {
            selected = selected.Except(interior).ToList();
            warnings.AddPt($"Piso interno: {interior.Count} pano(s) horizontal(is) com cobertura em cima ficam sem vento (não são cobertura): {string.Join(", ", interior.Take(12).Select(p => $"P{p.Id}"))}{(interior.Count > 12 ? "…" : "")}.");
        }
        foreach (var (side, top, needed) in UncoveredFaces(selected))
            warnings.AddPt($"Fachada {side} {(top is { } t ? $"com panos só até {t:0.##} m, abaixo da cobertura ({needed:0.##} m)" : "sem pano de parede")}: o vento que bate nela não tem onde agir, e a força dessa direção sai só com as outras faces. Contra a segurança: lance os panos dessa fachada e inclua-os no vento; se ela é aberta, lance o pano e informe-o como abertura dominante.");
        if (code.Status != DataStatus.Reviewed) warnings.AddPt($"DADOS_A_CONFERIR: os dados da {code.Designation}:{code.Edition} ainda não foram conferidos.");

        var info = selected.Select(p => (Panel: p, Normal: PlaneGeometry.Normal(p.Outline), Center: Centroid(p.Outline))).ToList();
        var walls = info.Where(i => Math.Abs(i.Normal.Z) < 0.05).ToList();
        var roofs = info.Except(walls).ToList();
        // Parede inteira acima da cobertura: platibanda, ou face vertical de telhado múltiplo (Tabela 12). Fica fora da
        // altura h; sem telhado múltiplo, é platibanda (sem ar interno atrás) e recebe a força de muro (7.1), sem Cpi.
        var roofBase = roofs.Select(i => i.Panel.Outline.Min(p => p.Z)).DefaultIfEmpty(double.PositiveInfinity).Min();
        var aboveRoof = walls.Where(i => i.Panel.Outline.Min(p => p.Z) >= roofBase - 1e-6).ToList();
        if (aboveRoof.Count == walls.Count) aboveRoof.Clear();

        // Planta pelas paredes: o que o telhado passa além delas é beiral (Nota 1 da Tabela 7).
        var points = selected.SelectMany(p => p.Outline).ToList();
        var plan = walls.Count > 0 ? walls.SelectMany(w => w.Panel.Outline).ToList() : points;
        var (x0, x1, y0, y1) = (plan.Min(p => p.X), plan.Max(p => p.X), plan.Min(p => p.Y), plan.Max(p => p.Y));
        var (z0, zTop) = (points.Min(p => p.Z), points.Max(p => p.Z));
        var center = new Vector3((x0 + x1) / 2, (y0 + y1) / 2, (z0 + zTop) / 2);
        var (lx, ly, height) = (x1 - x0, y1 - y0, zTop - z0);
        if (lx <= Tolerance || ly <= Tolerance || height <= Tolerance) throw new ArgumentException("Os panos não formam um volume.", nameof(panels));
        var longAlongX = lx >= ly;
        var (a, b) = longAlongX ? (lx, ly) : (ly, lx);
        (Vector3 Point, Vector3 Outward)? Overhang(Vector3 p)
        {
            var (ex, ey) = (p.X < x0 ? p.X - x0 : p.X > x1 ? p.X - x1 : 0, p.Y < y0 ? p.Y - y0 : p.Y > y1 ? p.Y - y1 : 0);
            if (Math.Abs(ex) < 1e-3 && Math.Abs(ey) < 1e-3) return null;
            var under = new Vector3(Math.Clamp(p.X, x0, x1), Math.Clamp(p.Y, y0, y1), p.Z);
            return Math.Abs(ex) >= Math.Abs(ey) ? (under, new Vector3(Math.Sign(ex), 0, 0)) : (under, new Vector3(0, Math.Sign(ey), 0));
        }
        // Planta em L, T, U: cada ponto em planta está dentro se cruza um número ímpar de paredes (as que passam na cota
        // dele) indo para +X. A face externa de uma parede é o lado de fora dessa planta; sem contorno fechado, o lado
        // oposto ao centro do retângulo envolvente.
        var segments = walls.Select(i =>
        {
            var d = Unit(new Vector3(-i.Normal.Y, i.Normal.X, 0));
            var o = i.Panel.Outline;
            return (A: o.MinBy(p => Vector3.Dot(p, d)), B: o.MaxBy(p => Vector3.Dot(p, d)), Z0: o.Min(p => p.Z), Z1: o.Max(p => p.Z));
        }).ToList();
        bool InPlan(Vector3 p)
        {
            var inside = false;
            foreach (var (pa, pb, za, zb) in segments)
                if (p.Z >= za && p.Z < zb && (pa.Y > p.Y) != (pb.Y > p.Y) && p.X < pa.X + (p.Y - pa.Y) * (pb.X - pa.X) / (pb.Y - pa.Y))
                    inside = !inside;
            return inside;
        }
        Vector3 Outward(Vector3 normal, Vector3 centroid)
        {
            var step = new Vector3(normal.X, normal.Y, 0) * 0.01;
            var (plus, minus) = (InPlan(centroid + step), InPlan(centroid - step));
            if (plus != minus) return plus ? normal * -1 : normal;
            return Vector3.Dot(normal, centroid - center) >= 0 ? normal : normal * -1;
        }
        // Paredes que não estão no contorno do retângulo envolvente: as do canto reentrante de L, T e U.
        // Fachada no mesmo plano, com pano que chega ao chão embaixo (prédio com um pano por pavimento): a parede é de fachada.
        bool Grounded((LoadPanel Panel, Vector3 Normal, Vector3 Center) i)
        {
            if (i.Panel.Outline.Min(p => p.Z) <= z0 + 1e-3) return true;
            var n = Unit(new Vector3(i.Normal.X, i.Normal.Y, 0));
            var t = new Vector3(-n.Y, n.X, 0);
            var (lo, hi) = (i.Panel.Outline.Min(p => Vector3.Dot(p, t)), i.Panel.Outline.Max(p => Vector3.Dot(p, t)));
            return walls.Any(j => j.Panel.Outline.Min(p => p.Z) <= z0 + 1e-3
                && Math.Abs(Math.Abs(Vector3.Dot(Unit(new Vector3(j.Normal.X, j.Normal.Y, 0)), n)) - 1) < 1e-6
                && Math.Abs(Vector3.Dot(j.Center - i.Center, n)) < 1e-3
                && j.Panel.Outline.Max(p => Vector3.Dot(p, t)) > lo + 1e-3 && j.Panel.Outline.Min(p => Vector3.Dot(p, t)) < hi - 1e-3);
        }
        var reentrant = walls.Where(i =>
            {
                if (!Grounded(i)) return false; // parede sem chão (água vertical de shed, andar recuado)
                var n = Outward(i.Normal, i.Center);
                var edge = n.X > 0.5 ? x1 : n.X < -0.5 ? x0 : n.Y > 0.5 ? y1 : n.Y < -0.5 ? y0 : double.NaN;
                return !double.IsNaN(edge) && Math.Abs((Math.Abs(n.X) > 0.5 ? i.Center.X : i.Center.Y) - edge) > 1e-3;
            }).Select(i => i.Panel).ToHashSet();
        var nonRectangular = reentrant.Count > 0;
        if (globalDrag is not null && nonRectangular)
            throw new ArgumentException("A força de arrasto global (6.1.2, Figuras 4 e 5) vale para planta retangular; esta planta tem canto reentrante.", nameof(globalDrag));
        // Ca por eixo do vento: informado, ou da Figura 4 (ℓ1 = face batida, ℓ2 = profundidade).
        var dragCa = new Dictionary<bool, double>();
        if (globalDrag is not null)
        {
            foreach (var alongX in new[] { true, false })
            {
                var (l1, l2) = alongX ? (ly, lx) : (lx, ly);
                var given = alongX ? globalDrag.AlongX : globalDrag.AlongY;
                var axis = alongX ? "X" : "Y";
                if (given is { } g) { dragCa[alongX] = g; warnings.AddPt($"Força de arrasto global, vento em {axis}: Ca = {g:0.0#} informado."); continue; }
                var (ratio, slender) = (l1 / l2, height / l1);
                var ca = Math.Round(BuildingDrag.LowTurbulence(ratio, slender), 2);
                dragCa[alongX] = ca;
                var outside = ratio < BuildingDrag.MinRatio || ratio > BuildingDrag.MaxRatio || slender > BuildingDrag.MaxSlenderness
                    ? " Fora dos limites da figura: lido na borda; confira." : "";
                var turbulence = "";
                if (globalDrag.HighTurbulence)
                    turbulence = l2 / l1 <= 1.0 / 3 || height > 80
                        ? $" Alta turbulência pedida, mas 6.1.3.1 não vale ({(height > 80 ? "altura acima de 80 m" : "profundidade/largura até 1/3")}): Figura 4."
                        : " Alta turbulência declarada (6.1.3.1): a Figura 5 ainda não está digitalizada, fica a Figura 4, a favor da segurança.";
                warnings.AddPt($"Força de arrasto global, vento em {axis}: ℓ1/ℓ2 = {ratio:0.##}, h/ℓ1 = {slender:0.##}, Ca = {ca:0.00} pela Figura 4 (6.1.2, baixa turbulência).{turbulence}{outside}");
            }
            warnings.AddPt($"Força de arrasto global (6.1.2): a fachada de barlavento recebe Ca·q(z), as outras paredes nenhuma pressão e nenhum Cpi; a cobertura segue as tabelas de Ce com Cpi.");
        }
        if (nonRectangular)
            warnings.Add("Planta não retangular: a norma só traz a retangular; cada parede recebe o Ce da Tabela 6 do retângulo envolvente pelo lado para onde olha e pela distância à borda de barlavento, e toda zona de sucção da cobertura recebe a maior sucção da tabela nessa direção (no túnel virtual, a cobertura de L e U deu −0,73 a −0,82 contra −0,67 do retângulo). As paredes do canto reentrante que não olham para o vento recebem −0,60 (túnel: −0,14 a −0,57 contra −0,30 da tabela); a que olha para o vento dentro do vão pode ter sucção (túnel: −0,20 no U) e a paralela ao vento junto à ala, pressão (+0,16 no T): nas direções com essas paredes sai um caso alternativo \"canto\" com o sinal trocado nelas (Ce de sotavento ou de barlavento da Tabela 6). Confira a planta em L, T ou U pelo túnel virtual OpenFOAM.");
        if (walls.Count > 0 && roofs.Any(r => r.Panel.Outline.Any(p => Overhang(p) is not null)))
            warnings.Add("Beiral: a face de baixo recebe o Ce da parede logo abaixo (Nota 1 da Tabela 7), no lugar do Cpi.");
        if (walls.Count == 0 && neighbors is { Count: > 0 })
            warnings.Add("Vizinhança ignorada: a cobertura isolada (7.2) não tem fator de vizinhança na norma.");
        if (walls.Count == 0)
            return IsolatedRoof(model, code, v0, s1, category, buildingClass, s3Group, directions, roofs, center, warnings, isolatedFriction);
        // Altura da parede (h das Tabelas 6 a 8): topo horizontal mais alto das paredes. O oitão sobe até a cumeeira
        // pelas bordas inclinadas, que não contam; sem borda horizontal no topo, vale o ponto mais alto do pano.
        var eave = walls.Except(aboveRoof).Max(w => WallTop(w.Panel.Outline)) - z0;

        // q varia com a cota (S2 em z) nas paredes; o telhado usa q no topo. Cada pano recebe a média de q·(Ce − Cpi) na
        // sua área, que conserva a resultante quando o pano cruza zonas de Ce ou faixas de altura.
        var cls = buildingClass ?? code.ClassFor(Math.Max(a, height));
        var s3 = code.S3(s3Group).Value;
        double QAt(Func<double, double> s2, double z) => code.DynamicPressure(code.CharacteristicSpeed(v0, s1, s2(Math.Max(z - z0, Tolerance)), s3));
        Func<double, double> classS2 = z => code.S2(category, cls, z).Value;
        var q = QAt(classS2, zTop);
        var profile = Levels(height, eave).Select(z =>
        {
            var s2z = classS2(Math.Max(z, Tolerance));
            var vk = code.CharacteristicSpeed(v0, s1, s2z, s3);
            return new WindProfilePoint(z, s2z, vk, code.DynamicPressure(vk));
        }).ToList();
        var trace = new List<WindPanelTrace>();
        warnings.AddPt($"q = {q:0.###} kN/m² no topo ({height:0.##} m), categoria {category}, classe {cls}; nas paredes q varia com a cota. Pano que cruza zonas de Ce ou faixas de altura recebe a média na área (a resultante se conserva; divida o pano para ver o pico local).");

        // 9.1: com T1 > 1 s vale o vento dinâmico, que o gerador não aplica. T1 pelas expressões da Tabela 31.
        if (code.Raw.Dinamico is not null)
        {
            // tipos da Tabela 31 pelo material das barras (concreto, aço, madeira); sem material informado, todos.
            var kinds = model.Members.Select(m => m.Material.Kind).Where(k => k != MaterialKind.Unspecified).ToHashSet();
            bool Fits(DynamicBuildingType t) => kinds.Count == 0
                || t.Id.Contains("concreto") && (kinds.Contains(MaterialKind.CastInPlaceConcrete) || kinds.Contains(MaterialKind.PrecastConcrete))
                || t.Id.Contains("aco") && kinds.Contains(MaterialKind.Steel)
                || t.Id.Contains("madeira") && kinds.Contains(MaterialKind.Timber);
            var slow = new DynamicWind(code).BuildingTypes.Where(t => Fits(t) && t.Period is not null && t.Period(height) > code.Raw.Dinamico.Limites.PeriodoSemEfeito).ToList();
            if (slow.Count > 0)
                warnings.AddPt($"Altura de {height:0.#} m: pela Tabela 31, T1 passa de {code.Raw.Dinamico.Limites.PeriodoSemEfeito:0.#} s em {string.Join("; ", slow.Select(t => $"{t.Description.ToLowerInvariant()} ({t.Period!(height):0.##} s)"))}. Nesses casos vale o vento dinâmico (Seção 9), que estes casos estáticos não incluem.");
        }

        // A tabela das paredes vai até a/b = 4. Mais alongada, vale a linha de a/b = 4: o excesso de comprimento fica a
        // sotavento das zonas de borda, e o atrito de 6.1.5 (ℓ2/ℓ1 > 4) já entra pela opção de atrito.
        if (eave / Math.Min(a, b) > 6)
            throw new ArgumentException(string.Create(PtBr, $"Edificação esbelta demais para a tabela das paredes: h/b = {eave / Math.Min(a, b):0.##} passa de 6. Use o vento dinâmico ou o túnel virtual."));
        var wallA = Math.Min(Math.Max(a, b), 4 * Math.Min(a, b));
        if (wallA < Math.Max(a, b) - 1e-9)
            warnings.AddPt($"Planta alongada: a/b = {Math.Max(a, b) / Math.Min(a, b):0.##} passa de 4, o limite da tabela das paredes; as paredes usam os coeficientes de a/b = 4, e o atrito (6.1.5) vale nas faces paralelas ao vento além de 4 vezes a menor dimensão.");
        var wallCe = code.Coefficients.Walls(eave, Math.Min(a, b), wallA);
        var theta = roofs.Count == 0 ? 0 : roofs.Max(r => Math.Acos(Math.Min(1, Math.Abs(r.Normal.Z))) * 180 / Math.PI);
        RoofCoefficients? roofCe = null;
        var longShed = false; // Ce das águas a 90° com o mínimo do túnel virtual (LongShedRoof)
        var multi = MultiSpan(roofs, walls, z0, x0, x1, y0, y1, code, warnings);
        if (multi is not null)
        {
            walls = walls.Except(multi.Raised).ToList();
            roofs = roofs.Concat(multi.Raised).ToList();
        }
        // Sem telhado múltiplo, a parede acima da cobertura no contorno da planta é platibanda; dentro da planta, é face
        // vertical de lanternim, que fica com o Ce da zona do telhado onde está (a norma só traz o Cpe médio, Nota 2 da
        // Tabela 7) e com o Cpi, porque o lanternim é aberto para dentro.
        bool OnEdge(Vector3 n, Vector3 c) => Math.Abs(n.X) > 0.5
            ? Math.Min(Math.Abs(c.X - x0), Math.Abs(c.X - x1)) < 1e-3
            : Math.Min(Math.Abs(c.Y - y0), Math.Abs(c.Y - y1)) < 1e-3;
        // Volume elevado (caixa d'água, casa de máquinas, andar recuado): paredes acima da cobertura que, ligadas pelas
        // pontas, olham para os quatro lados. A norma não cobre edificação com alturas diferentes; o volume recebe a Tabela 6
        // dele mesmo (h = altura acima da cobertura, a × b da planta dele) com q na cota, como uma edificação sobre a laje.
        // Como platibanda (muro curto, fora da Tabela 23) ou lanternim (sucção da zona do telhado nas duas faces), a face de
        // barlavento não tinha pressão e a força no volume saía nula ou contra o vento (ADR 0120, decisão 25).
        // O volume que ocupa a planta inteira é a própria edificação acima de um piso lançado como pano (fica como antes).
        var raisedOf = multi is null ? RaisedVolumes(aboveRoof, code).Where(kv => kv.Value.X1 - kv.Value.X0 < lx - 1e-3 || kv.Value.Y1 - kv.Value.Y0 < ly - 1e-3)
            .ToDictionary(kv => kv.Key, kv => kv.Value) : [];
        foreach (var r in raisedOf.Values.Distinct())
            warnings.AddPt($"Volume elevado de {r.X1 - r.X0:0.##} × {r.Y1 - r.Y0:0.##} m, {r.Top - r.Base:0.##} m acima da cobertura: as {r.Count} faces recebem a Tabela 6 do próprio volume, com q na cota e o Cpi da edificação; a norma não cobre alturas diferentes. Confira pelo túnel virtual OpenFOAM.");
        var parapets = multi is null ? aboveRoof.Where(i => !raisedOf.ContainsKey(i.Panel) && OnEdge(i.Normal, i.Center)).ToList() : [];
        var lanterns = multi is null ? aboveRoof.Except(parapets).Where(i => !raisedOf.ContainsKey(i.Panel)).ToList() : [];
        walls = walls.Except(parapets).Except(lanterns).ToList();
        if (lanterns.Count > 0)
            warnings.AddPt($"Lanternim: {lanterns.Count} face(s) vertical(is) acima da cobertura, dentro da planta, com o Ce da zona do telhado onde estão; o Cpe médio −2,0 da cobertura do lanternim (Nota 2 da Tabela 7) é só para telhas e fixações e não entra. No túnel virtual (lanternim de 4 m com faces de 1,5 m, malha média), a 90° a água de sotavento do lanternim deu −0,54 contra −0,40 do GHJ; confira pelo túnel virtual OpenFOAM.");
        if (parapets.Count > 0)
            warnings.AddPt($"Platibanda: {parapets.Count} pano(s) acima da cobertura recebem a força de muro (7.1, Tabela 23) com q no topo, sem Cpi, no sentido do vento; a de sotavento também (sem abrigo, a favor da segurança) e a paralela ao vento não recebe. Perto das pontas a força cresce (até 0,3·h, 2·h e 4·h da ponta), pela EN 1991-1-4, Tabela 7.9, que a NBR 6123 não traz. Os Cpe médios da cobertura junto à platibanda não entram (a platibanda alivia a sucção local da borda).");
        bool RidgeAlong(bool alongX) => roofs.All(r => Math.Abs(Horizontal(Up(r.Normal), alongX).Along) < 0.05);
        var ridgeOk = multi is null && RidgeAlong(longAlongX);
        // Cumeeira paralela ao lado menor: as Tabelas 7 e 8 pedem a cumeeira ao longo de a. Aproximação (ADR 0120): a tabela
        // com as zonas pelo vão (b) e pela cumeeira (a); h/b e a/b seguem a menor dimensão, como no cabeçalho da tabela.
        var ridgeSwapped = roofs.Count > 0 && multi is null && !ridgeOk && RidgeAlong(!longAlongX);
        if (ridgeSwapped)
        {
            ridgeOk = true;
            warnings.Add("Telhado com a cumeeira paralela ao lado menor: a norma não cobre (Tabelas 7 e 8 pedem a cumeeira ao longo do lado maior). O gerador aplica a tabela com as zonas pelo vão e pela cumeeira e, com o vento ao longo da cumeeira, dá à água inteira o Ce da faixa de barlavento (EG), porque o túnel virtual deu ali −0,56 a −0,65 contra −0,2 a −0,4 da tabela; confira pelo túnel virtual.");
        }
        else if (roofs.Count > 0 && multi is null && !ridgeOk)
            warnings.Add("Telhado sem vento: a cumeeira não é paralela a um lado da planta (caso fora da Tabela 7).");
        var roofAlongX = ridgeSwapped ? !longAlongX : longAlongX;
        var (ra, rb) = ridgeSwapped ? (b, a) : (a, b);
        // Uma água: um plano só, inclinado (Tabela 8); `upslope` aponta, no plano horizontal, para o beiral alto.
        var oneSlope = roofs.Count > 0 && theta >= 0.5 && roofs.All(r => (Up(r.Normal) - Up(roofs[0].Normal)).Length < 1e-3);
        var upslope = oneSlope ? Unit(new Vector3(-Up(roofs[0].Normal).X, -Up(roofs[0].Normal).Y, 0)) : Vector3.Zero;
        if (roofs.Count > 0 && ridgeOk && oneSlope && theta < 5 - 1e-6)
            warnings.AddPt($"Telhado sem vento: uma água com θ = {theta:0.#}° fica fora da Tabela 8 (de 5° a 30°).");
        else if (roofs.Count > 0 && ridgeOk)
        {
            try
            {
                roofCe = oneSlope ? code.Coefficients.OneSlopeRoof(eave, b, a, Math.Round(theta, 6)) : code.Coefficients.TwoSlopeRoof(eave, b, a, Math.Round(theta, 6));
                // Túnel virtual (26/12), vento perpendicular à cumeeira em galpões de 15 m de vão: a sucção das águas passa da
                // Tabela 7 e cresce com o comprimento e com a inclinação menor (sotavento a 70 m: −0,68 a 5°, −0,60 a 10°,
                // −0,51 a 20°; barlavento a 20°: −0,55). Descontado o exagero do RANS no ensaio em H (0,07 a 0,14), com a/b ≥ 4
                // ainda passa: ali vale LongShedRoof; entre 2 e 4, só o aviso.
                if (!oneSlope && Math.Max(a, b) >= 4 * Math.Min(a, b) - 1e-9 && roofCe.Ce.ContainsKey("90:GHJ") && roofCe.Ce.ContainsKey("90:EFI"))
                {
                    var (lee, wind) = LongShedRoof(theta);
                    var (oldLee, oldWind) = (roofCe.Ce["90:GHJ"], roofCe.Ce["90:EFI"]);
                    var ce = new Dictionary<string, double>(roofCe.Ce) { ["90:GHJ"] = Math.Min(oldLee, lee) };
                    if (wind is { } wv) ce["90:EFI"] = Math.Min(oldWind, wv);
                    roofCe = roofCe with { Ce = ce };
                    longShed = true;
                    warnings.AddPt($"Galpão comprido (a/b = {Math.Max(a, b) / Math.Min(a, b):0.##}): com vento perpendicular à cumeeira, a água de sotavento leva Ce = {ce["90:GHJ"]:0.0#} (Tabela 7: {oldLee:0.0#}){(ce["90:EFI"] != oldWind ? $" e a de barlavento {ce["90:EFI"]:0.0#} (Tabela 7: {oldWind:0.0#})" : "")}, pelo túnel virtual (galpão de 15 × 70 m: sotavento −0,68 a 5°, −0,60 a 10°, −0,51 a 20°; barlavento −0,55 a 20°; o modelo de turbulência pode exagerar de 0,07 a 0,14).");
                }
                else if (!oneSlope && Math.Max(a, b) > 2 * Math.Min(a, b))
                    warnings.AddPt($"Galpão comprido (a/b = {Math.Max(a, b) / Math.Min(a, b):0.##}): com vento perpendicular à cumeeira, o túnel virtual deu na água de sotavento mais sucção que a Tabela 7 (−0,52 contra −0,40 em 15 × 40 m, com malha média; o modelo de turbulência pode exagerar de 0,07 a 0,14, pelo ensaio dos prédios em H). Confira pelo túnel virtual as terças e as vigas do lado de sotavento.");
            }
            catch (ArgumentOutOfRangeException ex)
            {
                // Fora da tabela (uma água acima de 30°, por exemplo): as paredes seguem com vento e o telhado fica sem, com aviso.
                warnings.AddPt($"Telhado sem vento: {(oneSlope ? "uma água" : "duas águas")} com θ = {theta:0.#}°, h = {eave:0.##} m e planta {Math.Min(a, b):0.##} × {Math.Max(a, b):0.##} m fora da {(oneSlope ? "Tabela 8" : "Tabela 7")} ({ex.Message.Split(" (Parameter")[0]}); lance o vento do telhado à mão ou pelo túnel virtual.");
            }
        }

        // Vizinhança (6.4.4): fv nas paredes confrontantes (faces paralelas ao vento, voltadas para o vizinho, e a do outro lado) e na
        // cobertura, até a altura do topo do vizinho, quando o vento corre paralelo ao vão entre as duas.
        var near = new List<(Vector3 Side, double Height, double Wall, double Roof)>();
        foreach (var n in neighbors ?? [])
        {
            var side = Unit(new Vector3(Math.Round(n.Side.X), Math.Round(n.Side.Y), 0));
            if (n.Side.Length < Tolerance || Math.Abs(side.X) + Math.Abs(side.Y) != 1)
                throw new ArgumentException("O lado do vizinho deve ser ±X ou ±Y.", nameof(neighbors));
            var fw = code.NeighborFactor(false, n.Gap, a, b).Value;
            var fr = code.NeighborFactor(true, n.Gap, a, b).Value;
            near.Add((side, n.Height, fw, fr));
            warnings.AddPt($"Vizinho a {(side.X > 0 ? "+X" : side.X < 0 ? "−X" : side.Y > 0 ? "+Y" : "−Y")}, s = {n.Gap:0.##} m, topo a {n.Height:0.##} m: fv = {fw:0.###} nas paredes confrontantes (e, a favor da segurança, na parede do outro lado) e {fr:0.###} na cobertura (6.4.4, valores indicativos para duas edificações altas).");
        }
        double Fv(bool wall, Vector3 outward, Vector3 wind, Vector3 point)
        {
            var f = 1.0;
            foreach (var (side, h, fw, fr) in near)
            {
                if (Math.Abs(Vector3.Dot(side, wind)) > 0.5 || point.Z - z0 > h + Tolerance) continue;
                if (!wall) f = Math.Max(f, fr);
                // Também na parede do outro lado: no túnel virtual (prisma com vizinho a s = 6 m), o vizinho acelerou o
                // escoamento dos dois lados (A1 −0,93 a −0,96 contra −0,80 sem fv; ADR 0120, decisão 22).
                else if (Math.Abs(Vector3.Dot(outward, side)) > 0.5) f = Math.Max(f, fw);
            }
            return f;
        }

        // Face externa de cada pano, uma vez só: a paridade da planta percorre todas as paredes.
        var wallSet = walls.Select(i => i.Panel).ToHashSet();
        if (opening is not null && !wallSet.Any(p => p.Id == opening.Panel))
            throw new ArgumentException($"A abertura dominante precisa estar num pano de parede (pano {opening.Panel}).", nameof(opening));
        var outwardOf = info.ToDictionary(i => i.Panel, i => raisedOf.TryGetValue(i.Panel, out var rv)
            ? i.Normal * Math.Sign(Vector3.Dot(i.Normal, i.Center - rv.Center))
            : wallSet.Contains(i.Panel)
            ? Outward(i.Normal, i.Center)
            : lanterns.Any(l => l.Panel == i.Panel) ? i.Normal * Math.Sign(Vector3.Dot(i.Normal, i.Center - center))
            : multi?.Outward.GetValueOrDefault(i.Panel) ?? Up(i.Normal));

        var local = LocalPressures();
        IReadOnlyList<WindLocalPressure> LocalPressures()
        {
            // Pressões locais (Cpe médio): paredes pela Nota 4 da Tabela 6, faixa de min(0,2b; h) junto às arestas
            // verticais; telhado de duas águas pela figura da Tabela 7: oitões (hachurado), cantos do beiral até x
            // (tracejado), beirais (listrado) e cumeeira (pontilhado), faixas de y = min(h; 0,15b). Faixa sem valor na
            // tabela, ou ponto fora das faixas, fica com o menor Ce do pano nas duas direções.
            var s3c = code.S3Cladding(s3Group).Value;
            double QClad(double z) => code.DynamicPressure(code.CharacteristicSpeed(v0, s1, classS2(Math.Max(z - z0, Tolerance)), s3c));
            var openCpi = opening is null ? [] : code.Coefficients.InternalPressure(Permeability.DominantOpeningWindward, opening.Ratio);
            var (cpiHi, cpiLo) = (cpi.Concat(openCpi).Max(), cpi.Min());
            var wallAll = new[] { wallCe.A1B1, wallCe.A2B2, wallCe.C0, wallCe.D0, wallCe.A90, wallCe.B90, wallCe.C1D1, wallCe.C2D2, wallCe.A3B3 ?? wallCe.A2B2 };
            var wallStrip = Math.Min(0.2 * b, eave);
            var twoSlope = roofCe is not null && multi is null && !oneSlope;
            if (roofs.Count > 0 && !twoSlope)
                warnings.Add("Pressões locais da cobertura só no telhado de duas águas ou plano (Tabela 7): " + (multi is not null ? "telhado múltiplo" : oneSlope ? "uma água (Tabela 8)" : "telhado fora das tabelas") + " fica com o menor Ce geral.");
            var (y, xs) = (Math.Min(eave, 0.15 * rb), Math.Min(Math.Max(rb / 3, ra / 4), 2 * eave));
            var (u0, u1, v0r, v1r) = roofAlongX ? (x0, x1, y0, y1) : (y0, y1, x0, x1);
            var list = new List<WindLocalPressure>();
            foreach (var (panel, normal, _) in info)
            {
                var isWall = wallSet.Contains(panel);
                if (!isWall && !roofs.Any(r => r.Panel == panel)) continue;   // platibanda e lanternim: fora
                var general = isWall ? wallAll.Min() : roofCe?.Ce.Values.Min() ?? double.NaN;
                if (double.IsNaN(general)) continue;
                var top = panel.Outline.Max(p => p.Z);
                (double Cpe, string Zone) At(Vector3 p)
                {
                    var best = (general, "geral");
                    void Try(bool inside, string key, IReadOnlyDictionary<string, double>? table, double? value = null)
                    {
                        var v = value ?? (table is not null && table.TryGetValue(key, out var t) ? t : (double?)null);
                        if (inside && v is { } c && c < best.Item1) best = (c, key);
                    }
                    if (isWall)
                    {
                        var along = Math.Abs(normal.X) > 0.5 ? Math.Min(p.Y - y0, y1 - p.Y) : Math.Min(p.X - x0, x1 - p.X);
                        Try(along <= wallStrip + 1e-6, "aresta", null, wallCe.LocalMean);
                    }
                    else if (twoSlope)
                    {
                        var (pu, pv) = roofAlongX ? (p.X, p.Y) : (p.Y, p.X);
                        var (du, dv) = (Math.Min(pu - u0, u1 - pu), Math.Min(pv - v0r, v1r - pv));
                        Try(du <= y + 1e-6, "hachurado", roofCe!.LocalMean);
                        Try(dv <= y + 1e-6 && du <= xs + 1e-6, "tracejado", roofCe.LocalMean);
                        Try(dv <= y + 1e-6, "listrado", roofCe.LocalMean);
                        Try(theta >= 0.5 && Math.Abs(pv - (v0r + v1r) / 2) <= y + 1e-6, "pontilhado", roofCe.LocalMean);
                    }
                    return best;
                }
                var worst = SamplePoints(panel.Outline).Select(At).MinBy(t => t.Cpe);
                var q = isWall ? QClad(top) : QClad(zTop);
                var max = isWall ? wallAll.Max() : roofCe!.Ce.Values.Max();
                list.Add(new WindLocalPressure(panel.Id, worst.Zone, worst.Cpe, q * (worst.Cpe - cpiHi), q * (max - cpiLo)));
            }
            return list;
        }

        var cases = new List<WindCase>();
        var qMax = 0.0;
        foreach (var direction in directions)
        {
            var rad = direction * Math.PI / 180;
            var w = new Vector3(Math.Round(Math.Cos(rad)), Math.Round(Math.Sin(rad)), 0);
            var alpha0 = longAlongX ? Math.Abs(w.X) > 0.5 : Math.Abs(w.Y) > 0.5;
            var extent = alpha0 ? a : b;
            var start = Vector3.Dot(center, w) - extent / 2;
            var x = Math.Min(Math.Max(b / 3, a / 4), 2 * eave);

            // Anexo A (A.2): face frontal acima de 80 m usa o intervalo t = 7,5·Lt/Vt(h), salvo classe imposta por quem chama.
            var s2 = classS2;
            var frontal = Math.Max(height, alpha0 ? b : a);
            if (buildingClass is null && code.HasIntervalAnnex && frontal > code.IntervalAnnexMinimum)
            {
                var (t, _) = code.IntervalFor(category, height, frontal, v0, s1);
                s2 = z => code.S2ForInterval(category, t, z).Value;
                warnings.AddPt($"Vento a {direction:0}°: face frontal de {frontal:0.#} m > {code.IntervalAnnexMinimum:0} m, S2 com t = {t:0.#} s (Anexo A), q no topo = {QAt(s2, zTop):0.###} kN/m².");
            }
            // Os pontos de integração repetem as cotas de pano para pano: guarda q por cota.
            var qCache = new System.Collections.Concurrent.ConcurrentDictionary<double, double>();
            double Q(double z) => qCache.GetOrAdd(z, zz => QAt(s2, zz));
            var qTop = Q(zTop);
            qMax = Math.Max(qMax, qTop);

            // Atrito (6.1.5): com ℓ2/h ou ℓ2/ℓ1 > 4, Cf·q na cobertura e nas paredes paralelas ao vento, além de 4·min(h, ℓ1)
            // da borda de barlavento, no sentido do vento. O telhado múltiplo com vento através das cumeeiras já o inclui.
            var (l1, l2) = alpha0 ? (b, a) : (a, b);
            var frictionStart = l2 / eave > 4 || l2 / l1 > 4 ? 4 * Math.Min(eave, l1) : double.PositiveInfinity;
            var roofFriction = multi is null || Math.Abs(Vector3.Dot(w, multi.Across)) < 0.5;
            if (friction > 0 && frictionStart < l2)
                warnings.AddPt($"Vento a {direction:0}°: atrito (6.1.5) com Cf = {friction:0.0#} além de {frictionStart:0.##} m da borda de barlavento (ℓ2 = {l2:0.##} m).");
            double WallCe(Vector3 point, double facing) => WallZone(point, facing).Ce;
            (double Ce, string Zone) RaisedZone(RaisedVolume r, Vector3 point, double facing)
            {
                var (rx, ry, rh) = (r.X1 - r.X0, r.Y1 - r.Y0, r.Top - r.Base);
                var (va, vb) = (Math.Max(rx, ry), Math.Min(rx, ry));
                var along = rx >= ry ? Math.Abs(w.X) > 0.5 : Math.Abs(w.Y) > 0.5;
                var s = Vector3.Dot(point - r.Center, w) + (along ? va : vb) / 2;
                var vx = Math.Min(Math.Max(vb / 3, va / 4), 2 * rh);
                var c = r.Ce;
                var (ce, zone) = along
                    ? facing < -0.5 ? (c.C0, "C") : facing > 0.5 ? (c.D0, "D") : s <= vx ? (c.A1B1, "A1/B1") : s <= va / 2 ? (c.A2B2, "A2/B2") : (c.A3B3 ?? c.A2B2, "A3/B3")
                    : facing < -0.5 ? (c.A90, "A") : facing > 0.5 ? (c.B90, "B") : s <= Math.Min(2 * rh, vb / 2) ? (c.C1D1, "C1/D1") : (c.C2D2, "C2/D2");
                return (ce, zone + " (volume elevado)");
            }
            (double Ce, string Zone) WallZone(Vector3 point, double facing)
            {
                var s = Vector3.Dot(point, w) - start;
                return alpha0
                    ? facing < -0.5 ? (wallCe.C0, "C") : facing > 0.5 ? (wallCe.D0, "D") : s <= x ? (wallCe.A1B1, "A1/B1") : s <= a / 2 ? (wallCe.A2B2, "A2/B2") : (wallCe.A3B3 ?? wallCe.A2B2, "A3/B3")
                    : facing < -0.5 ? (wallCe.A90, "A") : facing > 0.5 ? (wallCe.B90, "B") : s <= Math.Min(2 * eave, b / 2) ? (wallCe.C1D1, "C1/D1") : (wallCe.C2D2, "C2/D2");
            }
            // Canto reentrante (túnel virtual, entrada a 10H): a ala desvia o escoamento e as paredes do vão que não olham para
            // o vento ficaram com −0,43 a −0,55 (malha grossa) e −0,14 a −0,57 (média) contra −0,30 da tabela; levam
            // −0,60 (decisão do João em 01/01/2027; antes a maior sucção das paredes, −0,80 a −0,90).
            const double wallSuction = ReentrantWallCe;
            string[] roofNames = roofCe is null || multi is not null ? []
                : oneSlope ? (roofAlongX ? Math.Abs(w.X) > 0.5 : Math.Abs(w.Y) > 0.5) ? ["H/L até b/2", "H/L de b/2 a a/2", "I/J"] : ["H/I", "L/J"]
                : (roofAlongX ? Math.Abs(w.X) > 0.5 : Math.Abs(w.Y) > 0.5) ? ["E/G", "F/H", "I/J"] : ["E/F", "G/H"];

            // Excentricidade (6.1.4): e = 0,075 (0,15 com vizinhos) da largura da face batida, nos dois sentidos. A pressão
            // nas faces de barlavento e sotavento varia linearmente na largura B, 1 + 12·e·t/B², o que desloca a resultante
            // de e sem mudar o valor.
            var width = alpha0 ? b : a;
            var e = (near.Count > 0 ? 0.15 : 0.075) * width;
            var across = new Vector3(-w.Y, w.X, 0);
            if (eccentric)
                warnings.AddPt($"Vento a {direction:0}°: casos com excentricidade ±{e:0.##} m (6.1.4{(near.Count > 0 ? ", com vizinhos" : "")}) no lugar do centrado, que fica entre os dois.");
            // Por pano, uma integração só por direção. A pressão média é linear no Cpi e no sentido da excentricidade:
            // média de q·(Ce·(1 + lado·k·t) − Cpi) = S0 + lado·S1 − Cpi·S2 (no beiral, o Ce da parede abaixo entra em S0).
            // Ce do telhado desta direção, lidos da tabela uma vez (a busca por chave em cada ponto de integração pesa).
            var roofAlpha0 = roofAlongX ? Math.Abs(w.X) > 0.5 : Math.Abs(w.Y) > 0.5;
            var roofX = Math.Min(Math.Max(rb / 3, ra / 4), 2 * eave);
            double[] roofZone = roofCe is null || multi is not null ? []
                : oneSlope
                    ? (roofAlpha0
                        ? new[] { roofCe.Ce["0:HL-ate-b/2"], roofCe.Ce["0:HL-de-b/2-a-a/2"], roofCe.Ce["0:IJ"] }
                        : new[] { roofCe.Ce[(Vector3.Dot(w, upslope) < 0 ? "90:" : "-90:") + "HI"], roofCe.Ce[(Vector3.Dot(w, upslope) < 0 ? "90:" : "-90:") + "LJ"] })
                    : (roofAlpha0 ? new[] { roofCe.Ce["0:EG"], roofCe.Ce["0:FH"], roofCe.Ce["0:IJ"] } : new[] { roofCe.Ce["90:EFI"], roofCe.Ce["90:GHJ"] });
            // Cumeeira curta (paralela ao lado menor): o túnel (Ponte OpenFOAM, 20 × 30 a 15 × 45 m) deu sucção quase
            // uniforme na água, −0,56 a −0,65 na zona IJ contra −0,2 a −0,4 da tabela; a água inteira leva o Ce de barlavento (EG).
            if (ridgeSwapped && roofAlpha0 && roofZone.Length == 3) roofZone[1] = roofZone[2] = Math.Min(roofZone[0], Math.Min(roofZone[1], roofZone[2]));
            // Planta em L, T ou U: a ala abriga e desvia o escoamento, e a sucção não cai nas zonas de esteira do retângulo
            // (túnel virtual: −0,82 na cobertura de L e U a 90° contra −0,67); toda zona de sucção leva a maior sucção da tabela.
            if (nonRectangular && roofZone.Length > 0)
            {
                var worst = roofZone.Min();
                for (var i = 0; i < roofZone.Length; i++)
                    if (roofZone[i] < 0) roofZone[i] = worst;
            }
            // Os panos são independentes: integra em paralelo e mantém a ordem.
            var found = new (LoadPanel Panel, Vector3 Normal, Vector3 Centroid, double Facing, Vector3 Outward, double S0, double S1, double S2, double Drag)?[info.Count];
            var zonesOf = new SortedSet<string>?[info.Count];
            // Faixas do pano ao longo do vento (zonas das Tabelas 6 e 7 e início do atrito): a média do pano inteiro diluía a
            // faixa de borda (EG, A1/B1) nas terças e longarinas do vão da ponta. Cortes em s = p·w − start.
            var bandsOf = new List<(double From, double S0, double S2)>?[info.Count];
            var dragBandsOf = new List<(double From, double Drag)>?[info.Count];
            double[] cuts = [x, a / 2, Math.Min(2 * eave, b / 2), roofX, ra / 2, rb / 2, .. raisedOf.Values.Distinct().SelectMany(RaisedCuts)];
            // Faixas do volume elevado (A1/B1, A2/B2, C1/D1) em s da edificação.
            IEnumerable<double> RaisedCuts(RaisedVolume r)
            {
                var (rx, ry, rh) = (r.X1 - r.X0, r.Y1 - r.Y0, r.Top - r.Base);
                var (va, vb) = (Math.Max(rx, ry), Math.Min(rx, ry));
                var along = rx >= ry ? Math.Abs(w.X) > 0.5 : Math.Abs(w.Y) > 0.5;
                var s0 = Vector3.Dot(r.Center, w) - (along ? va : vb) / 2 - start;
                return along ? [s0 + Math.Min(Math.Max(vb / 3, va / 4), 2 * rh), s0 + va / 2] : [s0 + Math.Min(2 * rh, vb / 2)];
            }
            try
            {
                Parallel.For(0, info.Count, k =>
                {
                    var (panel, normal, centroid) = info[k];
                    var isWall = wallSet.Contains(panel);
                    if (!isWall && (roofCe is null && multi is null || parapets.Any(i => i.Panel == panel))) return;
                    var outward = outwardOf[panel];
                    var facing = Vector3.Dot(outward, w);
                    var zones = zonesOf[k] = [];
                    double CeAt(Vector3 point)
                    {
                        var s = Vector3.Dot(point, w) - start;
                        if (isWall && globalDrag is not null)
                        {
                            zones.Add(facing < -0.5 ? "arrasto global" : "sem carga (arrasto global)");
                            return facing < -0.5 ? dragCa[Math.Abs(w.X) > 0.5] : 0;
                        }
                        if (isWall)
                        {
                            var (ce, zone) = raisedOf.TryGetValue(panel, out var rv) ? RaisedZone(rv, point, facing) : WallZone(point, facing);
                            if (facing > -0.5 && reentrant.Contains(panel)) (ce, zone) = (wallSuction, zone + " (canto reentrante)");
                            zones.Add(zone);
                            return ce;
                        }
                        if (multi is not null) { zones.Add("múltiplo"); return multi.Ce(point, outward, w); }
                        int i;
                        if (oneSlope)
                            // Tabela 8: H e I na metade do beiral alto; α = 90° quando o vento vem do lado alto.
                            i = roofAlpha0 ? s <= rb / 2 ? 0 : s <= ra / 2 ? 1 : 2 : Vector3.Dot(point - center, upslope) >= 0 ? 0 : 1;
                        else
                        {
                            var windward = theta < 0.5 ? s <= rb / 2 : facing < 0;
                            i = roofAlpha0 ? s <= roofX ? 0 : s <= ra / 2 ? 1 : 2 : windward ? 0 : 1;
                        }
                        zones.Add(roofNames[i]);
                        return roofZone[i];
                    }

                    // Ce − Cpi positivo empurra para dentro (contra a normal externa).
                    var shifted = eccentric && isWall && Math.Abs(facing) > 0.5;
                    (double, double, double) Pressure(Vector3 p)
                    {
                        var ce = CeAt(p) * Fv(isWall, outward, w, p);
                        var ecc = shifted ? ce * 12 * e * Vector3.Dot(p - center, across) / (width * width) : 0;
                        if (isWall) { var qz = Q(p.Z); return (qz * ce, qz * ecc, qz); }
                        // Beiral: embaixo age o Ce da parede abaixo dele, não o Cpi.
                        if (Overhang(p) is not { } u) return (qTop * ce, 0, qTop);
                        zones.Add("beiral");
                        return (qTop * (ce - WallCe(u.Point, Vector3.Dot(u.Outward, w))), 0, 0);
                    }
                    var (avg0, avg1, avg2) = AreaAverage(panel.Outline, Pressure);
                    // Com faixas, a média do pano é a soma das faixas (cada uma integrada só na sua parte, sem diluir a borda).
                    if (!shifted && Bands(panel.Outline, w, start, cuts, Pressure) is { } bands)
                    {
                        (avg0, avg1, avg2) = (bands.Sum(x => x.Avg.S0 * x.Area), bands.Sum(x => x.Avg.S1 * x.Area), bands.Sum(x => x.Avg.S2 * x.Area));
                        var area = bands.Sum(x => x.Area);
                        (avg0, avg1, avg2) = (avg0 / area, avg1 / area, avg2 / area);
                        bandsOf[k] = Merge(bands.Select(x => (x.From, x.Avg.S0, x.Avg.S2)).ToList());
                    }
                    var drag = 0.0;
                    if (friction > 0 && frictionStart < l2 && (isWall ? Math.Abs(facing) < 0.5 : roofFriction && Math.Abs(facing) < 0.9))
                    {
                        (double, double, double) Rub(Vector3 p) => (Vector3.Dot(p, w) - start > frictionStart ? friction * (isWall ? Q(p.Z) : qTop) : 0, 0, 0);
                        drag = AreaAverage(panel.Outline, Rub).S0;
                        if (Bands(panel.Outline, w, start, [frictionStart], Rub) is { } rubs)
                        {
                            drag = rubs.Sum(x => x.Avg.S0 * x.Area) / rubs.Sum(x => x.Area);
                            dragBandsOf[k] = Merge(rubs.Select(x => (x.From, x.Avg.S0, 0.0)).ToList())?.Select(x => (x.From, x.S0)).ToList();
                        }
                    }
                    found[k] = (panel, normal, centroid, isWall ? facing : 0, outward, avg0, avg1, avg2, drag);
                });
            }
            catch (AggregateException ae) when (ae.InnerExceptions.Count == 1)
            {
                // Mesmo erro que a versão sequencial daria, sem o invólucro do Parallel.
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ae.InnerExceptions[0]).Throw();
            }
            // Platibanda batida pelo vento (normal na direção do vento): F = Cf·q·ℓ·ha com q no topo (7.1, Tabela 23, muro no
            // solo, que aqui é a cobertura), no sentido do vento, a de barlavento e a de sotavento; a paralela não recebe.
            var parapetLoads = new List<(LoadPanel Panel, double Value, PanelLoadBands? Bands)>();
            foreach (var (panel, normal, _) in parapets)
            {
                if (Math.Abs(Vector3.Dot(normal, w)) < 0.5) continue;
                var o = panel.Outline;
                // ℓ da Tabela 23 é o da platibanda inteira naquela face, não o do pano: dividida em panos curtos, cada um
                // ficava abaixo de ℓ/ha = 1 e sem vento.
                var line = parapets.Where(j => Vector3.Dot(j.Normal, normal) * Vector3.Dot(j.Normal, normal) > 0.99
                    && Math.Abs(Vector3.Dot(j.Center - panel.Outline[0], normal)) < 1e-3).SelectMany(j => j.Panel.Outline).ToList();
                var (lo, hi) = (line.Min(p => Vector3.Dot(p, across)), line.Max(p => Vector3.Dot(p, across)));
                var length = hi - lo;
                var top = o.Max(p => p.Z);
                var ha = top - o.Min(p => p.Z);
                var cf = ParapetCf(code, length, ha, warnings);
                if (cf > 0)
                {
                    // Ponta que encontra a platibanda da face vizinha tem canto de retorno; senão é ponta livre.
                    bool Returns(double at) => parapets.Any(j => Math.Abs(Vector3.Dot(j.Normal, across)) > 0.99 && Math.Abs(Vector3.Dot(j.Center, across) - at) < 0.05);
                    var (steps, mean) = ParapetEndZones(lo, hi, ha, Returns(lo), Returns(hi), o.Min(p => Vector3.Dot(p, across)), o.Max(p => Vector3.Dot(p, across)));
                    var value = cf * Q(top) * Vector3.Dot(w, normal);
                    parapetLoads.Add((panel, value * mean, steps.Count < 2 ? null
                        : new PanelLoadBands(across, steps.Select(z => new PanelLoadBand(z.From, value * z.Factor)).ToList(), value * mean)));
                }
                trace.Add(new WindPanelTrace(direction, panel.Id, "platibanda", $"{code.Designation}:{code.Edition}, 7.1, Tabela 23 (Cf de muro, sem Cpi); pontas pela EN 1991-1-4, Tabela 7.9", "muro", cf, Q(top)));
            }

            // Excentricidade (6.1.4): cada pano recebe a média da pressão linear, que aplicada no centro dele torce menos que
            // F·e (n panos iguais na largura: (1 − 1/n²)·F·e; um pano só, nada). Reescala a parcela da excentricidade em cada
            // face para a torção dos panos fechar com F·e; face num pano só na largura não torce (aviso abaixo).
            if (eccentric)
            {
                var faces = Enumerable.Range(0, found.Length).Where(k => found[k] is { } f && f.S1 != 0 || found[k] is { Facing: var fc } && Math.Abs(fc) > 0.5)
                    .GroupBy(k => (Math.Round(found[k]!.Value.Outward.X, 3), Math.Round(found[k]!.Value.Outward.Y, 3)));
                foreach (var face in faces)
                {
                    double force = 0, twist = 0;
                    foreach (var k in face)
                    {
                        var f = found[k]!.Value;
                        var area = PlaneGeometry.Area(f.Panel.Outline);
                        force += area * f.S0;
                        twist += area * f.S1 * Vector3.Dot(f.Centroid - center, across);
                    }
                    if (Math.Abs(twist) < 1e-9 * Math.Max(1, Math.Abs(force) * e))
                        continue;   // um pano só na largura: o aviso de "excentricidade obtida" sai mais abaixo
                    var scale = e * force / twist;
                    foreach (var k in face)
                        found[k] = found[k]!.Value with { S1 = found[k]!.Value.S1 * scale };
                }
            }

            var terms = found.OfType<(LoadPanel Panel, Vector3 Normal, Vector3 Centroid, double Facing, Vector3 Outward, double S0, double S1, double S2, double Drag)>().ToList();
            for (var k = 0; k < found.Length; k++)
            {
                if (found[k] is not { } t) continue;
                var isWall = wallSet.Contains(t.Panel);
                var lantern = lanterns.Any(l => l.Panel == t.Panel);
                var (kind, table) = raisedOf.ContainsKey(t.Panel) ? ("parede de volume elevado", "6.2.2, Tabela 6 do próprio volume (ADR 0120, decisão 25)")
                    : isWall ? ("parede", globalDrag is null ? "6.2.2, Tabela 6" : "6.1.2, força de arrasto global, sem Cpi")
                    : multi is not null ? (multi.Raised.Any(r => r.Panel == t.Panel) ? "face vertical de telhado múltiplo" : "telhado múltiplo", "Tabela 12")
                    : lantern ? ("lanternim", oneSlope ? "Tabela 8 (zona do telhado)" : "Tabela 7 (zona do telhado)")
                    : ("telhado", oneSlope ? "Tabela 8" : "Tabela 7");
                var fv = near.Count > 0 ? "; com fv (6.4.4)" : "";
                if (!isWall && multi is null && nonRectangular) fv += "; planta não retangular: zonas de sucção com a maior sucção da tabela";
                if (!isWall && longShed && !roofAlpha0) fv += "; galpão comprido (a/b ≥ 4): Ce no mínimo do túnel virtual, não o da tabela (decisão de 26/12)";
                if (!isWall && multi is not null && multi.ShedRaised(t.Centroid, t.Outward, w)) fv += "; shed com vento pelas costas das faces verticais: água de barlavento e água do último tramo no mínimo do túnel virtual (−0,65 e −0,30), não o da tabela (decisão de 01/01/2027)";
                if (zonesOf[k]!.Contains("beiral")) fv += "; no beiral, Ce menos o Ce da parede abaixo e sem Cpi (Nota 1 da Tabela 7)";
                var q0 = isWall ? t.S2 : qTop;
                trace.Add(new WindPanelTrace(direction, t.Panel.Id, kind, $"{code.Designation}:{code.Edition}, {table}, α = {(alpha0 ? 0 : 90)}°{fv}",
                    string.Join(" + ", zonesOf[k]!), Math.Round(t.S0 / q0, 4), q0));
            }

            // Abertura dominante (6.3.2.2): a barlavento, Cpi pela razão de áreas; paralela ao vento na faixa de alta sucção
            // (A1, B1, C1, D1), pela outra tabela de razões; nos demais casos, o Ce médio da face onde ela está.
            var cpiHere = cpi;
            if (opening is not null)
            {
                var o = terms.Single(t => t.Panel.Id == opening.Panel);
                var s = Vector3.Dot(o.Centroid, w) - start;
                var highSuction = Math.Abs(o.Facing) < 0.5 && s <= (alpha0 ? x : Math.Min(2 * eave, b / 2));
                var c = o.Facing < -0.5 ? code.Coefficients.InternalPressure(Permeability.DominantOpeningWindward, opening.Ratio)[0]
                    : highSuction ? HighSuctionCpi(code, opening.Ratio)
                    : Math.Round(o.S0 / o.S2, 3);
                // Portão aberto e fechado: além do Cpi da abertura, os Cpi informados valem com ela fechada, e o pior dos
                // dois sai da combinação (a favor da segurança, porque o portão pode estar de um jeito ou de outro na tempestade).
                cpiHere = [c, .. cpi.Where(x => Math.Abs(x - c) > 1e-9)];
                if (o.Facing < -0.5 && opening.Ratio >= 6)
                    warnings.AddPt($"Vento a {direction:0}°: abertura dominante a barlavento com razão {opening.Ratio:0.#} (face praticamente aberta): no túnel virtual, o galpão com o oitão aberto deu sucção líquida 9% a 15% maior que q·(Ce − Cpi) com Cpi = {c:0.0#} nas laterais e na cobertura; confira pelo túnel virtual OpenFOAM.");
                if (highSuction && opening.Ratio >= 6)
                    warnings.AddPt($"Vento a {direction:0}°: abertura dominante em zona de alta sucção com razão {opening.Ratio:0.#} (face praticamente aberta): Cpi = {OpenFaceSuctionCpi:0.0#} em vez de {code.Coefficients.InternalPressure(Permeability.DominantOpeningHighSuction, opening.Ratio)[0]:0.0#} da tabela, porque o túnel virtual deu carga líquida 0,18 maior na parede de barlavento (ADR 0120, decisão 21).");
                var where = o.Facing < -0.5 ? "a barlavento" : highSuction ? "em zona de alta sucção" : o.Facing > 0.5 ? "a sotavento" : "em face paralela ao vento";
                warnings.AddPt($"Vento a {direction:0}°: abertura dominante no pano {opening.Panel} {where}, Cpi = {c:0.0##} (6.3.2.2) aberta; fechada, os Cpi informados.");
            }

            // A carga de cada pano é afim no Cpi (q·(Ce − Cpi)): um Cpi entre o menor e o maior é média ponderada dos dois
            // casos extremos e nunca governa a envoltória de uma análise linear. Ficam só os extremos.
            var (cHi, cLo) = (cpiHere.Max(), cpiHere.Min());
            var extremes = cpiHere.Where(x => x == cHi || x == cLo).Distinct().ToList();   // na ordem informada
            if (extremes.Count < cpiHere.Distinct().Count())
                warnings.AddPt($"Vento a {direction:0}°: Cpi {string.Join("; ", cpiHere.Except(extremes).Select(x => x.ToString("0.0#")))} fica entre {extremes.Max():0.0#} e {extremes.Min():0.0#} e não gera caso (nunca governa na análise linear; com tirantes ou não linearidade, informe só os Cpi que quer).");
            cpiHere = extremes;
            // Canto reentrante: um Ce só por caso não cobre os dois sinais. A face do vão voltada para o vento pode estar abrigada
            // pela ala (túnel virtual, U a 0°: −0,20 contra +0,70) e a paralela ao vento junto à ala pode receber estagnação
            // (T a 0°: +0,16 contra −0,70). Um caso alternativo da direção troca o sinal nessas paredes com valores da Tabela 6
            // (sotavento na primeira, barlavento na segunda); o túnel de poucas formas só mostrou a troca, não dá o valor.
            var flip = terms.Where(t => reentrant.Contains(t.Panel) && t.Facing < 0.5)
                .ToDictionary(t => t.Panel, t => t.Facing < -0.5 ? (alpha0 ? wallCe.D0 : wallCe.B90) : (alpha0 ? wallCe.C0 : wallCe.A90));
            foreach (var (panel, ce) in flip)
                trace.Add(new WindPanelTrace(direction, panel.Id, "parede (caso alternativo do canto reentrante)",
                    $"{code.Designation}:{code.Edition}, 6.2.2, Tabela 6, α = {(alpha0 ? 0 : 90)}°, Ce de {(ce > 0 ? "barlavento" : "sotavento")} com o sinal trocado (túnel virtual OpenFOAM em L, T e U; ADR 0120, decisão 11)",
                    ce > 0 ? (alpha0 ? "C" : "A") : (alpha0 ? "D" : "B"), ce, terms.First(t => t.Panel == panel).S2));
            foreach (var (c, side, corner) in cpiHere.SelectMany(c => (eccentric ? new[] { 1, -1 } : [0]).Select(side => (c, side)))
                         .SelectMany(x => (flip.Count > 0 ? new[] { false, true } : [false]).Select(corner => (x.c, x.side, corner))))
            {
                var tag = (side == 0 ? "" : side > 0 ? " e+" : " e−") + (corner ? " canto" : "");
                var (thrust, arm) = (0.0, 0.0);
                var load = new LoadCase($"Vento {direction:0}° Cpi {c:+0.0#;-0.0#;0}{tag}") { Nature = LoadNature.Wind, WindOrigin = new WindCaseOrigin(direction, c) };
                load.Description = string.Create(PtBr, $"{code.Designation}:{code.Edition}, gerado pelo Reação: vento a {direction:0}°, Cpi = {c:0.0#}, q no topo = {qTop:0.###} kN/m²")
                    + (side == 0 ? "." : string.Create(PtBr, $", resultante deslocada {side * e:+0.##;-0.##} m na direção {(Math.Abs(across.X) > 0.5 ? "X" : "Y")} (6.1.4)."))
                    + (corner ? $" Alternativo ao caso sem \"canto\": sinal trocado nas paredes {string.Join(", ", flip.Keys.Select(p => p.Id))} do canto reentrante (Ce da Tabela 6 de barlavento ou de sotavento)." : "");
                foreach (var t in terms)
                {
                    // Arrasto global: o Ca já é a força líquida da edificação, as paredes não levam Cpi.
                    var cpiTerm = globalDrag is not null && wallSet.Contains(t.Panel) ? 0 : c * t.S2;
                    var flips = corner && flip.ContainsKey(t.Panel);
                    var inward = (flips ? flip[t.Panel] * t.S2 : t.S0) + side * t.S1 - cpiTerm;
                    var sign = Math.Sign(Vector3.Dot(t.Normal, t.Outward));
                    var value = -inward * sign;
                    var k2 = Array.FindIndex(found, f => f?.Panel == t.Panel);
                    load.Add(new PanelLoad(t.Panel.Id, value, LoadDirection.LocalZ)
                    {
                        Bands = flips || value == 0 || bandsOf[k2] is not { } zb ? null
                            : new PanelLoadBands(w, zb.Select(z => new PanelLoadBand(start + z.From,
                                -(z.S0 - (globalDrag is not null && wallSet.Contains(t.Panel) ? 0 : c * z.S2)) * sign)).ToList(), value),
                    });
                    if (side > 0 && Math.Abs(t.Facing) > 0.5)
                    {
                        var push = -inward * PlaneGeometry.Area(t.Panel.Outline) * t.Facing;
                        (thrust, arm) = (thrust + push, arm + push * Vector3.Dot(t.Centroid - center, across));
                    }

                    if (t.Drag > 0)
                        load.Add(new PanelLoad(t.Panel.Id, t.Drag * (w.X + w.Y), Math.Abs(w.X) > 0.5 ? LoadDirection.GlobalX : LoadDirection.GlobalY)
                        {
                            Bands = dragBandsOf[Array.FindIndex(found, f => f?.Panel == t.Panel)] is { } db
                                ? new PanelLoadBands(w, db.Select(z => new PanelLoadBand(start + z.From, z.Drag * (w.X + w.Y))).ToList(), t.Drag * (w.X + w.Y))
                                : null,
                        });
                }

                foreach (var (panel, value, bands) in parapetLoads) load.Add(new PanelLoad(panel.Id, value, LoadDirection.LocalZ) { Bands = bands });

                cases.Add(new WindCase(load, direction, c));
                // Pano é carga uniforme: a fachada inteira num pano só perde a variação e a torção.
                if (side > 0 && !corner && c == cpiHere[0] && Math.Abs(thrust) > Tolerance && Math.Abs(arm / thrust) < 0.9 * e)
                    warnings.AddPt($"Vento a {direction:0}°: a excentricidade obtida é {arm / thrust:0.##} m de {e:0.##} m pedidos; divida as fachadas de barlavento e sotavento em mais panos na largura.");
            }
        }

        var memorial = new WindMemorial($"{code.Designation}:{code.Edition}", v0, s1, category.ToString(), cls.ToString(), s3Group, s3,
            eave, height, a, b, cpi, profile, trace);
        return new WindGeneration(cases, qMax, warnings, memorial, local);
    }

    /// <summary>Cotas do perfil do memorial: de 5 em 5 m (10 m acima de 50 m), mais a parede (h) e o topo.</summary>
    private static IEnumerable<double> Levels(double height, double eave)
    {
        var step = height > 50 ? 10 : 5;
        return Enumerable.Range(1, (int)(height / step)).Select(i => i * (double)step).Append(eave).Append(height)
            .Where(z => z > 0 && z <= height + 1e-9).Select(z => Math.Round(z, 3)).Distinct().Order();
    }

    // Telhado múltiplo reconhecido (Tabelas 10 a 12): `Spans` tramos iguais ao longo de `Across`, cumeeiras perpendiculares
    // a ele; nos assimétricos as águas íngremes (ou verticais) olham para −Across.
    private sealed record RaisedVolume(double X0, double X1, double Y0, double Y1, double Base, double Top, int Count, WallPressureCoefficients Ce)
    {
        public Vector3 Center => new((X0 + X1) / 2, (Y0 + Y1) / 2, (Base + Top) / 2);
    }

    // Grupos de paredes acima da cobertura ligadas pelas pontas em planta; o grupo com parede nos quatro lados do seu
    // retângulo fecha um volume.
    private static Dictionary<LoadPanel, RaisedVolume> RaisedVolumes(List<(LoadPanel Panel, Vector3 Normal, Vector3 Center)> above, Nbr6123 code)
    {
        var result = new Dictionary<LoadPanel, RaisedVolume>();
        var group = Enumerable.Range(0, above.Count).ToArray();
        int Find(int i) => group[i] == i ? i : group[i] = Find(group[i]);
        bool Touch(LoadPanel p, LoadPanel q) => p.Outline.Any(u => q.Outline.Any(v => Math.Abs(u.X - v.X) < 1e-3 && Math.Abs(u.Y - v.Y) < 1e-3));
        for (var i = 0; i < above.Count; i++)
            for (var j = i + 1; j < above.Count; j++)
                if (Touch(above[i].Panel, above[j].Panel)) group[Find(i)] = Find(j);
        foreach (var g in Enumerable.Range(0, above.Count).GroupBy(Find).Select(g => g.Select(k => above[k]).ToList()))
        {
            if (g.Count < 4) continue;
            var pts = g.SelectMany(i => i.Panel.Outline).ToList();
            var (x0, x1, y0, y1) = (pts.Min(p => p.X), pts.Max(p => p.X), pts.Min(p => p.Y), pts.Max(p => p.Y));
            var (bottom, top) = (pts.Min(p => p.Z), g.Max(i => WallTop(i.Panel.Outline)));
            // Cada lado precisa de parede (a normal só não distingue os lados opostos): as quatro bordas do retângulo.
            bool Side(bool alongX, double at) => g.Any(i => Math.Abs(alongX ? i.Normal.X : i.Normal.Y) > 0.5 && Math.Abs((alongX ? i.Center.X : i.Center.Y) - at) < 1e-3);
            if (!(Side(true, x0) && Side(true, x1) && Side(false, y0) && Side(false, y1))) continue;
            var (va, vb) = (Math.Max(x1 - x0, y1 - y0), Math.Min(x1 - x0, y1 - y0));
            var ce = code.Coefficients.Walls(Math.Min(top - bottom, 6 * vb), vb, Math.Min(va, 4 * vb));
            var r = new RaisedVolume(x0, x1, y0, y1, bottom, top, g.Count, ce);
            foreach (var i in g) result[i.Panel] = r;
        }
        return result;
    }

    /// <summary>
    /// Faixas da platibanda ao longo do comprimento, como fator sobre o Cf da Tabela 23 (que vale no meio dela): a NBR 6123
    /// não traz a concentração nas pontas; vem da EN 1991-1-4:2005, 7.4.1, Tabela 7.9 e Figura 7.19 (muro e platibanda
    /// cheios, φ = 1): zona A até 0,3·h da ponta, B até 2·h, C até 4·h e D no resto, com D = 1,2. Canto de retorno:
    /// 2,1/1,8/1,4; ponta livre: 2,3/1,4/1,2 com ℓ/h ≤ 3, 2,9/1,8/1,4 com 5 e 3,4/2,1/1,7 com 10 ou mais (linear entre elas).
    /// Devolve os degraus no trecho [from, to] do pano (posição ao longo do eixo) e o fator médio nele.
    /// </summary>
    private static (List<(double From, double Factor)> Steps, double Mean) ParapetEndZones(double lo, double hi, double h, bool returnLo, bool returnHi, double from, double to)
    {
        var ratio = (hi - lo) / h;
        double[] Row(bool ret) => ret ? [2.1, 1.8, 1.4]
            : ratio <= 3 ? [2.3, 1.4, 1.2]
            : ratio <= 5 ? Lerp([2.3, 1.4, 1.2], [2.9, 1.8, 1.4], (ratio - 3) / 2)
            : ratio < 10 ? Lerp([2.9, 1.8, 1.4], [3.4, 2.1, 1.7], (ratio - 5) / 5)
            : [3.4, 2.1, 1.7];
        static double[] Lerp(double[] a, double[] b, double t) => [.. a.Zip(b, (x, y) => x + (y - x) * t)];
        var (rowLo, rowHi) = (Row(returnLo), Row(returnHi));
        double Zone(double[] row, double d) => (d < 0.3 * h ? row[0] : d < 2 * h ? row[1] : d < 4 * h ? row[2] : 1.2) / 1.2;
        double Factor(double x) => Math.Max(Zone(rowLo, x - lo), Zone(rowHi, hi - x));
        var cuts = new[] { 0.3, 2.0, 4.0 }.SelectMany(k => new[] { lo + k * h, hi - k * h })
            .Where(x => x > from + 1e-9 && x < to - 1e-9).Append(from).Append(to).Distinct().Order().ToList();
        var steps = new List<(double From, double Factor)>();
        var sum = 0.0;
        for (var i = 0; i + 1 < cuts.Count; i++)
        {
            var f = Factor((cuts[i] + cuts[i + 1]) / 2);
            sum += f * (cuts[i + 1] - cuts[i]);
            if (steps.Count == 0 || Math.Abs(steps[^1].Factor - f) > 1e-12) steps.Add((cuts[i], f));
        }
        return (steps, to - from > 1e-9 ? sum / (to - from) : Factor(from));
    }

    private static double ParapetCf(Nbr6123 code, double length, double height, List<string> warnings)
    {
        try
        {
            // Sem saber se as platibandas fecham nos cantos, vale o maior Cf das duas condições de extremidade.
            return new[] { false, true }.Max(ends => code.Coefficients.WallOrPlate(length, height, 0, ends).Single(f => f.AlphaDegrees == 90).Cf);
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or NotSupportedException && length < height && length > 0)
        {
            // Mais alta que comprida: fora da Tabela 23 (ℓ/ha ≥ 1); fica o Cf de ℓ/ha = 1, o menor da tabela, em vez de nada.
            var text = $"Platibanda de {length:0.##} × {height:0.##} m: fora da Tabela 23 (ℓ/ha < 1), usado o Cf de ℓ/ha = 1.";
            lock (warnings) if (!warnings.Contains(text)) warnings.Add(text);
            return ParapetCf(code, height, height, warnings);
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or NotSupportedException)
        {
            var text = $"Platibanda de {length:0.##} × {height:0.##} m sem vento: {ex.Message.Split(" (Parameter")[0]}";
            lock (warnings) if (!warnings.Contains(text)) warnings.Add(text);
            return 0;
        }
    }

    private static double WallTop(IReadOnlyList<Vector3> outline)
    {
        var top = double.NegativeInfinity;
        for (var i = 0; i < outline.Count; i++)
        {
            var (p, q) = (outline[i], outline[(i + 1) % outline.Count]);
            if (Math.Abs(p.Z - q.Z) < 1e-6) top = Math.Max(top, p.Z);
        }

        return double.IsFinite(top) ? top : outline.Max(p => p.Z);
    }

    /// <summary>Ce das paredes do canto reentrante que não olham para o vento (ADR 0120, decisão 11).</summary>
    public const double ReentrantWallCe = -0.60;

    private sealed record MultiSpanGeometry(
        Nbr6123 Code, MultiSpanRoof Type, double Theta, Vector3 Across, int Spans, double Gutter, (double X0, double X1, double Y0, double Y1) Plan,
        IReadOnlyList<(LoadPanel Panel, Vector3 Normal, Vector3 Center)> Raised, IReadOnlyDictionary<LoadPanel, Vector3> Outward)
    {
        public double Ce(Vector3 point, Vector3 outward, Vector3 wind)
        {
            // α = 90°: vento paralelo às cumeeiras, faixas b1 e b2 de largura h a partir da borda de barlavento.
            if (Math.Abs(Vector3.Dot(wind, Across)) < 0.5)
            {
                var along = Vector3.Dot(point, wind) - Range(wind).Min;
                var strips = Code.Coefficients.MultiSpan(Type, Theta, 90).Ce;
                var ce90 = strips[along <= Gutter ? "b1" : along <= 2 * Gutter ? "b2" : "b3"];
                // Túnel virtual (duas e três naves simétricas): −0,59 a −0,64 em todas as águas contra −0,49 da média das
                // faixas; b3 sobe para b2 (a favor da segurança, ADR 0120).
                return Type == MultiSpanRoof.Symmetric ? Math.Min(ce90, strips["b2"]) : ce90;
            }
            // Simétrico: a* é o tramo de barlavento. Assimétrico: a* é o tramo para onde olham as águas íngremes, com
            // α = 0° quando o vento bate nelas e 180° no sentido contrário.
            var (u, alpha) = Type == MultiSpanRoof.Symmetric ? (wind, 0.0) : (Across, Vector3.Dot(wind, Across) > 0 ? 0.0 : 180.0);
            var (lo, hi) = Range(u);
            var k = Math.Clamp((int)Math.Floor((Vector3.Dot(point, u) - lo) / ((hi - lo) / Spans)), 0, Spans - 1);
            var (first, second) = k == 0 ? ("a*", "b*") : k == Spans - 1 ? ("x*", "z*") : k == 1 ? ("c*", "d*") : ("m*", "n*");
            var table = Code.Coefficients.MultiSpan(Type, Theta, alpha).Ce;
            var label = Vector3.Dot(outward, u) < 0 ? first : second;
            var ce = table[label];
            // Shed com vento pelas costas das faces verticais (α = 180°): o túnel virtual (malha média, 10H) deu −0,64 na água de
            // barlavento (z*) e −0,26 na água do último tramo (b*), contra −0,2 e −0,1 da Tabela 12 (decisão do João em 01/01/2027, ADR 0120).
            if (ShedRaised(label, alpha)) return Math.Min(ce, label == "z*" ? ShedFirst : ShedSecond);
            // Túnel virtual (duas naves simétricas, θ ≈ 11°): a água de barlavento das naves seguintes deu −0,48 a −0,53
            // contra −0,28 da tabela; leva ao menos o Ce de b* (a favor da segurança, ADR 0120).
            return Type == MultiSpanRoof.Symmetric && k > 0 && Vector3.Dot(outward, u) < 0 ? Math.Min(ce, table["b*"]) : ce;
        }

        public const double ShedFirst = -0.65, ShedSecond = -0.30;

        /// <summary>Verdadeiro quando o pano leva o Ce do túnel do shed (vento pelas costas das faces verticais, z* ou b*).</summary>
        public bool ShedRaised(Vector3 point, Vector3 outward, Vector3 wind)
        {
            if (Type != MultiSpanRoof.VerticalFace || Math.Abs(Vector3.Dot(wind, Across)) < 0.5 || Vector3.Dot(wind, Across) > 0) return false;
            var (lo, hi) = Range(Across);
            var k = Math.Clamp((int)Math.Floor((Vector3.Dot(point, Across) - lo) / ((hi - lo) / Spans)), 0, Spans - 1);
            var inclined = Vector3.Dot(outward, Across) >= 0;
            return inclined && (k == 0 || k == Spans - 1);
        }

        private bool ShedRaised(string label, double alpha) => Type == MultiSpanRoof.VerticalFace && alpha == 180 && label is "z*" or "b*";

        private (double Min, double Max) Range(Vector3 u)
        {
            var d = new[] { Plan.X0 * u.X + Plan.Y0 * u.Y, Plan.X1 * u.X + Plan.Y0 * u.Y, Plan.X0 * u.X + Plan.Y1 * u.Y, Plan.X1 * u.X + Plan.Y1 * u.Y };
            return (d.Min(), d.Max());
        }
    }

    /// <summary>
    /// Reconhece telhado múltiplo de tramos iguais: todas as águas com cumeeira na mesma direção e mais de um plano voltado
    /// para cada lado. Faces verticais que nascem na calha (sem tocar o chão) são a água vertical da Tabela 12.
    /// </summary>
    private static MultiSpanGeometry? MultiSpan(
        List<(LoadPanel Panel, Vector3 Normal, Vector3 Center)> roofs, List<(LoadPanel Panel, Vector3 Normal, Vector3 Center)> walls,
        double z0, double x0, double x1, double y0, double y1, Nbr6123 code, List<string> warnings)
    {
        if (roofs.Count == 0) return null;
        var gutter = roofs.Min(r => r.Panel.Outline.Min(p => p.Z));
        var above = walls.Where(i => i.Panel.Outline.Min(p => p.Z) > z0 + 1e-3 && Math.Abs(i.Panel.Outline.Min(p => p.Z) - gutter) < 1e-3).ToList();
        foreach (var axis in new[] { new Vector3(1, 0, 0), new Vector3(0, 1, 0) })
        {
            var across = axis;
            var perp = new Vector3(across.Y, across.X, 0);
            // faces verticais dos tramos olham ao longo do corte; os oitões acima da calha (normal ao longo das cumeeiras) são parede.
            var raised = above.Where(i => Math.Abs(Vector3.Dot(i.Normal, perp)) < 0.05).ToList();
            // dois tramos: shed de duas águas com duas faces verticais, ou duas águas por tramo (quatro águas).
            if (roofs.Count + raised.Count < 4) continue;
            if (!roofs.Concat(raised).All(r => Math.Abs(Vector3.Dot(r.Normal, perp)) < 0.05 && Math.Abs(Vector3.Dot(r.Normal, across)) > 0.05)) continue;
            // Água vertical olha para longe da água inclinada que termina no topo dela.
            var outward = new Dictionary<LoadPanel, Vector3>();
            foreach (var r in roofs) outward[r.Panel] = Up(r.Normal);
            foreach (var f in raised)
            {
                var top = f.Panel.Outline.Max(p => p.Z);
                var below = roofs.Where(r => Math.Abs(r.Panel.Outline.Max(p => p.Z) - top) < 1e-3)
                    .MinBy(r => Math.Abs(Vector3.Dot(r.Center - f.Center, across)));
                if (below.Panel is null) return null;
                outward[f.Panel] = across * Math.Sign(Vector3.Dot(f.Center - below.Center, across));
            }
            var all = roofs.Concat(raised).ToList();
            double Theta((LoadPanel Panel, Vector3 Normal, Vector3 Center) r) => Math.Acos(Math.Min(1, Math.Abs(r.Normal.Z))) * 180 / Math.PI;
            var minus = all.Where(r => Vector3.Dot(outward[r.Panel], across) < 0).ToList();
            var plus = all.Except(minus).ToList();
            int Planes(List<(LoadPanel Panel, Vector3 Normal, Vector3 Center)> side) =>
                side.Select(r => Math.Round(Vector3.Dot(outward[r.Panel], r.Center), 2)).Distinct().Count();
            var spans = Planes(minus);
            // Os tramos alternam as águas ao longo do corte; lanternim (duas águas para o mesmo lado em seguida) não é tramo.
            var order = all.OrderBy(r => Vector3.Dot(r.Center, across)).Select(r => minus.Contains(r)).ToList();
            if (order.Where((m, i) => i == 0 || m != order[i - 1]).Count() != 2 * spans) return null;
            if (spans < 2 || Planes(plus) != spans) return null;
            var (tMinus, tPlus) = (minus.Select(Theta).ToList(), plus.Select(Theta).ToList());
            if (tMinus.Max() - tMinus.Min() > 0.5 || tPlus.Max() - tPlus.Min() > 0.5)
            {
                warnings.Add("Telhado sem vento: telhado múltiplo com tramos de inclinações diferentes (as Tabelas 10 a 12 pedem tramos iguais).");
                return null;
            }
            var (steep, gentle) = (Math.Max(tMinus[0], tPlus[0]), Math.Min(tMinus[0], tPlus[0]));
            if (tPlus[0] > tMinus[0] + 0.5) across *= -1; // as íngremes passam a olhar para −Across
            var (type, theta) = steep - gentle <= 0.5 ? (MultiSpanRoof.Symmetric, gentle)
                : Math.Abs(steep - 60) <= 0.5 ? (MultiSpanRoof.Asymmetric, 60.0)
                : steep >= 85 ? (MultiSpanRoof.VerticalFace, gentle)
                : ((MultiSpanRoof?)null, 0.0);
            if (type is null)
            {
                warnings.AddPt($"Telhado sem vento: telhado múltiplo assimétrico com água de {steep:0.#}° (as Tabelas 11 e 12 só trazem 60° e a vertical).");
                return null;
            }
            var h = gutter - z0;
            var width = (Math.Abs(across.X) > 0.5 ? x1 - x0 : y1 - y0) / spans;
            if (h > width + 1e-6)
                warnings.AddPt($"Telhado múltiplo com h = {h:0.##} m maior que o tramo a' = {width:0.##} m: as Tabelas 10 a 12 pedem h ≤ a'.");
            var result = new MultiSpanGeometry(code, type.Value, Math.Round(theta, 6), across, spans, h, (x0, x1, y0, y1), raised, outward);
            try { result.Ce(new Vector3((x0 + x1) / 2, (y0 + y1) / 2, gutter), across, across); }
            catch (ArgumentOutOfRangeException e)
            {
                warnings.AddPt($"Telhado sem vento: {e.Message.Split(" (Parameter")[0]}");
                return null;
            }
            warnings.AddPt($"Telhado múltiplo: {spans} tramos de {width:0.##} m, θ = {theta:0.#}°, {code.Coefficients.MultiSpan(type.Value, theta, 90).Source.Table}; Cpe médios das bordas (hachuras) não aplicados (no túnel virtual, shed e duas águas múltiplas tiveram águas com sucção maior que a tabela: confira pelo túnel virtual OpenFOAM).");
            return result;
        }
        return null;
    }

    /// <summary>
    /// Cobertura isolada (7.2, panos sem paredes): uma água pela Tabela 24 e duas águas simétricas pela Tabela 25, só com o
    /// vento perpendicular à geratriz. Dois casos por direção (carregamentos 1 e 2), com Cpi zero na origem; o terreno é a
    /// menor cota dos nós do modelo e q vale no topo. Inclinação fora de 7.2.1 deixa a cobertura sem caso, com aviso; altura livre abaixo do
    /// mínimo usa a tabela mesmo assim, com aviso (sem levantamento seria contra a segurança).
    /// </summary>
    private static WindGeneration IsolatedRoof(
        StructuralModel model, Nbr6123 code, double v0, double s1, TerrainCategory category, BuildingClass? buildingClass, int s3Group,
        IReadOnlyList<double> directions, List<(LoadPanel Panel, Vector3 Normal, Vector3 Center)> roofs, Vector3 center, List<string> warnings,
        double? isolatedFriction)
    {
        var d = code.Raw.CoberturasIsoladas
            ?? throw new NotSupportedException($"Coberturas isoladas não cadastradas na {code.Designation}:{code.Edition}.");
        var points = roofs.SelectMany(r => r.Panel.Outline).ToList();
        var ground = model.Nodes.Select(n => n.Z).Append(points.Min(p => p.Z)).Min();
        var (zLow, zTop) = (points.Min(p => p.Z), points.Max(p => p.Z));
        var free = zLow - ground;
        var tan = roofs.Max(r => Math.Sqrt(Math.Max(0, 1 - r.Normal.Z * r.Normal.Z)) / Math.Abs(r.Normal.Z));
        var ups = roofs.Select(r => Up(r.Normal)).ToList();
        var oneSlope = ups.All(u => (u - ups[0]).Length < 1e-3);
        var gable = !oneSlope && roofs.All(r => Vector3.Dot(new Vector3(Up(r.Normal).X, Up(r.Normal).Y, 0), r.Center - center) > Tolerance);
        var size = Math.Max(points.Max(p => p.X) - points.Min(p => p.X), points.Max(p => p.Y) - points.Min(p => p.Y));
        var cls = buildingClass ?? code.ClassFor(Math.Max(size, zTop - ground));
        var s3 = code.S3(s3Group).Value;
        var q = code.DynamicPressure(code.CharacteristicSpeed(v0, s1, code.S2(category, cls, Math.Max(zTop - ground, Tolerance)).Value, s3));
        warnings.AddPt($"Cobertura isolada (7.2, sem paredes): q = {q:0.###} kN/m² no topo ({zTop - ground:0.##} m acima do nó mais baixo), categoria {category}, classe {cls}; Cpi não se aplica.");
        warnings.Add("Cobertura isolada: a Tabela 25 vale para o espaço livre embaixo. Material estocado, máquinas ou fechamento parcial sob a cobertura (obstrução, que a NBR 6123 não trata) podem dobrar o levantamento: no túnel virtual, um bloco junto ao beiral de sotavento deu 1,2 a 1,3 na água de barlavento contra 0,63 da tabela. Com obstrução prevista, confira pelo túnel virtual OpenFOAM.");
        if (!oneSlope && !gable)
        {
            warnings.Add("Cobertura isolada sem vento: só uma água ou duas águas simétricas com a cumeeira em cima (Tabelas 24 e 25).");
            return new WindGeneration([], 0, warnings);
        }
        if (gable && ups.Any(u => Math.Abs(u.Z - ups[0].Z) > 1e-3))
        {
            warnings.Add("Cobertura isolada sem vento: as duas águas não têm a mesma inclinação (Tabela 25 é para águas simétricas).");
            return new WindGeneration([], 0, warnings);
        }
        var (tgMin, tgMax) = oneSlope ? (0.0, d.UmaAgua.TgMax) : (d.DuasAguas.TgMin, d.DuasAguas.TgMax);
        if (tan < tgMin - 1e-9 || tan > tgMax + 1e-9)
        {
            warnings.AddPt($"Cobertura isolada sem vento: tg θ = {tan:0.###} fora de {tgMin:0.##} a {tgMax:0.##} (7.2.1).");
            return new WindGeneration([], 0, warnings);
        }
        // eixo da inclinação no plano: para onde a água sobe (uma água) ou a normal horizontal de uma das águas.
        var slopeAxis = tan < 1e-9 ? Vector3.Zero : Unit(new Vector3(-ups[0].X, -ups[0].Y, 0));
        var cases = new List<WindCase>();
        var trace = new List<WindPanelTrace>();
        foreach (var direction in directions)
        {
            var rad = direction * Math.PI / 180;
            var w = new Vector3(Math.Round(Math.Cos(rad)), Math.Round(Math.Sin(rad)), 0);
            if (slopeAxis != Vector3.Zero && Math.Abs(Vector3.Dot(w, slopeAxis)) < 0.5)
            {
                // Atrito (7.2.2): Ft = c·q·a·b na direção do vento, nas duas faces juntas; por área do pano, c·q·cos θ.
                if (d.Atrito is not { } f && isolatedFriction is null)
                {
                    warnings.AddPt($"Vento a {direction:0}°: paralelo à geratriz da cobertura isolada, sem caso (atrito não cadastrado nesta edição).");
                    continue;
                }
                // Coeficiente informado por quem chama tem prioridade sobre o da edição (0,5 impresso na de 2023, 0,05 na de 1988).
                var c = isolatedFriction ?? d.Atrito!.Coeficiente;
                var item = d.Atrito?.Item ?? "7.2.2";
                var drag = new LoadCase($"Vento {direction:0}° cobertura isolada atrito") { Nature = LoadNature.Wind, WindOrigin = new WindCaseOrigin(direction, 0) };
                drag.Description = string.Create(PtBr, $"{code.Designation}:{code.Edition}, gerado pelo Reação: cobertura isolada, vento a {direction:0}° paralelo à geratriz, atrito Ft = {c:0.0##}·q·a·b ({item}), q = {q:0.###} kN/m².");
                foreach (var (panel, normal, _) in roofs)
                    drag.Add(new PanelLoad(panel.Id, c * q * Math.Abs(normal.Z) * (w.X + w.Y), Math.Abs(w.X) > 0.5 ? LoadDirection.GlobalX : LoadDirection.GlobalY));
                cases.Add(new WindCase(drag, direction, 0));
                var source = string.Create(PtBr, $"{item}, atrito Ft = {c:0.0##}·q·a·b ({(isolatedFriction is null ? "valor da edição" : "coeficiente informado")})");
                trace.AddRange(roofs.Select(r => new WindPanelTrace(direction, r.Panel.Id, "cobertura isolada", source, "atrito", c, q)));
                warnings.AddPt($"Vento a {direction:0}°: paralelo à geratriz, atrito da cobertura isolada com Ft = {c:0.0##}·q·a·b ({item}).");
                if (c >= 0.1)
                    warnings.AddPt($"Atrito da cobertura isolada com coeficiente {c:0.0##}: é o valor impresso na NBR 6123:2023; a de 1988 trazia 0,05, e o atrito em superfícies (6.1.5 e EN 1991-1-4, 7.5) fica entre 0,01 e 0,04 por face. Confira se o atrito governa a estrutura.");
                continue;
            }
            var along = points.Select(p => Vector3.Dot(p, w)).ToList();
            var (start, depth) = (along.Min(), along.Max() - along.Min());
            // Cobertura baixa: a tabela não vale, mas ficar sem levantamento seria contra a segurança (o atrito a 0° esconderia
            // o pano da pendência de pano sem vento). Usa os coeficientes da tabela, com aviso para conferir pelo túnel.
            if (free < d.AlturaMinima * depth - 1e-9)
                warnings.AddPt($"Vento a {direction:0}°: altura livre {free:0.##} m < {d.AlturaMinima:0.##}·ℓ2 = {d.AlturaMinima * depth:0.##} m, fora da Tabela {(oneSlope ? "24" : "25")} (7.2.1): usados os coeficientes da tabela por aproximação; confira pelo túnel virtual.");
            for (var loading = 1; loading <= 2; loading++)
            {
                // Coeficiente positivo empurra a face de cima para baixo.
                Func<LoadPanel, Vector3, Vector3, double>? down = null;
                if (oneSlope)
                {
                    var u = d.UmaAgua;
                    if (loading == 2 && tan > u.Carregamento2.TgMax + 1e-9) continue;
                    var steep = loading == 2 && tan > u.Carregamento2.TgQuebra;
                    var (windward, leeward) = steep
                        ? (u.Carregamento2.Barlavento[0] * tan + u.Carregamento2.Barlavento[1], u.Carregamento2.Sotavento[0] * tan + u.Carregamento2.Sotavento[1])
                        : (u.Barlavento, u.Sotavento[0] * tan + u.Sotavento[1]);
                    // Carregamento 1: vento vindo do lado alto levanta, vindo do lado baixo empurra; o 2 é o contrário.
                    var fromHigh = Vector3.Dot(w, slopeAxis) <= 0;
                    var sign = (fromHigh ? -1 : 1) * (loading == 1 ? 1 : -1);
                    down = (_, _, p) => sign * (windward + (leeward - windward) * (Vector3.Dot(p, w) - start) / depth);
                }
                else
                {
                    var c = loading == 1 ? d.DuasAguas.Carregamento1 : d.DuasAguas.Carregamento2;
                    var k = tan <= d.DuasAguas.TgQuebra ? 0 : 1;
                    var cpb = Math.Min(c.Barlavento[k][0] * tan + c.Barlavento[k][1], c.BarlaventoMax ?? double.PositiveInfinity);
                    var cps = c.Sotavento[k][0] * tan + c.Sotavento[k][1];
                    down = (_, normal, _) => Vector3.Dot(Up(normal), w) < 0 ? cpb : cps;
                }
                var load = new LoadCase($"Vento {direction:0}° cobertura isolada carregamento {loading}") { Nature = LoadNature.Wind, WindOrigin = new WindCaseOrigin(direction, 0) };
                load.Description = string.Create(PtBr, $"{code.Designation}:{code.Edition}, gerado pelo Reação: cobertura isolada, vento a {direction:0}°, carregamento {loading} (Tabela {(oneSlope ? "24" : "25")}), q = {q:0.###} kN/m².");
                foreach (var (panel, normal, _) in roofs)
                {
                    var sgn = Math.Sign(Vector3.Dot(normal, Up(normal)));
                    var pushDown = AreaAverage(panel.Outline, p => q * down(panel, normal, p));
                    // Tabela 24: variação linear de barlavento a sotavento em oito faixas (formato 65), para a terça da borda não
                    // ficar com a média do pano.
                    PanelLoadBands? bands = null;
                    if (oneSlope && Bands(panel.Outline, w, start, Enumerable.Range(1, 7).Select(i => depth * i / 8),
                            p => (q * down(panel, normal, p), 0, 0)) is { } parts)
                    {
                        pushDown = parts.Sum(x => x.Avg.S0 * x.Area) / parts.Sum(x => x.Area);
                        if (pushDown != 0)
                            bands = new PanelLoadBands(w, parts.Select(x => new PanelLoadBand(start + x.From, -x.Avg.S0 * sgn)).ToList(), -pushDown * sgn);
                    }
                    load.Add(new PanelLoad(panel.Id, -pushDown * sgn, LoadDirection.LocalZ) { Bands = bands });
                    trace.Add(new WindPanelTrace(direction, panel.Id, "cobertura isolada", $"Tabela {(oneSlope ? "24" : "25")}", $"carregamento {loading}", pushDown / q, q));
                }
                cases.Add(new WindCase(load, direction, 0));
            }
        }
        var vk = code.CharacteristicSpeed(v0, s1, code.S2(category, cls, Math.Max(zTop - ground, Tolerance)).Value, s3);
        var memorial = new WindMemorial($"{code.Designation}:{code.Edition}", v0, s1, category.ToString(), cls.ToString(), s3Group, s3,
            free, zTop - ground, points.Max(p => p.X) - points.Min(p => p.X), points.Max(p => p.Y) - points.Min(p => p.Y), [],
            [new WindProfilePoint(zTop - ground, code.S2(category, cls, Math.Max(zTop - ground, Tolerance)).Value, vk, q)], trace);
        return new WindGeneration(cases, q, warnings, memorial);
    }

    /// <summary>
    /// Média de <paramref name="f"/> na área do pano: leque de triângulos a partir do 1º vértice, cada um dividido em
    /// <see cref="Subdivisions"/>² triângulos menores avaliados no centro.
    /// </summary>
    private static double AreaAverage(IReadOnlyList<Vector3> outline, Func<Vector3, double> f) => AreaAverage(outline, p => (f(p), 0, 0)).S0;

    /// <summary>Médias na área de três grandezas de uma vez (triângulos em leque, 12 × 12 subtriângulos cada).</summary>
    private static (double S0, double S1, double S2) AreaAverage(IReadOnlyList<Vector3> outline, Func<Vector3, (double, double, double)> f)
    {
        double s0 = 0, s1 = 0, s2 = 0, area = 0;
        void Add(double weight, (double A, double B, double C) v) => (s0, s1, s2) = (s0 + weight * v.A, s1 + weight * v.B, s2 + weight * v.C);
        // Áreas com sinal pela normal do pano: o leque vale também para pano côncavo (oitão com lanternim) e para a parte
        // cortada em faixas, onde os triângulos de fora se cancelam.
        var normal = PlaneGeometry.Normal(outline);
        for (var t = 1; t + 1 < outline.Count; t++)
        {
            var (p0, e1, e2) = (outline[0], outline[t] - outline[0], outline[t + 1] - outline[0]);
            var at = Vector3.Dot(Vector3.Cross(e1, e2), normal) / 2;
            if (at == 0) continue;
            const int n = Subdivisions;
            for (var i = 0; i < n; i++)
                for (var j = 0; i + j < n; j++)
                {
                    Add(at / (n * n), f(p0 + e1 * ((i + 1 / 3.0) / n) + e2 * ((j + 1 / 3.0) / n)));
                    if (i + j < n - 1) Add(at / (n * n), f(p0 + e1 * ((i + 2 / 3.0) / n) + e2 * ((j + 2 / 3.0) / n)));
                }
            area += at;
        }
        if (Math.Abs(area) > 1e-12) return (s0 / area, s1 / area, s2 / area);
        var (a, b, c) = f(Centroid(outline));
        return (a, b, c);
    }

    private const int Subdivisions = 12;

    /// <summary>
    /// O pano cortado em faixas perpendiculares a <paramref name="w"/> nos cortes que caem dentro dele (s = p·w − start),
    /// com a média de <paramref name="f"/> e a área de cada parte; nulo sem corte dentro do pano.
    /// </summary>
    private static List<(double From, (double S0, double S1, double S2) Avg, double Area)>? Bands(IReadOnlyList<Vector3> outline, Vector3 w, double start,
        IEnumerable<double> cuts, Func<Vector3, (double, double, double)> f)
    {
        var s = outline.Select(p => Vector3.Dot(p, w) - start).ToList();
        var (lo, hi) = (s.Min(), s.Max());
        var inside = cuts.Where(c => double.IsFinite(c) && c > lo + 1e-6 && c < hi - 1e-6).Distinct().Order().ToList();
        if (inside.Count == 0) return null;
        var edges = inside.Prepend(lo).Append(hi).ToList();
        var parts = new List<(double, (double, double, double), double)>();
        for (var i = 0; i + 1 < edges.Count; i++)
        {
            var part = Clip(Clip(outline, w, start + edges[i], 1), w, start + edges[i + 1], -1);
            var area = part.Count >= 3 ? PlaneGeometry.Area(part) : 0;
            if (area > 1e-9) parts.Add((edges[i], AreaAverage(part, f), area));
        }
        return parts.Count >= 2 ? parts : null;
    }

    /// <summary>Parte do polígono com lado·(p·w − c) ≥ 0 (Sutherland–Hodgman, um plano).</summary>
    private static List<Vector3> Clip(IReadOnlyList<Vector3> polygon, Vector3 w, double c, int side)
    {
        var result = new List<Vector3>();
        for (var i = 0; i < polygon.Count; i++)
        {
            var (p, q) = (polygon[i], polygon[(i + 1) % polygon.Count]);
            var (dp, dq) = (side * (Vector3.Dot(p, w) - c), side * (Vector3.Dot(q, w) - c));
            if (dp >= 0) result.Add(p);
            if (dp >= 0 != dq >= 0) result.Add(p + (q - p) * (dp / (dp - dq)));
        }
        return result;
    }

    /// <summary>Junta faixas vizinhas de mesmo valor; nulo quando sobra uma só.</summary>
    private static List<(double From, double S0, double S2)>? Merge(List<(double From, double S0, double S2)> bands)
    {
        var merged = new List<(double From, double S0, double S2)>();
        foreach (var band in bands)
            if (merged.Count == 0 || Math.Abs(band.S0 - merged[^1].S0) > 1e-9 * Math.Max(1, Math.Abs(band.S0)) || Math.Abs(band.S2 - merged[^1].S2) > 1e-9 * Math.Max(1, Math.Abs(band.S2)))
                merged.Add(band);
        return merged.Count >= 2 ? merged : null;
    }

    /// <summary>Vértices e pontos internos (os mesmos da média na área) do contorno.</summary>
    private static IEnumerable<Vector3> SamplePoints(IReadOnlyList<Vector3> outline)
    {
        foreach (var p in outline) yield return p;
        for (var t = 1; t + 1 < outline.Count; t++)
        {
            var (p0, e1, e2) = (outline[0], outline[t] - outline[0], outline[t + 1] - outline[0]);
            const int n = 2 * Subdivisions;   // passo fino: a faixa local mais estreita não escapa entre dois pontos
            for (var i = 0; i <= n; i++)
                for (var j = 0; i + j <= n; j++)
                    yield return p0 + e1 * ((double)i / n) + e2 * ((double)j / n);
        }
    }

    /// <summary>
    /// Panos horizontais ou inclinados com outro pano horizontal ou inclinado mais de 0,5 m acima do centro deles, dentro da
    /// planta desse outro (retângulo envolvente): lajes de pavimento e fundo de caixa d'água. Ficam fora do vento.
    /// </summary>
    public static IReadOnlyList<LoadPanel> InteriorPanels(IEnumerable<LoadPanel> panels)
    {
        var flat = panels.Where(p => p.Outline.Count >= 3 && Math.Abs(PlaneGeometry.Normal(p.Outline).Z) >= 0.05)
            .Select(p => (Panel: p, Center: Centroid(p.Outline))).ToList();
        return flat.Where(r => flat.Any(o => o.Panel != r.Panel && o.Panel.Outline.Min(v => v.Z) > r.Center.Z + 0.5
                && r.Center.X > o.Panel.Outline.Min(v => v.X) + 1e-3 && r.Center.X < o.Panel.Outline.Max(v => v.X) - 1e-3
                && r.Center.Y > o.Panel.Outline.Min(v => v.Y) + 1e-3 && r.Center.Y < o.Panel.Outline.Max(v => v.Y) - 1e-3))
            .Select(r => r.Panel).ToList();
    }

    /// <summary>
    /// Fachadas (+X, −X, +Y, −Y) sem parede de vento, ou com paredes que não chegam a 0,5 m da cobertura mais baixa (sem
    /// cobertura nos panos, só a falta de parede conta): o vento que bate ali não tem onde agir e a força da direção sai só com as outras
    /// faces. Top é o topo das paredes da face (nulo sem parede) e Needed a cota da cobertura. Vazio sem paredes (cobertura
    /// isolada). Pisos internos, platibandas e volumes acima da cobertura não contam.
    /// </summary>
    // shortcut: uma parede qualquer na metade do lado basta; fachada com buraco no meio (pano faltando entre outros) não é achada.
    public static IReadOnlyList<(string Side, double? Top, double Needed)> UncoveredFaces(IEnumerable<LoadPanel> panels)
    {
        var all = panels.Where(p => p.Outline.Count >= 3).ToList();
        var info = all.Except(InteriorPanels(all)).Select(p => (Panel: p, Normal: PlaneGeometry.Normal(p.Outline), Center: Centroid(p.Outline))).ToList();
        var walls = info.Where(i => Math.Abs(i.Normal.Z) < 0.05).ToList();
        if (walls.Count == 0) return [];
        var roofBase = info.Where(i => Math.Abs(i.Normal.Z) >= 0.05).Select(i => i.Panel.Outline.Min(p => p.Z)).DefaultIfEmpty(double.PositiveInfinity).Min();
        var body = walls.Where(i => i.Panel.Outline.Min(p => p.Z) < roofBase - 1).ToList();   // oitão só acima do beiral (galpão aberto) não é fachada
        if (body.Count == 0) return [];
        var pts = body.SelectMany(i => i.Panel.Outline).ToList();
        var (cx, cy) = ((pts.Min(p => p.X) + pts.Max(p => p.X)) / 2, (pts.Min(p => p.Y) + pts.Max(p => p.Y)) / 2);
        var list = new List<(string, double?, double)>();
        foreach (var (side, alongX, sign) in new[] { ("+X", true, 1), ("−X", true, -1), ("+Y", false, 1), ("−Y", false, -1) })
        {
            bool On((LoadPanel Panel, Vector3 Normal, Vector3 Center) i) => Math.Abs(alongX ? i.Normal.X : i.Normal.Y) > 0.9 && sign * (alongX ? i.Center.X - cx : i.Center.Y - cy) > -1e-6;
            // o topo conta também o oitão acima do beiral, que fecha a fachada até a cobertura
            double? top = body.Any(On) ? walls.Where(i => On(i) && i.Panel.Outline.Min(p => p.Z) < roofBase - 1e-6).Max(i => i.Panel.Outline.Max(p => p.Z)) : null;
            if (top is not { } t || !double.IsPositiveInfinity(roofBase) && t < roofBase - 0.5) list.Add((side, top, roofBase));
        }
        return list;
    }

    private static Vector3 Centroid(IReadOnlyList<Vector3> outline) =>
        outline.Aggregate(Vector3.Zero, (sum, p) => sum + p) * (1.0 / outline.Count);

    private static Vector3 Unit(Vector3 v) => v * (1 / v.Length);

    private static Vector3 Up(Vector3 n) => n.Z >= 0 ? n : n * -1;

    // Componente horizontal da normal ao longo do lado maior (zero quando a cumeeira é paralela a ele).
    private static (double Along, double Across) Horizontal(Vector3 n, bool longAlongX) => longAlongX ? (n.X, n.Y) : (n.Y, n.X);
}

internal sealed class IsolatedRoofData
{
    public double AlturaMinima { get; set; }
    public FrictionData? Atrito { get; set; }
    public OneSlopeData UmaAgua { get; set; } = new();
    public TwoSlopeData DuasAguas { get; set; } = new();

    internal sealed class FrictionData
    {
        public string Item { get; set; } = "";
        public double Coeficiente { get; set; }
    }

    internal sealed class OneSlopeData
    {
        public double TgMax { get; set; }
        public double Barlavento { get; set; }
        public List<double> Sotavento { get; set; } = new();
        public SteepData Carregamento2 { get; set; } = new();
    }

    internal sealed class SteepData
    {
        public double TgQuebra { get; set; }
        public double TgMax { get; set; }
        public List<double> Barlavento { get; set; } = new();
        public List<double> Sotavento { get; set; } = new();
    }

    internal sealed class TwoSlopeData
    {
        public double TgMin { get; set; }
        public double TgMax { get; set; }
        public double TgQuebra { get; set; }
        public LoadingData Carregamento1 { get; set; } = new();
        public LoadingData Carregamento2 { get; set; } = new();
    }

    internal sealed class LoadingData
    {
        public List<List<double>> Barlavento { get; set; } = new();
        public double? BarlaventoMax { get; set; }
        public List<List<double>> Sotavento { get; set; } = new();
    }
}
