using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Foundations;

public static partial class FoundationDesigner
{
    /// <summary>Peso da sapata corrida, do aterro em volta da parede e de metade do trecho das travessas fora dela, kN.</summary>
    public static double StripWeight(StripFooting f)
    {
        ArgumentNullException.ThrowIfNull(f);
        return f.Length * (ConcreteUnitWeight * f.B * f.H + (f.FillUnitWeight ?? DefaultFillUnitWeight) * (f.FillHeight ?? 0) * (f.B - f.WallThickness)
            + (f.Tie is { } t ? ConcreteUnitWeight * t.Width * t.Height * Math.Max(t.Span + f.WallThickness / 2 - f.B, 0) / 2 / t.Spacing : 0));
    }

    /// <summary>
    /// Sapata corrida sob parede, por metro de comprimento (Bastos, "Sapatas de fundação", UNESP, 2023, 1.7). O solo, a área
    /// comprimida, o tombamento, o deslizamento e o arrancamento são os da base B × comprimento inteira; no concreto vale a maior pressão em
    /// toda a base. Rígida (22.6.1): tirante das bielas, T = N·(B − b)/(8·d). Flexível: M = N·(B − b)/8 no eixo da parede, como laje, e a
    /// força cortante a d/2 da face (19.4.1). Nas duas, a compressão diagonal nas faces da parede (19.5.3.1). Com a parede na borda, ver
    /// <see cref="OnEdge"/> e <see cref="EdgeConcrete"/>.
    /// </summary>
    /// <param name="loads">Esforços no topo da sapata, no comprimento inteiro: a é a largura e b, o comprimento.</param>
    public static MemberCheckResult Strip(StripFooting f, IReadOnlyList<FoundationLoad> loads, ConcreteCriteria? criteria = null, bool seismic = false)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(loads);
        var fck = f.Fck / 1000;
        if (f.Validate() is { Count: > 0 } errors || fck is < 20 or > 90)
            return new(f.Id, null, [], [new(CriteriaIssueKind.Error, "DADOS_INVALIDOS", string.Join(" ", f.Validate().DefaultIfEmpty("O fck precisa ficar entre 20 e 90 MPa.")))]);
        var (checks, notes) = (new List<MemberCheck>(), new List<CriteriaIssue>());
        var concrete = new ConcreteDesignParameters(fck);
        var whole = new FootingData(f.B, f.Length, f.H, f.WallThickness, f.Length, f.Cover, fck, f.SoilPressure) { Weight = StripWeight(f) };

        var applied = loads;
        if (f.Edge != StripEdge.None)
            loads = [.. loads.Select(l => OnEdge(f, l))];
        var service = loads.Where(l => !l.Ultimate).ToList();
        if (service.Count == 0)
            notes.Add(new(CriteriaIssueKind.Error, "SEM_SERVICO", "Sem combinação de serviço: o solo não foi verificado."));
        else
            checks.Add(Worst(service.Select(l =>
            {
                var (ma, mb) = l.AtBase(f.H);
                var p = l.N + whole.Weight > 0 ? SpreadFooting.SoilPressureBiaxial(l.N + whole.Weight, ma, mb, f.B, f.Length) : null;
                var (limit, text) = l.Allowable(f.SoilPressure);
                var u = p is { } q ? q.Max / limit : double.PositiveInfinity;
                return new MemberCheck("SOLO", "Tensão no solo", Norm with { Item = "22.6" }, l.Combination, 0, u,
                    Step("SOLO", "Tensão máxima no solo", "σmáx ≤ σadm", u,
                        Sym("N", l.N / f.Length, "kN/m", "carga de serviço por metro de parede"), Sym("W", whole.Weight / f.Length, "kN/m", "peso da sapata e do aterro"),
                        Sym("M,base", ma / f.Length, "kN·m/m", "momento na largura, na base"), Sym("M,par", mb, "kN·m", "momento no plano da parede, na base, no comprimento inteiro"),
                        Sym("B", f.B, "m", "largura da sapata"), Sym("L", f.Length, "m", "comprimento"),
                        Sym("σmáx", p?.Max ?? double.NaN, "kPa", "maior tensão"), Sym("σadm", limit, "kPa", text)));
            })));
        if (Contact(service.Select(l => (l.Combination, l.AtBase(f.H) is var (ma, mb) && l.N + whole.Weight > 0
                ? SpreadFooting.SoilPressureBiaxial(l.N + whole.Weight, ma, mb, f.B, f.Length)?.ContactRatio ?? 0 : 0))) is { } contact)
            checks.Add(contact);
        if (Overturning(whole, loads) is { } overturning)
            checks.Add(overturning);
        if (Uplift(loads, whole.Weight, "a sapata corrida") is { } uplift)
            checks.Add(uplift);
        if (f.SoilFriction is { } mu && Sliding(loads, whole.Weight, mu) is { } sliding)
            checks.Add(sliding);

        // Todas as verificações do concreto crescem com a carga equivalente: basta a combinação de maior carga.
        var standing = loads.Where(l => l.Ultimate && l.N > 0 && Eccentricity(whole, l) < 1).Select(l => (Load: l, N: Equivalent(whole, l) / f.Length)).ToList();
        if (standing.Count > 0 && f.Edge != StripEdge.None)
            checks.AddRange(EdgeConcrete(f, standing.ConvertAll(x => x.Load), [.. applied.Where(l => l.Ultimate && l.N > 0)], concrete, whole.Weight, seismic, criteria ?? ConcreteCriteria.Default, notes));
        else if (standing.Count > 0)
            checks.AddRange(StripConcrete(f, standing.MaxBy(x => x.N), concrete));
        else if (!loads.Any(l => l.Ultimate && l.N > 0))
            notes.Add(new(CriteriaIssueKind.Error, "SEM_ELU", "Sem combinação última com compressão: o concreto e as barras não foram verificados."));

        // shortcut: a sapata corrida não leva barras em cima; a aba que fica sem solo embaixo só passa com a tração do concreto simples (24.5.2), e
        // a parede tracionada não é coberta. Posição de barras de cima, quando houver muro com momento grande.
        var plain = PlainMoment(f, concrete, seismic);
        var flap = loads.Where(l => l.Ultimate && l.N + 0.9 * whole.Weight > 0 && Eccentricity(whole, l) < 1)
            .SelectMany(l => new[] { 0.9, 1.4 }.Select(g => f.Edge != StripEdge.None ? -Overhang(f, l, g * whole.Weight).Moment
                : TopMoment(l.N, g * whole.Weight, l.AtBase(f.H).Ma, f.B, f.Length, f.WallThickness)))
            .DefaultIfEmpty(0).Max();
        if (flap > plain + 1e-9 || loads.Any(l => l.Ultimate && l.N < 0))
            notes.Add(new(CriteriaIssueKind.Error, "SAPATA_FACE_SUPERIOR", "A parede ou as travessas que ela segura tracionam a sapata corrida, ou a base descola, e a face de cima pediria armadura: caso não verificado. Aumente a largura ou a altura, ou ligue a sapata a outra fundação.",
                Norm with { Item = "22.6.4.1.3" }));
        checks.Add(CoverCheck(f.Cover, criteria ?? ConcreteCriteria.Default));
        if (WindIncrease(loads) is { } wind)
            notes.Add(wind);
        return WithSliding(new(f.Id, null, checks, notes), loads);
    }

    // Momento por metro que a seção resiste sem armadura (24.5.2), kN·m/m.
    private static double PlainMoment(StripFooting f, ConcreteDesignParameters concrete, bool seismic) =>
        !seismic && concrete.FckMPa <= 40 ? 0.85 * 0.7 * concrete.Fctm / (1.2 * 1.4) * f.H * f.H / 6 : 0;

    private static IEnumerable<MemberCheck> StripConcrete(StripFooting f, (FoundationLoad Load, double N) x, ConcreteDesignParameters concrete)
    {
        var (l, n, d) = (x.Load, x.N, f.H - f.Cover - 0.01);
        var rigid = f.H >= (f.B - f.WallThickness) / 3 - 1e-9;
        var (tau, tauRd2) = (n * (1 - f.WallThickness / f.B) / (2 * d), Punching.TauRd2(concrete));
        var need = StripSteel(f, n, concrete);
        var u = double.IsFinite(need.Main) ? tau / tauRd2 : double.PositiveInfinity;
        TrailSymbol[] steel = [Sym("As,princ", double.IsFinite(need.Main) ? need.Main * 1e4 : double.NaN, "cm²/m", $"armadura principal, na largura, com a mínima ({(rigid ? "0,67·ρmín·h, como na sapata isolada" : "ρmín·h, laje numa direção")})"),
            Sym("As,distr", double.IsFinite(need.Main) ? need.Distribution * 1e4 : double.NaN, "cm²/m", $"distribuição, ao longo da parede: 20 % da principal e 0,9 cm²/m{(rigid ? "" : " e 0,5·ρmín·h")} (Tabela 19.1)")];
        yield return new MemberCheck("BIELA_PAREDE", rigid ? "Bielas junto à parede e tirante" : "Compressão diagonal junto à parede", Norm with { Item = "22.6.2.2 e 22.6.3" }, l.Combination, 0, u,
            Step("BIELA_PAREDE", "Compressão diagonal nas faces da parede", "τSd ≤ τRd2", u,
            [
                Sym("Nd", l.N / f.Length, "kN/m", "carga de cálculo por metro"), Sym("Nd,eq", n, "kN/m", "σmáx·B − 0,9·W, com os momentos"), Sym("d", d, "m", "altura útil"),
                Sym("τSd", tau, "kPa", "tensão nas duas faces da parede"), Sym("τRd2", tauRd2, "kPa", "resistência da biela (19.5.3.1)"),
                .. rigid ? steel.Prepend(Sym("Td", n * (f.B - f.WallThickness) / (8 * d), "kN/m", "tirante, Nd,eq·(B − b)/(8·d)")) : [],
            ]));
        if (!rigid)
        {
            var m = n * (f.B - f.WallThickness) / 8;
            yield return new MemberCheck("FLEXAO_SAPATA", "Flexão da sapata corrida flexível", Norm with { Item = "22.6.2.3 e 17.2.2" }, l.Combination, 0, need.X,
                Step("FLEXAO_SAPATA", "Momento no eixo da parede", "x ≤ x,lim", need.X, [Sym("Md", m, "kN·m/m", "Nd,eq·(B − b)/8"), Sym("d", d, "m", "altura útil"), .. steel]));
            var v = n / f.B * Math.Max((f.B - f.WallThickness) / 2 - d / 2, 0);
            var have = f.Main is { } bar ? Math.PI * bar.Diameter * bar.Diameter / 4 / bar.Spacing : double.IsFinite(need.Main) ? need.Main : 0;
            var rd = SlabShear.VRd1(1, d, have, concrete);
            yield return new MemberCheck("CORTANTE_SAPATA", "Força cortante da sapata corrida flexível", Norm with { Item = "19.4.1" }, l.Combination, 0, v / rd,
                Step("CORTANTE_SAPATA", "Seção a d/2 da face da parede, sem estribos", "VSd ≤ VRd1", v / rd,
                    Sym("VSd", v, "kN/m", "cortante de cálculo"), Sym("VRd1", rd, "kN/m", "resistência sem armadura transversal")));
        }

        foreach (var check in StripBarChecks(f, need.Main, need.Distribution, Math.Min(2 * f.H, 0.20), 0.33, l.Combination))
            yield return check;

        if (f.Main is { } main && double.IsFinite(need.Main))
        {
            var ratio = Math.Min(need.Force / (Math.PI * main.Diameter * main.Diameter / 4 / main.Spacing), 1);
            var (length, room) = (Anchorage.Necessary(main.Diameter, concrete, ratio, 1, AnchorageEnd.Hook), (f.B - f.WallThickness) / 2 - f.Cover);
            var ua = room > 0 ? length / room : double.PositiveInfinity;
            yield return new MemberCheck("ANCORAGEM_SAPATA", "Ancoragem das barras principais", Norm with { Item = "22.6.4.1.1 e 9.4.2.5" }, l.Combination, 0, ua,
                Step("ANCORAGEM_SAPATA", "Da face da parede à ponta da barra, com gancho", "ℓb,nec ≤ ℓb,disp", ua,
                    Sym("φ", main.Diameter * 1000, "mm", "bitola"), Sym("As,calc/As,adot", ratio, "", "tração de cálculo, sem a mínima, sobre a das barras gravadas"),
                    Sym("ℓb,nec", length, "m", "comprimento necessário, com o mínimo de 9.4.2.5"), Sym("ℓb,disp", room, "m", "aba menos o cobrimento")));
        }
    }

    private static IEnumerable<MemberCheck> StripBarChecks(StripFooting f, double main, double distribution, double mainLimit, double distributionLimit, string combination)
    {
        foreach (var (bar, area, limit, what, item) in new[] { (f.Main, main, mainLimit, "principais", "20.1"), (f.Distribution, distribution, distributionLimit, "de distribuição", "20.1") })
        {
            if (bar is null)
                continue;
            var have = Math.PI * bar.Diameter * bar.Diameter / 4 / bar.Spacing;
            yield return new MemberCheck("ARMADURA_ADOTADA", $"Barras {what} gravadas", Norm with { Item = "22.6.4.1.1" }, combination, 0, area / have,
                Step("ARMADURA_ADOTADA", $"Barras {what}", "As,nec ≤ As,adot", area / have, Sym("As,nec", area * 1e4, "cm²/m", "necessária"), Sym("As,adot", have * 1e4, "cm²/m", "gravada")));
            yield return new MemberCheck("ESPACAMENTO", $"Espaçamento das barras {what}", Norm with { Item = item }, "", 0, bar.Spacing / limit,
                Step("ESPACAMENTO", $"Barras {what}", "s ≤ s,máx", bar.Spacing / limit, Sym("s", bar.Spacing * 100, "cm", "espaçamento gravado"), Sym("s,máx", limit * 100, "cm", "limite das lajes")));
        }
    }

    // Armaduras por metro (m²/m) para a carga equivalente n (kN/m), x/x,lim da flexível e a principal sem a mínima; infinitas quando a seção não fecha.
    private static (double Main, double Distribution, double X, double Force) StripSteel(StripFooting f, double n, ConcreteDesignParameters concrete)
    {
        var d = f.H - f.Cover - 0.01;
        if (f.H >= (f.B - f.WallThickness) / 3 - 1e-9)
        {
            // A 22.6.4.1.1 não fixa mínima para a rígida; a de laje em duas direções é a mesma da sapata isolada, a favor da segurança.
            var force = SpreadFooting.Tie(n, f.B, f.WallThickness, d) is { } t ? StrutAndTie.TieSteel(t) : double.PositiveInfinity;
            var tie = Math.Max(force, SlabMinimumSteel.PerMeter(SlabSteelPosition.PositiveTwoWay, f.H, d, concrete));
            return (tie, Math.Max(0.2 * tie, 0.9e-4), 0, force);
        }

        try
        {
            var r = RectangularBeamFlexure.DesignSingly(1, f.H, d, n * (f.B - f.WallThickness) / 8, concrete);
            var main = Math.Max(r.AsRequired, SlabMinimumSteel.PerMeter(SlabSteelPosition.PositiveOneWayMain, f.H, d, concrete));
            return (main, SlabMinimumSteel.PerMeter(SlabSteelPosition.PositiveOneWaySecondary, f.H, d, concrete, mainSteel: main), r.X / r.XLimit, r.AsRequired);
        }
        catch (ArgumentException) { return (double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity); } // pede armadura de compressão: reprova
    }

    /// <summary>
    /// A sapata com as barras mais leves que atendem: as principais das bitolas de <see cref="ConcreteCriteria.FootingBarDiameters"/> e as de distribuição a partir
    /// de φ 5, de centímetro em centímetro, entre 10 cm (prática, para concretar) e 20 cm. Posição sem bitola que sirva fica sem barras.
    /// </summary>
    public static StripFooting WithStripBars(StripFooting f, IReadOnlyList<FoundationLoad> loads, ConcreteCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(loads);
        ArgumentNullException.ThrowIfNull(criteria);
        var bare = f with { Main = null, Distribution = null };
        var trail = Strip(bare, loads, criteria).Checks.SelectMany(c => c.Trail.Symbols).ToList();
        double Need(string name) => trail.FirstOrDefault(s => s.Name == name)?.Value is { } v && double.IsFinite(v) ? v / 1e4 : double.PositiveInfinity;
        StripBars? Lightest(double area, IEnumerable<double> diameters, Func<StripBars, bool> fits) => diameters
            .Select(phi => new StripBars(phi, Math.Min(0.20, Math.Floor(100 * Math.PI * phi * phi / 4 / area + 1e-9) / 100)))
            .Where(b => b.Spacing >= 0.10 - 1e-9 && fits(b)).MinBy(b => b.Diameter * b.Diameter / b.Spacing);
        // As longitudinais de canto com torção não são mais finas que o estribo.
        var main = Lightest(Need("As,princ"), criteria.FootingBarDiameters, b => Strip(bare with { Main = b }, loads, criteria).Checks.All(c => c.Id != "ANCORAGEM_SAPATA" || c.Ok));
        return bare with
        {
            // A bitola precisa ancorar na aba: quem diz é a própria verificação.
            Main = main,
            Distribution = Lightest(Need("As,distr"), criteria.FootingBarDiameters.Prepend(0.0063).Prepend(0.005).Distinct(), b => f.Tie is null || b.Diameter >= (main?.Diameter ?? 0) - 1e-9),
            Tie = f.Tie is { } tie ? tie with { Bars = LeverBars(TieBeam(f), Strip(bare with { Tie = tie with { Bars = null } }, loads, criteria), criteria.Aggregate, criteria.FootingBarDiameters) is { Count: > 0 } bars ? bars : null } : null,
        };
    }

    // Da face de cima da sapata à malha, onde a espera da parede se apoia: duas camadas de 1 cm.
    private const double StripMesh = 0.02;

    /// <summary>
    /// Esperas da parede de concreto dentro da sapata corrida (9.4.2.5): tracionadas, com gancho sobre a malha; de parede comprimida, retas,
    /// porque o gancho não conta (9.4.2.1).
    /// </summary>
    /// <param name="starters">Bitola (m), As,calc/As,ef e se ancora reta, por face.</param>
    public static MemberCheck StripStarters(StripFooting f, IReadOnlyList<(double Diameter, double Ratio, bool Straight)> starters)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(starters);
        var concrete = new ConcreteDesignParameters(f.Fck / 1000);
        var (need, bar) = starters.Select(s => (Anchorage.Necessary(s.Diameter, concrete, Math.Min(s.Ratio, 1), 1, s.Straight ? AnchorageEnd.Straight : AnchorageEnd.Hook), s)).MaxBy(x => x.Item1);
        var room = f.H - f.Cover - StripMesh;
        var u = room > 0 ? need / room : double.PositiveInfinity;
        return new("ANCORAGEM_ESPERAS_PAREDE", "Ancoragem das esperas da parede", Norm with { Item = bar.Straight ? "9.4.2.1 e 9.4.2.5" : "9.4.2.5" }, "", 0, u,
            Step("ANCORAGEM_ESPERAS_PAREDE", bar.Straight ? "Barra comprimida, reta, da face de cima da sapata à malha" : "Barra tracionada, com gancho sobre a malha", "ℓb,nec ≤ ℓb,disp", u,
                Sym("φ", bar.Diameter * 1000, "mm", "vertical da parede"), Sym("As,calc/As,ef", bar.Ratio, "", "com o maior momento e a maior tração da parede"),
                Sym("ℓb,nec", need, "m", "com o mínimo de 9.4.2.5"), Sym("ℓb,disp", room, "m", "altura menos o cobrimento e a malha")));
    }

    /// <summary>
    /// A menor sapata corrida que atende, já com as barras: largura e altura de 5 em 5 cm, rígida, com 40 cm de largura e 20 cm de altura
    /// de partida (prática; o mínimo de 60 cm da NBR 6122, 7.7.1, é das isoladas). Nula quando nem com 5 m de largura atende.
    /// </summary>
    public static StripFooting? SizeStrip(StripFooting f, IReadOnlyList<FoundationLoad> loads, ConcreteCriteria criteria, bool seismic = false, IReadOnlyList<(double Diameter, double Ratio, bool Straight)>? starters = null)
    {
        ArgumentNullException.ThrowIfNull(f);
        var least = starters is { Count: > 0 } ? StripStarters(f with { H = f.Cover + StripMesh + 1 }, starters).Utilization + f.Cover + StripMesh : 0;
        var edge = f.Edge != StripEdge.None;
        static double Up(double v) => Math.Round(Math.Ceiling(v / 0.05 - 1e-6) * 0.05, 2);
        for (var b = Up(Math.Max(0.40, f.WallThickness + 0.10)); b <= 5 + 1e-9; b = Math.Round(b + 0.05, 2))
        {
            for (var (h, k) = (Up(Math.Max(Math.Max(Math.Max(0.20, least), f.Cover + 0.10), (b - f.WallThickness) / (edge ? 1.5 : 3))), 0); k < (edge ? 9 : 5); h = Math.Round(h + 0.05, 2), k++)
            {
                if (f.Tie is { } given && given.Span <= b)
                    return null;
                var tried = WithStripBars(f with { B = b, H = h }, loads, criteria);
                // A travessa cresce até as barras caberem: primeiro a altura, depois a largura.
                if (f.Tie is not null)
                    tried = new[] { f.Tie.Width, 0.15, 0.20, 0.25, 0.30 }.Where(w => w >= f.Tie.Width - 1e-9).Distinct()
                        .SelectMany(w => Enumerable.Range(0, 12).Select(i => WithStripBars(f with { B = b, H = h, Tie = f.Tie with { Width = w, Height = Math.Round(0.25 + 0.05 * i, 2) } }, loads, criteria)))
                        .FirstOrDefault(t => t.Tie!.Bars is not null && Strip(t, loads, criteria, seismic).Checks.All(c => c.Ok || !c.Id.StartsWith("VIGA_ALAVANCA", StringComparison.Ordinal)), tried);

                var result = Strip(tried, loads, criteria, seismic);
                if (tried is { Main: not null, Distribution: not null } && result.Checks.All(c => c.Ok) && result.Notes.All(n => n.Kind != CriteriaIssueKind.Error))
                    return tried;
                if (!edge && result.Checks.Any(c => c.Id is "SOLO" && !c.Ok))
                    break; // mais altura só aumenta o peso
            }
        }

        return null;
    }

    /// <summary>
    /// Lista de ferros da sapata corrida: as principais de borda a borda, com gancho reto de 8φ nas pontas, e as de distribuição no comprimento,
    /// emendadas a cada 12 m com o traspasse de ℓb (todas na mesma seção, 9.5.2.2.1). Vazia sem as duas barras.
    /// </summary>
    public static IReadOnlyList<BarMark> StripSchedule(StripFooting f)
    {
        ArgumentNullException.ThrowIfNull(f);
        if (f is not { Main: { } main, Distribution: { } along })
            return [];
        static int Count(double free, double spacing) => (int)Math.Ceiling(Math.Max(free, 0) / spacing - 1e-6) + 1;
        var length = f.Length - 2 * f.Cover;
        var laps = Math.Max(0, (int)Math.Ceiling(length / 12 - 1e-9) - 1);
        // Gancho: reta de 8φ mais o arco de 90° do mandril de 5φ, no eixo da barra (9.4.2.3), além da face da dobra.
        var hook = (8 + Math.PI / 2 * 3 - 3.5) * main.Diameter;
        if (f.Tie is { } tie)
        {
            // Estribo fechado em volta da sapata e as longitudinais nas quatro faces.
            var around = 2 * Count(f.B - 2 * f.Cover, along.Spacing) + 2 * Math.Max(Count(f.H - 2 * f.Cover, along.Spacing) - 2, 0);
            return
            [
                new($"SC{f.Id}.1", main.Diameter, Count(length, main.Spacing), HoopLength(f.B, f.H, f.Cover, main.Diameter)),
                new($"SC{f.Id}.2", along.Diameter, around, length + laps * 2 * Anchorage.Basic(along.Diameter, new ConcreteDesignParameters(f.Fck / 1000))),
                .. TieSchedule(f, tie),
            ];
        }

        return
        [
            new($"SC{f.Id}.1", main.Diameter, Count(length, main.Spacing), f.B - 2 * f.Cover + 2 * hook),
            new($"SC{f.Id}.2", along.Diameter, Count(f.B - 2 * f.Cover, along.Spacing),
                length + laps * 2 * Anchorage.Basic(along.Diameter, new ConcreteDesignParameters(f.Fck / 1000))),
        ];
    }

    // Nd com os momentos já na pressão: σmáx·a·b − 0,9·W, nunca menor que a carga. Exige a resultante dentro da base.
    private static double Equivalent(FootingData f, FoundationLoad l)
    {
        var (ma, mb) = l.AtBase(f.H);
        var w = 0.9 * f.Weight;
        return Math.Max(l.N, SpreadFooting.SoilPressureBiaxial(l.N + w, ma, mb, f.A, f.B)!.Value.Max * f.A * f.B - w);
    }
}
