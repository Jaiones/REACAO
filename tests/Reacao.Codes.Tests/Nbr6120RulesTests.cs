using Reacao.Codes.Nbr;

namespace Reacao.Codes.Tests;

/// <summary>
/// Regras de cargas variáveis da ABNT NBR 6120:2019, seção 6 (Tabelas 11 a 19). Os valores esperados vêm das
/// próprias tabelas e figuras da norma, ou da conta feita à mão nos comentários com as expressões dos itens citados.
/// </summary>
public class Nbr6120RulesTests
{
    private static readonly Nbr6120Rules Rules = Nbr6120.Edition2019.Rules;

    /// <summary>
    /// Redução de cargas variáveis (6.12, Tabela 19): reproduz os multiplicadores das Figuras 12, 13 e 14 da norma,
    /// pavimento por pavimento, de cima para baixo.
    /// </summary>
    [Theory]
    [MemberData(nameof(ReductionFigures))]
    public void ReductionReproducesTheFiguresOfTheCode(string figure, FloorUse[] floors, double[] expected)
    {
        Assert.Equal(expected, Rules.ReductionMultipliers(floors));
        Assert.False(string.IsNullOrEmpty(figure));
    }

    public static IEnumerable<object[]> ReductionFigures()
    {
        var roof = FloorUse.NotReducible("cobertura");
        var attic = FloorUse.NotReducible("atico");
        var ground = FloorUse.NotReducible("terreo");
        var garage = FloorUse.NotReducible("garagens");
        var full = FloorUse.NotReducible("c.v.n.r.");
        FloorUse U(string use) => new(use, true);
        FloorUse[] Many(string use, int n) => Enumerable.Repeat(U(use), n).ToArray();
        object[] Case(string figure, FloorUse[] floors, params double[] alpha) => new object[] { figure, floors, alpha };

        yield return Case("Figura 12, um uso",
            new[] { roof, attic }.Concat(Many("Uso1", 9)).Concat(new[] { ground, garage }).ToArray(),
            1, 1, 1, 1, 1, 0.8, 0.6, 0.4, 0.4, 0.4, 0.4, 1, 1);
        yield return Case("Figura 12, com pavimentos não redutíveis no meio",
            new[] { roof, attic }.Concat(Many("Uso1", 4)).Concat(new[] { full, full }).Concat(Many("Uso1", 5)).Concat(new[] { ground, garage }).ToArray(),
            1, 1, 1, 1, 1, 0.8, 1, 1, 0.6, 0.4, 0.4, 0.4, 0.4, 1, 1);
        yield return Case("Figura 13, dois usos",
            new[] { roof, attic }.Concat(Many("Uso1", 6)).Concat(Many("Uso2", 8)).Concat(new[] { ground, garage }).ToArray(),
            1, 1, 1, 1, 1, 0.8, 0.6, 0.4, 1, 1, 1, 0.8, 0.6, 0.4, 0.4, 0.4, 1, 1);
        yield return Case("Figura 13, três usos (torre dos usos 1 e 2)",
            new[] { roof, attic }.Concat(Many("Uso1", 4)).Append(full).Concat(Many("Uso1", 2)).Concat(Many("Uso2", 8)).Concat(new[] { ground, garage }).ToArray(),
            1, 1, 1, 1, 1, 0.8, 1, 0.6, 0.4, 1, 1, 1, 0.8, 0.6, 0.4, 0.4, 0.4, 1, 1);
        yield return Case("Figura 13, três usos (torre do uso 3)",
            Many("Uso3", 11),
            1, 1, 1, 0.8, 0.6, 0.4, 0.4, 0.4, 0.4, 0.4, 0.4);
        yield return Case("Figura 14, mesmo uso com áreas diferentes",
            new[] { roof, attic }.Concat(Many("Uso1-A", 7)).Concat(Many("Uso1-B", 6)).Concat(new[] { ground, garage }).ToArray(),
            1, 1, 1, 1, 1, 0.8, 0.6, 0.4, 0.4, 1, 1, 1, 0.8, 0.6, 0.4, 1, 1);
    }

    /// <summary>Tabela 19 e ligação com a Tabela 10: escritório reduz; garagem e sala de aula, não.</summary>
    [Fact]
    public void ReductionTableAndUseLoads()
    {
        Assert.Equal(new[] { 1.0, 1.0, 1.0, 0.8, 0.6, 0.4, 0.4 }, Enumerable.Range(1, 7).Select(Rules.ReductionMultiplier));
        Assert.Equal("Tabela 19", Rules.ReductionSource.Table);
        var office = Assert.Single(Nbr6120.Edition2019.SearchUseLoads("comerciais corporativos salas de uso geral"));
        var classroom = Assert.Single(Nbr6120.Edition2019.SearchUseLoads("escolas sala de aula"));
        Assert.True(FloorUse.From(office).Reducible);
        Assert.False(FloorUse.From(classroom).Reducible);
        var floors = Enumerable.Repeat(FloorUse.From(office), 5).Append(FloorUse.From(classroom)).ToArray();
        Assert.Equal(new[] { 1.0, 1.0, 1.0, 0.8, 0.6, 1.0 }, Rules.ReductionMultipliers(floors));
    }

    /// <summary>Paredes divisórias sem posição definida (6.2, Tabela 11).</summary>
    [Fact]
    public void PartitionAllowance()
    {
        Assert.Equal((0.5, true), Pair(Rules.PartitionAllowance(0.8, 1.5)));
        Assert.Equal((0.5, true), Pair(Rules.PartitionAllowance(1.0, 1.5)));
        Assert.Equal((0.75, true), Pair(Rules.PartitionAllowance(1.5, 2.5)));
        Assert.Equal((1.0, true), Pair(Rules.PartitionAllowance(3.0, 2.0)));

        // Com carga de uso de 4,0 kN/m² ou mais, a carga adicional pode ser dispensada.
        Assert.Equal((0.75, false), Pair(Rules.PartitionAllowance(2.0, 4.0)));

        // Parede acima de 3,0 kN/m: entra como carga linear permanente, mesmo com carga de uso alta.
        var heavy = Rules.PartitionAllowance(3.5, 5.0);
        Assert.Null(heavy.Load);
        Assert.True(heavy.AsPermanentLineLoad);
        Assert.True(heavy.Required);
        Assert.Equal("Tabela 11", heavy.Source.Table);

        static (double?, bool) Pair(PartitionAllowance a) => (a.Load, a.Required);
    }

    /// <summary>
    /// Cobertura acessível só para manutenção (6.4): q = 0,50·α com α = 1,0 até 2 %, 2,0 − 0,5·i entre 2 % e 3 % e 0,5
    /// a partir de 3 %. À mão: i = 2,5 % → α = 0,75 → q = 0,375 kN/m².
    /// </summary>
    [Theory]
    [InlineData(1.0, 0.5)]
    [InlineData(1.5, 0.5)]
    [InlineData(2.0, 0.5)]
    [InlineData(2.5, 0.375)]
    [InlineData(3.0, 0.25)]
    [InlineData(10.0, 0.25)]
    public void RoofLiveLoadBySlope(double slope, double expected)
    {
        var load = Rules.RoofLiveLoad(slope);
        Assert.Equal(expected, load.Distributed, 12);
        Assert.Equal(1.0, load.Concentrated);
        Assert.Equal("6.4", load.Source.Item);
    }

    [Fact]
    public void RoofSpecialCases()
    {
        Assert.Equal(0.25, Rules.RoofLiveLoad(1.5, RoofKind.FlexibleMembrane).Distributed);
        Assert.Equal(0.25, Rules.RoofLiveLoad(1.5, RoofKind.PondingVerified).Distributed);
        Assert.Equal(5.0, Rules.PondingCheckExemptSlope);
        Assert.Throws<ArgumentOutOfRangeException>(() => Rules.RoofLiveLoad(0.5));
    }

    /// <summary>
    /// Garagens (6.6.1, Tabela 13): as cargas concentradas das Figuras 3 a 6 somam o valor da coluna 5 da tabela
    /// (2 × 30 = 60; 2 × 50 = 100; 4 × 42,5 = 170; 6 × 42,5 = 255 kN). Categoria pela altura livre.
    /// </summary>
    [Fact]
    public void GarageCategories()
    {
        var categories = Rules.GarageCategories;
        Assert.Equal(new[] { "I", "II", "III", "IV", "V" }, categories.Select(c => c.Id));
        Assert.Equal(new[] { 3.0, 5, 7, 10, 10 }, categories.Select(c => c.Distributed));
        Assert.Equal(new[] { 12.0 }, categories[0].Concentrated.Select(w => w.Total));
        Assert.Equal(new[] { 60.0 }, categories[1].Concentrated.Select(w => w.Total));
        Assert.Equal(new[] { 100.0 }, categories[2].Concentrated.Select(w => w.Total));
        Assert.Equal(new[] { 170.0, 255.0 }, categories[3].Concentrated.Select(w => w.Total));
        Assert.Equal(new[] { 170.0 }, categories[4].Concentrated.Select(w => w.Total));
        Assert.Equal((320.0, 160.0, 1.0), (categories[3].Fx, categories[3].Fy, categories[3].ForceHeight));
        Assert.All(categories, c => Assert.Equal("Tabela 13", c.Source.Table));

        Assert.Equal("I", Rules.GarageCategoryForHeight(2.2).Id);
        Assert.Equal("I", Rules.GarageCategoryForHeight(2.3).Id);
        Assert.Equal("II", Rules.GarageCategoryForHeight(2.5).Id);
        Assert.Equal("III", Rules.GarageCategoryForHeight(2.8).Id);
        Assert.Equal("IV", Rules.GarageCategoryForHeight(3.5).Id);
        Assert.Equal("IV", Rules.GarageCategoryForHeight(5.0).Id);
        Assert.Equal((25.0, 0.5, 2.0), (Rules.VehicleBarrierForce, Rules.VehicleBarrierForceHeight, Rules.RampColumnFactor));
    }

    /// <summary>
    /// Impacto em pilar adjacente a via (6.6.1, Tabela 14): as forças caem linearmente até zero a 10 m. À mão, pilar
    /// sem proteção a 4 m: 200 × (1 − 4/10) = 120 kN e 100 × 0,6 = 60 kN.
    /// </summary>
    [Fact]
    public void ColumnImpactDecaysWithDistance()
    {
        var near = Rules.ColumnImpact("sem-protecao", 0);
        Assert.Equal((200.0, 100.0, 1.0), (near.Fx, near.Fy, near.Height));
        var mid = Rules.ColumnImpact("sem-protecao", 4);
        Assert.Equal(120.0, mid.Fx, 12);
        Assert.Equal(60.0, mid.Fy, 12);
        Assert.Equal((0.0, 0.0), (Rules.ColumnImpact("guia-ate-15", 12).Fx, Rules.ColumnImpact("guia-ate-15", 12).Fy));
        Assert.Equal(100.0, Rules.ColumnImpact("guia-15-a-50", 0).Fx);
        Assert.Throws<ArgumentException>(() => Rules.ColumnImpact("outro", 1));
    }

    /// <summary>
    /// Empilhadeiras (6.6.2, Tabela 15). À mão, classe E3: carga por eixo 63 kN; com rodas pneumáticas,
    /// 1,4 × 63 = 88,2 kN; força horizontal 0,3 × 63 = 18,9 kN (sem o impacto).
    /// </summary>
    [Fact]
    public void Forklifts()
    {
        Assert.Equal(new[] { "E1", "E2", "E3", "E4", "E5", "E6" }, Rules.ForkliftClasses.Select(c => c.Id));
        var e3 = Rules.ForkliftClasses.Single(c => c.Id == "E3");
        Assert.Equal((44.0, 25.0, 63.0), (e3.Tare, e3.LiftLoad, e3.AxleLoad));
        Assert.Equal(88.2, Rules.ForkliftDynamicFactor(pneumaticTires: true) * e3.AxleLoad, 12);
        Assert.Equal(2.0, Rules.ForkliftDynamicFactor(pneumaticTires: false));
        Assert.Equal(18.9, Rules.ForkliftHorizontalForce(e3), 12);
        Assert.Equal(0.5, Rules.ForkliftClearZone);
        Assert.True(Rules.ForkliftClasses.Zip(Rules.ForkliftClasses.Skip(1)).All(p => p.First.AxleLoad < p.Second.AxleLoad));
    }

    /// <summary>
    /// Helipontos (6.7, Tabela 16). À mão, helicóptero de 45 kN: categoria 2 (d = 2,5 m); cada roda com
    /// 0,75 × 45 = 33,75 kN na área de pouso e 0,5 × 45 = 22,5 kN no taxiamento; força horizontal 0,5 × 45 = 22,5 kN.
    /// </summary>
    [Fact]
    public void Helipads()
    {
        Assert.Equal("1", Rules.HelicopterCategoryFor(15).Id);
        var category = Rules.HelicopterCategoryFor(45);
        Assert.Equal(("2", 2.5), (category.Id, category.WheelDistance));
        Assert.Equal("5", Rules.HelicopterCategoryFor(270).Id);
        Assert.Throws<ArgumentOutOfRangeException>(() => Rules.HelicopterCategoryFor(300));

        var landing = Rules.HelipadWheels(45);
        Assert.Equal((2, 33.75, 2.5, 0.20), (landing.Wheels, landing.WheelLoad, landing.Track, landing.Patch));
        Assert.Equal(22.5, Rules.HelipadWheels(45, taxiing: true).WheelLoad, 12);
        Assert.Equal(22.5, Rules.HelipadHorizontalForce(45), 12);
        Assert.Equal((3.0, 1.0), (Rules.HelipadDistributedLoad, Rules.HelipadDistributedWithWheels));
        Assert.Equal((1.25, 2.5), (Rules.HelipadNetLoad(publicUse: false), Rules.HelipadNetLoad(publicUse: true)));
    }

    /// <summary>
    /// Pisos industriais e porta-paletes (6.10, Tabelas 17 e 18). À mão: depósito com 6 m de estoque,
    /// 20 + 2 × (6 − 3) = 26 kN/m²; centro de distribuição com 12 m, vale o mínimo de 10 m,
    /// 20 + 3 × (10 − 3) = 41 kN/m², e exige estudo específico.
    /// </summary>
    [Fact]
    public void IndustrialFloorsAndPalletRacks()
    {
        var logistics = Rules.IndustrialFloors.Single(f => f.Id == "logistica");
        Assert.Equal((40.0, 30.0, 0.10, 0.15), (logistics.Distributed, logistics.Concentrated, logistics.PatchX, logistics.PatchY));
        Assert.Equal("Tabela 17", logistics.Source.Table);

        Assert.Equal(20.0, Rules.PalletRackLoad("salao-de-vendas", 2).Distributed);
        Assert.Equal(26.0, Rules.PalletRackLoad("depositos", 6).Distributed, 12);
        var tall = Rules.PalletRackLoad("centros-de-distribuicao", 12);
        Assert.Equal(41.0, tall.Distributed, 12);
        Assert.True(tall.StudyRequired);
        Assert.False(Rules.PalletRackLoad("centros-de-distribuicao", 10).StudyRequired);
        Assert.Throws<ArgumentException>(() => Rules.PalletRackLoad("garagem", 3));
    }

    /// <summary>Guarda-corpos (6.3, Tabela 12): forças a 1,1 m do piso; 5,0 kN/m para eventos extremos; 15 kN por ancoragem.</summary>
    [Fact]
    public void BarrierForces()
    {
        Assert.Equal(10, Rules.BarrierForces.Count);
        Assert.Equal(Rules.BarrierForces.Count, Rules.BarrierForces.Select(b => b.Id).Distinct().Count());
        Assert.All(Rules.BarrierForces, b => Assert.Equal("Tabela 12", b.Source.Table));
        Assert.Equal(0.4, Rules.BarrierForces.Single(b => b.Id == "inspecao-manutencao").Force);
        Assert.Equal(3.0, Rules.BarrierForces.Single(b => b.Id == "multidoes").Force);
        Assert.True(Rules.BarrierForces.Single(b => b.Id == "multidoes").ExtremeEventsApply);
        Assert.False(Rules.BarrierForces.Single(b => b.Id == "areas-privativas").ExtremeEventsApply);
        Assert.Equal((1.1, 5.0, 15.0), (Rules.BarrierForceHeight, Rules.ExtremeEventBarrierForce, Rules.AnchorDesignForce));
    }
}
