using Reacao.Codes.Trail;
using CatalogDeck = Reacao.Catalogs.Slabs.SteelDeck;

namespace Reacao.Codes.Nbr;

/// <summary>
/// Seção efetiva da fôrma de aço por metro de largura (kN e m), medida a partir da face inferior.
/// </summary>
/// <param name="Height">Altura da fôrma h_F (m).</param>
/// <param name="Thickness">Espessura de projeto t_F (m).</param>
/// <param name="Area">A_F,ef por metro (m²/m).</param>
/// <param name="Centroid">e, do centro geométrico à face inferior (m).</param>
/// <param name="PlasticAxis">e_p, da linha neutra plástica à face inferior (m).</param>
/// <param name="PlasticModulus">Z por metro (m³/m).</param>
public sealed record DeckSection(double Height, double Thickness, double Area, double Centroid, double PlasticAxis, double PlasticModulus)
{
    /// <summary>
    /// Pela geometria trapezoidal do catálogo (passo, larguras e altura da nervura), na linha média, sem mossas nem a
    /// aba de encaixe. Quando o catálogo traz as propriedades da espessura, a área e o centro geométrico são os dele.
    /// </summary>
    /// <remarks>shortcut: a altura da linha média é tomada igual à da nervura; para chapas de até 1,25 mm o erro é desprezível.</remarks>
    public static DeckSection FromCatalog(CatalogDeck deck, double nominalThickness)
    {
        ArgumentNullException.ThrowIfNull(deck);
        if (deck.Pitch is not { } p || deck.TopWidth is not { } top || deck.RibBaseWidth is not { } baseW)
            throw new NotSupportedException($"Fôrma \"{deck.Designation}\" sem passo e larguras no catálogo: a geometria da seção não é conhecida.");
        // A espessura de projeto é a nominal sem o revestimento: a maior até a nominal, desde que perto dela.
        var props = deck.Properties?.Where(x => x.DesignThickness <= nominalThickness && nominalThickness - x.DesignThickness < 0.1).MaxBy(x => x.DesignThickness);
        var t = (props?.DesignThickness ?? nominalThickness) / 1000;
        var h = deck.RibHeight / 1000;
        var n = 1000 / p; // nervuras por metro
        var topLength = n * top / 1000;
        var bottomLength = n * (p - baseW) / 1000;
        var web = Math.Sqrt(Math.Pow((baseW - top) / 2000, 2) + h * h);
        var webLength = 2 * n * web;
        var total = topLength + bottomLength + webLength;

        // Linha neutra plástica: metade do comprimento abaixo.
        var half = total / 2;
        var ep = bottomLength >= half ? 0 : topLength >= half ? h : (half - bottomLength) / webLength * h;
        var z = t * (bottomLength * ep + topLength * (h - ep) + webLength / h * (ep * ep + (h - ep) * (h - ep)) / 2);
        var centroid = (topLength * h + webLength * h / 2) / total;
        return props is { } q
            ? new DeckSection(h, t, q.Area / 1e6, q.Centroid is { } c ? c / 1000 : centroid, ep, z)
            : new DeckSection(h, t, total * t, centroid, ep, z);
    }
}

/// <summary>
/// Rigidez e peso da laje mista para o cálculo, por metro de largura (ADR 0132). A inércia, homogeneizada em concreto, é a
/// média da seção não fissurada com a fissurada (EN 1994-1-1:2004, 9.8.2(5)); o peso é o da chapa com o concreto das
/// nervuras, sem a capa, que o cálculo leva como casca.
/// </summary>
/// <param name="Inertia">m⁴/m, no módulo do concreto.</param>
/// <param name="WeightWithoutTopping">kN/m².</param>
public sealed record DeckSlabStiffness(double Inertia, double WeightWithoutTopping)
{
    private const double SteelE = 200e6, SteelWeight = 77;

    /// <param name="nominalThickness">Espessura da chapa (mm), uma das do catálogo.</param>
    /// <param name="topping">Concreto acima da chapa, t_c (m).</param>
    /// <param name="concreteE">Módulo do concreto da laje (kN/m²).</param>
    /// <param name="concreteWeight">Peso específico do concreto (kN/m³).</param>
    /// <returns>Nulo quando o catálogo não traz a geometria da nervura.</returns>
    public static DeckSlabStiffness? Of(CatalogDeck deck, double nominalThickness, double topping, double concreteE, double concreteWeight)
    {
        if (deck.Pitch is not { } p || deck.TopWidth is not { } top || deck.RibBaseWidth is not { } baseW || !(topping > 0 && concreteE > 0))
            return null;
        var section = DeckSection.FromCatalog(deck, nominalThickness);
        var (hf, tc) = (section.Height, topping);
        // Concreto da nervura por metro: trapézio de base (p − larguraInferior) e topo (p − larguraSuperior).
        var (b1, b2) = ((p - baseW) / p, (p - top) / p);
        var rib = (b1 + b2) / 2 * hf;
        var ribAxis = tc + hf * (2 * b1 + b2) / (3 * (b1 + b2)); // da face superior da laje
        var ribInertia = hf * hf * hf * (b1 * b1 + 4 * b1 * b2 + b2 * b2) / (36 * (b1 + b2));

        var n = SteelE / concreteE;
        var steel = n * section.Area;
        var steelInertia = n * (deck.Properties?.FirstOrDefault(x => Math.Abs(x.DesignThickness / 1000 - section.Thickness) < 1e-9)?.Inertia ?? 0) * 1e-12;
        var d = tc + hf - section.Centroid;
        double About(double x) => tc * tc * tc / 12 + tc * Math.Pow(x - tc / 2, 2) + steel * Math.Pow(d - x, 2) + steelInertia;

        var whole = (tc * tc / 2 + rib * ribAxis + steel * d) / (tc + rib + steel);
        var uncracked = About(whole) + ribInertia + rib * Math.Pow(ribAxis - whole, 2);

        // Fissurada: só o concreto comprimido, x²/2 = n·A·(d − x); com x abaixo da capa, só a capa (o da nervura fica de fora).
        var axis = -steel + Math.Sqrt(steel * steel + 2 * steel * d);
        var cracked = axis <= tc
            ? axis * axis * axis / 3 + steel * Math.Pow(d - axis, 2) + steelInertia
            : About((steel * d + tc * tc / 2) / (tc + steel));
        return new DeckSlabStiffness((uncracked + cracked) / 2, rib * concreteWeight + section.Area * SteelWeight);
    }
}

/// <summary>Resultado de uma verificação da laje mista, por metro de largura (kN, kN·m).</summary>
public sealed record CompositeSlabResult(double Resistance, CalcStep Trail);

/// <summary>
/// Lajes mistas de aço e concreto, Anexo N da ABNT NBR 8800:2024 (conferido no texto de 2024), por metro de largura:
/// flecha da fôrma na fase inicial (N.2.2), momento positivo sem armadura adicional (N.3.1.1.2), cisalhamento
/// longitudinal pelo m-k (N.3.1.2) e cisalhamento vertical (N.3.1.3). A fôrma na fase inicial (N.2.1) segue a
/// NBR 14762. Unidades: kN e m.
/// </summary>
public static class Nbr8800CompositeSlab
{
    private static TrailSymbol S(string name, double value, string unit, string meaning) => new(name, value, unit, meaning);

    /// <summary>Flecha máxima da fôrma sob peso próprio e concreto fresco: o menor entre L_F/180 e 20 mm (N.2.2).</summary>
    public static double InitialDeflectionLimit(double span) => Math.Min(span / 180, 0.020);

    /// <summary>
    /// Largura efetiva da laje mista sob carga concentrada ou de linha paralela às nervuras (m). O Anexo N não a traz e
    /// remete à EN 1994-1-1, de onde vem a regra (9.4.3): b_m = b_p + 2·(h_c + h_f); na flexão, b_m + 2·L_p·(1 − L_p/L)
    /// no vão biapoiado e b_m + 1,33·L_p·(1 − L_p/L) no contínuo; na cortante, b_m + L_p·(1 − L_p/L); sempre até a
    /// largura da laje. Vale com armadura transversal de pelo menos 0,2 % do concreto acima das nervuras.
    /// </summary>
    /// <param name="loadWidth">b_p, largura da carga perpendicular às nervuras.</param>
    /// <param name="topping">h_c, concreto acima da fôrma.</param>
    /// <param name="finish">h_f, revestimento sobre a laje.</param>
    /// <param name="position">L_p, distância do centro da carga ao apoio mais próximo.</param>
    /// <param name="span">L, vão da laje.</param>
    /// <param name="slabWidth">Largura da laje, que limita o resultado.</param>
    /// <param name="continuous">Vão contínuo (na flexão).</param>
    /// <param name="forShear">Largura para a cortante em vez da flexão.</param>
    public static double LoadWidth(double loadWidth, double topping, double finish, double position, double span, double slabWidth, bool continuous = false, bool forShear = false)
    {
        Nbr8800.Positive(topping, span, slabWidth);
        if (loadWidth < 0 || finish < 0 || position < 0 || position > span / 2 + 1e-12)
            throw new ArgumentOutOfRangeException(nameof(position), "b_p e h_f não negativos; L_p entre 0 e L/2 (distância ao apoio mais próximo).");
        var bm = loadWidth + 2 * (topping + finish);
        var spread = position * (1 - position / span);
        return Math.Min(bm + (forShear ? 1.0 : continuous ? 1.33 : 2.0) * spread, slabWidth);
    }

    /// <summary>Vão de cisalhamento L_s para carga uniforme: L_F/4 (N.3.1.2.2-a).</summary>
    public static double UniformShearSpan(double span) => span / 4;

    /// <summary>
    /// Momento fletor positivo resistente sem armadura adicional (N.3.1.1.2): linha neutra acima da fôrma,
    /// M_Rd = N_pa·(d_F − 0,5·a); na fôrma, M_Rd = N_cf·y + M_pr.
    /// </summary>
    /// <param name="deck">Seção da fôrma.</param>
    /// <param name="slab">Laje: t_c acima da fôrma, f_ck e η_c (<see cref="CompositeSlab.EtaC"/>).</param>
    /// <param name="fy">f_y da fôrma (kN/m²).</param>
    /// <param name="moment">M_Sd por metro (kN·m/m).</param>
    public static CompositeSlabResult PositiveMoment(DeckSection deck, CompositeSlab slab, double fy, double? moment = null)
    {
        ArgumentNullException.ThrowIfNull(deck);
        ArgumentNullException.ThrowIfNull(slab);
        Nbr8800.Positive(fy, slab.Thickness, slab.Fck);
        var fyd = fy / Nbr8800.GammaA1;
        var fcd = slab.Fck / Nbr8800.GammaC;
        var eta = slab.EtaC;
        var tc = slab.Thickness;
        var ht = tc + deck.Height;
        var dF = ht - deck.Centroid;
        var npa = deck.Area * fyd;
        var ncf = 0.85 * tc * eta * fcd;
        double resistance;
        CalcStep root;
        if (npa <= ncf)
        {
            var a = npa / (0.85 * eta * fcd);
            resistance = npa * (dF - 0.5 * a);
            root = new CalcStep
            {
                Id = "nbr8800.lajemista.momento",
                Title = "Momento fletor positivo resistente da laje mista: linha neutra acima da fôrma",
                Formula = "M_Rd = N_pa·(d_F − 0,5·a); N_pa = A_F,ef·f_yFd; a = N_pa/(0,85·η_c·f_cd·b)",
                Symbols = new[] { S("N_pa", npa, "kN/m", "tração na fôrma"), S("N_cf", ncf, "kN/m", "compressão máxima no concreto acima da fôrma"), S("d_F", dF, "m", "face superior ao centro da fôrma"), S("a", a, "m", "altura do bloco comprimido"), S("η_c", eta, "", "fragilidade do concreto"),
                    S("A_F,ef", deck.Area, "m²/m", "área efetiva da fôrma"), S("f_yFd", fyd, "kN/m²", "f_y/γ_a1 da fôrma"), S("f_cd", fcd, "kN/m²", "f_ck/γ_c"), S("b", 1, "m", "largura de cálculo (por metro)") },
            };
        }
        else
        {
            var mpa = deck.PlasticModulus * fyd;
            var mpr = Math.Min(1.25 * mpa * (1 - ncf / npa), mpa);
            var y = ht - 0.5 * tc - deck.PlasticAxis + (deck.PlasticAxis - deck.Centroid) * ncf / npa;
            resistance = ncf * y + mpr;
            root = new CalcStep
            {
                Id = "nbr8800.lajemista.momento",
                Title = "Momento fletor positivo resistente da laje mista: linha neutra na fôrma",
                Formula = "M_Rd = N_cf·y + M_pr; M_pr = 1,25·M_pa·(1 − N_cf/N_pa) ≤ M_pa; y = h_t − 0,5·t_c − e_p + (e_p − e)·N_cf/N_pa",
                Symbols = new[] { S("N_pa", npa, "kN/m", "tração na fôrma"), S("N_cf", ncf, "kN/m", "0,85·b·t_c·η_c·f_cd"), S("M_pa", mpa, "kN·m/m", "plastificação da fôrma"), S("M_pr", mpr, "kN·m/m", "reduzido pela força axial"), S("y", y, "m", "braço"),
                    S("h_t", ht, "m", "altura total da laje"), S("t_c", tc, "m", "concreto acima da fôrma"), S("e_p", deck.PlasticAxis, "m", "linha neutra plástica da fôrma, da face inferior"), S("e", deck.Centroid, "m", "centro da fôrma, da face inferior") },
            };
        }

        root.Value = resistance;
        root.Unit = "kN·m/m";
        root.Norm = Nbr8800.Ref("N.3.1.1.2");
        root.Verdict = moment is { } m ? Nbr8800.Verdict(m, resistance) : null;
        if (moment is { } ms)
            root.Symbols = [.. root.Symbols, S("M_Sd", ms, "kN·m/m", "momento de cálculo")];
        return new CompositeSlabResult(resistance, root);
    }

    /// <summary>
    /// Cortante resistente associada ao cisalhamento longitudinal pelo m-k (N.3.1.2.1), por metro:
    /// V_ℓ,Rd = b·d_F/γ_sℓ·[m·A_F,ef/(b·L_s) + k]. m, k e γ_sℓ são os do ensaio do fabricante.
    /// </summary>
    /// <param name="m">m (kN/m²).</param>
    /// <param name="k">k (kN/m²).</param>
    /// <param name="gammaSl">γ_sℓ da norma do ensaio.</param>
    /// <param name="shearSpan">L_s (m), por exemplo <see cref="UniformShearSpan"/>.</param>
    public static CompositeSlabResult LongitudinalShear(DeckSection deck, CompositeSlab slab, double m, double k, double gammaSl, double shearSpan, double? shear = null)
    {
        ArgumentNullException.ThrowIfNull(deck);
        ArgumentNullException.ThrowIfNull(slab);
        Nbr8800.Positive(gammaSl, shearSpan);
        var dF = slab.Thickness + deck.Height - deck.Centroid;
        var resistance = dF / gammaSl * (m * deck.Area / shearSpan + k);
        var step = new CalcStep
        {
            Id = "nbr8800.lajemista.longitudinal",
            Title = "Cortante associada ao cisalhamento longitudinal (m-k)",
            Formula = "V_ℓ,Rd = b·d_F/γ_sℓ·[m·A_F,ef/(b·L_s) + k]",
            Symbols = [ S("d_F", dF, "m", "face superior ao centro da fôrma"), S("A_F,ef", deck.Area, "m²/m", "área efetiva da fôrma"), S("L_s", shearSpan, "m", "vão de cisalhamento"), S("m", m, "kN/m²", "ensaio"), S("k", k, "kN/m²", "ensaio"), S("γ_sℓ", gammaSl, "", "ponderação do ensaio"), S("b", 1, "m", "largura de cálculo (por metro)"),
                .. shear is { } vs ? new[] { S("V_Sd", vs, "kN/m", "cortante de cálculo") } : []],
            Value = resistance,
            Unit = "kN/m",
            Norm = Nbr8800.Ref("N.3.1.2.1"),
            Verdict = shear is { } v ? Nbr8800.Verdict(v, resistance) : null,
        };
        return new CompositeSlabResult(resistance, step);
    }

    /// <summary>
    /// Cortante vertical resistente (N.3.1.3), por metro: V_v,Rd = V_v,F,Rd + V_v,c,Rd ≤ V_max, com
    /// V_v,c,Rd = τ_Rd·k_v·(1,2 + 40·ρ)·A_v/b_n (por metro), τ_Rd = 0,25·f_ctd, f_ctd = η·0,21·f_ck^(2/3)/γ_c e
    /// V_max = 0,285·√f_ck·A_v/b_n (f_ck em MPa).
    /// </summary>
    /// <param name="concreteArea">A_v, área resistente do concreto numa nervura (m²), Figura N.5.</param>
    /// <param name="ribSpacing">b_n, distância entre nervuras (m).</param>
    /// <param name="fck">f_ck (kN/m²).</param>
    /// <param name="deckShear">V_v,F,Rd da fôrma pela NBR 14762 (kN/m); 0 para desprezar.</param>
    /// <param name="rebarArea">A_s da armadura de tração na área A_v (m²); 0 sem armadura.</param>
    /// <param name="rebarDepth">d, da face superior ao centro da armadura (m), para k_v quando a armadura se estende além da seção.</param>
    /// <param name="eta">η de L.1.3.4 (1 no concreto de densidade normal).</param>
    public static CompositeSlabResult VerticalShear(double concreteArea, double ribSpacing, double fck, double deckShear = 0, double rebarArea = 0, double? rebarDepth = null, double eta = 1.0, double? shear = null)
    {
        Nbr8800.Positive(concreteArea, ribSpacing, fck);
        var fckMpa = fck / 1000;
        var fctd = eta * 0.21 * Math.Pow(fckMpa, 2.0 / 3) * 1000 / Nbr8800.GammaC;
        var tau = 0.25 * fctd;
        var rho = Math.Min(rebarArea / concreteArea, 0.02);
        var kv = rebarDepth is { } d ? Math.Max(1.6 - d, 1.0) : 1.0;
        var vc = tau * kv * (1.2 + 40 * rho) * concreteArea / ribSpacing;
        var vmax = 0.285 * Math.Sqrt(fckMpa) * 1000 * concreteArea / ribSpacing;
        var resistance = Math.Min(deckShear + vc, vmax);
        var step = new CalcStep
        {
            Id = "nbr8800.lajemista.vertical",
            Title = "Cortante vertical resistente da laje mista",
            Formula = "V_v,Rd = V_v,F,Rd + V_v,c,Rd ≤ V_max; V_v,c,Rd = τ_Rd·k_v·(1,2 + 40·ρ)·A_v/b_n; V_max = 1000·0,285·√f_ck·A_v/b_n",
            Symbols = [ S("f_ctd", fctd, "kN/m²", "η·0,21·f_ck^(2/3)/γ_c"), S("τ_Rd", tau, "kN/m²", "0,25·f_ctd"), S("ρ", rho, "", "A_s/A_v ≤ 0,02"), S("k_v", kv, "", "1,6 − d (m) ≥ 1 com armadura ancorada"), S("V_v,c,Rd", vc, "kN/m", "concreto"), S("V_v,F,Rd", deckShear, "kN/m", "fôrma (NBR 14762)"), S("V_max", vmax, "kN/m", "limite"),
                S("A_v", concreteArea, "m²", "área resistente do concreto numa nervura"), S("b_n", ribSpacing, "m", "distância entre nervuras"), S("f_ck", fckMpa, "MPa", "em MPa nesta fórmula"),
                .. shear is { } vs ? new[] { S("V_Sd", vs, "kN/m", "cortante de cálculo") } : []],
            Value = resistance,
            Unit = "kN/m",
            Norm = Nbr8800.Ref("N.3.1.3"),
            Verdict = shear is { } v ? Nbr8800.Verdict(v, resistance) : null,
        };
        return new CompositeSlabResult(resistance, step);
    }

    /// <summary>
    /// Punção sob carga concentrada (N.3.1.4): V_p,Rd = u_cr·d_1·τ_Rd, com d_1 = (d_F + t_c)/2,
    /// τ_Rd = 0,13·k_p·(100·ρ·f_ck)^(1/3) ≥ 0,30·f_ctd (MPa), k_p = 1 + √(200/d_1) ≤ 2 (d_1 em mm) e ρ = √(ρ_F·ρ_s) ≤ 0,02.
    /// Perímetro crítico pela Figura N.6: o retângulo carregado (b_p + 2·h_r) × (b_1 + 2·h_r) afastado t_c na direção de
    /// b_p (perpendicular às nervuras) e d_F na de b_1, com os cantos em quarto de elipse de semieixos t_c e d_F
    /// (perímetro da elipse pela aproximação de Ramanujan).
    /// </summary>
    /// <param name="deck">Seção da fôrma (A_F por metro e centro geométrico).</param>
    /// <param name="slab">Laje: t_c e f_ck.</param>
    /// <param name="loadWidth">b_p, largura da carga perpendicular às nervuras (m).</param>
    /// <param name="loadLength">b_1, largura da carga na direção das nervuras (m).</param>
    /// <param name="finish">h_r, revestimento (m).</param>
    /// <param name="longitudinalRebar">A_sℓ por metro na direção das nervuras (m²/m).</param>
    /// <param name="transverseRebar">A_st por metro na direção transversal (m²/m); zero dá ρ = 0 e τ_Rd = 0,30·f_ctd.</param>
    /// <param name="force">Força concentrada de cálculo (kN).</param>
    public static CompositeSlabResult Punching(DeckSection deck, CompositeSlab slab, double loadWidth, double loadLength, double finish = 0,
        double longitudinalRebar = 0, double transverseRebar = 0, double? force = null)
    {
        ArgumentNullException.ThrowIfNull(deck);
        ArgumentNullException.ThrowIfNull(slab);
        Nbr8800.Positive(slab.Thickness, slab.Fck);
        if (loadWidth < 0 || loadLength < 0 || finish < 0 || longitudinalRebar < 0 || transverseRebar < 0)
            throw new ArgumentOutOfRangeException(nameof(loadWidth), "Larguras, revestimento e armaduras não negativos.");
        var tc = slab.Thickness;
        var dF = tc + deck.Height - deck.Centroid;
        var d1 = (dF + tc) / 2;
        var fckMpa = slab.Fck / 1000;
        var fctd = 0.21 * Math.Pow(fckMpa, 2.0 / 3) / Nbr8800.GammaC; // MPa, η = 1 no concreto de densidade normal (L.1.3.4)
        var kp = Math.Min(1 + Math.Sqrt(200 / (d1 * 1000)), 2.0);
        var widthF = loadWidth + 2 * finish + 3 * dF;
        var widthS = loadLength + 2 * finish + 3 * dF;
        var rhoF = (deck.Area + longitudinalRebar) * widthF / (dF * widthF);
        var rhoS = transverseRebar * widthS / (tc * widthS);
        var rho = Math.Min(Math.Sqrt(rhoF * rhoS), 0.02);
        var tau = Math.Max(0.13 * kp * Math.Pow(100 * rho * fckMpa, 1.0 / 3), 0.30 * fctd); // MPa
        double a = tc, b = dF;
        var ellipse = Math.PI * (3 * (a + b) - Math.Sqrt((3 * a + b) * (a + 3 * b)));
        var ucr = 2 * (loadWidth + 2 * finish) + 2 * (loadLength + 2 * finish) + ellipse;
        var resistance = ucr * d1 * tau * 1000; // m · m · kN/m²
        var step = new CalcStep
        {
            Id = "nbr8800.lajemista.puncao",
            Title = "Punção da laje mista sob carga concentrada",
            Formula = "V_p,Rd = u_cr·d_1·τ_Rd; d_1 = (d_F + t_c)/2; τ_Rd = 0,13·k_p·(100·ρ·f_ck)^(1/3) ≥ 0,30·f_ctd; k_p = 1 + √(200/d_1) ≤ 2; ρ = √(ρ_F·ρ_s) ≤ 0,02",
            Symbols =
            [
                S("b_p", loadWidth, "m", "carga, perpendicular às nervuras"), S("b_1", loadLength, "m", "carga, na direção das nervuras"), S("h_r", finish, "m", "revestimento"),
                S("t_c", tc, "m", "concreto acima da fôrma"), S("d_F", dF, "m", "topo da laje ao centro geométrico da fôrma"), S("d_1", d1, "m", "(d_F + t_c)/2"),
                S("u_cr", ucr, "m", "perímetro crítico (Figura N.6, cantos em quarto de elipse de semieixos t_c e d_F)"),
                S("k_p", kp, "", "1 + √(200/d_1), d_1 em mm, ≤ 2"), S("ρ_F", rhoF, "", "(A_F + A_sℓ)/(d_F·(b_p + 2·h_r + 3·d_F))"),
                S("ρ_s", rhoS, "", "A_st/(t_c·(b_1 + 2·h_r + 3·d_F))"), S("ρ", rho, "", "√(ρ_F·ρ_s) ≤ 0,02"),
                S("f_ctd", fctd, "MPa", "0,21·f_ck^(2/3)/γ_c"), S("τ_Rd", tau, "MPa", "tensão resistente"), S("f_ck", fckMpa, "MPa", "em MPa nesta fórmula"),
                .. force is { } f ? new[] { S("F_Sd", f, "kN", "carga concentrada de cálculo") } : [],
            ],
            Value = resistance,
            Unit = "kN",
            Norm = Nbr8800.Ref("N.3.1.4"),
            Verdict = force is { } v ? Nbr8800.Verdict(v, resistance) : null,
            Comment = transverseRebar == 0 ? "Sem armadura transversal informada: ρ_s = 0, ρ = 0 e τ_Rd = 0,30·f_ctd (a favor da segurança)." : null,
        };
        return new CompositeSlabResult(resistance, step);
    }

    /// <summary>
    /// Momento negativo resistente sobre o apoio da laje contínua (N.3.1.1.1): seção de concreto armado com a armadura
    /// negativa tracionada e o concreto das nervuras comprimido, sem a fôrma (que só conta se for contínua ou ancorada na
    /// viga, o que o arquivo não diz). Bloco retangular da ABNT NBR 6118 (0,85·f_cd numa altura y) na largura do fundo
    /// das nervuras de concreto, a menor, o que fica a favor da segurança também quando y passa da altura da fôrma.
    /// M_Rd = A_s·f_yd·(d − y/2), y = A_s·f_yd/(0,85·f_cd·b_c).
    /// </summary>
    /// <param name="rebar">A_s da armadura negativa (m²/m).</param>
    /// <param name="depth">d, da face de baixo da laje ao centro da armadura (m).</param>
    /// <param name="compressedWidth">b_c, largura de concreto comprimida por metro de laje (m/m).</param>
    /// <param name="fck">f_ck (kN/m²).</param>
    /// <param name="fys">f_ys da armadura (kN/m²); CA-50 por padrão.</param>
    /// <param name="moment">Momento negativo de cálculo, em módulo (kN·m/m).</param>
    public static CompositeSlabResult NegativeMoment(double rebar, double depth, double compressedWidth, double fck, double fys = 500e3, double? moment = null)
    {
        Nbr8800.Positive(rebar, depth, compressedWidth, fck, fys);
        var fyd = fys / 1.15;
        var fcd = fck / Nbr8800.GammaC;
        var y = rebar * fyd / (0.85 * fcd * compressedWidth);
        var resistance = rebar * fyd * Math.Max(depth - y / 2, 0);
        var step = new CalcStep
        {
            Id = "nbr8800.lajemista.negativo",
            Title = "Momento negativo resistente da laje mista sobre o apoio",
            Formula = "M_Rd = A_s·f_yd·(d − y/2); y = A_s·f_yd/(0,85·f_cd·b_c)",
            Symbols =
            [
                S("A_s", rebar, "m²/m", "armadura negativa"), S("f_yd", fyd, "kN/m²", "f_ys/1,15"), S("f_cd", fcd, "kN/m²", "f_ck/γ_c"),
                S("b_c", compressedWidth, "m/m", "fundo das nervuras de concreto por metro de laje"), S("d", depth, "m", "face de baixo ao centro da armadura"),
                S("y", y, "m", "altura do bloco comprimido"),
                .. moment is { } m ? new[] { S("M_Sd", m, "kN·m/m", "momento negativo de cálculo") } : [],
            ],
            Value = resistance,
            Unit = "kN·m/m",
            Norm = Nbr8800.Ref("N.3.1.1.1"),
            Verdict = moment is { } v ? Nbr8800.Verdict(v, resistance) : null,
            Comment = "A fôrma comprimida não entra (N.3.1.1.1): só valeria contínua ou ancorada na viga.",
        };
        return new CompositeSlabResult(resistance, step);
    }

    /// <summary>
    /// Tensão na armadura negativa em serviço, para a fissuração sem calcular a abertura (N.3.2.1.1, com o método opcional
    /// da Tabela L.5 da ABNT NBR 8800:2024): seção fissurada no estádio II, concreto das nervuras de largura b_c comprimido,
    /// α_e = E_s/E_cs, σ_si = M/(A_s·(d − x/3)). O limite devolvido é o da última linha da Tabela L.5 (400 MPa); o diâmetro e
    /// o espaçamento máximos de cada linha vão no comentário, porque o arquivo não guarda a bitola.
    /// </summary>
    /// <param name="moment">Momento negativo de serviço, em módulo (kN·m/m).</param>
    public static CompositeSlabResult NegativeCracking(double rebar, double depth, double compressedWidth, double fck, double moment)
    {
        Nbr8800.Positive(rebar, depth, compressedWidth, fck);
        var fckMpa = fck / 1000;
        var ecs = 0.85 * 5600 * Math.Sqrt(fckMpa) * Math.Min(0.8 + 0.2 * fckMpa / 80, 1.0); // MPa, ABNT NBR 6118 8.2.8, granito
        var alpha = 210000 / ecs;
        var n = alpha * rebar;
        var x = (-n + Math.Sqrt(n * n + 2 * compressedWidth * n * depth)) / compressedWidth;
        var sigma = moment / (rebar * (depth - x / 3)) / 1000; // MPa
        (double S, double Phi, double Spacing)[] table = [(280, 16, 150), (320, 12.5, 100), (360, 10, 50), (400, 8, 50)];
        var row = table.FirstOrDefault(r => sigma <= r.S + 1e-9);
        var step = new CalcStep
        {
            Id = "nbr8800.lajemista.fissuracao",
            Title = "Fissuração sobre o apoio: tensão na armadura negativa em serviço",
            Formula = "σ_si = M_ser/(A_s·(d − x/3)) ≤ 400 MPa (Tabela L.5); b_c·x²/2 = α_e·A_s·(d − x)",
            Symbols =
            [
                S("M_ser", moment, "kN·m/m", "momento negativo de serviço"), S("E_cs", ecs, "MPa", "ABNT NBR 6118, 8.2.8 (granito)"), S("α_e", alpha, "", "E_s/E_cs"),
                S("x", x, "m", "linha neutra no estádio II"), S("σ_si", sigma, "MPa", "tensão na armadura"),
            ],
            Value = sigma,
            Unit = "MPa",
            Norm = Nbr8800.Ref("N.3.2.1.1"),
            Verdict = Nbr8800.Verdict(sigma, 400),
            Comment = row.S > 0
                ? $"Atende à Tabela L.5 com barras de diâmetro até {row.Phi:0.#} mm e espaçamento até {row.Spacing:0} mm (linha de {row.S:0} MPa); o programa não sabe a bitola."
                : "Tensão acima da Tabela L.5: aumentar a armadura negativa.",
        };
        return new CompositeSlabResult(400, step);
    }
}
