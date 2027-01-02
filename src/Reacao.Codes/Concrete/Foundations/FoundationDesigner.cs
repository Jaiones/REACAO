using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;

namespace Reacao.Codes.Concrete.Foundations;

/// <summary>Esforços no topo da fundação numa combinação: N de compressão positiva, momentos e horizontais, kN e kN·m.</summary>
/// <param name="Ultimate">Verdadeiro para ELU (concreto e aço); falso para serviço (solo e estacas).</param>
/// <param name="Ma">Momento no plano da dimensão a (gira em torno do eixo paralelo a b).</param>
/// <param name="Mb">Momento no plano da dimensão b.</param>
/// <param name="Ha">Força horizontal na direção de a; o momento na base cresce Ha·h.</param>
/// <param name="Hb">Força horizontal na direção de b.</param>
public sealed record FoundationLoad(string Combination, bool Ultimate, double N, double Ma = 0, double Mb = 0, double Ha = 0, double Hb = 0)
{
    // Momentos na base do elemento de fundação (altura h), com as horizontais aplicadas no topo.
    internal (double Ma, double Mb) AtBase(double h) => (Ma + Ha * h, Mb + Hb * h);

    /// <summary>
    /// Fator sobre a tensão admissível do solo nesta combinação de serviço: 1 + o acréscimo do critério quando o vento é a
    /// ação variável principal (NBR 6122:2019, 6.3.2); 1 nas demais.
    /// </summary>
    public double SoilFactor { get; init; } = 1;

    /// <summary>Combinação quase permanente: a da flecha da viga alavanca (NBR 6118, Tabela 13.3). Sem nenhuma marcada, valem todas as de serviço.</summary>
    public bool QuasiPermanent { get; init; }

    /// <summary>
    /// Sapata de divisa: momento no pé do pilar (kN·m) e empuxo na base (kN, positivo para o pilar interno) do pórtico com a viga alavanca,
    /// já somados nos esforços do pilar. O empuxo fica na viga, que o leva à outra base, e não entra em <see cref="Ha"/> e <see cref="Hb"/>. Nulo sem esse cálculo: vale a estimativa
    /// de <see cref="AssociatedFootings.LeverFrame"/>.
    /// </summary>
    public (double Moment, double Thrust)? LeverFrame { get; init; }

    /// <summary>
    /// Peso do pilarete sobre a fundação, kN (característico; fora de <see cref="N"/>). Entra no peso da fundação, em
    /// serviço e como favorável (÷ 1,2) no tombamento, no deslizamento e no arrancamento, e com 1,4 em N nas bielas.
    /// </summary>
    public double PedestalWeight { get; init; }

    /// <summary>Tensão (ou carga de estaca) admissível desta combinação e o texto da trilha.</summary>
    internal (double Limit, string Text) Allowable(double value, string what = "tensão admissível") => SoilFactor > 1 + 1e-9
        ? (value * SoilFactor, string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
            $"{what} com {(SoilFactor - 1) * 100:0.#} % a mais, vento como ação variável principal (ABNT NBR 6122:2019, 6.3.2)"))
        : (value, what);
}

/// <summary>Sapata isolada retangular, com pilar centrado ou, com <see cref="ColumnA"/> e <see cref="ColumnB"/>, fora do centro. Dimensões em m, σadm em kN/m², fck em MPa.</summary>
/// <param name="Cover">Cobrimento nominal da face inferior, m; d = h − cobrimento − 1 cm (meia barra de 20 mm).</param>
/// <param name="AllowableSoilPressure">Tensão admissível do solo (serviço), kN/m².</param>
public sealed record FootingData(double A, double B, double H, double Ap, double Bp, double Cover, double FckMPa, double AllowableSoilPressure)
{
    public double D => H - Cover - 0.01;

    /// <summary>
    /// Peso permanente sobre o solo, kN: sapata como paralelepípedo a·b·h a 25 kN/m³ (NBR 6120) e, pelo registro, o aterro
    /// (<see cref="FoundationDesigner.FillWeight"/>).
    /// </summary>
    // Pelo registro vem o volume da piramidal (FoundationDesigner.Volume); o padrão aqui é o paralelepípedo.
    public double Weight { get; init; } = FoundationDesigner.ConcreteUnitWeight * A * B * H;

    /// <summary>Coeficiente de atrito base–solo μ = tg δ; nulo = não informado (o deslizamento fica como nota).</summary>
    public double? SoilFriction { get; init; }

    /// <summary>Eixo do pilar a partir do centro da sapata, na direção de a (m); os momentos das cargas são os do centro.</summary>
    public double ColumnA { get; init; }

    /// <summary>Ver <see cref="ColumnA"/>, na direção de b.</summary>
    public double ColumnB { get; init; }

    /// <summary>
    /// Lados da sapata centrada que tem, dos dois lados do pilar, a aba maior desta: bielas, tirantes e rigidez saem dela, com a
    /// mesma pressão no solo (a favor da segurança na aba menor). Iguais a a e b com o pilar no centro.
    /// </summary>
    internal (double A, double B) Mirrored => (A + 2 * Math.Abs(ColumnA), B + 2 * Math.Abs(ColumnB));

    /// <summary>
    /// Falso quando o modelo tem sismo: a NBR 6118 (24.2) não admite concreto simples sob sismo, então a face de cima da
    /// aba que descola não pode contar com a tração do concreto.
    /// </summary>
    public bool PlainConcreteAllowed { get; init; } = true;

    /// <summary>Piramidal: a altura cai da face do pilar para a borda, e a flexível não é verificada assim.</summary>
    public bool Sloped { get; init; }

    /// <summary>Faces reais do pilar (m), para a rigidez, quando ap e bp são os do quadrado equivalente ao circular; nulo = ap e bp.</summary>
    internal (double Ap, double Bp)? Faces { get; init; }

    /// <summary>Mesas do pilar em U, a partir do eixo dele (<see cref="Reacao.Core.Model.FoundationColumn.Flanges"/>).</summary>
    public (bool AlongA, double First, double Second, double Thickness)? Flanges { get; init; }

    /// <summary>Altura na borda e largura do topo da piramidal (m) em a e em b; só contam com <see cref="Sloped"/>.</summary>
    public (double H0, double TopA, double TopB) Ramp { get; init; }

    /// <summary>
    /// Seção na face do pilar, por metro, para o momento na direção de a ou de b: módulo do topo W (m³/m) e altura média (m).
    /// Altura constante: h²/6 e h. Piramidal: retângulo da borda com o trapézio da rampa em cima.
    /// </summary>
    internal (double Modulus, double Mean) FaceSection(bool alongA)
    {
        if (!Sloped)
            return (H * H / 6, H);
        var (w, top, h0) = (alongA ? B : A, alongA ? Ramp.TopB : Ramp.TopA, Ramp.H0);
        var t = H - h0;
        var (a1, a2) = (w * h0, (w + top) / 2 * t);
        var (y1, y2) = (h0 / 2, h0 + t / 3 * (w + 2 * top) / (w + top));
        var y = (a1 * y1 + a2 * y2) / (a1 + a2);
        var inertia = w * h0 * h0 * h0 / 12 + a1 * (y - y1) * (y - y1)
            + t * t * t * (w * w + 4 * w * top + top * top) / (36 * (w + top)) + a2 * (y2 - y) * (y2 - y);
        return (inertia / (H - y) / w, (a1 + a2) / w);
    }
}

/// <summary>Bloco rígido com n estacas iguais em polígono regular e pilar centrado. Dimensões em m, cargas em kN.</summary>
/// <param name="Piles">Número de estacas, 2 ou mais.</param>
/// <param name="Radius">Distância do centro ao eixo de cada estaca (duas estacas: metade do espaçamento).</param>
/// <param name="StartAngle">Ângulo da primeira estaca a partir do eixo de a, rad (quatro estacas com lados paralelos: π/4).</param>
/// <param name="PileDiameter">Diâmetro da estaca.</param>
/// <param name="PileCapacity">Carga admissível de uma estaca (serviço), kN.</param>
/// <param name="Cover">Cobrimento até a armadura, m; d = h − cobrimento − 1 cm.</param>
public sealed record PileCapData(int Piles, double Radius, double StartAngle, double H, double Ap, double Bp, double PileDiameter,
    double PileCapacity, double Cover, double FckMPa)
{
    public double D => H - Cover - 0.01;

    /// <summary>Peso do bloco e do aterro, kN, somado à força do pilar nas estacas em serviço (0 quando não se sabe a planta).</summary>
    public double Weight { get; init; }

    /// <summary>Quanto a biela junto à estaca se alarga para cada lado até a armadura, m (<see cref="ConcreteCriteria.PileStrutSpread"/>); zero = nada.</summary>
    public double StrutSpread { get; init; }

    /// <summary>Limites do projeto para o bloco; nulo = só os da norma.</summary>
    public PileCapSettings? Settings { get; init; }
}

/// <summary>
/// Fachada das fundações para a janela do módulo (ADR 0131): recebe a geometria e os esforços por combinação e devolve
/// as verificações com aproveitamento e trilha, no mesmo <see cref="MemberCheckResult"/> das barras (Id = nó do apoio).
/// Sapata: solo com descolamento (serviço), rigidez, bielas junto ao pilar e tirantes (ELU). Bloco: carga nas estacas
/// (serviço), ângulo, bielas junto ao pilar e às estacas e tirantes (ELU), pelo modelo de Blévot.
/// </summary>
public static partial class FoundationDesigner
{
    private static readonly NormReference Norm = new("ABNT NBR 6118", "2023");

    /// <summary>Peso específico do concreto armado, kN/m³ (ABNT NBR 6120:2019, Tabela 1).</summary>
    public const double ConcreteUnitWeight = 25;

    /// <summary>Peso específico do aterro quando o registro dá só a altura, kN/m³ (ABNT NBR 6120:2019, Tabela 1, solo).</summary>
    public const double DefaultFillUnitWeight = 18;

    /// <summary>
    /// Aterro sobre a fundação (formato 38), kN: γs·hf·(a·b − Σ ap·bp), descontando a seção dos pilares que o atravessam.
    /// </summary>
    /// <remarks>
    /// Na sapata piramidal o aterro também enche o vazio sobre as rampas, a·b·h − V.
    /// </remarks>
    public static double FillWeight(Reacao.Core.Model.Foundation f) =>
        f.FillHeight is > 0 && f.FillHeight is { } hf
            ? (f.FillUnitWeight ?? DefaultFillUnitWeight) * (hf * Math.Max(0, f.A * f.B - f.Columns.Sum(c => c.Ap * c.Bp)) + f.A * f.B * f.H - Volume(f))
            : 0;

    /// <summary>Folga do topo da sapata piramidal quando o registro não a traz, m (prática de projeto).</summary>
    public const double DefaultTopMargin = 0.025;

    /// <summary>
    /// Volume de concreto da fundação, m³: a·b·h; na sapata piramidal (formato 43), o prisma da borda a·b·h0 mais o
    /// tronco até o topo (pilar mais a folga) pela fórmula do prismoide, (h − h0)/6·(A_base + A_topo + 4·A_meio), exata
    /// para faces planas.
    /// </summary>
    public static double Volume(Reacao.Core.Model.Foundation f)
    {
        if (!f.IsSloped || f.Columns.Count != 1)
            return f.A * f.B * f.H;
        var (h0, margin) = (f.EdgeHeight!.Value, f.TopMargin ?? DefaultTopMargin);
        var (a0, b0) = (f.Columns[0].Ap + 2 * margin, f.Columns[0].Bp + 2 * margin);
        return f.A * f.B * h0 + (f.H - h0) / 6 * (f.A * f.B + a0 * b0 + 4 * (f.A + a0) / 2 * (f.B + b0) / 2);
    }

    // Fundação e aterro, kN.
    private static double WeightOf(Reacao.Core.Model.Foundation f) => ConcreteUnitWeight * Volume(f) + FillWeight(f);

    /// <summary>
    /// Pilar tracionando a fundação: equilíbrio no ELU com o peso como ação permanente favorável, γf = 0,9 (ABNT NBR
    /// 8681:2025, 5.1.4.1, Tabelas 1 e 2 dão 1,0 para a permanente favorável; 0,9 fica a favor da segurança no equilíbrio
    /// de corpo rígido): −Nd ≤ 0,9·W. Nulo quando nenhuma combinação última traciona. Sem peso conhecido, W = 0 e a
    /// verificação falha, para não passar em silêncio.
    /// </summary>
    internal static MemberCheck? Uplift(IReadOnlyList<FoundationLoad> loads, double weight, string what, string pull = "força normal de cálculo (negativa: tração)")
    {
        var worst = loads.Where(l => l.Ultimate && l.N < 0).MinBy(l => l.N);
        if (worst is null)
            return null;
        var u = weight > 0 ? -worst.N / (FavorableWeight * weight) : double.PositiveInfinity;
        return new MemberCheck("ARRANCAMENTO", "Arrancamento", Geotechnical with { Item = "6.2.1.1.2" }, worst.Combination, 0, u,
            Step("ARRANCAMENTO", $"Pilar tracionando {what}", "−Nd ≤ W/1,2", u,
                Sym("Nd", worst.N, "kN", pull), Sym("W", weight, "kN", "peso da sapata e do aterro"),
                Sym("W/1,2", FavorableWeight * weight, "kN", "peso favorável minorado por γm = 1,2")));
    }

    /// <summary>
    /// Área comprimida da base em serviço: pelo menos 2/3 da área total (<see cref="SpreadFooting.MinimumContact"/>). Nulo com
    /// a base toda em contato em todas as combinações; resultante fora da base (contato 0) dá aproveitamento infinito.
    /// </summary>
    internal static MemberCheck? Contact(IEnumerable<(string Combination, double Ratio)> service)
    {
        var (combination, ratio) = service.Append((Combination: "", Ratio: 1)).MinBy(c => c.Ratio);
        if (ratio > 1 - 1e-9)
            return null;
        var u = ratio > 0 ? SpreadFooting.MinimumContact / ratio : double.PositiveInfinity;
        return new MemberCheck("AREA_COMPRIMIDA", "Área comprimida da base", Geotechnical with { Item = "7.6.2" }, combination, 0, u,
            Step("AREA_COMPRIMIDA", "Base em contato com o solo", "Ac ≥ 2/3·A", u,
                Sym("Ac/A", ratio, "", "fração da base em contato com o solo"), Sym("2/3", SpreadFooting.MinimumContact, "", "fração mínima")));
    }

    /// <summary>Peso favorável na tração, no deslizamento e no tombamento: minorado por γm = 1,2 (ABNT NBR 6122:2019, 6.2.1.1.2).</summary>
    internal const double FavorableWeight = 1 / 1.2;

    /// <summary>Minoração da resistência do solo no deslizamento: γm = 1,4 (ABNT NBR 6122:2019, 6.2.1.1.2).</summary>
    internal const double SoilResistanceFactor = 1.4;

    internal static readonly NormReference Geotechnical = new("ABNT NBR 6122", "2019");


    /// <summary>
    /// Tombamento da sapata isolada no ELU: a resultante de Nd com o peso favorável W/1,2 (ABNT NBR 6122:2019, 6.2.1.1.2)
    /// fica dentro da base, e ≤ a/2 e e ≤ b/2. Entram também as combinações que tracionam o pilar sem levantar a sapata; as que
    /// a levantam (Nd + W/1,2 ≤ 0) ficam com o arrancamento. Nulo sem momento na base.
    /// </summary>
    private static MemberCheck? Overturning(FootingData f, IReadOnlyList<FoundationLoad> loads)
    {
        var worst = loads.Where(l => l.Ultimate && l.N + FavorableWeight * f.Weight > 0).MaxBy(l => Eccentricity(f, l));
        if (worst is null || Eccentricity(f, worst) is var u && u < 1e-9)
            return null;
        var (ma, mb) = worst.AtBase(f.H);
        var n = worst.N + FavorableWeight * f.Weight;
        return new MemberCheck("TOMBAMENTO", "Tombamento da sapata", Geotechnical with { Item = "6.2.1.1.2" }, worst.Combination, 0, u,
            Step("TOMBAMENTO", "Resultante dentro da base", "e ≤ a/2 e e ≤ b/2", u,
                Sym("Nd", worst.N, "kN", "força normal de cálculo (negativa: tração)"), Sym("W/1,2", FavorableWeight * f.Weight, "kN", "peso da sapata e do aterro, favorável, minorado por γm = 1,2"),
                Sym("Ma,base", ma, "kN·m", "momento na base no plano de a"), Sym("Mb,base", mb, "kN·m", "momento na base no plano de b"),
                Sym("ea", Math.Abs(ma) / n, "m", "excentricidade na direção de a"), Sym("a/2", f.A / 2, "m", "limite na direção de a"),
                Sym("eb", Math.Abs(mb) / n, "m", "excentricidade na direção de b"), Sym("b/2", f.B / 2, "m", "limite na direção de b")));
    }

    // Excentricidade da resultante no ELU como fração da meia base, a maior das duas direções: 1 é a borda. Exige Nd + W/1,2 > 0.
    private static double Eccentricity(FootingData f, FoundationLoad l)
    {
        var (ma, mb) = l.AtBase(f.H);
        return 2 / (l.N + FavorableWeight * f.Weight) * Math.Max(Math.Abs(ma) / f.A, Math.Abs(mb) / f.B);
    }

    public static MemberCheckResult Footing(int nodeId, FootingData f, IReadOnlyList<FoundationLoad> loads)
    {
        ArgumentNullException.ThrowIfNull(f);
        var checks = new List<MemberCheck>();
        var notes = new List<CriteriaIssue>();
        if (!(f.A > f.Ap && f.B > f.Bp && f.Ap > 0 && f.Bp > 0 && f.D > 0 && f.AllowableSoilPressure > 0 && f.FckMPa is >= 20 and <= 90))
            return new(nodeId, null, [], [new(CriteriaIssueKind.Error, "DADOS_INVALIDOS", "Confira a > ap, b > bp, d > 0, σadm > 0 e fck de 20 a 90 MPa.")]);
        var (aw, bw) = f.Mirrored;
        var offCenter = aw + bw > f.A + f.B + 1e-9;
        var flexible = !SpreadFooting.IsRigid(aw, bw, f.Faces?.Ap ?? f.Ap, f.Faces?.Bp ?? f.Bp, f.H);
        if (flexible && offCenter)
            notes.Add(new(CriteriaIssueKind.Error, "SAPATA_FLEXIVEL", "Sapata flexível com o pilar fora do centro (h menor que um terço da maior aba, dobrada): caso não verificado; aumente h até ficar rígida (22.6.1).", Norm with { Item = "22.6.1" }));
        else if (flexible)
            notes.Add(f.Sloped || loads.Any(l => l.Ultimate && l.N < 0)
                ? new(CriteriaIssueKind.Error, "SAPATA_FLEXIVEL", $"Sapata flexível (h < (a − ap)/3) {(f.Sloped ? "piramidal" : "com o pilar tracionado")}: caso não verificado; aumente h até ficar rígida (22.6.1).", Norm with { Item = "22.6.1" })
                : new(CriteriaIssueKind.Note, "SAPATA_FLEXIVEL", "Sapata flexível (h < (a − ap)/3): verificada como laje, por flexão, força cortante e punção (22.6.2.3).", Norm with { Item = "22.6.2.3" }));
        var concrete = new ConcreteDesignParameters(f.FckMPa);

        // Solo com o peso da sapata; combinação que traciona a base inteira (N + W ≤ 0) dá aproveitamento infinito.
        var service = loads.Where(l => !l.Ultimate).ToList();
        if (service.Count == 0)
            notes.Add(new(CriteriaIssueKind.Error, "SEM_SERVICO", "Sem combinação de serviço: o solo não foi verificado."));
        else
            checks.Add(Worst(service.Select(l =>
            {
                var (ma, mb) = l.AtBase(f.H);
                var p = l.N + f.Weight > 0 ? SpreadFooting.SoilPressureBiaxial(l.N + f.Weight, ma, mb, f.A, f.B) : null;
                var (limit, text) = l.Allowable(f.AllowableSoilPressure);
                var u = p is { } q ? q.Max / limit : double.PositiveInfinity;
                return new MemberCheck("SOLO", "Tensão no solo", Norm with { Item = "22.6" }, l.Combination, 0, u,
                    Step("SOLO", "Tensão máxima no solo com descolamento", "σmáx ≤ σadm", u,
                        Sym("N", l.N, "kN", "força normal de serviço"), Sym("W", f.Weight, "kN", "peso da sapata e do aterro"),
                        Sym("Ma,base", ma, "kN·m", "momento na base no plano de a"),
                        Sym("Mb,base", mb, "kN·m", "momento na base no plano de b"), Sym("σmáx", p?.Max ?? double.NaN, "kPa", "maior tensão, num canto"),
                        Sym("σadm", limit, "kPa", text),
                        Sym("contato", p?.ContactRatio ?? 0, "", "fração da base em contato com o solo")));
            })));
        if (Contact(service.Select(l => (l.Combination, l.AtBase(f.H) is var (ma, mb) && l.N + f.Weight > 0
                ? SpreadFooting.SoilPressureBiaxial(l.N + f.Weight, ma, mb, f.A, f.B)?.ContactRatio ?? 0 : 0))) is { } contact)
            checks.Add(contact);

        if (Overturning(f, loads) is { } overturning)
            checks.Add(overturning);

        var ultimate = loads.Where(l => l.Ultimate).Select(OnStruts).Where(l => l.N > 0).ToList();
        // Combinação que tomba não tem pressão no solo que dê bielas: ela reprova no tombamento, não aqui.
        var standing = ultimate.Where(l => Eccentricity(f, l) < 1).ToList();
        if (ultimate.Count == 0)
            notes.Add(new(loads.Any(l => l.Ultimate) ? CriteriaIssueKind.Note : CriteriaIssueKind.Error, "SEM_ELU", "Sem combinação última com compressão: bielas e tirantes não foram verificados."));
        else if (standing.Count > 0 && flexible)
        {
            if (!f.Sloped && !offCenter)
                foreach (var kind in standing.SelectMany(l => FlexibleFooting(f, l, Equivalent(f, l), concrete)).GroupBy(k => k.Id))
                    checks.Add(Worst(kind));
        }
        else if (standing.Count > 0)
            checks.Add(Worst(standing.Select(l =>
            {
                // Com momento, toma-se a pressão máxima em toda a base: Nd,eq = σmáx·a·b (a favor da segurança). O peso da
                // sapata (0,9·W, favorável) segura a base no chão e desce direto ao solo: entra no equilíbrio e sai da
                // pressão que chega às bielas. Sem ele, o pilar leve de galpão com vento "tombava" sempre.
                var ndEq = Equivalent(f, l);
                var (tauSd, tauRd2) = SpreadFooting.ColumnFaceShear(ndEq * (aw / f.A) * (bw / f.B), aw, bw, f.Ap, f.Bp, f.D, concrete);
                var ta = SpreadFooting.Tie(ndEq * (aw / f.A), aw, f.Ap, f.D);
                var tb = SpreadFooting.Tie(ndEq * (bw / f.B), bw, f.Bp, f.D);
                var u = ta is null || tb is null ? double.PositiveInfinity : tauSd / tauRd2;
                // Mínima: a 22.6.4.1.1 não fixa uma para a sapata rígida; a flexível segue as lajes (22.6.4.1.3). Aplica-se a de
                // laje armada em duas direções (19.3.3.2, Tabela 19.1: 0,67·ρmín·h por metro) também na rígida, a favor da segurança.
                var perMeter = SlabMinimumSteel.PerMeter(SlabSteelPosition.PositiveTwoWay, f.H, Math.Min(f.D, 0.999 * f.H), concrete);
                var (minA, minB) = (perMeter * f.B, perMeter * f.A);
                return new MemberCheck("BIELA_PILAR", "Bielas junto ao pilar e tirantes", Norm with { Item = "22.6.2.2 e 22.6.3" }, l.Combination, 0, u,
                    Step("BIELA_PILAR", "Compressão diagonal junto ao pilar", "τSd ≤ τRd2", u,
                        Sym("Nd", l.N, "kN", "força normal de cálculo"), Sym("Nd,eq", ndEq, "kN", "σmáx·a·b − 0,9·W, com os momentos"),
                        Sym("a'", offCenter ? aw : double.NaN, "m", "lado em a com a aba maior dos dois lados do pilar"), Sym("b'", offCenter ? bw : double.NaN, "m", "lado em b com a aba maior dos dois lados do pilar"),
                        Sym("d", f.D, "m", "altura útil"), Sym("τSd", tauSd, "kPa", "tensão no contorno do pilar"),
                        Sym("τRd2", tauRd2, "kPa", "resistência da biela (19.5.3.1)"),
                        Sym("As,mín", perMeter * 1e4, "cm²/m", "0,67·ρmín·h (Tabela 19.1, laje em duas direções)"),
                        Sym("As,a", ta is { } x ? Math.Max(StrutAndTie.TieSteel(x), minA) * 1e4 : double.NaN, "cm²", "tirante na direção de a, com a mínima na largura b (sem valor com a biela abatida, tg θ < 0,57)"),
                        Sym("As,b", tb is { } y ? Math.Max(StrutAndTie.TieSteel(y), minB) * 1e4 : double.NaN, "cm²", "tirante na direção de b, com a mínima na largura a")));
            })));

        BetweenFlanges(f, standing, concrete, checks, notes);

        // Base que descola no ELU: na aba do lado que sobe não há pressão do solo embaixo, e o peso da sapata e do aterro a
        // flexiona para baixo, com tração na face de cima. O modelo de bielas (22.6.3) só vê a face de baixo. Em cada
        // direção, distribuição plana numa direção (triangular no trecho em contato) e a aba do lado de menor pressão como
        // balanço a partir da face do pilar: Md = ∫(γ·w − σ)·s ds por metro, com γ = 0,9 e 1,4 no peso (o pior). Com Md > 0
        // a face de cima precisa de armadura de flexão (22.6.4.1.3, que manda a sapata seguir as lajes, e 17.3.5.2.1 para a
        // mínima), nas posições "superior a" e "superior b" (WithTop); sem elas gravadas fica a pendência com Md e As.
        var flaps = loads.Where(l => l.Ultimate && l.N + 0.9 * f.Weight > 0 && Eccentricity(f, l) < 1
                && l.AtBase(f.H) is var (ma0, mb0) && SpreadFooting.SoilPressureBiaxial(l.N + 0.9 * f.Weight, ma0, mb0, f.A, f.B) is { ContactRatio: < 1 - 1e-9 }).SelectMany(l =>
        {
            var (ma, mb) = l.AtBase(f.H);
            return new[] { (Dir: "a", M: ma, Len: f.A, Wid: f.B, Col: f.Ap, At: f.ColumnA), (Dir: "b", M: mb, Len: f.B, Wid: f.A, Col: f.Bp, At: f.ColumnB) }
                .Select(d => (l.Combination, d.Dir, Md: new[] { 0.9, 1.4 }.Max(g => TopMoment(l.N, g * f.Weight, d.M, d.Len, d.Wid, d.Col, d.At))));
        }).Where(x => x.Md > 1e-6).OrderByDescending(x => x.Md / f.FaceSection(x.Dir == "a").Modulus).ToList();
        foreach (var lifted in flaps.Take(1))
        {
            // Sem armadura em cima, a aba é concreto simples nessa face (24.1): vale a tração do concreto no ELU (24.5.1), com
            // σct,Rd = 0,85·fctk,inf/γc e γc = 1,2·1,4 (24.5.2.1 e 24.5.2.2), por metro: Mrd = σct,Rd·W, W = h²/6 na altura constante.
            // A sapata apoia direto no solo (24.2); com sismo ou fora de C15 a C40 (24.3) o concreto simples não vale e segue a armadura.
            var plainOk = f.PlainConcreteAllowed && f.FckMPa <= 40;
            var (modulus, mean) = f.FaceSection(lifted.Dir == "a");
            var plain = 0.85 * 0.7 * concrete.Fctm / (1.2 * 1.4) * modulus;
            if (plainOk && lifted.Md <= plain)
            {
                checks.Add(new MemberCheck("FLEXAO_FACE_SUPERIOR", "Face de cima da aba sem solo embaixo", Norm with { Item = "24.5.2.1 e 24.5.2.2" }, lifted.Combination, 0,
                    lifted.Md / plain,
                    Step("FLEXAO_FACE_SUPERIOR", $"Aba na direção de {lifted.Dir} do lado que descola, em concreto simples na face de cima", "Md ≤ σct,Rd·W", lifted.Md / plain,
                        Sym("Md", lifted.Md, "kN·m/m", "peso da sapata e do aterro (γ 0,9 ou 1,4) menos a pressão do solo na aba"),
                        Sym("h", f.H, "m", "altura da sapata"),
                        Sym("W", modulus, "m³/m", f.Sloped ? "módulo do topo da seção com as rampas, na face do pilar" : "h²/6"),
                        Sym("σct,Rd", 0.85 * 0.7 * concrete.Fctm / (1.2 * 1.4), "kPa", "0,85·fctk,inf/(1,2·1,4), tração do concreto simples"),
                        Sym("Mrd", plain, "kN·m/m", "momento que a seção de 1 m resiste sem armadura em cima"))));
                continue;
            }

            var asTop = Reacao.Codes.Concrete.Beams.RectangularBeamFlexure.DesignSingly(1, mean, mean - (f.H - f.D), lifted.Md, concrete);
            var need = Math.Max(asTop.AsRequired, asTop.AsMin);
            // A verificação é a da pior direção; a área, a de cada uma, na largura toda. Zero onde o concreto simples basta.
            double Total(string dir)
            {
                var (w, depth) = f.FaceSection(dir == "a");
                var md = flaps.Where(x => x.Dir == dir).Select(x => x.Md).DefaultIfEmpty(0).Max();
                if (md <= (plainOk ? 0.85 * 0.7 * concrete.Fctm / (1.2 * 1.4) * w : 0))
                    return 0;
                var steel = Reacao.Codes.Concrete.Beams.RectangularBeamFlexure.DesignSingly(1, depth, depth - (f.H - f.D), md, concrete);
                return Math.Max(steel.AsRequired, steel.AsMin) * (dir == "a" ? f.B : f.A);
            }

            var (totalA, totalB) = (Total("a"), Total("b"));
            var positions = $"sugira ou digite no Detalhamento {string.Join(" e ", new[] { (totalA, CapBars.TopA), (totalB, CapBars.TopB) }.Where(x => x.Item1 > 0).Select(x => $"\"{x.Item2}\""))} e grave";
            checks.Add(new MemberCheck("FLEXAO_FACE_SUPERIOR", "Face de cima da aba sem solo embaixo", Norm with { Item = "22.6.4.1.3 e 17.3.5.2.1" }, lifted.Combination, 0,
                asTop.X / asTop.XLimit,
                Step("FLEXAO_FACE_SUPERIOR", $"Aba na direção de {lifted.Dir} do lado que descola, em balanço da face do pilar", "x ≤ x,lim", asTop.X / asTop.XLimit,
                    Sym("Md", lifted.Md, "kN·m/m", "peso da sapata e do aterro (γ 0,9 ou 1,4) menos a pressão do solo na aba"),
                    Sym("Mrd,simples", plainOk ? plain : 0, "kN·m/m", plainOk ? "o concreto simples (24.5.2) não basta" : "concreto simples não vale: sismo (24.2) ou fck acima de 40 MPa (24.3)"),
                    Sym("d", mean - (f.H - f.D), "m", f.Sloped ? "altura útil com a altura média da seção" : "altura útil"), Sym("As,sup", need * 1e4, "cm²/m", "armadura da face de cima, com a mínima"),
                    Sym("As,sup,a", totalA * 1e4, "cm²", "barras de cima em a, na largura toda"), Sym("As,sup,b", totalB * 1e4, "cm²", "barras de cima em b, na largura toda"))));
            notes.Add(new(CriteriaIssueKind.Note, "SAPATA_FACE_SUPERIOR", string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                $"A base descola em {lifted.Combination} e a aba na direção de {lifted.Dir} fica com tração em cima (Md = {lifted.Md:0.0} kN·m/m{(plainOk ? $", acima dos {plain:0.0} kN·m/m do concreto simples" : ", sem poder contar com o concreto simples")}): arme a face de cima com {need * 1e4:0.00} cm²/m; {positions}."),
                Norm with { Item = "22.6.4.1.3" }));
        }

        // Pilar tracionado que a sapata segura pelo peso (0,9·W ≥ Nd, senão reprova no arrancamento): a sapata trabalha
        // invertida, com o peso para baixo e o pilar puxando para cima. Mesmo modelo de bielas com |Nd|: compressão junto
        // ao pilar e tirantes na face de cima (22.6.2.2 e 22.6.3). Antes essas combinações ficavam sem verificação.
        var pulled = loads.Where(l => l.Ultimate && l.N < 0 && -l.N <= 0.9 * f.Weight).ToList();
        if (pulled.Count > 0 && !flexible)
            checks.Add(Worst(pulled.Select(l =>
            {
                var nt = -l.N;
                var (tauSd, tauRd2) = SpreadFooting.ColumnFaceShear(nt * (aw / f.A) * (bw / f.B), aw, bw, f.Ap, f.Bp, f.D, concrete);
                // Na piramidal as barras de cima descem com a rampa: o tirante usa a altura útil média da seção na face do pilar.
                double TopDepth(bool alongA) => f.FaceSection(alongA).Mean - (f.H - f.D);
                var ta = SpreadFooting.Tie(nt * (aw / f.A), aw, f.Ap, TopDepth(true));
                var tb = SpreadFooting.Tie(nt * (bw / f.B), bw, f.Bp, TopDepth(false));
                var u = ta is null || tb is null ? double.PositiveInfinity : tauSd / tauRd2;
                return new MemberCheck("BIELA_TRACAO", "Pilar tracionado: bielas e tirantes de cima", Norm with { Item = "22.6.2.2 e 22.6.3" }, l.Combination, 0, u,
                    Step("BIELA_TRACAO", "Sapata invertida, segura pelo peso", "τSd ≤ τRd2", u,
                        Sym("Nd", l.N, "kN", "força normal de cálculo (tração)"), Sym("0,9·W", 0.9 * f.Weight, "kN", "peso que segura a sapata"),
                        Sym("τSd", tauSd, "kPa", "tensão no contorno do pilar"), Sym("τRd2", tauRd2, "kPa", "resistência da biela (19.5.3.1)"),
                        Sym("As,sup,a", ta is { } x ? StrutAndTie.TieSteel(x) * 1e4 : double.NaN, "cm²", "tirante de cima na direção de a"),
                        Sym("As,sup,b", tb is { } y ? StrutAndTie.TieSteel(y) * 1e4 : double.NaN, "cm²", "tirante de cima na direção de b")));
            })));

        if (Uplift(loads, f.Weight, "a sapata") is { } uplift)
            checks.Add(uplift);
        if (f.SoilFriction is { } mu && Sliding(loads, f.Weight, mu) is { } sliding)
            checks.Add(sliding);
        return WithSliding(new(nodeId, null, checks, notes), loads);
    }

    /// <summary>
    /// Momento de cálculo (kN·m/m, positivo com tração em cima) na face do pilar da aba de menor pressão, numa direção:
    /// carga para baixo w = W/(a·b) menos a pressão plana do solo (triangular com descolamento), em balanço de (a − ap)/2,
    /// mais ou menos a posição do pilar (<paramref name="column"/>, do centro da sapata) no lado oposto ao que M comprime.
    /// </summary>
    internal static double TopMoment(double nd, double weight, double m, double a, double b, double ap, double column = 0)
    {
        var n = nd + weight;
        if (!(n > 0) || SpreadFooting.SoilPressureUniaxial(n, m, a, b) is not { } p)
            return 0;
        var e = Math.Abs(m) / n;
        // Pressão a t do bordo mais comprimido: triangular no contato, ou trapezoidal com a base toda em contato.
        double Sigma(double t) => p.ContactLength < a - 1e-12
            ? Math.Max(0, p.Max * (1 - t / p.ContactLength))
            : p.Max - (p.Max - n / (a * b) * (1 - 6 * e / a)) * t / a;
        var (w, len, steps) = (weight / (a * b), Math.Max((a - ap) / 2 + (m >= 0 ? column : -column), 0), 400);
        var md = 0.0;
        for (var i = 0; i < steps; i++)
        {
            var s = (i + 0.5) * len / steps; // distância à face do pilar
            md += (w - Sigma(a - len + s)) * s * len / steps;
        }

        return md;
    }

    public static MemberCheckResult PileCapCheck(int nodeId, PileCapData c, IReadOnlyList<FoundationLoad> loads)
    {
        ArgumentNullException.ThrowIfNull(c);
        var checks = new List<MemberCheck>();
        var notes = new List<CriteriaIssue>();
        if (!(c.Piles >= 2 && c.Radius > 0 && c.D > 0 && c.Ap > 0 && c.Bp > 0 && c.PileDiameter > 0 && c.PileCapacity > 0 && c.FckMPa is >= 20 and <= 90))
            return new(nodeId, null, [], [new(CriteriaIssueKind.Error, "DADOS_INVALIDOS", "Confira estacas (2 ou mais), raio, d, pilar, estaca, carga admissível e fck.")]);
        var concrete = new ConcreteDesignParameters(c.FckMPa);
        var positions = Enumerable.Range(0, c.Piles).Select(i => c.StartAngle + 2 * Math.PI * i / c.Piles)
            .Select(t => (c.Radius * Math.Cos(t), c.Radius * Math.Sin(t))).ToArray();
        // Blévot: a biela parte a ap/4 do centro com duas estacas (ap medido na linha delas) e a ap·√2/4 com mais. O pilar
        // retangular entra pelo menor lado: pelo maior, os tirantes da outra direção não fechavam o equilíbrio.
        var (across, along) = (Math.Abs(Math.Sin(c.StartAngle)), Math.Abs(Math.Cos(c.StartAngle)));
        var offset = c.Piles == 2 ? Math.Min(c.Ap / 4 / Math.Max(along, 1e-9), c.Bp / 4 / Math.Max(across, 1e-9)) : Math.Min(c.Ap, c.Bp) * Math.Sqrt(2) / 4;
        if (!(c.Radius > offset))
            return new(nodeId, null, [], [new(CriteriaIssueKind.Error, "ESTACAS_SOB_O_PILAR", "As estacas ficam dentro do apoio do pilar: a carga desce direto, e o modelo de bielas e tirantes não vale. Afaste as estacas ou confira o bloco à mão.", Norm with { Item = "22.7" })]);
        var pileArea = Math.PI * c.PileDiameter * c.PileDiameter / 4;

        var service = loads.Where(l => !l.Ultimate).ToList();
        if (service.Count == 0)
            notes.Add(new(CriteriaIssueKind.Error, "SEM_SERVICO", "Sem combinação de serviço: a carga nas estacas não foi verificada."));
        else
            checks.Add(Worst(service.Select(l =>
            {
                var (ma, mb) = l.AtBase(c.H);
                double[]? r = null;
                try { r = PileCap.Reactions(positions, l.N + c.Weight, mb, ma); }
                catch (ArgumentException) { } // duas estacas e momento fora da linha delas
                var (limit, text) = l.Allowable(c.PileCapacity, "carga admissível");
                var uplift = c.Settings?.UpliftRatio ?? 0;
                var u = PileUse(r, limit, c.PileCapacity, uplift);
                return new MemberCheck("ESTACAS", "Carga nas estacas", Norm with { Item = "22.7" }, l.Combination, 0, u,
                    Step("ESTACAS", "Estaca mais carregada", "Rmáx ≤ Radm e −Rmín ≤ Rt,adm", u,
                        Sym("N", l.N, "kN", "força normal de serviço"), Sym("W", c.Weight, "kN", "peso do bloco e do aterro"), Sym("Rmáx", r?.Max() ?? double.NaN, "kN", "maior reação"),
                        Sym("Rmín", r?.Min() ?? double.NaN, "kN", "menor reação (negativa: estaca tracionada)"), Sym("Radm", limit, "kN", text),
                        Sym("Rt,adm", uplift * c.PileCapacity, "kN", "carga admissível à tração, das configurações do concreto")));
            })));

        double[]? Ultimate(FoundationLoad l, double weight)
        {
            var (ma, mb) = l.AtBase(c.H);
            try { return PileCap.Reactions(positions, l.N + weight, mb, ma); }
            catch (ArgumentException) { return null; }
        }

        var ultimate = loads.Where(l => l.Ultimate).Select(OnStruts).Where(l => l.N > 0).ToList();
        var suspension = SuspensionSteel(positions, c.H, ultimate.Max(l => Ultimate(l, 0)?.Max()) ?? 0);
        if (ultimate.Count == 0)
            notes.Add(new(loads.Any(l => l.Ultimate) ? CriteriaIssueKind.Note : CriteriaIssueKind.Error, "SEM_ELU", "Sem combinação última com compressão: bielas e tirantes não foram verificados."));
        else
        {
            var columnArea = c.Ap * c.Bp;
            var results = ultimate.Select(l =>
            {
                var (ma, mb) = l.AtBase(c.H);
                PileCapResult? cap = null;
                try { cap = PileCap.DesignWithMoments(c.Piles, c.Radius, offset, l.N, mb, ma, c.D, columnArea, pileArea, concrete, c.StartAngle, spread: c.StrutSpread).Cap; }
                catch (ArgumentException) { notes.RemoveAll(n => n.Id == "ESTACAS_EM_LINHA"); notes.Add(InLine); }
                return (Load: l, Cap: cap);
            }).ToList();
            // O ângulo não depende da carga.
            var first = PileCap.Design(c.Piles, c.Radius, offset, 1, c.D, columnArea, pileArea, concrete);
            if (AngleNote([first.TanTheta], c.Settings) is { } angle)
                notes.Add(angle);
            checks.Add(Worst(results.Select(x => Strut("BIELA_PILAR", "Biela junto ao pilar", x.Load, x.Cap?.StressAtColumn, x.Cap?.LimitAtColumn, x.Cap))));
            checks.Add(Worst(results.Select(x => Strut("BIELA_ESTACA", "Biela junto às estacas", x.Load, x.Cap?.StressAtPile, x.Cap?.LimitAtPile, x.Cap,
                [Sym("As,susp", suspension * 1e4, "cm²", "armadura de suspensão (22.7.4.1.3); zero quando não precisa")]))));
        }

        if (PileSpacingNote(positions, c.PileDiameter, c.Settings) is { } close)
            notes.Add(close);
        if (SuspensionNote(positions, suspension) is { } hanging)
            notes.Add(hanging);
        TensionPiles(checks, notes, positions, l => Ultimate(l, FavorableWeight * c.Weight), loads, c.Ap, c.Bp, c.D, pileArea, concrete);
        return WithSliding(new(nodeId, null, checks, notes), loads);
    }

    private static readonly CriteriaIssue InLine = new(CriteriaIssueKind.Error, "ESTACAS_EM_LINHA",
        "Estacas em linha com momento fora da linha delas: o bloco sozinho não resiste. Lance no modelo a viga baldrame que trava o bloco, no nó do pilar, e libere a rotação do apoio nessa direção, para o momento ir à viga; ou use estacas fora da linha.", Norm with { Item = "22.7" });

    private static MemberCheck Strut(string id, string title, FoundationLoad l, double? stress, double? limit, PileCapResult? cap, params TrailSymbol[] extra) =>
        new(id, title, Norm with { Item = "22.7 e 22.3.2" }, l.Combination, 0, stress / limit ?? double.PositiveInfinity,
            Step(id, title, "σ ≤ fcd,lim", stress / limit ?? double.PositiveInfinity,
                [Sym("Nd", l.N, "kN", "força normal de cálculo"), Sym("tg θ", cap?.TanTheta ?? double.NaN, "", "inclinação da biela"),
                Sym("σ", stress ?? double.NaN, "kPa", "tensão na biela"), Sym("fcd,lim", limit ?? double.NaN, "kPa", "limite do nó (22.3.2)"),
                Sym("FSd", cap?.TieForce ?? double.NaN, "kN", "força em cada tirante"), Sym("As", (cap?.TieSteel ?? double.NaN) * 1e4, "cm²", "armadura de cada tirante"), .. extra]));

    // Bielas fora da faixa: a da norma (tg θ de 0,57 a 2) ou a mais fechada do projeto. A estaca sob o pilar não conta.
    private static CriteriaIssue? AngleNote(IReadOnlyList<double> tangents, PileCapSettings? settings)
    {
        var (low, high) = (settings ?? PileCapSettings.Default).AngleRange;
        var angles = tangents.Where(double.IsFinite).Select(t => Math.Atan(t) * 180 / Math.PI).ToList();
        if (angles.All(a => a >= low - 1e-6 && a <= high + 1e-6))
            return null;
        var worst = angles.MaxBy(a => Math.Max(low - a, a - high));
        return new(CriteriaIssueKind.Error, "ANGULO_BIELA", string.Format(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
            "Biela a {0:0.0}°, fora de {1:0.0}° a {2:0.0}° (22.3.1, com os limites das configurações do concreto): mude a altura ou o espaçamento das estacas.", worst, low, high),
            Norm with { Item = "22.3.1" });
    }

    // Só com a distância mínima do projeto digitada: a NBR 6118 não fixa um valor.
    private static CriteriaIssue? PileSpacingNote(IReadOnlyList<(double X, double Y)> piles, double diameter, PileCapSettings? settings)
    {
        if (settings is not { MinSpacing: > 0 and var ratio } || piles.Count < 2)
            return null;
        var nearest = piles.SelectMany((p, i) => piles.Skip(i + 1).Select(q => Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y)))).Min();
        return nearest >= ratio * diameter - 1e-6 ? null : new(CriteriaIssueKind.Error, "ESPACAMENTO_ESTACAS", string.Format(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
            "Estacas a {0:0.##} m entre eixos, menos que {1:0.##} vezes o diâmetro ({2:0.##} m), o mínimo das configurações do concreto: afaste as estacas.", nearest, ratio, ratio * diameter));
    }

    // shortcut: sem μ na fundação (formato 42), e no bloco sobre estacas, o deslizamento (NBR 6122) fica como nota; o esforço lateral nas estacas só é calculado com a sondagem gravada.
    // O tombamento já aparece: TOMBAMENTO na sapata isolada; nas outras, resultante fora da base dá aproveitamento infinito.
    internal static MemberCheckResult WithSliding(MemberCheckResult r, IReadOnlyList<FoundationLoad> loads) =>
        r.Notes.Any(n => n.Id is "DESLIZAMENTO" or "ESTACA_HORIZONTAL") || r.Checks.Any(k => k.Id is "DESLIZAMENTO" or "FLEXAO_ESTACA") || loads.Where(l => Math.Abs(l.Ha) + Math.Abs(l.Hb) > 1e-9).MaxBy(l => Math.Sqrt(l.Ha * l.Ha + l.Hb * l.Hb)) is not { } h
            ? r
            : r with { Notes = [.. r.Notes, new(CriteriaIssueKind.Note, "DESLIZAMENTO",
                $"Força horizontal na base (até {Math.Sqrt(h.Ha * h.Ha + h.Hb * h.Hb):0.##} kN em {h.Combination}): o deslizamento no solo e o esforço lateral nas estacas não foram verificados (NBR 6122).")] };

    /// <summary>
    /// Deslizamento da base no ELU (ABNT NBR 6122:2019, 6.2.1.1.2): Hd ≤ μ·(Nd + W/1,2)/1,4, com Hd a resultante de Ha e
    /// Hb de cálculo, Nd já de cálculo (sem outro coeficiente), o peso da sapata e do aterro minorado por γm = 1,2 e a
    /// resistência do solo por γm = 1,4. Nulo sem força horizontal; base tracionada dá aproveitamento infinito.
    /// </summary>
    internal static MemberCheck? Sliding(IReadOnlyList<FoundationLoad> loads, double weight, double mu, string axial = "força normal de cálculo")
    {
        var pushed = loads.Where(l => l.Ultimate && Math.Abs(l.Ha) + Math.Abs(l.Hb) > 1e-9).ToList();
        if (pushed.Count == 0)
            return null;
        return Worst(pushed.Select(l =>
        {
            var h = Math.Sqrt(l.Ha * l.Ha + l.Hb * l.Hb);
            var resist = mu * (l.N + FavorableWeight * weight) / SoilResistanceFactor;
            var u = resist > 0 ? h / resist : double.PositiveInfinity;
            return new MemberCheck("DESLIZAMENTO", "Deslizamento da base", Geotechnical with { Item = "6.2.1.1.2" }, l.Combination, 0, u,
                Step("DESLIZAMENTO", "Deslizamento da base", "Hd ≤ μ·(Nd + W/1,2)/1,4", u,
                    Sym("Hd", h, "kN", "força horizontal de cálculo"), Sym("Nd", l.N, "kN", axial),
                    Sym("W", weight, "kN", "peso da sapata e do aterro"), Sym("μ", mu, "", "atrito base–solo"),
                    Sym("γm,peso", 1 / FavorableWeight, "", "minoração do peso favorável"), Sym("γm,solo", SoilResistanceFactor, "", "minoração da resistência do solo"),
                    Sym("Rd", resist, "kN", "resistência ao deslizamento")));
        }));
    }

    private static MemberCheck Worst(IEnumerable<MemberCheck> checks) => checks.MaxBy(k => k.Utilization)!;

    // A combinação da pior biela nem sempre é a de maior armadura: cada símbolo citado sai pela pior combinação dele, dita no significado.
    private static MemberCheck Enveloped(IEnumerable<MemberCheck> checks, params string[] names)
    {
        var all = checks.ToList();
        var worst = Worst(all);
        worst.Trail.Symbols = [.. worst.Trail.Symbols.Select(s =>
        {
            if (!names.Contains(s.Name))
                return s;
            var (from, value) = all.Select(c => (c.Combination, c.Trail.Symbols.First(x => x.Name == s.Name).Value)).MaxBy(x => Math.Abs(x.Value));
            return Math.Abs(value) > Math.Abs(s.Value) ? s with { Value = value, Meaning = $"{s.Meaning}; de {from}" } : s;
        })];
        return worst;
    }

    private static TrailSymbol Sym(string name, double value, string unit, string meaning) => new(name, value, unit, meaning);

    private static CalcStep Step(string id, string title, string formula, double utilization, params TrailSymbol[] symbols) => new()
    {
        Id = id,
        Title = title,
        Formula = formula,
        Symbols = symbols,
        Value = utilization,
        Norm = Norm,
        Verdict = new TrailVerdict(utilization <= 1, utilization),
    };
}
