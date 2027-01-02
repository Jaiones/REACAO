using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Foundations;

public static partial class FoundationDesigner
{
    /// <summary>
    /// Verifica uma fundação gravada no modelo (formato 24, ADR 0248) com os quatro tipos: sapata isolada e bloco pelas
    /// fachadas acima; sapata de divisa e associada pelo equilíbrio de <see cref="AssociatedFootings"/>, com a largura
    /// adotada contra a necessária (divisa) e a tensão no solo com a resultante fora do centro (associada).
    /// </summary>
    /// <param name="loadsAt">Esforços no topo de cada pilar, por nó, já nos eixos a e b da fundação. Na sapata isolada fora do
    /// centro do pilar, os momentos são os do centro da sapata, onde o cálculo põe o apoio (AnalysisModel).</param>
    /// <param name="nodeXY">Posição em planta (X, Y) de cada nó, m; usada na divisa e na associada.</param>
    /// <param name="criteria">Critério do concreto do modelo, pela classe de agressividade do cobrimento; nulo = CAA II.</param>
    /// <param name="concreteColumn">Falso quando o pilar que chega é de aço ou de outro material sem armadura (sem a pendência do cobrimento do pilar).</param>
    /// <param name="columnCover">Cobrimento nominal gravado no pilar que chega (m), pelo critério da barra; nulo = o do <paramref name="criteria"/>.</param>
    /// <param name="seismic">Verdadeiro quando o modelo tem sismo: a face de cima da sapata não conta com o concreto simples (24.2).</param>
    /// <param name="pedestal">Pilarete sob pilar de aço (<see cref="Foundation.Pedestal"/>): os esforços do nó (topo do
    /// pilarete) descem até a fundação com H·hp e o peso dele, e entra a verificação da armadura do pilarete.</param>
    public static MemberCheckResult Check(Foundation f, Func<int, IReadOnlyList<FoundationLoad>> loadsAt, Func<int, (double X, double Y)> nodeXY,
        ConcreteCriteria? criteria = null, bool concreteColumn = true, double? columnCover = null, bool seismic = false,
        (double Height, bool PlateBuried) pedestal = default)
    {
        ArgumentNullException.ThrowIfNull(f);
        // Cálice: o nó fica no topo do colarinho, e a fundação recebe os esforços pelo contorno de fora dele.
        var (own, atCollar) = (f, loadsAt);
        if (f.Socket is not null && f.Columns.Count == 1)
            f = f with { Columns = [f.Outline(f.Columns[0])], Socket = null };
        if (pedestal.Height > 0 && f.Columns.Count == 1)
        {
            var (top, c) = (loadsAt, f.Columns[0]);
            loadsAt = n => n == c.Node ? [.. top(n).Select(l => BelowPedestal(l, c.Ap, c.Bp, pedestal.Height))] : top(n);
        }

        // Pilarete fora do centro da sapata: o peso dele dá momento nela, e o momento na base dele é o do eixo do pilar.
        var (centered, (oa, ob)) = (loadsAt, f.Kind == FoundationKind.Footing ? OffsetAxes(f) : (0, 0));
        if (pedestal.Height > 0 && (oa != 0 || ob != 0))
            loadsAt = n => [.. centered(n).Select(l => l with { Ma = l.Ma - oa * l.PedestalWeight, Mb = l.Mb - ob * l.PedestalWeight })];

        var result = CheckRecord(f, loadsAt, nodeXY, seismic, criteria ?? ConcreteCriteria.Default);
        if (f.Kind != FoundationKind.PileCap)
            result = WithTop(f, result, seismic);
        if (f.Columns.Count > 0)
            result = WithPile(f, WithCapShape(f, result), loadsAt(f.Columns[0].Node), criteria ?? ConcreteCriteria.Default);
        if (result.Checks.Count > 0)
            result = result with { Checks = [.. result.Checks, CoverCheck(f.Cover, criteria ?? ConcreteCriteria.Default)] };
        // Sapata isolada com lado abaixo de 60 cm em planta (NBR 6122:2019, 7.7.1).
        if (result.Checks.Count > 0 && f.Kind == FoundationKind.Footing)
        {
            var side = Math.Min(f.A, f.B);
            var u = side > 0 ? MinimumSide / side : double.PositiveInfinity;
            result = result with { Checks = [.. result.Checks, new MemberCheck("DIMENSAO_MINIMA", "Dimensão mínima em planta", Geotechnical with { Item = "7.7.1" }, "", 0, u,
                Step("DIMENSAO_MINIMA", "Menor lado da sapata em planta", "min(a, b) ≥ 60 cm", u,
                    Sym("a", f.A, "m", "lado na direção a"), Sym("b", f.B, "m", "lado na direção b"), Sym("mín", MinimumSide, "m", "menor lado permitido")))] };
        }
        // Na divisa, a profundidade de apoio pede pelo menos 1,5 m, salvo rocha ou obra de sapatas pequenas (7.7.2).
        if (result.Checks.Count > 0 && f.Kind == FoundationKind.EdgeFooting && f.FillHeight is { } fill && fill + f.H < 1.5 - 1e-9)
            result = result with { Notes = [.. result.Notes, new(CriteriaIssueKind.Note, "PROFUNDIDADE_DIVISA",
                $"Sapata de divisa apoiada a {fill + f.H:0.##} m abaixo do topo do aterro (altura da sapata mais o aterro): nas divisas a profundidade de apoio pede pelo menos 1,5 m, salvo sobre rocha ou em obra com sapatas, na maioria, menores que 1,0 m.",
                Geotechnical with { Item = "7.7.2" })] };
        // O pilar enterrado no aterro pede 45 mm de cobrimento nesse trecho (nota da Tabela 7.2); a barra do pilar é
        // detalhada com o cobrimento do critério, então fica como pendência visível.
        if (concreteColumn && f.FillHeight is > 0 && result.Checks.Count > 0 && (columnCover ?? (criteria ?? ConcreteCriteria.Default).NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn)) < 0.045 - 1e-9)
            result = result with { Notes = [.. result.Notes, new(CriteriaIssueKind.Note, "COBRIMENTO_PILAR_SOLO",
                $"Pilar em contato com o aterro ({f.FillHeight.Value * 100:0} cm acima da fundação): nesse trecho a armadura do pilar pede cobrimento nominal de pelo menos 4,5 cm. Confira o cobrimento do pilar ou aumente a seção no trecho enterrado.",
                Norm with { Item = "7.4.7.2 e Tabela 7.2" })] };
        if (result.Checks.Count > 0)
            result = result with { Notes = [.. result.Notes, .. f.Columns.Where(c => c.Equal is not null).Select(c => new CriteriaIssue(CriteriaIssueKind.Note, "PILAR_COMPOSTO", string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                $"Pilar em L, T ou U no nó {c.Node}: bielas e tirantes com o retângulo de {Square(c, f.Kind).Ap * 100:0} × {Square(c, f.Kind).Bp * 100:0} cm, que dá o mesmo momento na fundação, e não com o de {c.Ap * 100:0} × {c.Bp * 100:0} cm em volta dele.{EdgeGap(c)}"), Norm with { Item = "22.6.2.2" }))] };
        // Sem altura de aterro (nula, não zero) o peso sobre a sapata é só o dela: a tensão no solo sai menor e o
        // arrancamento maior do que com o aterro que quase sempre existe. Pendência visível em vez de silêncio.
        if (f.FillHeight is null && result.Checks.Count > 0)
            result = result with { Notes = [.. result.Notes, new(CriteriaIssueKind.Note, "ATERRO_NAO_INFORMADO",
                "Altura do aterro sobre a fundação não informada: o solo e o arrancamento foram verificados só com o peso do concreto. Informe a altura (0 se não houver aterro).")] };
        if (result.Checks.Count > 0 && f.Columns.Count > 0 && WindIncrease(loadsAt(f.Columns[0].Node)) is { } wind)
            result = result with { Notes = [.. result.Notes, wind] };
        if (own.Socket is not null)
            result = WithSocket(own, result, atCollar(own.Columns[0].Node));
        else if (f.Columns.Count > 0)
            result = WithPedestal(f, result, pedestal, centered(f.Columns[0].Node));
        return WithBars(f, f.Columns.Count > 0 ? WithSliding(result, OnBase(f, loadsAt)) : result, criteria ?? ConcreteCriteria.Default);

        // Na divisa, a face do L, T ou U não fica a meio lado do nó: a folga real, para conferir com a linha da divisa.
        string EdgeGap(FoundationColumn c) => f.Kind != FoundationKind.EdgeFooting ? "" : string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
            $" A borda da sapata na divisa fica a {Math.Max(AlongLever(f).Rim - OuterReach(f, c), 0) * 100:0} cm da face dele.");
    }

    /// <summary>N, Ha e Hb na base: na associada, a soma dos dois pilares na mesma combinação; nas outras, os do pilar.</summary>
    private static IReadOnlyList<FoundationLoad> OnBase(Foundation f, Func<int, IReadOnlyList<FoundationLoad>> loadsAt)
    {
        var loads = loadsAt(f.Columns[0].Node);
        if (f.Kind != FoundationKind.CombinedFooting)
            return loads;
        var second = loadsAt(f.Columns[1].Node);
        return [.. loads.Select(l => second.FirstOrDefault(x => x.Ultimate == l.Ultimate && x.Combination == l.Combination) is { } o
            ? l with { N = l.N + o.N, Ha = l.Ha + o.Ha, Hb = l.Hb + o.Hb } : l)];
    }

    /// <summary>
    /// Nota do acréscimo da tensão ou da carga admissível com o vento principal (NBR 6122:2019, 6.3.2): o fator de
    /// segurança global não pode ficar abaixo de 1,6, e acima de 15 % só nas obras que o item lista. Nulo sem acréscimo.
    /// </summary>
    internal static CriteriaIssue? WindIncrease(IEnumerable<FoundationLoad> loads)
    {
        var factor = loads.Where(l => !l.Ultimate).Select(l => l.SoilFactor).DefaultIfEmpty(1).Max();
        if (!(factor > 1 + 1e-9))
            return null;
        var percent = (factor - 1) * 100;
        var text = string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
            $"Tensão ou carga admissível com {percent:0.#} % a mais nas combinações de serviço com o vento como ação variável principal; nas demais, sem acréscimo. Use só se o fator de segurança global da tensão ou da carga admissível não ficar abaixo de 1,6.");
        if (percent > 15 + 1e-9)
            text += " Acima de 15 %, só em galpões industriais, torres de linhas de transmissão, reservatórios elevados, silos graneleiros, torres eólicas, torres de telecomunicações e tanques de produtos químicos.";
        return new CriteriaIssue(CriteriaIssueKind.Note, "SOLO_VENTO", text,
            new NormReference("ABNT NBR 6122", "2019", "6.3.2"));
    }

    /// <summary>
    /// Cobrimento gravado contra o mínimo dos elementos em contato com o solo (Tabela 7.2, que já soma Δc): sem isso, uma
    /// sapata com 2,5 cm de cobrimento passava calada. A redução de 5 mm por classe acima da mínima não é aplicada (a favor da segurança).
    /// </summary>
    private static MemberCheck CoverCheck(double cover, ConcreteCriteria criteria)
    {
        var need = Nbr6118.NominalCover(ConcreteKind.Reinforced, CoverElement.SoilContact, criteria.Exposure, criteria.RigorousControl);
        var u = need / cover;
        return new MemberCheck("COBRIMENTO", "Cobrimento em contato com o solo", Norm with { Item = "7.4.7.2 e Tabela 7.2" }, "", 0, u,
            Step("COBRIMENTO", "Cobrimento nominal da fundação", "c,nom,mín ≤ c", u,
                Sym("c,nom,mín", need * 100, "cm", $"elementos em contato com o solo, CAA {(int)criteria.Exposure + 1}"),
                Sym("c", cover * 100, "cm", "cobrimento gravado na fundação")));
    }

    /// <summary>
    /// Malha gravada contra os tirantes do modelo de bielas: sem isso, a fundação com menos aço que o cálculo pede saía
    /// "atende". Sapata: "a" e "b" contra As,a e As,b. Bloco em arranjo qualquer: "a" (ou "tirante") e "b" contra as trações
    /// totais As,x e As,y. Bloco de Blévot (polígono regular): a As de cada tirante contra a malha de cada fila de estacas,
    /// só com as estacas em grade (2 em linha, 4 em quadrado); nos outros, com barras gravadas, a fundação fica "não
    /// verificada" (os tirantes não seguem a e b), a não ser com os tirantes na posição "lado", conferidos lado a lado.
    /// </summary>
    private static MemberCheckResult WithBars(Foundation f, MemberCheckResult result, ConcreteCriteria criteria)
    {
        if (f.Bars is not { Count: > 0 } bars || result.Checks.Count == 0)
            return result;
        // Na sapata, as de cima são conferidas por WithTop.
        if (f.Kind == FoundationKind.PileCap)
            result = result with
            {
                Checks = [.. result.Checks, .. ExtraCapBars(bars, result)],
                Notes = bars.Any(b => CapBars.Is(b, CapBars.Hoops) && b.Count > 0) ? [.. result.Notes.Where(n => n.Id != "BLOCO_UMA_ESTACA")] : result.Notes,
            };
        double Have(string position) => bars.Where(b => b.Position.Trim().Equals(position, StringComparison.OrdinalIgnoreCase)
            || (position == "a" && b.Position.Trim().Equals("tirante", StringComparison.OrdinalIgnoreCase)))
            .Sum(b => b.Count * Math.PI * b.Diameter * b.Diameter / 4);
        double Symbol(MemberCheck c, string name) =>
            (c.Trail.Symbols.FirstOrDefault(s => s.Name == name)?.Value is { } v && double.IsFinite(v) ? v : 0) / 1e4;
        if (f.Kind == FoundationKind.PileCap && bars.FirstOrDefault(b => CapBars.Is(b, CapBars.Sides)) is { } side)
        {
            var sides = f.Piles?.Count ?? 0;
            if (sides < 3 || result.Checks.FirstOrDefault(c => c.Id == "BIELA_PILAR" && c.Trail.Symbols.Any(s => s.Name == "As")) is not { } ring)
                return result with { Notes = [.. result.Notes, new(CriteriaIssueKind.Error, "MALHA_NAO_VERIFICADA",
                    "Barras na posição \"lado\" pedem três estacas ou mais em polígono regular: as gravadas não foram conferidas contra os tirantes.", Norm with { Item = "22.7.4" })] };
            var wrap = bars.FirstOrDefault(b => CapBars.Is(b, CapBars.Suspension))?.Diameter ?? 0;
            var factor = CapBars.SideFactor(side, sides, f.H, f.Cover, f.PileDiameter ?? 0.3, wrap, criteria.Aggregate);
            var needed = Symbol(ring, "As") * factor;
            var adopted = side.Count / sides * Math.PI * side.Diameter * side.Diameter / 4;
            var checks = new List<MemberCheck> { Saved("Tirantes gravados nos lados do bloco", "22.7.4.1.1", needed, adopted, "tirante de cada lado, na altura útil do lado que fica por cima", "barras gravadas em cada lado") };
            // Σcos² = n/2: em cada direção os n tirantes somam n·As/2, e a malha leva 20 %.
            foreach (var position in new[] { "a", "b" })
                if (Have(position) is > 0 and var mesh)
                    checks.Add(Saved($"Malha de distribuição em {position}", "22.7.4.1.2", 0.2 * needed * sides / 2, mesh, "20 % dos tirantes na direção", "barras gravadas na direção"));
            return result with { Checks = [.. result.Checks, .. checks, TieAnchorage(f, ring, side.Diameter, needed / adopted, SideRoom(f), "em cada lado")] };

            MemberCheck Saved(string title, string item, double need, double have, string needText, string haveText)
            {
                var u = have > 0 ? need / have : double.PositiveInfinity;
                return new("ARMADURA_ADOTADA", title, Norm with { Item = item }, ring.Combination, 0, u, Step("ARMADURA_ADOTADA", title, "As,nec ≤ As,adot", u,
                    Sym("As,nec", need * 1e4, "cm²", needText), Sym("As,adot", have * 1e4, "cm²", haveText)));
            }
        }

        (double NeedA, double NeedB, MemberCheck Tie)? need = null;
        if (result.Checks.FirstOrDefault(c => c.Trail.Symbols.Any(s => s.Name == "As,a")) is { } footing)
            need = (Symbol(footing, "As,a"), Symbol(footing, "As,b"), footing);
        else if (result.Checks.FirstOrDefault(c => c.Trail.Symbols.Any(s => s.Name == "As,x")) is { } general)
            need = (Symbol(general, "As,x"), Symbol(general, "As,y"), general);
        else if (f.Kind == FoundationKind.PileCap && result.Checks.FirstOrDefault(c => c.Id == "BIELA_PILAR") is { } blevot && f.Piles is { } piles)
        {
            // Estacas em grade: filas em a = posições distintas em b, e vice-versa; cada fila leva um tirante de As.
            var (rowsA, rowsB) = (piles.Select(p => Math.Round(p.Y, 3)).Distinct().Count(), piles.Select(p => Math.Round(p.X, 3)).Distinct().Count());
            if (rowsA * rowsB != piles.Count || piles.Count > 4)
                // Só as de cima e a suspensão gravadas: os tirantes ficam como no bloco sem barras, com a As na trilha.
                return bars.All(b => CapBars.Is(b, CapBars.TopA) || CapBars.Is(b, CapBars.TopB) || CapBars.Is(b, CapBars.Suspension)) ? result : result with { Notes = [.. result.Notes, new(CriteriaIssueKind.Error, "MALHA_NAO_VERIFICADA",
                    "Bloco com barras gravadas e tirantes fora das direções a e b: a malha gravada não foi conferida contra os tirantes. Grave os tirantes na posição \"lado\".", Norm with { Item = "22.7.4" })] };
            var tie = Symbol(blevot, "As");
            // Em linha só há tirante na direção da linha.
            need = (rowsB > 1 ? tie * rowsA : 0, rowsA > 1 ? tie * rowsB : 0, blevot);
        }

        if (need is not { } n)
            return result;
        var (ua, ub) = (Ratio(n.NeedA, Have("a")), Ratio(n.NeedB, Have("b")));
        if (ua is null && ub is null)
            return result;
        var u = Math.Max(ua ?? 0, ub ?? 0);
        var a = (ua ?? 0) >= (ub ?? 0);
        var check = new MemberCheck("ARMADURA_ADOTADA", "Malha gravada", Norm with { Item = f.Kind == FoundationKind.PileCap ? "22.7.4.1.1" : "22.6.4.1.1" }, n.Tie.Combination, 0, u,
            Step("ARMADURA_ADOTADA", $"Malha gravada contra os tirantes em {(a ? "a" : "b")}", "As,nec ≤ As,adot", u,
                Sym("As,nec", (a ? n.NeedA : n.NeedB) * 1e4, "cm²", "tirantes do modelo de bielas na direção"),
                Sym("As,adot", Have(a ? "a" : "b") * 1e4, "cm²", "barras gravadas na direção")));
        // O tirante do bloco ancora a partir da face de dentro da estaca; na sapata, a tração chega a zero na borda.
        IEnumerable<MemberCheck> anchored = f.Kind != FoundationKind.PileCap ? [] : new[] { (Ratio: ua, Position: "a"), (Ratio: ub, Position: "b") }.Where(x => x.Ratio is > 0).Select(x =>
            TieAnchorage(f, n.Tie, bars.Where(b => CapBars.Is(b, x.Position) || (x.Position == "a" && CapBars.Is(b, "tirante"))).Max(b => b.Diameter), x.Ratio!.Value, RowRoom(f, x.Position == "a"), $"em {x.Position}"));
        return result with { Checks = [.. result.Checks, check, .. anchored] };

        // Direção sem barra gravada fica de fora (escolha automática).
        static double? Ratio(double need, double have) => have > 0 ? need / have : null;
    }

    // A 45° até a armadura, sem sair do bloco nem invadir o alargamento da estaca vizinha; zero com o critério desligado.
    private static double StrutSpread(Foundation f, ConcreteCriteria criteria)
    {
        if (!criteria.PileStrutSpread)
            return 0;
        var (piles, radius) = (f.Piles!, f.PileDiameter!.Value / 2);
        var edge = piles.Min(p => Math.Min(f.A / 2 - Math.Abs(p.X), f.B / 2 - Math.Abs(p.Y))) - radius;
        var gap = piles.SelectMany((p, i) => piles.Skip(i + 1).Select(q => Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y)))).DefaultIfEmpty(double.PositiveInfinity).Min() / 2 - radius;
        return Math.Max(Math.Min(f.Cover + 0.01, Math.Min(edge, gap)), 1e-6);
    }

    // Deslocamento do centro em relação ao primeiro pilar, nos eixos a e b.
    private static (double A, double B) OffsetAxes(Foundation f)
    {
        var (cos, sin) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
        return (f.OffsetX * cos + f.OffsetY * sin, -f.OffsetX * sin + f.OffsetY * cos);
    }

    private static MemberCheckResult CheckRecord(Foundation f, Func<int, IReadOnlyList<FoundationLoad>> loadsAt, Func<int, (double X, double Y)> nodeXY, bool seismic, ConcreteCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(f);
        var column = f.Columns.Count > 0 ? f.Columns[0] : null;
        var node = column?.Node ?? 0;
        if (f.Validate() is { Count: > 0 } errors || column is null)
            return new(node, null, [], [new(CriteriaIssueKind.Error, "DADOS_INVALIDOS", string.Join(" ", f.Validate()))]);
        var fck = f.Fck / 1000;
        var (cos, sin) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
        var (oa, ob) = OffsetAxes(f);
        var loads = loadsAt(node);
        var real = column;
        column = Square(column, f.Kind);
        switch (f.Kind)
        {
            case FoundationKind.Footing:
                if (!Covers(f, real, -oa, -ob))
                    return new(node, null, [], [new(CriteriaIssueKind.Error, "SAPATA_DESLOCADA", "O pilar sai da sapata isolada: diminua o deslocamento do centro ou aumente a sapata.")]);
                var footing = Footing(node, new FootingData(f.A, f.B, f.H, column.Ap, column.Bp, f.Cover, fck, f.SoilPressure!.Value) { Weight = WeightOf(f) + Pedestal(loads), SoilFriction = f.SoilFriction, PlainConcreteAllowed = !seismic, Sloped = f.IsSloped, ColumnA = -oa, ColumnB = -ob, Flanges = real.Flanges,
                    Faces = real.Equal is null ? (real.Ap, real.Bp) : (column.Ap, column.Bp), Ramp = (f.EdgeHeight ?? f.H, real.Ap + 2 * (f.TopMargin ?? DefaultTopMargin), real.Bp + 2 * (f.TopMargin ?? DefaultTopMargin)) }, loads);
                if (Math.Abs(oa) + Math.Abs(ob) <= 1e-6 || loads.Count == 0)
                    return footing;
                // O que o pilar recebe: o momento no eixo dele é o do centro da sapata mais N·e.
                var worst = loads.Where(l => l.Ultimate).DefaultIfEmpty(loads[0]).MaxBy(l => Math.Abs(l.N))!;
                return footing with { Notes = [.. footing.Notes, new(CriteriaIssueKind.Note, "SAPATA_EXCENTRICA", string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                    $"Sapata fora do centro do pilar ({Math.Abs(oa) * 100:0.#} cm em a e {Math.Abs(ob) * 100:0.#} cm em b), com o apoio no centro da sapata: N·e chega a {Math.Abs(worst.N) * Math.Sqrt(oa * oa + ob * ob):0.#} kN·m em {worst.Combination}. Com o apoio rotulado, esse momento vai todo para o pilar, e a base do pilar precisa ser armada para ele; com o apoio engastado, fica com o solo."))] };

            case FoundationKind.PileCap:
                // Estacas a partir do centro do pilar (o centro do bloco fica a (oa, ob) dele).
                var piles = f.Piles!.Select(p => (X: p.X + oa, Y: p.Y + ob)).ToArray();
                // Quatro estacas com os lados em a e b sob pilar retangular: bielas a ap/4 e bp/4 (PileCapGeneral), e não pelo menor lado nas duas direções. Com barras gravadas nos lados, o anel de Blévot, que as confere.
                // shortcut: nos outros polígonos o pilar retangular segue pelo menor lado; os tirantes em anel não fecham o equilíbrio com dois braços.
                var square = piles.Length == 4 && f.Bars?.Any(b => CapBars.Is(b, CapBars.Sides)) != true && Math.Abs(column.Ap - column.Bp) > 1e-6 && piles.Select(p => Math.Round(Math.Abs(p.X), 3)).Concat(piles.Select(p => Math.Round(Math.Abs(p.Y), 3))).Distinct().Count() == 1;
                return !square && Regular(piles) is { } polygon
                    ? PileCapCheck(node, new PileCapData(piles.Length, polygon.Radius, polygon.Start, f.H, column.Ap, column.Bp, f.PileDiameter!.Value,
                        f.PileCapacity!.Value, f.Cover, fck) { Weight = WeightOf(f) + Pedestal(loads), StrutSpread = StrutSpread(f, criteria), Settings = criteria.PileCap }, loads)
                    : PileCapAnyLayout(node, f, piles, column, fck, loads, criteria);
        }

        // Divisa e associada: direção u do primeiro pilar para o outro (viga alavanca ou segundo pilar).
        var other = f.Kind == FoundationKind.EdgeFooting ? f.LeverNode!.Value : f.Columns[1].Node;
        var (p1, p2) = (nodeXY(node), nodeXY(other));
        var span = Math.Sqrt((p2.X - p1.X) * (p2.X - p1.X) + (p2.Y - p1.Y) * (p2.Y - p1.Y));
        if (!(span > 0))
            return new(node, null, [], [new(CriteriaIssueKind.Error, "DADOS_INVALIDOS", "Os dois pilares estão no mesmo ponto.")]);
        var (ux, uy) = ((p2.X - p1.X) / span, (p2.Y - p1.Y) / span);
        var alongA = Math.Abs(ux * cos + uy * sin) >= Math.Abs(-ux * sin + uy * cos);
        var (length, width) = alongA ? (f.A, f.B) : (f.B, f.A);
        var e = Math.Abs(f.OffsetX * ux + f.OffsetY * uy);
        var side = alongA ? column.Ap : column.Bp;
        // No L, T ou U o nó fica a menos de meio lado da borda: o apoio na viga alavanca, menor, não passa dela (a favor da segurança).
        if (f.Kind == FoundationKind.EdgeFooting && real.Equal is not null)
            side = Math.Min(side, 2 * (length / 2 - e));
        // Pilares nos eixos a e b a partir do centro da sapata: a distância transversal também dá momento.
        var (p1a, p1b) = (-oa, -ob);
        var (p2a, p2b) = (p1a + (p2.X - p1.X) * cos + (p2.Y - p1.Y) * sin, p1b - (p2.X - p1.X) * sin + (p2.Y - p1.Y) * cos);
        if (real.Equal is not null && !Covers(f, real, p1a, p1b) || f.Kind == FoundationKind.CombinedFooting && f.Columns[1].Equal is not null && !Covers(f, f.Columns[1], p2a, p2b))
            return new(node, null, [], [new(CriteriaIssueKind.Error, "SAPATA_DESLOCADA", "O contorno do pilar em L, T ou U sai da sapata: aumente a folga da divisa ou os lados da sapata.")]);
        var soil = f.SoilPressure!.Value;
        // O trecho da viga alavanca fora da sapata apoia metade do peso nela.
        var weight = WeightOf(f) + Pedestal(loads) + (f.LeverBeam is { } lever ? ConcreteUnitWeight * lever.Width * lever.Height * Math.Max(span - length, 0) / 2 : 0);
        // Na divisa o peso segura o pilar pela viga alavanca, com o braço menor: −R1d = (|Nd|·ℓ + |M|)/(ℓ − e), não |Nd|.
        double Pull(FoundationLoad l) => e < span ? (-l.N * span + Math.Abs(l.AtBase(f.H) is var (ma, mb) ? (alongA ? ma : mb) : 0)) / (span - e) : double.PositiveInfinity;
        MemberCheck? Lifted() => f.Kind == FoundationKind.EdgeFooting
            ? Uplift([.. loads.Select(l => l.N < 0 ? l with { N = -Pull(l) } : l)], weight, "a sapata de divisa, com a reação da viga alavanca", "−(|Nd|·ℓ + |M|)/(ℓ − e), com Nd a tração do pilar")
            : Uplift(loads, weight, "a sapata");
        // A associada fica com todas: o pilar 1 tracionado com o 2 comprimido é o caso de maior excentricidade.
        var combined = f.Kind == FoundationKind.CombinedFooting;
        var service = loads.Where(l => !l.Ultimate && (combined || l.N > 0)).ToList();
        if (service.Count == 0)
            return new(node, null, Lifted() is { } up ? [up] : [],
                [new(loads.Any(l => !l.Ultimate) ? CriteriaIssueKind.Note : CriteriaIssueKind.Error, "SEM_SERVICO", "Sem combinação de serviço com compressão: o solo não foi verificado.")]);

        // Força centrada que dá em toda a base a maior pressão com o momento transversal, como na sapata isolada; nula se a sapata tomba.
        double? Equivalent(double n, double mAcross) =>
            n + 0.9 * weight > 0 && SpreadFooting.SoilPressureUniaxial(n + 0.9 * weight, mAcross, width, length) is { } q ? Math.Max(n, q.Max * length * width - 0.9 * weight) : null;
        var concrete = new ConcreteDesignParameters(fck);
        var d = combined ? CombinedDepth(f, width, criteria.Aggregate) : f.H - f.Cover - 0.01;
        if (f.Kind == FoundationKind.EdgeFooting)
        {
            // A borda da sapata fica na divisa: folga = a/2 − ap/2 − e na direção da viga.
            var gap = length / 2 - side / 2 - e;
            var across = alongA ? column.Bp : column.Ap;
            // Momento do pilar no plano da viga (vai para a viga alavanca) e no plano transversal (fica na sapata).
            (double Along, double Across) Moments(FoundationLoad l) => l.AtBase(f.H) is var (ma, mb) ? (alongA ? (ma, mb) : (mb, ma)) : default;
            var edgeChecks = new List<MemberCheck>();
            if (Lifted() is { } up)
                edgeChecks.Add(up);
            // Serviço: R1 = (N1·ℓ + |M|)/(ℓ − e) com o momento do pilar no plano da viga (a favor da segurança no sinal),
            // mais o peso da sapata e do aterro e o momento transversal, com descolamento quando sai do núcleo.
            edgeChecks.Add(Worst(service.Select(l =>
            {
                EdgeFootingResult? r = null;
                try { r = AssociatedFootings.Edge(l.N, span, length, side, Math.Max(gap, 0), soil); }
                catch (ArgumentException) { }
                var (mAlong, mAcross) = Moments(l);
                var r1 = r is null ? double.NaN : (l.N * span + Math.Abs(mAlong)) / (span - r.Eccentricity);
                mAcross += r1 * (alongA ? p1b : p1a);
                // Com descolamento (e⊥ > b/6) o diagrama é triangular: a soma N/A + 6M/(a·b²) ficaria abaixo da tensão real.
                var sigma = r is null ? double.NaN : SpreadFooting.SoilPressureUniaxial(r1 + weight, mAcross, width, length)?.Max ?? double.PositiveInfinity;
                var (limit, text) = l.Allowable(soil);
                var u = r is null ? double.PositiveInfinity : sigma / limit;
                return new MemberCheck("SOLO", "Tensão no solo da sapata de divisa", Norm with { Item = "22.6" }, l.Combination, 0, u,
                    Step("SOLO", "Tensão máxima com a reação da viga alavanca, o peso e o momento transversal", "σmáx ≤ σadm", u,
                        Sym("N1", l.N, "kN", "força normal de serviço do pilar de divisa"), Sym("ℓ", span, "m", "vão da viga alavanca"),
                        Sym("e", r?.Eccentricity ?? double.NaN, "m", "do eixo do pilar ao centro da sapata"),
                        Sym("M", mAlong, "kN·m", "momento do pilar no plano da viga"),
                        Sym("R1", r1, "kN", "reação do solo, (N1·ℓ + |M|)/(ℓ − e)"), Sym("ΔN", r1 - l.N, "kN", "alívio no pilar interno"),
                        Sym("W", weight, "kN", "peso da sapata e do aterro"), Sym("M⊥", mAcross, "kN·m", "momento transversal, na sapata"),
                        Sym("σmáx", sigma, "kPa", "maior tensão"), Sym("σadm", limit, "kPa", text),
                        Sym("bnec", r?.Width ?? double.NaN, "m", "largura necessária só com N1"), Sym("b", width, "m", "largura adotada")));
            })));
            if (Contact(service.Select(l =>
                {
                    EdgeFootingResult? r = null;
                    try { r = AssociatedFootings.Edge(l.N, span, length, side, Math.Max(gap, 0), soil); }
                    catch (ArgumentException) { }
                    if (r is null)
                        return (l.Combination, 0);
                    var (mAlong, mAcross) = Moments(l);
                    var r1 = (l.N * span + Math.Abs(mAlong)) / (span - r.Eccentricity);
                    return (l.Combination, SpreadFooting.SoilPressureUniaxial(r1 + weight, mAcross + r1 * (alongA ? p1b : p1a), width, length)?.ContactLength / width ?? 0);
                })) is { } edgeContact)
                edgeChecks.Add(edgeContact);

            // ELU: R1d como no serviço; a sapata são dois balanços a partir da viga (tirante transversal pelas bielas,
            // 22.6.3, com a largura do pilar no lugar da viga) e a compressão junto ao pilar em três faces (22.6.2.2).
            // A viga alavanca leva os esforços de AssociatedFootings.LeverForces; sem a seção gravada, fica como pendência.
            var edgeUltimate = loads.Where(l => l.Ultimate).Select(OnStruts).Where(l => l.N > 0).ToList();
            var pulledUltimate = loads.Where(l => l.Ultimate && l.N < 0).ToList();
            var edgeNotes = new List<CriteriaIssue>();
            if (edgeUltimate.Count == 0)
                edgeNotes.Add(new(loads.Any(l => l.Ultimate) && pulledUltimate.Count == 0 ? CriteriaIssueKind.Note : CriteriaIssueKind.Error, "SEM_ELU", "Sem combinação última com compressão: a sapata e a viga alavanca não foram verificadas."));
            else
            {
                var e1 = length / 2 - Math.Max(gap, 0) - side / 2;
                LeverLoad? Lever(FoundationLoad l)
                {
                    // Pilar tracionado: o peso faz o papel do solo, para baixo, com os mesmos esforços e a tração embaixo.
                    try { return AssociatedFootings.LeverForces(Math.Abs(l.N), Math.Abs(Moments(l).Along), span, length, side, Math.Max(gap, 0)) is var v ? new(l.Combination, v.EdgeShear, v.SpanShear, v.Moment, v.X, Math.Max(gap, 0) + side / 2 + span) : null; }
                    catch (ArgumentException) { return null; }
                }

                edgeChecks.Add(Enveloped(edgeUltimate.Select(l =>
                {
                    var (mAlong, mAcross) = Moments(l);
                    var r1d = e1 < span ? (l.N * span + Math.Abs(mAlong)) / (span - e1) : double.NaN;
                    var r1eq = e1 < span ? Equivalent(r1d, mAcross + r1d * (alongA ? p1b : p1a)) : null;
                    var tie = width > across && r1eq is { } req ? SpreadFooting.Tie(req, width, across, d) : null;
                    var tau = l.N / ((across + 2 * side) * d);
                    var tauRd2 = Slabs.Punching.TauRd2(concrete);
                    var u = tie is null || !double.IsFinite(r1d) ? double.PositiveInfinity : tau / tauRd2;
                    var check = new MemberCheck("BIELA_PILAR", "Sapata de divisa: compressão junto ao pilar e tirante transversal", Norm with { Item = "22.6.2.2 e 22.6.3" }, l.Combination, 0, u,
                        Step("BIELA_PILAR", "Compressão diagonal junto ao pilar, três faces", "τSd ≤ τRd2", u,
                            Sym("N1d", l.N, "kN", "força normal de cálculo"), Sym("R1d", r1d, "kN", "reação do solo de cálculo"), Sym("R1d,eq", r1eq ?? double.NaN, "kN", "σmáx·a·b − 0,9·W, com o momento transversal"),
                            Sym("d", d, "m", "altura útil"), Sym("τSd", tau, "kPa", "N1d/((b⊥ + 2·a∥)·d)"), Sym("τRd2", tauRd2, "kPa", "resistência da biela (19.5.3.1)"),
                            Sym(alongA ? "As,b" : "As,a", tie is { } t ? StrutAndTie.TieSteel(t) * 1e4 : double.NaN, "cm²", "tirante transversal à viga, R1d,eq·(b − b⊥)/(8d)"),
                            Sym(alongA ? "As,a" : "As,b", double.NaN, "cm²", "na direção da viga: distribuição, fica com quem detalha"),
                            Sym("Md,viga", Lever(l)?.Moment ?? double.NaN, "kN·m", "viga alavanca, maior momento"),
                            Sym("Vd,viga", Lever(l)?.EdgeShear ?? double.NaN, "kN", "viga alavanca, na face de dentro do pilar de divisa"),
                            Sym("Vd,vão", Lever(l)?.SpanShear ?? double.NaN, "kN", "viga alavanca, da sapata ao pilar interno")));
                    return check;
                }), alongA ? "As,b" : "As,a", "Md,viga", "Vd,viga", "Vd,vão"));
                var levers = edgeUltimate.Select(Lever).OfType<LeverLoad>().ToList();
                var pt = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
                if (f.LeverBeam is not null && levers.Count == edgeUltimate.Count)
                {
                    var (own, pending) = LeverChecks(f, levers, [.. pulledUltimate.Select(Lever).OfType<LeverLoad>()], criteria.Aggregate);
                    edgeChecks.AddRange(own);
                    var lasting = service.Where(l => l.QuasiPermanent).ToList();
                    if (LeverDeflection(f, own[0], (lasting.Count > 0 ? lasting : service).Select(l => (l.Combination, l.N, Math.Abs(Moments(l).Along))),
                            span, length, side, Math.Max(gap, 0), criteria.Creep) is { } deflection)
                        edgeChecks.Add(deflection);
                    if (pending is not null)
                        edgeNotes.Add(pending);
                    // Escolha do João (30/12/2026), como Bastos, Sapatas de fundação, UNESP, 2023, item 1.10.4 e exemplo 8.
                    edgeNotes.Add(new(CriteriaIssueKind.Note, "RIGIDEZ_VIGA_ALAVANCA",
                        $"Na direção da viga alavanca a altura da sapata não é comparada com (a − ap)/3 = {(100 * (length - side) / 3).ToString("0", pt)} cm (h = {(100 * f.H).ToString("0", pt)} cm): "
                        + "quem leva a flexão nessa direção é a viga alavanca, verificada na força cortante e na flexão. A rigidez é exigida na direção transversal a ela.", Norm with { Item = "22.6.1" }));
                }
                else if (levers.Count > 0)
                    edgeNotes.Add(new(CriteriaIssueKind.Note, "VIGA_ALAVANCA",
                        $"Viga alavanca: Md = {levers.Max(l => l.Moment).ToString("0.0", pt)} kN·m (tração em cima), Vd = {levers.Max(l => l.EdgeShear).ToString("0.0", pt)} kN na face do pilar de divisa "
                        + $"e {levers.Max(l => l.SpanShear).ToString("0.0", pt)} kN da sapata ao pilar interno; a fundação está sem a seção dela: informe a largura e a altura e grave.", Norm with { Item = "22.6" }));
            }

            // Pilar de divisa tracionado: a sapata trabalha invertida, com o peso para baixo, como BIELA_TRACAO na isolada.
            if (pulledUltimate.Count > 0)
            {
                edgeChecks.Add(Enveloped(pulledUltimate.Select(l =>
                {
                    var (pull, tauRd2) = (Pull(l), Slabs.Punching.TauRd2(concrete));
                    var tau = -l.N / ((across + 2 * side) * d);
                    var tie = width > across && double.IsFinite(pull) ? SpreadFooting.Tie(pull, width, across, d) : null;
                    var u = tie is null ? double.PositiveInfinity : tau / tauRd2;
                    return new MemberCheck("BIELA_TRACAO", "Pilar de divisa tracionado: bielas e tirante de cima", Norm with { Item = "22.6.2.2 e 22.6.3" }, l.Combination, 0, u,
                        Step("BIELA_TRACAO", "Sapata invertida, segura pelo peso e pela viga alavanca", "τSd ≤ τRd2", u,
                            Sym("Nd", l.N, "kN", "força normal de cálculo (tração)"), Sym("Pd", pull, "kN", "peso que precisa pendurar na sapata, (|Nd|·ℓ + |M|)/(ℓ − e)"),
                            Sym("τSd", tau, "kPa", "|Nd|/((b⊥ + 2·a∥)·d)"), Sym("τRd2", tauRd2, "kPa", "resistência da biela (19.5.3.1)"),
                            Sym(alongA ? "As,sup,b" : "As,sup,a", tie is { } t ? StrutAndTie.TieSteel(t) * 1e4 : double.NaN, "cm²", "tirante de cima transversal à viga, Pd·(b − b⊥)/(8d)")));
                }), alongA ? "As,sup,b" : "As,sup,a"));
                if (f.LeverBeam is null)
                    edgeNotes.Add(new(CriteriaIssueKind.Note, "VIGA_ALAVANCA_TRACAO", "O pilar de divisa fica tracionado e a viga alavanca inverte: sem a seção gravada, ela não foi verificada com a tração embaixo.",
                        Norm with { Item = "9.4.2" }));
            }

            // Pórtico da viga alavanca com o pilar, que a análise não tem porque a viga não está nela: o do prédio inteiro, já somado nos
            // esforços, ou a estimativa de um lance só, engastado em cima, que falta somar.
            (double Moment, double Thrust) Frame(FoundationLoad l) => l.LeverFrame ?? Estimate(l);
            (double Moment, double Thrust) Estimate(FoundationLoad l) => f.LeverBeam is { } s && column.Lift is { } lift
                ? AssociatedFootings.LeverFrame(l.N, e, span, Reacao.Catalogs.Materials.Concrete.FromFck(fck).SecantModulus * s.Width * Math.Pow(s.Height, 3) / 12,
                    lift.Modulus * (column.Round ? Math.PI * Math.Pow(side, 4) / 64 : across * Math.Pow(side, 3) / 12), lift.Length) : default;
            var pushes = edgeUltimate.Where(l => l.N > 0).Select(l => (l.Combination, Frame: Frame(l), Whole: l.LeverFrame is not null)).ToList();
            if (pushes.Count > 0 && pushes.MaxBy(p => Math.Abs(p.Frame.Moment)) is var push && Math.Abs(push.Frame.Moment) > 0.05)
            {
                var (moment, thrust) = (Number(push.Frame.Moment), Number(push.Frame.Thrust));
                edgeNotes.Add(new(CriteriaIssueKind.Note, "EMPUXO_VIGA_ALAVANCA",
                    push.Whole
                        ? $"Engastado na viga alavanca, o pilar de divisa segura parte do giro dela: {moment} kN·m no pé do pilar e {thrust} kN de empuxo na base ({push.Combination}). A viga não está no modelo de análise: esses esforços são calculados à parte, com a rigidez do prédio inteiro, e já estão somados na armadura dos pilares e das vigas e na carga vertical das fundações; a viga alavanca leva o empuxo até a base do pilar interno, e ele não entra no solo. Os diagramas da análise não mostram esses esforços."
                        : $"A viga alavanca não está no pórtico da análise. Engastado nela, o pilar de divisa seguraria parte do giro: até {moment} kN·m no pé do pilar e {thrust} kN de empuxo na base ({push.Combination}), estimados com as seções brutas e a outra ponta do lance engastada. "
                            + "A viga alavanca leva o empuxo até a base do pilar interno, e ele não entra no solo; o momento não está na armadura do pilar.",
                    Norm with { Item = "14.6.7 e 22.6" }));
            }

            static string Number(double v) => Math.Abs(v).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));

            // Na base entra a menor reação do solo, com o momento do pilar tirando compressão; a horizontal da análise fica toda nesta
            // sapata. O empuxo do pórtico com a viga alavanca não: ela liga as duas bases e o leva à do pilar interno.
            FoundationLoad OnSoil(FoundationLoad l) => l with { N = e < span ? (l.N * span - Math.Abs(Moments(l).Along)) / (span - e) : 0 };

            if (f.SoilFriction is { } friction && Sliding([.. loads.Select(OnSoil)], weight, friction, "menor reação do solo sem o peso, (N1d·ℓ − |M|)/(ℓ − e)") is { } edgeSliding)
                edgeChecks.Add(edgeSliding);
            return new(node, null, edgeChecks, [.. edgeNotes, .. Across()]);
        }

        // Associada: pilares nas posições s ao longo do lado da sapata mais alinhado com eles, a partir do centro e com o sinal do eixo.
        var (s1, s2) = alongA ? (p1a, p2a) : (p1b, p2b);
        var loads2 = loadsAt(other);
        var notes = new List<CriteriaIssue>();
        var checks = new List<MemberCheck>();
        var pairs = service.Select(l => (L1: l, L2: loads2.FirstOrDefault(x => !x.Ultimate && x.Combination == l.Combination))).Where(p => p.L2 is not null).ToList();
        if (pairs.Count == 0)
            notes.Add(new(CriteriaIssueKind.Error, "SEM_SERVICO", "Sem a mesma combinação de serviço nos dois pilares: o solo não foi verificado."));
        else
            checks.Add(Worst(pairs.Select(p =>
            {
                var n = p.L1.N + p.L2!.N + weight;
                var (m1a, m1b) = p.L1.AtBase(f.H);
                var (m2a, m2b) = p.L2.AtBase(f.H);
                // Resultante fora do centro gera momento N·posição nas duas direções.
                var (ma, mb) = (m1a + m2a + p.L1.N * p1a + p.L2.N * p2a, m1b + m2b + p.L1.N * p1b + p.L2.N * p2b);
                var q = n > 0 ? SpreadFooting.SoilPressureBiaxial(n, ma, mb, f.A, f.B) : null;
                var (limit, text) = p.L1.Allowable(soil);
                var u = q is { } x ? x.Max / limit : double.PositiveInfinity;
                return new MemberCheck("SOLO", "Tensão no solo da sapata associada", Norm with { Item = "22.6" }, p.L1.Combination, 0, u,
                    Step("SOLO", "Tensão máxima no solo com os dois pilares", "σmáx ≤ σadm", u,
                        Sym("N1", p.L1.N, "kN", "pilar 1"), Sym("N2", p.L2.N, "kN", "pilar 2"), Sym("W", weight, "kN", "peso da sapata e do aterro"),
                        Sym("s1", s1, "m", "pilar 1 a partir do centro"),
                        Sym("s2", s2, "m", "pilar 2 a partir do centro"), Sym("Ma,base", ma, "kN·m", "momento na base no plano de a"),
                        Sym("Mb,base", mb, "kN·m", "momento na base no plano de b"), Sym("σmáx", q?.Max ?? double.NaN, "kPa", "maior tensão"),
                        Sym("σadm", limit, "kPa", text), Sym("contato", q?.ContactRatio ?? 0, "", "fração da base em contato com o solo")));
            })));
        if (Contact(pairs.Select(p =>
            {
                var n = p.L1.N + p.L2!.N + weight;
                var (m1a, m1b) = p.L1.AtBase(f.H);
                var (m2a, m2b) = p.L2.AtBase(f.H);
                return (p.L1.Combination, n > 0 ? SpreadFooting.SoilPressureBiaxial(n, m1a + m2a + p.L1.N * p1a + p.L2.N * p2a,
                    m1b + m2b + p.L1.N * p1b + p.L2.N * p2b, f.A, f.B)?.ContactRatio ?? 0 : 0);
            })) is { } contact)
            checks.Add(contact);
        // Só com os dois pilares na combinação; a torção em planta das horizontais não entra.
        if (f.SoilFriction is { } mu && Sliding([.. OnBase(f, loadsAt).Where(l => loads2.Any(x => x.Ultimate == l.Ultimate && x.Combination == l.Combination))], weight, mu, "N1d + N2d") is { } sliding)
            checks.Add(sliding);
        // ELU como viga invertida ao longo dos pilares (AssociatedFootings.CombinedUltimate), com a largura toda: flexão
        // nas duas faces (17.2.2), cortante com estribos pelo modelo I, dispensados até VRd1 só com a largura de 5d ou mais (19.4.1), bielas
        // junto a cada pilar (22.6.2.2, sem desconto da reação sob o pilar) e tirante transversal de cada pilar (22.6.3).
        var other2 = Square(f.Columns[1], f.Kind);
        var (side2, across1, across2) = (alongA ? other2.Ap : other2.Bp, alongA ? column.Bp : column.Ap, alongA ? other2.Bp : other2.Ap);
        // As transversais de cima ficam por baixo das longitudinais.
        double Laid(string position, double phi) => f.Bars?.FirstOrDefault(b => CapBars.Is(b, position))?.Diameter ?? phi;
        var topDepth = Math.Min(d, f.H - f.Cover - Laid(CombinedPositions.Stirrups, 0.008) - Laid(CombinedPositions.Top, 0.020) - Laid(alongA ? CapBars.TopB : CapBars.TopA, 0.010) / 2);
        var ultimatePairs = loads.Where(l => l.Ultimate).Select(l => (L1: l, L2: loads2.FirstOrDefault(x => x.Ultimate && x.Combination == l.Combination)))
            .Where(p => p.L2 is not null).Select(p => (p.L1, L2: p.L2!)).ToList();
        if (ultimatePairs.Count == 0)
            notes.Add(new(loads.Any(l => l.Ultimate) ? CriteriaIssueKind.Note : CriteriaIssueKind.Error, "SEM_ELU", "Sem a mesma combinação última nos dois pilares: a sapata associada não foi dimensionada."));
        else
            checks.Add(Enveloped(ultimatePairs.Select(p =>
            {
                double Along(FoundationLoad l) => l.AtBase(f.H) is var (ma, mb) ? (alongA ? ma : mb) : 0;
                (double MaxPositive, double MaxNegative, double MaxShear)? beam = null;
                try { beam = AssociatedFootings.CombinedUltimate(p.L1.N, Along(p.L1), s1, p.L2!.N, Along(p.L2), s2, length, FavorableWeight * weight); }
                catch (ArgumentException) { }
                Beams.BeamFlexureResult? Bend(double md)
                {
                    try { return Beams.RectangularBeamFlexure.Design(width, f.H, d, f.Cover + 0.01, md, concrete); }
                    catch (ArgumentException) { return null; }
                }
                var (bottom, top) = beam is { } bm ? (Bend(bm.MaxPositive), Bend(-bm.MaxNegative)) : (null, null);
                var vd = beam?.MaxShear ?? double.NaN;
                var vrd1 = bottom is not null && top is not null ? SlabShear.VRd1(width, d, Math.Min(bottom.As, top.As), concrete) : double.NaN;
                var shear = Beams.BeamShear.ModelI(width, d, double.IsFinite(vd) ? vd : 0, concrete);
                // Mais estreita que 5d, é viga: estribo mínimo sempre (17.4.1.1.1).
                var stirrups = vd > vrd1 || width < 5 * d ? shear.AswPerS : 0;
                var tauRd2 = Slabs.Punching.TauRd2(concrete);
                var (tau1, tau2) = (Math.Abs(p.L1.N) / (2 * (side + across1) * d), Math.Abs(p.L2.N) / (2 * (side2 + across2) * d));
                // O momento transversal dos dois pilares aumenta os tirantes de baixo na razão da maior pressão para a média; o pilar tracionado
                // pendura o peso e pede o tirante em cima, como BIELA_TRACAO na isolada.
                double Side(FoundationLoad l) => l.AtBase(f.H) is var (ma, mb) ? (alongA ? mb : ma) : 0;
                var (total, pressed) = (p.L1.N + p.L2.N, Math.Max(p.L1.N, 0) + Math.Max(p.L2.N, 0));
                var uneven = Equivalent(total, Side(p.L1) + Side(p.L2) + p.L1.N * (alongA ? p1b : p1a) + p.L2.N * (alongA ? p2b : p2a)) is { } eq
                    ? pressed > 0 ? 1 + (eq - total) / pressed : 1 : (double?)null;
                // As barras de cima vão iguais de ponta a ponta: a faixa do pilar, com d de cada lado, tem que levar sozinha o tirante dele.
                double Top(double n, double cross, double along) => n < 0 && width > cross && SpreadFooting.Tie(-n, width, cross, topDepth) is { } tie
                    ? StrutAndTie.TieSteel(tie) * 1e4 * length / Math.Min(length, along + 2 * topDepth) : 0;
                var t1 = width > across1 && uneven is { } k1 ? SpreadFooting.Tie(Math.Max(p.L1.N, 0) * k1, width, across1, d) : null;
                var t2 = width > across2 && uneven is { } k2 ? SpreadFooting.Tie(Math.Max(p.L2.N, 0) * k2, width, across2, d) : null;
                var asMax = 0.04 * width * f.H;
                var u = beam is null || bottom is null || top is null || t1 is null || t2 is null || bottom.ExceedsMaximum || top.ExceedsMaximum
                    || bottom.AsCompression > top.As || top.AsCompression > bottom.As
                    ? double.PositiveInfinity
                    : new[] { vd / shear.VRd2, tau1 / tauRd2, tau2 / tauRd2, Math.Max(bottom.As, top.As) / asMax }.Max();
                var transverse = t1 is { } x1 && t2 is { } x2 ? (StrutAndTie.TieSteel(x1) + StrutAndTie.TieSteel(x2)) * 1e4 : double.NaN;
                return new MemberCheck("VIGA_ASSOCIADA", "Sapata associada como viga invertida", Norm with { Item = "17.2.2, 19.4.1, 22.6.2.2 e 22.6.3" }, p.L1.Combination, 0, u,
                    Step("VIGA_ASSOCIADA", "Flexão, cortante, bielas junto aos pilares e tirantes transversais", "VSd ≤ VRd2, τSd ≤ τRd2, As ≤ 4 % Ac", u,
                        Sym("N1d", p.L1.N, "kN", "pilar 1"), Sym("N2d", p.L2.N, "kN", "pilar 2"), Sym("bw", width, "m", "largura transversal aos pilares"), Sym("d", d, "m", "altura útil, por dentro dos estribos"),
                        Sym("Md+", beam?.MaxPositive ?? double.NaN, "kN·m", "maior momento com tração embaixo"),
                        Sym("Md−", beam?.MaxNegative ?? double.NaN, "kN·m", "maior momento com tração em cima"),
                        Sym(alongA ? "As,a" : "As,b", (bottom?.As ?? double.NaN) * 1e4, "cm²", "longitudinal de baixo, na largura toda"),
                        Sym("As,sup", (top?.As ?? double.NaN) * 1e4, "cm²", "longitudinal de cima, na largura toda"),
                        Sym(alongA ? "As,b" : "As,a", transverse, "cm²", "tirantes transversais dos dois pilares, Nd·(b − b⊥)/(8d) vezes a razão da maior pressão transversal para a média"),
                        Sym(alongA ? "As,sup,b" : "As,sup,a", Math.Max(Top(p.L1.N, across1, side), Top(p.L2.N, across2, side2)), "cm²", "barras transversais de cima, no comprimento todo, com o tirante do pilar tracionado na faixa dele (lado + 2·d)"),
                        Sym("VSd", vd, "kN", "maior cortante"), Sym("VRd1", vrd1, "kN", "sem estribos (19.4.1), só com bw ≥ 5d"), Sym("VRd2", shear.VRd2, "kN", "bielas"),
                        Sym("Asw/s", stirrups * 1e4, "cm²/m", "estribos, com VSd > VRd1 ou, ao menos os mínimos, bw < 5d"),
                        Sym("τSd,1", tau1, "kPa", "junto ao pilar 1"), Sym("τSd,2", tau2, "kPa", "junto ao pilar 2"), Sym("τRd2", tauRd2, "kPa", "19.5.3.1")));
            }), "Md+", "Md−", "As,a", "As,b", "As,sup", "As,sup,a", "As,sup,b", "VSd", "Asw/s"));

        if (checks.FirstOrDefault(c => c.Id == "VIGA_ASSOCIADA") is { } inverted)
        {
            var (adopted, missing) = CombinedAdopted(f, inverted);
            if (adopted is not null)
                checks.Add(adopted);
            if (missing is not null)
                notes.Add(missing);
        }

        // Levanta a sapata a soma dos dois pilares, com o peso dela inteiro.
        var together = loads.Select(l => loads2.FirstOrDefault(x => x.Ultimate == l.Ultimate && x.Combination == l.Combination) is { } l2 ? l with { N = l.N + l2.N } : l).ToList();
        if (Uplift(together, weight, "a sapata") is { } uplift)
            checks.Add(uplift);
        return new(node, null, checks, [.. notes, .. Across()]);

        // As bielas do tirante transversal são as da sapata rígida (22.6.2.2 e 22.6.3).
        CriteriaIssue[] Across() => f.H >= (width - AcrossSide(f, alongA)) / 3 - 1e-9 ? [] : [new(CriteriaIssueKind.Error, "SAPATA_FLEXIVEL",
            "Sapata flexível na direção transversal aos pilares (h < (b − b⊥)/3): o modelo de bielas não vale; aumente h (22.6.1).", Norm with { Item = "22.6.1" })];
    }

    // Pilar circular como quadrado: na sapata, o de mesmo perímetro (πD/4), que é o que conta na tensão junto ao pilar e na
    // punção; no bloco, o de mesma área (D·√π/2), a da biela junto ao pilar. O D × D gravado tem 27 % a mais dos dois.
    // Pilar em L, T ou U: o retângulo equivalente. No bloco, com a área do pilar no máximo, a da biela junto a ele.
    private static FoundationColumn Square(FoundationColumn c, FoundationKind kind) =>
        c.Equal is { } q && kind != FoundationKind.PileCap ? c with { Ap = q.Ap, Bp = q.Bp }
        : c.Equal is { } p && Math.Min(1, Math.Sqrt(p.Area / (p.Ap * p.Bp))) is var k ? c with { Ap = p.Ap * k, Bp = p.Bp * k }
        : !c.Round ? c
        : kind == FoundationKind.PileCap ? c with { Ap = c.Ap * Math.Sqrt(Math.PI) / 2, Bp = c.Bp * Math.Sqrt(Math.PI) / 2 }
        : c with { Ap = c.Ap * Math.PI / 4, Bp = c.Bp * Math.PI / 4 };

    private static double AcrossSide(Foundation f, bool alongA) => f.Columns.Select(c => Square(c with { Round = false }, f.Kind)).Min(c => alongA ? c.Bp : c.Ap);

    // O contorno do pilar, com o nó em (pa, pb) a partir do centro, cabe na base (1 mm de arredondamento).
    private static bool Covers(Foundation f, FoundationColumn c, double pa, double pb) => c.Ends(true) is var a && c.Ends(false) is var b
        && Math.Min(pa + a.From + f.A / 2, f.A / 2 - pa - a.To) >= -1e-3 && Math.Min(pb + b.From + f.B / 2, f.B / 2 - pb - b.To) >= -1e-3;

    /// <summary>
    /// Sapata de divisa ou associada que pode ser flexível na largura, para o aviso de arquivo antigo: sem os nós à mão, a associada segue
    /// os pilares pelo lado maior e na de divisa basta uma das direções.
    /// </summary>
    public static bool FlexibleAcross(Foundation f)
    {
        if (f.Kind is not (FoundationKind.EdgeFooting or FoundationKind.CombinedFooting) || f.Columns.Count == 0)
            return false;
        var (b, a) = (f.B - AcrossSide(f, true), f.A - AcrossSide(f, false));
        return f.H < (f.Kind == FoundationKind.EdgeFooting ? Math.Max(a, b) : Math.Min(a, b)) / 3 - 1e-9;
    }

    // Polígono regular centrado no pilar (raio e passo iguais): vai para Blévot em PileCapCheck.
    private static (double Radius, double Start)? Regular((double X, double Y)[] piles)
    {
        if (piles.Length < 2) return null;
        var polar = piles.Select(p => (R: Math.Sqrt(p.X * p.X + p.Y * p.Y), T: Math.Atan2(p.Y, p.X))).OrderBy(p => p.T).ToArray();
        var step = 2 * Math.PI / piles.Length;
        var tol = 1e-6 * Math.Max(polar[0].R, 1);
        for (var i = 0; i < polar.Length; i++)
        {
            if (Math.Abs(polar[i].R - polar[0].R) > tol) return null;
            if (Math.Abs(polar[i].T - polar[0].T - i * step) > 1e-6) return null;
        }

        return (polar[0].R, polar[0].T);
    }

    // Bloco com estacas fora de polígono regular: reações com o pilar fora do centroide e bielas de PileCapGeneral.
    private static MemberCheckResult PileCapAnyLayout(int node, Foundation f, (double X, double Y)[] piles, FoundationColumn column, double fck,
        IReadOnlyList<FoundationLoad> loads, ConcreteCriteria criteria)
    {
        var checks = new List<MemberCheck>();
        var notes = new List<CriteriaIssue>();
        var (cx, cy) = (piles.Average(p => p.X), piles.Average(p => p.Y));
        var d = f.H - f.Cover - 0.01;
        var pileArea = Math.PI * f.PileDiameter!.Value * f.PileDiameter.Value / 4;
        var concrete = new ConcreteDesignParameters(fck);
        double[]? Reactions(FoundationLoad l, double share)
        {
            var (ma, mb) = l.AtBase(f.H);
            // N no pilar (origem) e não no centroide: Mx += −N·cy, My += −N·cx.
            // O peso do bloco atua no centroide das estacas: inteiro em serviço, zero nas bielas do ELU (elas levam só a carga
            // do pilar) e minorado na tração das estacas.
            var w = share * (WeightOf(f) + l.PedestalWeight);
            try { return PileCap.Reactions(piles, l.N + w, mb - l.N * cy, ma - l.N * cx); }
            catch (ArgumentException) { return null; }
        }

        var service = loads.Where(l => !l.Ultimate).ToList();
        if (service.Count == 0)
            notes.Add(new(CriteriaIssueKind.Error, "SEM_SERVICO", "Sem combinação de serviço: a carga nas estacas não foi verificada."));
        else
            checks.Add(Worst(service.Select(l =>
            {
                var r = Reactions(l, 1);
                var uplift = criteria.PileCap.UpliftRatio;
                var (limit, text) = l.Allowable(f.PileCapacity!.Value, "carga admissível");
                var u = PileUse(r, limit, f.PileCapacity!.Value, uplift);
                return new MemberCheck("ESTACAS", "Carga nas estacas", Norm with { Item = "22.7" }, l.Combination, 0, u,
                    Step("ESTACAS", "Estaca mais carregada", "Rmáx ≤ Radm e −Rmín ≤ Rt,adm", u,
                        Sym("N", l.N, "kN", "força normal de serviço"), Sym("Rmáx", r?.Max() ?? double.NaN, "kN", "maior reação"),
                        Sym("Rmín", r?.Min() ?? double.NaN, "kN", "menor reação (negativa: estaca tracionada)"),
                        Sym("Radm", limit, "kN", text),
                        Sym("Rt,adm", uplift * f.PileCapacity.Value, "kN", "carga admissível à tração, das configurações do concreto")));
            })));

        if (PileSpacingNote(piles, f.PileDiameter.Value, criteria.PileCap) is { } close)
            notes.Add(close);
        TensionPiles(checks, notes, piles, l => Reactions(l, FavorableWeight), loads, column.Ap, column.Bp, d, pileArea, concrete);
        var ultimate = loads.Where(l => l.Ultimate).Select(OnStruts).Where(l => l.N > 0).ToList();
        if (ultimate.Count == 0)
        {
            notes.Add(new(loads.Any(l => l.Ultimate) ? CriteriaIssueKind.Note : CriteriaIssueKind.Error, "SEM_ELU", "Sem combinação última com compressão: bielas e tirantes não foram verificados."));
            return new(node, null, checks, notes);
        }

        // Uma estaca só, com a carga centrada nela: o bloco é de transição entre o pilar e a estaca.
        if (piles.Length == 1 && ultimate.All(l => Reactions(l, 0) is not null))
        {
            var (check, hoops) = SinglePileCap(ultimate.MaxBy(l => l.N)!, column, f.PileDiameter.Value, pileArea, concrete);
            checks.Add(check);
            if (hoops is not null)
                notes.Add(hoops);
            return new(node, null, checks, notes);
        }

        var results = ultimate.Select(l =>
        {
            PileCapGeneralResult? g = null;
            // A estaca tracionada fica com o modelo espelhado de TensionPiles; aqui, só as comprimidas.
            var r = Reactions(l, 0)?.Select(x => Math.Max(x, 0)).ToArray();
            if (r is not null)
                try { g = PileCapGeneral.Design(piles, r, column.Ap, column.Bp, d, pileArea, concrete, StrutSpread(f, criteria)); }
                catch (ArgumentException) { }
            return (Load: l, G: g, Max: r?.Max() ?? 0);
        }).ToList();
        var suspension = SuspensionSteel(piles, f.H, results.Max(x => x.Max));
        if (SuspensionNote(piles, suspension) is { } hanging)
            notes.Add(hanging);
        // O modelo de bielas não se aplica (uma estaca só, momento fora da linha delas): pendência visível em vez do infinito calado.
        if (results.Any(x => x.G is null))
            notes.Add(new(CriteriaIssueKind.Error, "BIELAS_NAO_APLICAVEIS", piles.Length < 2
                ? "Bloco de uma estaca com momento ou com o pilar fora do eixo da estaca: sozinha ela não equilibra o momento; lance no modelo as vigas baldrame que travam o bloco nas duas direções, no nó do pilar, e libere a rotação do apoio; ou use duas estacas ou mais."
                : "Em alguma combinação o modelo de bielas não se aplicou (arranjo sem reações): bielas e tirantes dela sem verificação.", Norm with { Item = "22.7" }));
        if (AngleNote([.. results.SelectMany(x => x.G?.TanTheta ?? [])], criteria.PileCap) is { } angle)
            notes.Add(angle);
        // Os tirantes são os maiores entre as combinações: a de maior tensão na biela nem sempre é a de maior tração.
        var ties = results.Where(x => x.G is not null).Select(x => x.G!.TieSteel()).DefaultIfEmpty((X: double.NaN, Y: double.NaN)).ToList();
        var (steelX, steelY) = (ties.Max(t => t.X), ties.Max(t => t.Y));
        MemberCheck General(string id, string title, (FoundationLoad Load, PileCapGeneralResult? G, double Max) x, Func<PileCapGeneralResult, double> u)
        {
            var value = x.G is { } g ? u(g) : double.PositiveInfinity;
            return new(id, title, Norm with { Item = "22.7 e 22.3.2" }, x.Load.Combination, 0, value,
                Step(id, title, "σ ≤ fcd,lim", value,
                    Sym("Nd", x.Load.N, "kN", "força normal de cálculo"), Sym("tg θmín", x.G?.TanTheta.Min() ?? double.NaN, "", "biela mais abatida"),
                    Sym("As,x", steelX * 1e4, "cm²", "tirantes na direção de a"),
                    Sym("As,y", steelY * 1e4, "cm²", "tirantes na direção de b"),
                    Sym("As,susp", suspension * 1e4, "cm²", "armadura de suspensão (22.7.4.1.3); zero quando não precisa")));
        }

        checks.Add(Worst(results.Select(x => General("BIELA_PILAR", "Biela junto ao pilar", x, g => g.StressAtColumn / g.LimitAtColumn))));
        checks.Add(Worst(results.Select(x => General("BIELA_ESTACA", "Biela junto às estacas", x, g => g.StressAtPile.Max() / g.LimitAtPile))));
        return new(node, null, checks, notes);
    }
}
