using Reacao.Codes.Nbr;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>
/// Combinações da ABNT NBR 8681:2025. Os valores esperados são montados à mão com as expressões dos itens 5.1.3
/// (últimas) e 5.1.5 (serviço) e os coeficientes das Tabelas 1 a 6, e um exemplo é conferido com W. Pfeil e
/// M. Pfeil, <i>Estruturas de Aço: Dimensionamento Prático</i>, 8ª ed., LTC, 2009.
/// </summary>
public class Nbr8681Tests
{
    private static readonly Nbr8681 Code = Nbr8681.Edition2025;

    private static (StructuralModel Model, ProjectCriteria Criteria) Start(CriteriaLevel level = CriteriaLevel.Advanced)
    {
        var model = new StructuralModel();
        model.Criteria = new ProjectCriteria { Code = Code.Id, Level = level };
        return (model, model.Criteria);
    }

    private static LoadCase Case(StructuralModel model, string name, LoadNature nature, string? gamma = null, string? psi = null) =>
        model.AddLoadCase(new LoadCase(name) { Nature = nature, GammaClass = gamma, PsiClass = psi });

    /// <summary>Coeficientes de uma combinação na ordem dos casos dados (zero quando o caso não entra).</summary>
    private static double[] Factors(GeneratedCombination c, params LoadCase[] cases) =>
        cases.Select(x => c.Terms.Where(t => ReferenceEquals(t.Case, x)).Sum(t => t.Factor)).ToArray();

    private static bool Has(IEnumerable<GeneratedCombination> set, CombinationKind kind, LoadCase[] cases, params double[] expected) =>
        set.Any(c => c.Kind == kind && Factors(c, cases).Zip(expected).All(p => Math.Abs(p.First - p.Second) < 1e-9));

    /// <summary>
    /// Pfeil e Pfeil, Estruturas de Aço: Dimensionamento Prático, 8ª ed., problema resolvido 1.11.1, p. 45: viga de edifício comercial com momentos
    /// Mg1 = 10 kN·m (peso próprio da estrutura metálica), Mg2 = 50 kN·m (outros componentes permanentes),
    /// Mq = 30 kN·m (ocupação) e Mv = 20 kN·m (vento). O livro obtém Md = 149,3 kN·m com a ocupação como variável
    /// principal e 147,0 kN·m com o vento como principal. O livro usa os coeficientes da NBR 8800:2008, que para
    /// estas quatro ações são os mesmos das Tabelas 1, 4 e 6 da NBR 8681:2025 (1,25; 1,5; 1,5; 1,4; ψ0 0,7 e 0,6).
    /// </summary>
    [Fact]
    public void PfeilBeamDesignMoment()
    {
        var (model, criteria) = Start();
        var g1 = Case(model, "g1", LoadNature.Permanent, "pp-metalica");
        var g2 = Case(model, "g2", LoadNature.Permanent, "construtivos-gerais");
        var q = Case(model, "q", LoadNature.Variable, psi: "uso-com-predominancia");
        var v = Case(model, "v", LoadNature.Wind);
        var set = Code.Generate(model, criteria);
        Assert.False(set.HasErrors);

        var moments = new Dictionary<LoadCase, double> { [g1] = 10, [g2] = 50, [q] = 30, [v] = 20 };
        double Moment(GeneratedCombination c) => c.Terms.Sum(t => t.Factor * moments[t.Case]);
        var ultimate = set.Combinations.Where(c => c.Kind == CombinationKind.UltimateNormal).ToList();

        Assert.Equal(149.3, ultimate.Max(Moment), 9);
        var all = new[] { g1, g2, q, v };
        Assert.True(Has(ultimate, CombinationKind.UltimateNormal, all, 1.25, 1.5, 1.5, 1.4 * 0.6));
        Assert.True(Has(ultimate, CombinationKind.UltimateNormal, all, 1.25, 1.5, 1.5 * 0.7, 1.4));
        Assert.Equal(147.0, Moment(ultimate.First(c => Factors(c, v)[0] == 1.4 && Factors(c, q)[0] > 0 && Factors(c, g1)[0] == 1.25)), 9);
    }

    /// <summary>
    /// Pfeil e Pfeil, Estruturas de Aço: Dimensionamento Prático, 8ª ed., problema resolvido 1.11.2, p. 45 e 46:
    /// diagonal de treliça de cobertura com Ng = 1 kN (peso próprio), Nv1 = 1,5 kN (vento de sobrepressão),
    /// Nv2 = −3 kN (vento de sucção) e Nq = 0,5 kN (sobrecarga, com ψ0 = 0,5 no livro). Os ventos não atuam juntos.
    /// O livro chega às expressões 1,25·Ng + 1,4·Nv1 + 1,5 × 0,5·Nq e 1,0·Ng + 1,4·Nv2 = −3,20 kN, esta com a
    /// permanente favorável. Observação: o livro imprime 3,87 kN para a primeira expressão, que dá 3,725 kN, e repete
    /// −3,26 kN no resumo final em vez de −3,20; o teste confere as expressões.
    /// </summary>
    [Fact]
    public void PfeilTrussDiagonalWithWindSuction()
    {
        var (model, criteria) = Start();
        criteria.Options[Nbr8681.OptionKeys.Families] = "elu-normal";
        var g = Case(model, "g", LoadNature.Permanent, "pp-metalica");
        var v1 = Case(model, "v1", LoadNature.Wind);
        var v2 = Case(model, "v2", LoadNature.Wind);
        var q = Case(model, "q", LoadNature.Variable, psi: "uso-sem-predominancia");
        model.AddLoadGroup("Vento", LoadGroupRelation.Alternative, v1, v2);
        var set = Code.Generate(model, criteria);
        Assert.False(set.HasErrors);

        var forces = new Dictionary<LoadCase, double> { [g] = 1, [v1] = 1.5, [v2] = -3, [q] = 0.5 };
        double N(GeneratedCombination c) => c.Terms.Sum(t => t.Factor * forces[t.Case]);
        Assert.All(set.Combinations, c => Assert.False(c.Terms.Any(t => ReferenceEquals(t.Case, v1)) && c.Terms.Any(t => ReferenceEquals(t.Case, v2))));
        Assert.Equal(1.25 + 1.4 * 1.5 + 1.5 * 0.5 * 0.5, set.Combinations.Max(N), 12);
        Assert.Equal(-3.20, set.Combinations.Min(N), 12);
        Assert.True(Has(set.Combinations, CombinationKind.UltimateNormal, new[] { g, v2, q }, 1.0, 1.4, 0));
    }

    /// <summary>
    /// Permanentes favoráveis por ação (5.1.7): G1 estabiliza e G2 não. À mão, com efeitos +10 (G1, estrutura
    /// metálica, 1,25 ou 1,0), −4 (G2, elementos construtivos, 1,5 ou 1,0) e −20 (vento, 1,4): o pior valor negativo é
    /// 1,0 × 10 + 1,5 × (−4) + 1,4 × (−20) = −24. Em bloco, o pior seria −22 (todas favoráveis) ou −21,5 (todas
    /// desfavoráveis): o bloco não enxerga a combinação crítica.
    /// </summary>
    [Fact]
    public void FavorablePermanentsPerAction()
    {
        var (model, criteria) = Start();
        criteria.Options[Nbr8681.OptionKeys.Families] = "elu-normal";
        var g1 = Case(model, "G1", LoadNature.Permanent, "pp-metalica");
        var g2 = Case(model, "G2", LoadNature.Permanent, "construtivos-gerais");
        var w = Case(model, "W", LoadNature.Wind);
        var effects = new Dictionary<LoadCase, double> { [g1] = 10, [g2] = -4, [w] = -20 };
        double E(GeneratedCombination c) => c.Terms.Sum(t => t.Factor * effects[t.Case]);

        // O padrão (auto) já gera por ação com duas permanentes; em bloco, só pedindo.
        Assert.Equal(-24.0, Code.Generate(model, criteria).Combinations.Min(E), 12);
        criteria.Options[Nbr8681.OptionKeys.FavorablePermanent] = "sim";
        var block = Code.Generate(model, criteria).Combinations;
        Assert.Equal(-22.0, block.Min(E), 12);

        criteria.Options[Nbr8681.OptionKeys.FavorablePermanent] = "por-acao";
        var perAction = Code.Generate(model, criteria);
        Assert.False(perAction.HasErrors);
        Assert.DoesNotContain(perAction.Deviations, i => i.Id == "DESVIO_SEM_FAVORAVEIS");
        Assert.Equal(-24.0, perAction.Combinations.Min(E), 12);
        Assert.True(Has(perAction.Combinations, CombinationKind.UltimateNormal, new[] { g1, g2, w }, 1.0, 1.5, 1.4));
        Assert.Equal(8, perAction.Combinations.Count);

        // Grupo de casos que atuam juntos é uma ação só: favorável ou desfavorável inteiro.
        model.AddLoadGroup("Permanentes", LoadGroupRelation.Together, g1, g2);
        Assert.Equal(-22.0, Code.Generate(model, criteria).Combinations.Min(E), 12);
    }

    /// <summary>
    /// Caso pequeno conferido à mão: uma permanente G (estrutura moldada no local: 1,35 e 1,0), uma carga de uso Q
    /// (1,5; ψ 0,5/0,4/0,3) e vento W (1,4; ψ 0,6/0,3/0). NBR 8681:2025, 5.1.3.1 e Tabelas 1, 4 e 6.
    /// </summary>
    [Fact]
    public void SmallCaseUltimateNormalByHand()
    {
        var (model, criteria) = Start();
        var g = Case(model, "G", LoadNature.Permanent, "pp-moldada-no-local");
        var q = Case(model, "Q", LoadNature.Variable, psi: "uso-sem-predominancia");
        var w = Case(model, "W", LoadNature.Wind);
        var set = Code.Generate(model, criteria);
        var ultimate = set.Combinations.Where(c => c.Kind == CombinationKind.UltimateNormal).ToList();
        var all = new[] { g, q, w };

        // Para cada γg (1,35 e 1,0): só G; G+Q; G+W; G+Q+ψ0·W; G+W+ψ0·Q → 10 combinações.
        var expected = new List<double[]>();
        foreach (var gg in new[] { 1.35, 1.0 })
        {
            expected.Add(new[] { gg, 0, 0 });
            expected.Add(new[] { gg, 1.5, 0 });
            expected.Add(new[] { gg, 0, 1.4 });
            expected.Add(new[] { gg, 1.5, 1.4 * 0.6 });
            expected.Add(new[] { gg, 1.5 * 0.5, 1.4 });
        }

        Assert.Equal(expected.Count, ultimate.Count);
        Assert.All(expected, e => Assert.True(Has(ultimate, CombinationKind.UltimateNormal, all, e), string.Join(" ", e)));
        Assert.All(ultimate, c => Assert.Equal("5.1.3.1", c.Rule.Item));
        Assert.Contains(ultimate, c => c.Description == "1,35·G + 1,5·Q + 0,84·W");
    }

    /// <summary>
    /// Serviço, mesmo caso pequeno, à mão (NBR 8681:2025, 5.1.5.2 a 5.1.5.4): quase permanente G + ψ2·Q;
    /// frequente G + ψ1·Q1 + ψ2·Qj; rara G + Q1 + ψ1·Qj. Com ψ2 do vento igual a zero, o vento some das parcelas
    /// secundárias e as combinações repetidas são eliminadas. Só as permanentes (as variáveis todas aliviando) também é
    /// frequente e rara: a variável que alivia fica de fora, como no ELU.
    /// </summary>
    [Fact]
    public void SmallCaseServiceByHand()
    {
        var (model, criteria) = Start();
        var g = Case(model, "G", LoadNature.Permanent, "pp-moldada-no-local");
        var q = Case(model, "Q", LoadNature.Variable, psi: "uso-sem-predominancia");
        var w = Case(model, "W", LoadNature.Wind);
        var set = Code.Generate(model, criteria).Combinations;
        var all = new[] { g, q, w };

        var quasi = set.Where(c => c.Kind == CombinationKind.ServiceQuasiPermanent).ToList();
        Assert.Equal(2, quasi.Count);
        Assert.True(Has(quasi, CombinationKind.ServiceQuasiPermanent, all, 1, 0.3, 0));
        Assert.True(Has(quasi, CombinationKind.ServiceQuasiPermanent, all, 1, 0, 0));

        var frequent = set.Where(c => c.Kind == CombinationKind.ServiceFrequent).ToList();
        Assert.Equal(4, frequent.Count);
        Assert.True(Has(frequent, CombinationKind.ServiceFrequent, all, 1, 0, 0));
        Assert.True(Has(frequent, CombinationKind.ServiceFrequent, all, 1, 0.4, 0));
        Assert.True(Has(frequent, CombinationKind.ServiceFrequent, all, 1, 0, 0.3));
        Assert.True(Has(frequent, CombinationKind.ServiceFrequent, all, 1, 0.3, 0.3));

        var rare = set.Where(c => c.Kind == CombinationKind.ServiceRare).ToList();
        Assert.Equal(5, rare.Count);
        Assert.True(Has(rare, CombinationKind.ServiceRare, all, 1, 0, 0));
        Assert.True(Has(rare, CombinationKind.ServiceRare, all, 1, 1, 0));
        Assert.True(Has(rare, CombinationKind.ServiceRare, all, 1, 0, 1));
        Assert.True(Has(rare, CombinationKind.ServiceRare, all, 1, 1, 0.3));
        Assert.True(Has(rare, CombinationKind.ServiceRare, all, 1, 0.4, 1));
    }

    /// <summary>
    /// Vento na montagem (ação de construção, natureza vento): nas combinações especiais o vento do prédio pronto não o
    /// acompanha (só um vento de cada vez); a sobrecarga continua com ψ0. Fora delas, o vento de montagem não entra.
    /// </summary>
    [Fact]
    public void ErectionWindIsNotAccompaniedByTheFinishedBuildingWind()
    {
        var (model, criteria) = Start();
        criteria.Options[Nbr8681.OptionKeys.FavorablePermanent] = "nao";
        var g = Case(model, "G", LoadNature.Permanent, "pp-metalica");
        var q = Case(model, "Q", LoadNature.Variable, psi: "uso-com-predominancia");
        var w = Case(model, "Vento", LoadNature.Wind);
        var m = Case(model, "Vento montagem 0°", LoadNature.Wind);
        m.Occurrence = LoadOccurrence.SpecialOrConstruction;
        var set = Code.Generate(model, criteria);
        var special = set.Combinations.Where(c => c.Kind == CombinationKind.UltimateSpecial).ToList();
        Assert.NotEmpty(special);
        Assert.All(special, c => Assert.Contains(c.Terms, t => ReferenceEquals(t.Case, m)));
        Assert.All(special, c => Assert.DoesNotContain(c.Terms, t => ReferenceEquals(t.Case, w) && t.Factor != 0));
        Assert.Contains(special, c => c.Terms.Any(t => ReferenceEquals(t.Case, q) && t.Factor > 0));
        Assert.DoesNotContain(set.Combinations, c => c.Kind is not CombinationKind.UltimateSpecial && c.Terms.Any(t => ReferenceEquals(t.Case, m)));
    }

    /// <summary>
    /// Combinações especiais (5.1.3.2) e excepcionais (5.1.3.3), à mão, com estrutura metálica: coluna "especial ou
    /// de construção" (γg 1,15; γq 1,3) e coluna "excepcional" (γg 1,10; γq 1,0; ação excepcional com 1,0;
    /// secundárias com ψ2, por a ação excepcional ser de duração muito curta).
    /// </summary>
    [Fact]
    public void SpecialAndExceptionalByHand()
    {
        var (model, criteria) = Start();
        criteria.Options[Nbr8681.OptionKeys.FavorablePermanent] = "nao";
        var g = Case(model, "G", LoadNature.Permanent, "pp-metalica");
        var q = Case(model, "Q", LoadNature.Variable, psi: "uso-com-predominancia");
        var m = Case(model, "Montagem", LoadNature.Variable, psi: "uso-com-predominancia");
        m.Occurrence = LoadOccurrence.SpecialOrConstruction;
        var x = Case(model, "Choque", LoadNature.Exceptional);
        var set = Code.Generate(model, criteria);
        var all = new[] { g, q, m, x };

        var special = set.Combinations.Where(c => c.Kind == CombinationKind.UltimateSpecial).ToList();
        Assert.Equal(2, special.Count);
        Assert.True(Has(special, CombinationKind.UltimateSpecial, all, 1.15, 1.3 * 0.7, 1.3, 0));
        Assert.True(Has(special, CombinationKind.UltimateSpecial, all, 1.15, 0, 1.3, 0));

        var exceptional = set.Combinations.Where(c => c.Kind == CombinationKind.UltimateExceptional).ToList();
        Assert.Equal(2, exceptional.Count);
        Assert.True(Has(exceptional, CombinationKind.UltimateExceptional, all, 1.10, 1.0 * 0.4, 0, 1.0));
        Assert.True(Has(exceptional, CombinationKind.UltimateExceptional, all, 1.10, 0, 0, 1.0));

        // A ação de construção não entra nas combinações normais nem nas de serviço.
        Assert.DoesNotContain(set.Combinations, c => c.Kind is not CombinationKind.UltimateSpecial && c.Terms.Any(t => ReferenceEquals(t.Case, m)));
        Assert.Contains(set.Issues, i => i.Id == "PSI_EFETIVO_EXCEPCIONAL");
        Assert.Contains(set.Deviations, i => i.Id == "DESVIO_SEM_FAVORAVEIS");
    }

    /// <summary>Grupo de casos alternativos: o vento entra numa direção de cada vez; grupo de casos que atuam juntos é uma ação só.</summary>
    [Fact]
    public void GroupsAlternativeAndTogether()
    {
        var (model, criteria) = Start();
        criteria.Options[Nbr8681.OptionKeys.Families] = "elu-normal";
        criteria.Options[Nbr8681.OptionKeys.FavorablePermanent] = "nao";
        var g1 = Case(model, "PP", LoadNature.Permanent, "pp-metalica");
        var g2 = Case(model, "Revestimento", LoadNature.Permanent, "construtivos-gerais");
        var winds = new[] { "V0", "V90", "V180", "V270" }.Select(n => Case(model, n, LoadNature.Wind)).ToArray();
        model.AddLoadGroup("Permanentes", LoadGroupRelation.Together, g1, g2);
        model.AddLoadGroup("Vento", LoadGroupRelation.Alternative, winds);
        var set = Code.Generate(model, criteria).Combinations;

        // Só permanentes (1) + vento em cada uma das quatro direções (4).
        Assert.Equal(5, set.Count);
        Assert.All(set, c => Assert.True(c.Terms.Count(t => winds.Contains(t.Case)) <= 1));
        Assert.All(winds, w => Assert.True(Has(set, CombinationKind.UltimateNormal, new[] { g1, g2, w }, 1.25, 1.5, 1.4)));
    }

    /// <summary>
    /// Vento lançado à mão, sem grupo: as quatro direções não atuam juntas, então saem como o grupo alternativo do teste
    /// acima (só permanentes e cada direção sozinha), com a nota que explica. Contagem feita à mão: 1 + 4 = 5.
    /// </summary>
    [Fact]
    public void LooseWindCasesAreAlternatives()
    {
        var (model, criteria) = Start();
        criteria.Options[Nbr8681.OptionKeys.Families] = "elu-normal";
        criteria.Options[Nbr8681.OptionKeys.FavorablePermanent] = "nao";
        var g = Case(model, "PP", LoadNature.Permanent, "pp-metalica");
        var winds = new[] { "V0", "V90", "V180", "V270" }.Select(n => Case(model, n, LoadNature.Wind)).ToArray();
        var result = Code.Generate(model, criteria);

        Assert.Equal(5, result.Combinations.Count);
        Assert.All(result.Combinations, c => Assert.True(c.Terms.Count(t => winds.Contains(t.Case)) <= 1));
        Assert.All(winds, w => Assert.True(Has(result.Combinations, CombinationKind.UltimateNormal, new[] { g, w }, 1.25, 1.4)));
        Assert.Contains(result.Issues, i => i.Id == "VENTO_ALTERNATIVO");
    }

    /// <summary>
    /// Ações agrupadas (NBR 8681:2025, Tabelas 2 e 5): 1,35 para as permanentes e 1,5 para as variáveis. As variáveis
    /// conjuntas exigem as permanentes agrupadas (nota da Tabela 5), e a temperatura pode ficar com o 1,2 da Tabela 4.
    /// </summary>
    [Fact]
    public void GroupedActions()
    {
        var (model, criteria) = Start();
        criteria.Options[Nbr8681.OptionKeys.Permanent] = "agrupadas";
        criteria.Options[Nbr8681.OptionKeys.Variable] = "conjuntas";
        criteria.Options[Nbr8681.OptionKeys.Use] = "uso-sem-predominancia";
        var g = Case(model, "G", LoadNature.Permanent);
        var q = Case(model, "Q", LoadNature.Variable);
        var w = Case(model, "W", LoadNature.Wind);
        var t = Case(model, "T", LoadNature.Temperature);
        var set = Code.Generate(model, criteria);
        Assert.False(set.HasErrors);
        Assert.True(Has(set.Combinations, CombinationKind.UltimateNormal, new[] { g, q, w, t }, 1.35, 1.5, 1.5 * 0.6, 1.2 * 0.6));

        criteria.Options[Nbr8681.OptionKeys.Permanent] = "separadas";
        Assert.Contains(Code.Generate(model, criteria).Issues, i => i.Kind == CriteriaIssueKind.Error && i.Id == "OPCAO_INVALIDA");
        criteria.Options[Nbr8681.OptionKeys.Permanent] = "agrupadas";
        var term = set.Combinations.First(c => c.Kind == CombinationKind.UltimateNormal).Terms.First(t => ReferenceEquals(t.Case, g));
        Assert.Equal("Tabela 2", term.Coefficients[0].Source!.Table);
    }

    /// <summary>
    /// Modo automático das permanentes favoráveis: com cinco permanentes independentes (acima do limite de 4), volta ao
    /// bloco com observação; com uma só, bloco e por ação são o mesmo (duas combinações).
    /// </summary>
    [Fact]
    public void FavorablePermanentsAutoFallsBackToBlock()
    {
        var (model, criteria) = Start();
        criteria.Options[Nbr8681.OptionKeys.Families] = "elu-normal";
        Case(model, "G1", LoadNature.Permanent, "pp-metalica");
        Assert.Equal(2, Code.Generate(model, criteria).Combinations.Count);
        for (var i = 2; i <= 5; i++)
            Case(model, $"G{i}", LoadNature.Permanent, "construtivos-gerais");
        var set = Code.Generate(model, criteria);
        Assert.Equal(2, set.Combinations.Count);
        Assert.Contains(set.Issues, x => x.Id == "PERMANENTES_EM_BLOCO");
    }

    /// <summary>
    /// NBR 8681:2025, Tabela 3: os efeitos de recalque e retração somem quando favoráveis (coeficiente zero tira o caso
    /// da combinação); a protensão fica com 1,20 desfavorável e 0,90 favorável.
    /// </summary>
    [Fact]
    public void SettlementDropsOutWhenFavorable()
    {
        var (model, criteria) = Start();
        criteria.Options[Nbr8681.OptionKeys.Families] = "elu-normal";
        var g = Case(model, "G", LoadNature.Permanent, "pp-moldada-no-local");
        var r = Case(model, "Recalque", LoadNature.Permanent, "recalque-retracao");
        criteria.Options[Nbr8681.OptionKeys.FavorablePermanent] = "sim";
        var set = Code.Generate(model, criteria).Combinations;
        Assert.Equal(2, set.Count);
        Assert.True(Has(set, CombinationKind.UltimateNormal, new[] { g, r }, 1.35, 1.2));
        Assert.True(Has(set, CombinationKind.UltimateNormal, new[] { g, r }, 1.0, 0));

        var p = Case(model, "Protensão", LoadNature.Permanent, "protensao");
        set = Code.Generate(model, criteria).Combinations;
        Assert.True(Has(set, CombinationKind.UltimateNormal, new[] { g, r, p }, 1.35, 1.2, 1.2));
        Assert.True(Has(set, CombinationKind.UltimateNormal, new[] { g, r, p }, 1.0, 0, 0.9));
    }

    /// <summary>
    /// Caso dos cabos de uma laje protendida sem classe de γ: entra como protensão, 1,2 desfavorável e 0,9 favorável
    /// (NBR 8681, 5.1.4.1, Tabela 3; NBR 6118:2023, 11.7.1, Tabela 11.1), e 1,0 em serviço. Pedido da frente IA.
    /// </summary>
    [Fact]
    public void TendonCaseIsPrestressing()
    {
        var (model, criteria) = Start();
        criteria.Options[Nbr8681.OptionKeys.Families] = "elu-normal,els-quase-permanente";
        criteria.Options[Nbr8681.OptionKeys.FavorablePermanent] = "sim";
        var g = Case(model, "G", LoadNature.Permanent, "pp-moldada-no-local");
        var p = model.AddLoadCase(new LoadCase("P") { Nature = LoadNature.Permanent });
        model.SetPlate(new Plate(1, [new(0, 0, 3), new(8, 0, 3), new(8, 8, 3), new(0, 8, 3)], 0.20, new Material("C35", 32e6, 0.2, 25), 0.5)
        {
            Tendons = [new SlabTendon("C1", [new(0, 4, 3), new(4, 4, 3), new(8, 4, 3)], [0, -0.06, 0], 150, "P")],
        });
        var set = Code.Generate(model, criteria).Combinations;
        Assert.True(Has(set, CombinationKind.UltimateNormal, new[] { g, p }, 1.35, 1.2));
        Assert.True(Has(set, CombinationKind.UltimateNormal, new[] { g, p }, 1.0, 0.9));
        Assert.True(Has(set, CombinationKind.ServiceQuasiPermanent, new[] { g, p }, 1.0, 1.0));
    }

    /// <summary>Os três níveis do perfil: o básico só aceita as opções gerais; trocar coeficiente exige o especialista e fica registrado como desvio.</summary>
    [Fact]
    public void CriteriaLevelsAndDeviations()
    {
        var (model, criteria) = Start(CriteriaLevel.Basic);
        criteria.Options[Nbr8681.OptionKeys.Structure] = "metalica";
        criteria.Options[Nbr8681.OptionKeys.Use] = "uso-sem-predominancia";
        var g = model.AddLoadCase(new LoadCase("PP", includeSelfWeight: true) { Nature = LoadNature.Permanent });
        var q = Case(model, "SC", LoadNature.Variable);
        var basic = Code.Generate(model, criteria);
        Assert.False(basic.HasErrors);
        Assert.Empty(basic.Deviations);
        Assert.True(Has(basic.Combinations, CombinationKind.UltimateNormal, new[] { g, q }, 1.25, 1.5));

        // Opção de nível avançado no perfil básico: erro, e nada é gerado.
        criteria.Options[Nbr8681.OptionKeys.Subsets] = "nao";
        var blocked = Code.Generate(model, criteria);
        Assert.True(blocked.HasErrors);
        Assert.Empty(blocked.Combinations);
        Assert.Contains(blocked.Issues, i => i.Id == "NIVEL");
        criteria.Options.Remove(Nbr8681.OptionKeys.Subsets);

        // Coeficiente trocado fora do nível especialista: erro.
        criteria.Overrides.Add(new CoefficientOverride("gamma:pp-metalica:normal:desfavoravel", 1.10, "Controle rigoroso de peso"));
        criteria.Level = CriteriaLevel.Advanced;
        Assert.True(Code.Generate(model, criteria).HasErrors);

        // No especialista vale, com aviso de desvio que cita o valor e a tabela da norma.
        criteria.Level = CriteriaLevel.Expert;
        var expert = Code.Generate(model, criteria);
        Assert.False(expert.HasErrors);
        Assert.True(Has(expert.Combinations, CombinationKind.UltimateNormal, new[] { g, q }, 1.10, 1.5));
        var deviation = Assert.Single(expert.Deviations);
        Assert.Equal("DESVIO_COEFICIENTE", deviation.Id);
        Assert.Contains("1,25", deviation.Message);
        Assert.Contains("Tabela 1", deviation.Message);
        var coefficient = expert.Combinations.First(c => Factors(c, g)[0] == 1.10).Terms.First(t => ReferenceEquals(t.Case, g)).Coefficients[0];
        Assert.True(coefficient.IsOverridden);
        Assert.Equal(1.25, coefficient.CodeValue);

        criteria.Overrides.Add(new CoefficientOverride("gamma:nao-existe", 1.0));
        Assert.Contains(Code.Check(model, criteria), i => i.Id == "COEFICIENTE_DESCONHECIDO");
    }

    /// <summary>Sem classe informada, a norma adota a mais desfavorável e avisa; caso sem natureza fica de fora, com aviso.</summary>
    [Fact]
    public void DefaultsAreConservativeAndReported()
    {
        var (model, criteria) = Start(CriteriaLevel.Basic);
        var g = Case(model, "G", LoadNature.Permanent);
        var q = Case(model, "Q", LoadNature.Variable);
        var w = Case(model, "W", LoadNature.Wind);
        var other = Case(model, "Sem natureza", LoadNature.Unspecified);
        var set = Code.Generate(model, criteria);
        Assert.True(Has(set.Combinations, CombinationKind.UltimateNormal, new[] { g, q, w }, 1.5, 1.5 * 0.8, 1.4));
        Assert.Contains(set.Issues, i => i.Id == "PADRAO_GAMMA");
        Assert.Contains(set.Issues, i => i.Id == "PADRAO_PSI");
        Assert.Contains(set.Issues, i => i.Id == "SEM_NATUREZA");
        Assert.DoesNotContain(set.Combinations, c => c.Terms.Any(t => ReferenceEquals(t.Case, other)));
    }

    [Fact]
    public void LimitStopsRunawayGeneration()
    {
        var (model, criteria) = Start();
        criteria.Options[Nbr8681.OptionKeys.Limit] = "20";
        Case(model, "G", LoadNature.Permanent);
        for (var i = 0; i < 6; i++)
        {
            Case(model, $"Q{i}", LoadNature.Variable);
        }

        var set = Code.Generate(model, criteria);
        Assert.True(set.HasErrors);
        Assert.Empty(set.Combinations);
        Assert.Contains(set.Issues, i => i.Id == "LIMITE");
    }

    /// <summary>Cada coeficiente cadastrado tem norma, edição, item e tabela (o γ da ação excepcional tem só o item).</summary>
    [Fact]
    public void EveryCoefficientHasItsSource()
    {
        Assert.Equal("NBR8681:2025", Code.Id);
        Assert.NotEmpty(Code.OverridableCoefficients);
        Assert.All(Code.OverridableCoefficients, c =>
        {
            Assert.NotNull(c.Source);
            Assert.Equal("ABNT NBR 8681", c.Source!.Code);
            Assert.Equal("2025", c.Source.Edition);
            Assert.False(string.IsNullOrEmpty(c.Source.Item));
            Assert.True(c.Symbol == "gamma:excepcional" || !string.IsNullOrEmpty(c.Source.Table), c.Symbol);
            Assert.InRange(c.Value, 0.0, 1.5);
        });
        Assert.Equal(Code.OverridableCoefficients.Count, Code.OverridableCoefficients.Select(c => c.Symbol).Distinct().Count());
        Assert.Same(Code, CodeRegistry.Find("nbr8681:2025"));
        Assert.Equal("ABNT NBR 8681:2025, 5.1.4.4, Tabela 6", Code.PsiClasses.First(p => p.Key == "vento").Source.ToString());
    }

    /// <summary>
    /// Incêndio (NBR 8681:2025, 5.1.3.3 e Tabela 6, nota c): com a redução ligada, ψ2 das variáveis que acompanham o
    /// fogo é multiplicado por 0,7. À mão, estrutura moldada no local (γg 1,15 na coluna excepcional) e uso sem
    /// predominância (ψ2 0,3): 1,15·G + 1,0·Fogo + 1,0 × 0,3 × 0,7 = 0,21·Q. Sem a redução, ou com outra ação
    /// excepcional, fica 0,3·Q.
    /// </summary>
    [Fact]
    public void FireReducesPsi2()
    {
        var (model, criteria) = Start();
        criteria.Options[Nbr8681.OptionKeys.Families] = "elu-excepcional";
        criteria.Options[Nbr8681.OptionKeys.FavorablePermanent] = "nao";
        var g = Case(model, "G", LoadNature.Permanent, "pp-moldada-no-local");
        var q = Case(model, "Q", LoadNature.Variable, psi: "uso-sem-predominancia");
        var fire = Case(model, "Incêndio", LoadNature.Exceptional, "incendio");
        var crash = Case(model, "Choque", LoadNature.Exceptional);
        var all = new[] { g, q, fire, crash };

        var plain = Code.Generate(model, criteria);
        Assert.False(plain.HasErrors);
        Assert.True(Has(plain.Combinations, CombinationKind.UltimateExceptional, all, 1.15, 0.3, 1.0, 0));

        criteria.Options[Nbr8681.OptionKeys.FirePsi2Reduction] = "sim";
        var reduced = Code.Generate(model, criteria);
        Assert.True(Has(reduced.Combinations, CombinationKind.UltimateExceptional, all, 1.15, 0.21, 1.0, 0));
        Assert.True(Has(reduced.Combinations, CombinationKind.UltimateExceptional, all, 1.15, 0.3, 0, 1.0));
        var term = reduced.Combinations.Single(c => Math.Abs(Factors(c, q)[0] - 0.21) < 1e-12)
            .Terms.Single(t => ReferenceEquals(t.Case, q));
        Assert.Equal(new[] { "γq", "ψ2", "fator de incêndio sobre ψ2" }, term.Coefficients.Select(k => k.Symbol));
        Assert.Equal("Tabela 6", term.Coefficients[2].Source!.Table);

        // Com ψ0 nas excepcionais, a redução não se aplica e a geração avisa.
        criteria.Options[Nbr8681.OptionKeys.EffectivePsiExceptional] = "psi0";
        var withPsi0 = Code.Generate(model, criteria);
        Assert.True(Has(withPsi0.Combinations, CombinationKind.UltimateExceptional, all, 1.15, 0.5, 1.0, 0));
        Assert.Contains(withPsi0.Issues, i => i.Id == "REDUCAO_INCENDIO_SEM_EFEITO");

        fire.GammaClass = "meteoro";
        Assert.Contains(Code.Generate(model, criteria).Issues, i => i.Id == "CLASSE_DESCONHECIDA");
        Assert.Equal(new[] { "geral", "incendio" }, Code.ExceptionalClasses.Select(c => c.Key));
    }

    /// <summary>
    /// Silos e reservatórios (Tabela 6, nota d): ψ0 = ψ1 = ψ2 = 1,0. À mão, com vento principal:
    /// 1,35·G + 1,4·W + 1,5 × 1,0·Água; quase permanente G + 1,0·Água.
    /// </summary>
    [Fact]
    public void SilosAndReservoirsUseUnitFactors()
    {
        var (model, criteria) = Start();
        var g = Case(model, "G", LoadNature.Permanent, "pp-moldada-no-local");
        var water = Case(model, "Água", LoadNature.Variable, psi: "silo-reservatorio");
        var w = Case(model, "W", LoadNature.Wind);
        var set = Code.Generate(model, criteria).Combinations;
        Assert.True(Has(set, CombinationKind.UltimateNormal, new[] { g, water, w }, 1.35, 1.5, 1.4));
        Assert.True(Has(set, CombinationKind.ServiceQuasiPermanent, new[] { g, water, w }, 1, 1, 0));
    }

    /// <summary>
    /// Fadiga (5.1.4.5, Tabela 7). Vigas longitudinais de ponte rodoviária, interpoladas pelo vão (nota a): 150 m →
    /// 0,5 + (0,4 − 0,5) × 50/100 = 0,45; 250 m → 0,35; até 100 m, 0,5; a partir de 300 m, 0,3.
    /// </summary>
    [Fact]
    public void FatigueFactors()
    {
        Assert.Equal(10, Code.FatigueFactors.Count);
        Assert.All(Code.FatigueFactors, f => Assert.Equal("Tabela 7", f.Source.Table));
        Assert.Equal(0.8, Code.FatigueFactorFor("rodoviaria-laje"));
        Assert.Equal(2_000_000, Code.FatigueFactors.Single(f => f.Key == "rodoviaria-laje").Cycles);
        Assert.Equal(0.45, Code.FatigueFactorFor("rodoviaria-longarinas", 150), 12);
        Assert.Equal(0.35, Code.FatigueFactorFor("rodoviaria-longarinas", 250), 12);
        Assert.Equal(0.5, Code.FatigueFactorFor("rodoviaria-longarinas", 60), 12);
        Assert.Equal(0.3, Code.FatigueFactorFor("rodoviaria-longarinas", 400), 12);
        Assert.Throws<ArgumentException>(() => Code.FatigueFactorFor("rodoviaria-longarinas"));
        var light = Code.FatigueFactors.Single(f => f.Key == "ponte-rolante-leve");
        Assert.Equal((0.0, 20_000L), (light.Psi1Fat, light.Cycles!.Value));
        Assert.Null(Code.FatigueFactors.Single(f => f.Key == "passarela").Cycles);
    }

    /// <summary>
    /// Os dados da NBR 8681:2025 foram conferidos contra o texto da norma (ver o campo "fonte" do arquivo de dados):
    /// a situação é "conferida" e a geração não leva o aviso de dados a conferir.
    /// </summary>
    [Fact]
    public void DataIsReviewed()
    {
        Assert.Equal(DataStatus.Reviewed, Code.Status);
        var (model, criteria) = Start();
        Case(model, "G", LoadNature.Permanent);
        Assert.DoesNotContain(Code.Generate(model, criteria).Issues, i => i.Id == "DADOS_A_CONFERIR");
    }

    /// <summary>Barra de 5 m com o material dado, para os testes do peso próprio pelo material.</summary>
    private static void Bar(StructuralModel model, int id, Material material)
    {
        var a = model.Nodes.FirstOrDefault(n => n.Id == 2 * id - 1) ?? model.AddNode(2 * id - 1, 10 * id, 0, 0);
        var b = model.AddNode(2 * id, 10 * id + 5, 0, 0);
        model.AddMember(new Member(id, a, b, Section.Plane("s", 0.01, 1e-4), material));
    }

    /// <summary>
    /// Peso próprio pelo material (ADR 0049): o γg sai da linha da Tabela 1 da NBR 8681:2025 (5.1.4.1) que
    /// corresponde ao tipo do material: estrutura metálica 1,25 e moldada no local 1,35 nas combinações normais,
    /// 1,0 quando favorável. Modelo misto usa a de maior coeficiente e avisa; material sem tipo cai na linha de
    /// elementos construtivos em geral (1,50), também com aviso; a opção do projeto sobrescreve tudo.
    /// </summary>
    [Fact]
    public void SelfWeightFactorComesFromTheMaterialType()
    {
        var steel = new Material("aço", 200e6, 77.8) { Kind = MaterialKind.Steel };
        var concrete = new Material("C30", 26e6, 25.0) { Kind = MaterialKind.CastInPlaceConcrete };
        var (model, criteria) = Start(CriteriaLevel.Basic);
        Bar(model, 1, steel);
        var g = model.AddLoadCase(new LoadCase("PP", includeSelfWeight: true) { Nature = LoadNature.Permanent });
        var q = Case(model, "SC", LoadNature.Variable);
        Assert.Equal("pelo-material", Code.Options.Single(o => o.Key == Nbr8681.OptionKeys.Structure).Default);

        var set = Code.Generate(model, criteria);
        Assert.False(set.HasErrors);
        Assert.True(Has(set.Combinations, CombinationKind.UltimateNormal, new[] { g, q }, 1.25, 1.5));
        Assert.DoesNotContain(set.Issues, i => i.Id is "PP_MATERIAIS_MISTOS" or "PP_SEM_TIPO" or "PADRAO_GAMMA");
        Assert.Equal("pp-metalica", Code.Describe(model, criteria).Single(c => c.Case == g).GammaClass);

        // Aço e concreto moldado no local: um caso só de peso próprio, com o maior γg (1,35) e observação.
        Bar(model, 2, concrete);
        set = Code.Generate(model, criteria);
        Assert.True(Has(set.Combinations, CombinationKind.UltimateNormal, new[] { g, q }, 1.35, 1.5));
        Assert.True(Has(set.Combinations, CombinationKind.UltimateNormal, new[] { g, q }, 1.0, 1.5));
        var mixed = Assert.Single(set.Issues, i => i.Id == "PP_MATERIAIS_MISTOS");
        Assert.Contains("moldada no local", mixed.Message);
        Assert.Equal("5.1.4.1", mixed.Reference!.Item);

        // A opção do projeto sobrescreve o material.
        criteria.Options[Nbr8681.OptionKeys.Structure] = "metalica";
        set = Code.Generate(model, criteria);
        Assert.True(Has(set.Combinations, CombinationKind.UltimateNormal, new[] { g, q }, 1.25, 1.5));
        Assert.DoesNotContain(set.Issues, i => i.Id == "PP_MATERIAIS_MISTOS");

        // O valor antigo "nao-informada" (arquivos até o formato 5) vale como "pelo-material", sem erro.
        criteria.Options[Nbr8681.OptionKeys.Structure] = "nao-informada";
        set = Code.Generate(model, criteria);
        Assert.False(set.HasErrors);
        Assert.True(Has(set.Combinations, CombinationKind.UltimateNormal, new[] { g, q }, 1.35, 1.5));

        // Material sem tipo, com peso: maior coeficiente da Tabela 1 e aviso para informar o tipo.
        criteria.Options.Remove(Nbr8681.OptionKeys.Structure);
        Bar(model, 3, new Material("sem tipo", 200e6, 10.0));
        set = Code.Generate(model, criteria);
        Assert.True(Has(set.Combinations, CombinationKind.UltimateNormal, new[] { g, q }, 1.5, 1.5));
        Assert.Contains(set.Issues, i => i.Id == "PP_SEM_TIPO");

        // Material sem peso não conta: só aço com peso → estrutura metálica.
        var (light, lightCriteria) = Start(CriteriaLevel.Basic);
        Bar(light, 1, steel);
        Bar(light, 2, new Material("cabo sem peso", 200e6));
        var pp = light.AddLoadCase(new LoadCase("PP", includeSelfWeight: true) { Nature = LoadNature.Permanent });
        Assert.Equal("pp-metalica", Code.Describe(light, lightCriteria).Single(c => c.Case == pp).GammaClass);
    }

    /// <summary>Tipo do material → linha da Tabela 1 da NBR 8681:2025 (5.1.4.1).</summary>
    [Theory]
    [InlineData(MaterialKind.Steel, "pp-metalica")]
    [InlineData(MaterialKind.Aluminum, "pp-metalica")]
    [InlineData(MaterialKind.PrecastConcrete, "pp-pre-moldada-ou-madeira")]
    [InlineData(MaterialKind.Timber, "pp-pre-moldada-ou-madeira")]
    [InlineData(MaterialKind.CastInPlaceConcrete, "pp-moldada-no-local")]
    [InlineData(MaterialKind.Masonry, "construtivos-gerais")]
    [InlineData(MaterialKind.Unspecified, null)]
    [InlineData(MaterialKind.Other, null)]
    public void MaterialKindMapsToTable1Row(MaterialKind kind, string? row)
    {
        var (model, criteria) = Start(CriteriaLevel.Basic);
        Bar(model, 1, new Material("m", 200e6, 10.0) { Kind = kind });
        var g = model.AddLoadCase(new LoadCase("PP", includeSelfWeight: true) { Nature = LoadNature.Permanent });
        Assert.Equal(row ?? "construtivos-gerais", Code.Describe(model, criteria).Single(c => c.Case == g).GammaClass);
    }

    /// <summary>
    /// Ajuda do botão "?" (ADR 0049): toda opção e todo coeficiente sobrescrevível tem texto em português e em inglês
    /// e cita o item da norma (só o limite de combinações, que é do programa, fica sem item). As classes das
    /// tabelas têm descrição em inglês. O texto é redação própria; o teste confere presença e referência.
    /// </summary>
    [Fact]
    public void EveryOptionAndCoefficientHasHelpInBothLanguages()
    {
        foreach (var option in Code.Options)
        {
            var help = option.Help;
            Assert.NotNull(help);
            Assert.False(string.IsNullOrWhiteSpace(help!.Pt), option.Key);
            Assert.False(string.IsNullOrWhiteSpace(help.En), option.Key);
            Assert.NotEqual(help.Pt, help.En);
            if (option.Key == Nbr8681.OptionKeys.Limit)
            {
                Assert.Null(help.Source);
            }
            else
            {
                Assert.False(string.IsNullOrEmpty(help.Source?.Item), option.Key);
                Assert.StartsWith("ABNT NBR 8681:2025, ", help.Source!.ToString());
            }
        }

        foreach (var c in Code.OverridableCoefficients)
        {
            var help = c.Help;
            Assert.NotNull(help);
            Assert.False(string.IsNullOrWhiteSpace(help!.Pt), c.Symbol);
            Assert.False(string.IsNullOrWhiteSpace(help.En), c.Symbol);
            Assert.DoesNotContain("{", help.Pt + help.En);
            Assert.Equal(c.Source, help.Source);
            Assert.False(string.IsNullOrEmpty(help.Source?.Item), c.Symbol);
        }

        var steel = Code.OverridableCoefficients.Single(c => c.Symbol == "gamma:pp-metalica:normal:favoravel").Help!;
        Assert.Contains("aço", steel.Pt);
        Assert.Contains("favorável", steel.Pt);
        Assert.Contains("steel", steel.En);
        Assert.Contains("favourable", steel.En);
        Assert.Equal("Tabela 1", steel.Source!.Table);
        Assert.Equal(steel.En, steel.For("en-US"));
        Assert.Equal(steel.Pt, steel.For("pt-BR"));

        var actions = Code.Actions;
        Assert.All(actions.PermanentClasses.Concat(actions.VariableClasses).Concat(actions.PsiClasses).Concat(actions.ExceptionalClasses),
            a => Assert.False(string.IsNullOrWhiteSpace(a.DescriptionEn), a.Key));

        // Os coeficientes das combinações não levam a ajuda (só os descritores levam).
        var (model, criteria) = Start();
        Case(model, "G", LoadNature.Permanent);
        Assert.All(Code.Generate(model, criteria).Combinations.SelectMany(x => x.Terms).SelectMany(t => t.Coefficients),
            c => Assert.Null(c.Help));
    }
}
