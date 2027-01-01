using System.Globalization;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Foundations;

// Bloco sobre estacas: estaca tracionada e armadura de suspensão, comuns ao polígono regular e a qualquer arranjo.
public static partial class FoundationDesigner
{
    // shortcut: a carga admissível à tração é uma fração da de compressão, igual em todos os blocos do projeto; campo
    // próprio na fundação quando um projeto tiver estacas diferentes.
    private static double PileUse(double[]? r, double limit, double capacity, double upliftRatio) =>
        r is null || (r.Min() < 0 && upliftRatio <= 0) ? double.PositiveInfinity
            : Math.Max(r.Max() / limit, r.Min() < 0 ? -r.Min() / (upliftRatio * capacity) : 0);

    /// <summary>
    /// Estacas tracionadas no ELU (22.7.4.1.1): com o peso do bloco e do aterro favorável (W/1,2), as reações negativas vão a
    /// um modelo de bielas espelhado, com a armadura da estaca ancorada no topo do bloco e os tirantes em cima. A capacidade
    /// da estaca à tração (solo e fuste) não é daqui.
    /// </summary>
    private static void TensionPiles(List<MemberCheck> checks, List<CriteriaIssue> notes, IReadOnlyList<(double X, double Y)> piles,
        Func<FoundationLoad, double[]?> reactions, IReadOnlyList<FoundationLoad> loads, double ap, double bp, double d, double pileArea, ConcreteDesignParameters concrete)
    {
        var limit = StrutAndTie.StrutStrength(StrutNode.Ctt, concrete);
        var results = new List<(FoundationLoad Load, double Pull, PileCapGeneralResult Cap)>();
        foreach (var l in loads.Where(l => l.Ultimate).OrderBy(l => l.N))
        {
            var r = reactions(l);
            var pull = r is null ? 0 : -r.Min();
            if (r is not null && pull <= 1e-3)
                continue;
            if (r is not null && piles.Count > 1)
                results.Add((l, pull, PileCapGeneral.Design(piles, [.. r.Select(x => Math.Max(-x, 0))], ap, bp, d, pileArea, concrete)));
            else if ((r is not null || l.N < 0) && notes.All(n => n.Id != "ARRANCAMENTO"))
                notes.Add(new(CriteriaIssueKind.Error, "ARRANCAMENTO", string.Format(CultureInfo.GetCultureInfo("pt-BR"),
                    "A combinação {0} traciona as estacas (Nd = {1:0.##} kN no pilar) e o modelo de bielas não se aplica a este arranjo: o bloco não foi verificado nela.", l.Combination, l.N)));
        }

        if (results.Count == 0)
            return;
        // As armaduras são as maiores entre as combinações: a do aproveitamento da biela nem sempre é a dos tirantes.
        var top = results.MaxBy(x => x.Pull);
        var (steelA, steelB) = (results.Max(x => x.Cap.TieSteel().X), results.Max(x => x.Cap.TieSteel().Y));
        var pile = StrutAndTie.TieSteel(top.Pull);
        checks.Add(Worst(results.Select(x =>
        {
            var u = x.Cap.StressAtColumn / limit;
            return new MemberCheck("ESTACA_TRACIONADA", "Bielas das estacas tracionadas", Norm with { Item = "22.7.4.1.1 e 22.3.2" }, x.Load.Combination, 0, u,
                Step("ESTACA_TRACIONADA", "Modelo de bielas com os tirantes no topo do bloco", "σ ≤ fcd2", u,
                    Sym("Nd", x.Load.N, "kN", "força normal de cálculo (negativa: tração)"), Sym("Rt,d", x.Pull, "kN", "maior tração em uma estaca, com o peso favorável W/1,2"),
                    Sym("σ", x.Cap.StressAtColumn, "kPa", "tensão nas bielas junto ao pilar"), Sym("fcd2", limit, "kPa", "limite do nó (22.3.2)"),
                    Sym("As,sup,a", steelA * 1e4, "cm²", "tirantes de cima na direção de a, o maior entre as combinações"),
                    Sym("As,sup,b", steelB * 1e4, "cm²", "tirantes de cima na direção de b, o maior entre as combinações"),
                    Sym("As,est", pile * 1e4, "cm²", "armadura da estaca, ancorada no topo do bloco")));
        })));
        notes.Add(new(CriteriaIssueKind.Note, "ESTACA_TRACIONADA", string.Format(CultureInfo.GetCultureInfo("pt-BR"),
            "Estaca tracionada no ELU, até {0:0.#} kN em {1}: pelo menos {2:0.##} cm² da armadura da estaca sobem e ancoram no topo do bloco. A tração no solo ao longo do fuste só é verificada com a sondagem gravada (NBR 6122).",
            top.Pull, top.Load.Combination, pile * 1e4), Norm with { Item = "22.7.4.1.1" }));
    }

    /// <summary>
    /// Bloco de uma estaca, com a carga centrada: a compressão passa direto do pilar à estaca e abre o concreto onde a seção muda. Em cada
    /// direção, Td = 0,25·Nd·(1 − menor/maior) entre o lado do pilar e φe, em estribos horizontais fechados (P. S. Bastos, Blocos de
    /// Fundação, UNESP, 2023, item 5, p. 4: T = 0,25·P·(1 − ap/φe)), e a biela vertical sobre a estaca até fcd1 (22.3.2). O contato
    /// do pilar com o bloco (21.2.1) é CONCRETO_DA_PONTA, no pilar.
    /// </summary>
    private static (MemberCheck Check, CriteriaIssue? Hoops) SinglePileCap(FoundationLoad l, FoundationColumn column, double pile, double pileArea, ConcreteDesignParameters concrete)
    {
        double Split(double side) => 0.25 * l.N * (1 - Math.Min(side, pile) / Math.Max(side, pile));
        var (ta, tb) = (Split(column.Ap), Split(column.Bp));
        // Cada estribo fechado corta a seção com dois ramos nas duas direções: governa a pior.
        var steel = StrutAndTie.TieSteel(Math.Max(ta, tb));
        var (sigma, limit) = (l.N / pileArea, StrutAndTie.StrutStrength(StrutNode.Ccc, concrete));
        var u = sigma / limit;
        return (new MemberCheck("BLOCO_UMA_ESTACA", "Bloco de uma estaca: biela vertical e fendilhamento", Norm with { Item = "21.2, 22.3.2 e 22.7.3" }, l.Combination, 0, u,
            Step("BLOCO_UMA_ESTACA", "Carga direta do pilar à estaca", "σ ≤ fcd1", u,
                Sym("Nd", l.N, "kN", "força normal de cálculo"), Sym("φe", pile, "m", "diâmetro da estaca"), Sym("σ", sigma, "kPa", "tensão sobre a estaca"),
                Sym("fcd1", limit, "kPa", "limite da biela (22.3.2)"), Sym("Td,a", ta, "kN", "fendilhamento em a, 0,25·Nd·(1 − menor/maior) entre ap e φe"),
                Sym("Td,b", tb, "kN", "fendilhamento em b"), Sym("As,estribos", steel * 1e4, "cm²", "estribos horizontais fechados na altura do bloco, somando os dois ramos"))),
            steel <= 0 ? null : new(CriteriaIssueKind.Note, "BLOCO_UMA_ESTACA", string.Format(CultureInfo.GetCultureInfo("pt-BR"),
                "Bloco de uma estaca: estribos horizontais fechados somando {0:0.00} cm² (dois ramos) na altura do bloco, contra o fendilhamento, e estribos verticais construtivos nas duas direções; sugira ou digite a posição \"estribo horizontal\" no Detalhamento e grave.",
                steel * 1e4), Norm with { Item = "22.7.3" }));
    }

    /// <summary>
    /// Armadura de suspensão total, m²: com alguma estaca a mais de três alturas do bloco da vizinha (22.7.4.1.3),
    /// Nd/(1,5·n·fyd), com Nd = n·Rmáx (P. S. Bastos, Blocos de Fundação, UNESP, 2023, p. 16). Zero quando não precisa.
    /// </summary>
    internal static double SuspensionSteel(IReadOnlyList<(double X, double Y)> piles, double h, double maxReaction) =>
        WidestGap(piles) > 3 * h + 1e-6 ? StrutAndTie.TieSteel(Math.Max(maxReaction, 0)) / 1.5 : 0;

    // A maior das distâncias de cada estaca à vizinha mais próxima.
    private static double WidestGap(IReadOnlyList<(double X, double Y)> piles) => piles.Count < 2 ? 0
        : piles.Select((p, i) => piles.Where((_, j) => j != i).Min(q => Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y)))).Max();

    private static CriteriaIssue? SuspensionNote(IReadOnlyList<(double X, double Y)> piles, double steel) => steel <= 0 ? null
        : new(CriteriaIssueKind.Note, "ARMADURA_SUSPENSAO", string.Format(CultureInfo.GetCultureInfo("pt-BR"),
            "Estacas a {0:0.##} m entre eixos, mais que três vezes a altura do bloco: armadura de suspensão de {1:0.##} cm², em estribos verticais fechados entre as estacas, somando os dois ramos.",
            WidestGap(piles), steel * 1e4), Norm with { Item = "22.7.4.1.3" });

    /// <summary>
    /// Sapata com o pilar tracionado ou com a base descolada: as barras de cima (As,sup,a e As,sup,b) contra as posições "superior a" e "superior b" gravadas; sem elas, a
    /// pendência TIRANTE_DE_CIMA, a não ser quando a tração cabe no concreto simples da face de cima (24.5.2, como em FLEXAO_FACE_SUPERIOR).
    /// shortcut: na associada a posição não é desenhada, e a pendência fica.
    /// </summary>
    private static MemberCheckResult WithTop(Foundation f, MemberCheckResult result, bool seismic)
    {
        var concrete = new ConcreteDesignParameters(f.Fck / 1000);
        var drawn = f.Kind != FoundationKind.CombinedFooting;
        // Piramidal: o módulo com as rampas é menor que h²/6, e a armadura vai sempre.
        var plain = drawn && !f.IsSloped && !seismic && concrete.FckMPa <= 40 ? 0.85 * 0.7 * concrete.Fctm / (1.2 * 1.4) * f.H * f.H / 6 : 0;
        var covered = true;
        foreach (var (symbol, position, id, width) in new[] { ("As,sup,a", CapBars.TopA, "ARMADURA_SUPERIOR_A", f.B), ("As,sup,b", CapBars.TopB, "ARMADURA_SUPERIOR_B", f.A) })
        {
            // Do pilar tracionado (bielas) e da base que descola (FLEXAO_FACE_SUPERIOR, com a nota dela): vale a maior.
            double Of(MemberCheck c) => c.Trail.Symbols.FirstOrDefault(s => s.Name == symbol)?.Value is > 0 and var v ? v / 1e4 : 0;
            if (result.Checks.Where(c => Of(c) > 0).MaxBy(Of) is not { } source)
                continue;
            var need = Of(source);
            var flap = result.Checks.Any(c => c.Id == "FLEXAO_FACE_SUPERIOR" && Of(c) > 0);
            var have = drawn ? (f.Bars ?? []).Where(b => CapBars.Is(b, position)).Sum(b => b.Count * Area(b.Diameter)) : 0;
            if (have > 0)
            {
                var u = need / have;
                result = result with { Checks = [.. result.Checks, new MemberCheck(id, $"Barras de cima em {position[^1]}", Norm with { Item = "22.6.3" }, source.Combination, 0, u,
                    Step(id, $"Posição \"{position}\" gravada contra a armadura da face de cima", "As,nec ≤ As,adot", u,
                        Sym("As,nec", need * 1e4, "cm²", "tirante do pilar tracionado ou flexão da aba que descola"), Sym("As,adot", have * 1e4, "cm²", "barras gravadas na posição")))] };
            }
            covered &= have > 0 || !flap;
            if (have <= 0 && result.Checks.Where(c => c.Id != "FLEXAO_FACE_SUPERIOR" && Of(c) > 0).MaxBy(Of) is { } pulled && Of(pulled) * Nbr6118.Fyd(500_000) * (f.H - f.Cover - 0.01) / width > plain)
                result = result with { Notes = [.. result.Notes, new(CriteriaIssueKind.Note, "TIRANTE_DE_CIMA", string.Format(CultureInfo.GetCultureInfo("pt-BR"),
                    "Pilar tracionado em {0}: a face de cima da sapata pede {1:0.00} cm² na direção {2}{3}.", pulled.Combination, Of(pulled) * 1e4, position[^1],
                    drawn ? $"; sugira ou digite a posição \"{position}\" no Detalhamento e grave" : ", junto ao pilar tracionado, que o desenho automático não traz"), Norm with { Item = "22.6.3" })] };
        }

        return covered && drawn && result.Checks.Any(c => c.Id.StartsWith("ARMADURA_SUPERIOR", StringComparison.Ordinal))
            ? result with { Notes = [.. result.Notes.Where(n => n.Id != "SAPATA_FACE_SUPERIOR")] } : result;
    }

    /// <summary>
    /// Forma do bloco que o modelo de bielas supõe: rígido, h ≥ (a − ap)/3 nas duas direções (22.7.1, com a maior aba dobrada quando o pilar sai do
    /// centro), e cada estaca inteira embaixo dele. O flexível pede flexão, cortante e punção (22.7.3), que não são feitas aqui.
    /// </summary>
    private static MemberCheckResult WithCapShape(Foundation f, MemberCheckResult result)
    {
        if (f.Kind != FoundationKind.PileCap || f.Piles is not { Count: > 0 } piles || f.Columns.Count == 0 || result.Checks.Count == 0)
            return result;
        var ptBr = CultureInfo.GetCultureInfo("pt-BR");
        var notes = result.Notes.ToList();
        var (oa, ob) = OffsetAxes(f);
        var rigid = Math.Max(f.A + 2 * Math.Abs(oa) - f.Columns[0].Ap, f.B + 2 * Math.Abs(ob) - f.Columns[0].Bp) / 3;
        // Com uma estaca a carga desce direto do pilar a ela: não há aba que trabalhe.
        if (piles.Count > 1 && f.H < rigid - 1e-6)
            notes.Add(new(CriteriaIssueKind.Error, "BLOCO_FLEXIVEL", string.Format(ptBr,
                "Bloco flexível: a altura de {0:0.##} m é menor que um terço da aba, {1:0.##} m, e as bielas não bastam (faltam flexão, cortante e punção). Aumente a altura até {1:0.##} m ou aproxime as estacas.",
                f.H, Math.Ceiling(rigid * 100 - 1e-6) / 100), Norm with { Item = "22.7.1 e 22.7.3" }));
        var half = (f.PileDiameter ?? 0) / 2;
        if (piles.Max(p => Math.Max(Math.Abs(p.X) - f.A / 2, Math.Abs(p.Y) - f.B / 2)) + half is > 1e-6 and var over)
            notes.Add(new(CriteriaIssueKind.Error, "ESTACA_FORA_DO_BLOCO", string.Format(ptBr,
                "Alguma estaca passa {0:0.#} cm da face do bloco em planta: a biela não teria onde apoiar. Aumente o bloco ou aproxime as estacas.", over * 100), Norm with { Item = "22.7" }));
        return result with { Notes = notes };
    }

    /// <summary>
    /// Ancoragem do tirante do bloco (22.7.4.1.1) a partir da face de dentro da estaca, com o gancho da ponta (α = 0,7, 9.4.2.5: a faixa fica longe da
    /// face lateral) e a compressão da estaca sobre as barras, que a norma deixa contar: 1 − 0,04·p ≥ 0,7, p em MPa (EN 1992-1-1, 8.4.4, α5).
    /// shortcut: p é o da reação média da combinação da biela; com momento, a estaca menos carregada aperta menos as barras, mas o tirante já
    /// foi calculado com a mais carregada. Reação por estaca, se algum bloco com momento grande ficar no limite.
    /// </summary>
    private static MemberCheck TieAnchorage(Foundation f, MemberCheck tie, double diameter, double ratio, double room, string where)
    {
        var (pressure, alpha) = TieHook(f, tie);
        var need = TieLength(f, diameter, ratio, alpha);
        var u = room > 0 ? need / room : double.PositiveInfinity;
        return new("ANCORAGEM_TIRANTE", $"Ancoragem dos tirantes do bloco {where}", Norm with { Item = "22.7.4.1.1 e 9.4.2.5" }, tie.Combination, 0, u,
            Step("ANCORAGEM_TIRANTE", "Da face de dentro da estaca à ponta da barra", "ℓb,nec ≤ ℓb,disp", u,
                Sym("φ", diameter * 1000, "mm", "maior bitola da posição"), Sym("As,nec/As,adot", Math.Min(ratio, 1), "", "tração do tirante sobre a das barras gravadas"),
                Sym("p", pressure, "MPa", "compressão da estaca sobre as barras, Nd/(n·Aest)"), Sym("α", alpha, "", "gancho (0,7) e compressão transversal (1 − 0,04·p ≥ 0,7)"),
                Sym("ℓb,nec", need, "m", "comprimento necessário, com o mínimo de 9.4.2.5"), Sym("ℓb,disp", room, "m", "da face de dentro da estaca à face do bloco, menos o cobrimento")));
    }

    private static (double Pressure, double Alpha) TieHook(Foundation f, MemberCheck tie)
    {
        var pressure = tie.Trail.Symbols.First(s => s.Name == "Nd").Value / f.Piles!.Count / (Math.PI * Math.Pow(f.PileDiameter ?? 0.3, 2) / 4) / 1000;
        return (pressure, 0.7 * Math.Clamp(1 - 0.04 * pressure, 0.7, 1));
    }

    private static double TieLength(Foundation f, double diameter, double ratio, double alpha) =>
        Detailing.Anchorage.Necessary(diameter, new ConcreteDesignParameters(f.Fck / 1000), Math.Min(ratio, 1), 1, Detailing.AnchorageEnd.Hook, hookAlpha: alpha);

    /// <summary>
    /// Maior As,nec/As,adot com que a bitola ancora na estaca, na posição de tirante do bloco (ANCORAGEM_TIRANTE): 1 quando ancora com a tração
    /// toda, 0 quando nem o mínimo de 9.4.2.5 cabe.
    /// </summary>
    public static double TieShare(Foundation f, MemberCheckResult result, string position, double diameter)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(result);
        if (f.Kind != FoundationKind.PileCap || f.Piles is not { Count: > 1 } || result.Checks.FirstOrDefault(c => c.Id == "BIELA_PILAR") is not { } tie)
            return 1;
        var room = position == CapBars.Sides ? SideRoom(f) : RowRoom(f, position != "b");
        var alpha = TieHook(f, tie).Alpha;
        return TieLength(f, diameter, 0, alpha) > room ? 0 : Math.Min(1, room / TieLength(f, diameter, 1, alpha));
    }

    // Espaço de ancoragem dos tirantes em a (ou em b), da estaca mais perto da face do bloco.
    private static double RowRoom(Foundation f, bool alongA) =>
        (alongA ? f.A : f.B) / 2 - f.Cover - f.Piles!.Max(p => Math.Abs(alongA ? p.X : p.Y)) + (f.PileDiameter ?? 0.3) / 2;

    // O mesmo ao longo dos lados do polígono, com o recuo de até 8 cm que o desenho dá às pontas, sem parar antes da estaca.
    private static double SideRoom(Foundation f)
    {
        var (piles, half) = (f.Piles!, (f.PileDiameter ?? 0.3) / 2);
        var (cx, cy) = (piles.Average(p => p.X), piles.Average(p => p.Y));
        var around = piles.OrderBy(p => Math.Atan2(p.Y - cy, p.X - cx)).ToList();
        double Reach(FoundationPile p, double dx, double dy)
        {
            double Axis(double at, double v, double limit) => Math.Abs(v) < 1e-9 ? double.PositiveInfinity : (limit - Math.Sign(v) * at) / Math.Abs(v);
            return Math.Min(Axis(p.X, dx, f.A / 2 - f.Cover), Axis(p.Y, dy, f.B / 2 - f.Cover));
        }

        return half + around.Select((p, k) =>
        {
            var q = around[(k + 1) % around.Count];
            var side = Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y));
            var (dx, dy) = ((q.X - p.X) / side, (q.Y - p.Y) / side);
            var reach = Math.Min(Reach(p, -dx, -dy), Reach(q, dx, dy));
            return Math.Max(reach - 0.08, Math.Min(reach, half));
        }).Min();
    }

    /// <summary>Barras gravadas de cima ("superior a", "superior b") e de "suspensão" contra o que o bloco pede; sem a posição
    /// gravada, reprova, porque o desenho e a lista sairiam sem ela.</summary>
    private static IEnumerable<MemberCheck> ExtraCapBars(IReadOnlyList<FoundationBars> bars, MemberCheckResult result)
    {
        foreach (var (symbol, position, id, title, legs, item) in new[]
        {
            ("As,sup,a", CapBars.TopA, "ARMADURA_SUPERIOR_A", "Barras de cima em a", 1, "22.7.4.1.1"),
            ("As,sup,b", CapBars.TopB, "ARMADURA_SUPERIOR_B", "Barras de cima em b", 1, "22.7.4.1.1"),
            ("As,susp", CapBars.Suspension, "ARMADURA_SUSPENSAO", "Estribos de suspensão", 2, "22.7.4.1.3"),
            ("As,estribos", CapBars.Hoops, "ARMADURA_FENDILHAMENTO", "Estribos horizontais do bloco", 2, "22.7.3"),
        })
        {
            if (result.Checks.FirstOrDefault(c => c.Trail.Symbols.Any(s => s.Name == symbol && s.Value > 1e-6)) is not { } source)
                continue;
            var need = source.Trail.Symbols.First(s => s.Name == symbol).Value / 1e4;
            var have = bars.Where(b => CapBars.Is(b, position)).Sum(b => legs * b.Count * Math.PI * b.Diameter * b.Diameter / 4);
            // Sem os horizontais gravados, a nota BLOCO_UMA_ESTACA já deixa a pendência.
            if (have <= 0 && position == CapBars.Hoops)
                continue;
            var u = have > 0 ? need / have : double.PositiveInfinity;
            yield return new MemberCheck(id, title, Norm with { Item = item }, source.Combination, 0, u,
                Step(id, $"Posição \"{position}\" gravada contra a necessária", "As,nec ≤ As,adot", u,
                    Sym("As,nec", need * 1e4, "cm²", "pedida pelo cálculo do bloco"),
                    Sym("As,adot", have * 1e4, "cm²", legs == 2 ? "estribos gravados, dois ramos cada" : "barras gravadas na posição")));
        }
    }
}

/// <summary>Nomes das posições de armadura do bloco além de "a", "b" e "tirante" (<see cref="FoundationBars.Position"/>).</summary>
public static class CapBars
{
    public const string TopA = "superior a";
    public const string TopB = "superior b";

    /// <summary>Estribos verticais fechados entre as estacas; a quantidade é a do bloco todo.</summary>
    public const string Suspension = "suspensão";

    /// <summary>Estribos horizontais fechados do bloco de uma estaca, contra o fendilhamento; a quantidade é a da altura do bloco.</summary>
    public const string Hoops = "estribo horizontal";

    /// <summary>Tirantes nos lados do polígono de três estacas ou mais; a quantidade é a do bloco todo, dividida pelos lados.</summary>
    public const string Sides = "lado";

    /// <summary>Folga livre entre barras paralelas (NBR 6118:2023, 18.3.2.2), m.</summary>
    internal static double Gap(double phi, double aggregate) => Math.Max(Math.Max(0.02, phi), 1.2 * aggregate);

    /// <summary>Barras que cabem numa camada da faixa.</summary>
    internal static int Fit(double width, double phi, double aggregate) => Math.Max(1, (int)Math.Floor((width + Gap(phi, aggregate)) / (phi + Gap(phi, aggregate)) + 1e-9));

    /// <summary>Lados vizinhos se cruzam sobre a estaca, um por cima do outro: dois níveis com lados pares, três com ímpares.</summary>
    internal static int SideLevels(int sides) => sides % 2 == 0 ? 2 : 3;

    internal static int SideLevel(int side, int sides) => sides % 2 == 1 && side == sides - 1 ? 2 : side % 2;

    /// <summary>Altura das barras de um lado: φ, ou 2φ mais a folga quando não cabem numa camada da faixa de 1,2 vez a estaca.</summary>
    internal static double SideStack(FoundationBars bar, int sides, double pile, double aggregate) =>
        Math.Ceiling((double)bar.Count / sides) > Fit(1.2 * pile, bar.Diameter, aggregate) ? 2 * bar.Diameter + Gap(bar.Diameter, aggregate) : bar.Diameter;

    /// <summary>
    /// Quanto a As de cada lado cresce porque o lado de cima fica mais alto que a armadura a 1 cm do cobrimento da altura útil do bloco (T = H/d).
    /// </summary>
    public static double SideFactor(FoundationBars bar, int sides, double height, double cover, double pile, double wrap, double aggregate)
    {
        var d = height - cover - 0.01;
        var real = height - cover - wrap - (SideLevels(sides) - 0.5) * SideStack(bar, sides, pile, aggregate);
        return real > 0 ? Math.Max(1, d / real) : double.PositiveInfinity;
    }

    public static bool Is(FoundationBars bar, string position) => bar.Position.Trim().Equals(position, StringComparison.OrdinalIgnoreCase);
}
