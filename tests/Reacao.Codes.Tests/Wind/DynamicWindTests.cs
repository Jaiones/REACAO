using Reacao.Core.Model;
using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Vento dinâmico, Seção 9 da ABNT NBR 6123:2023 (p. 61–65): velocidade de projeto (9.2), Tabelas 31 e 32, campo de
/// aplicação (9.1), modelos contínuo (9.3.2) e discreto (9.4.3), combinação dos modos (9.4.4) e transversal (9.5).
/// Valores esperados de conta à mão no comentário de cada teste.
/// </summary>
public class DynamicWindTests
{
    private static readonly DynamicWind Wind = new(Nbr6123.Edition2023);

    /// <summary>9.2: V̄p = 0,69·40·1·1 = 27,6 m/s; q̄0 = 0,613·27,6² = 466,96 N/m² = 0,46696 kN/m².</summary>
    [Fact]
    public void DesignSpeedAndReferencePressure()
    {
        var vp = Wind.DesignSpeed(40, 1, 1);
        Assert.Equal(27.6, vp, 9);
        Assert.Equal(0.46696, Wind.ReferencePressure(vp), 5);
    }

    /// <summary>
    /// Tabela 31: concreto aporticado h = 50 m → T1 = 0,05 + 0,015·50 = 0,80 s, γ = 1,2, ζ = 0,020; aço soldado
    /// h = 100 m → T1 = 0,29·√100 − 0,4 = 2,5 s. Tabela 32: categoria III → p = 0,185, bm = 0,86.
    /// </summary>
    [Fact]
    public void TablesThirtyOneAndThirtyTwo()
    {
        var concrete = Wind.BuildingTypes.Single(t => t.Id == "concreto-aporticado");
        Assert.Equal(0.80, concrete.Period!(50), 9);
        Assert.Equal(1.2, concrete.Gamma);
        Assert.Equal(0.020, concrete.Zeta);
        Assert.Equal(2.5, Wind.BuildingTypes.Single(t => t.Id == "edificio-aco-soldado").Period!(100), 9);
        Assert.Null(Wind.BuildingTypes.Single(t => t.Id == "madeira").Period);
        Assert.Equal((0.185, 0.86), Wind.Roughness(TerrainCategory.III));
    }

    /// <summary>9.1: T1 = 2,5 s pede o dinâmico; T1 = 0,8 s não; f1 &lt; 0,2 Hz ou altura &gt; 200 m ficam fora.</summary>
    [Fact]
    public void ApplicationField()
    {
        Assert.True(Wind.IsRequired(100, 0.4));
        Assert.False(Wind.IsRequired(50, 1.25));
        Assert.Throws<ArgumentOutOfRangeException>(() => Wind.IsRequired(100, 0.15));
        Assert.Throws<ArgumentOutOfRangeException>(() => Wind.IsRequired(210, 0.4));
    }

    /// <summary>
    /// 9.4.3, duas coordenadas (z = 10 e 20 m, A = 30 m², m = 1, Ca = 1,3, x = 0,5 e 1), categoria II (p = 0,15,
    /// bm = 1), q̄0 = 1, ξ = 1,5: X̄1 = 1,3·30 = 39; X̄2 = 39·2^0,3 = 48,0146; Σβx = 39·(0,5 + 2^0,15) = 62,7732;
    /// Σψx² = 1,25; FH = 62,7732/1,25·1,5 = 75,3279; X̂1 = 37,6639; X̂2 = 75,3279; Y = X/3.
    /// </summary>
    [Fact]
    public void DiscreteModelByHand()
    {
        var nodes = new[] { new DynamicWindNode(10, 30, 1, 1.3, 0.5), new DynamicWindNode(20, 30, 1, 1.3, 1) };
        var f = Wind.Discrete(nodes, 1, TerrainCategory.II, 1.5);
        Assert.Equal(39, f.Mean[0], 6);
        Assert.Equal(48.0146, f.Mean[1], 4);
        Assert.Equal(37.6639, f.Fluctuating[0], 4);
        Assert.Equal(75.3279, f.Fluctuating[1], 4);
        Assert.Equal((48.0146 + 75.3279) / 3, f.Transverse[1], 3);
        Assert.Equal(new[] { 5.0 }, DynamicWind.Srss([3.0], [4.0]));
    }

    /// <summary>
    /// O modelo contínuo de 9.3.2 é o limite do discreto com massa e largura uniformes e forma x = (z/h)^γ: com 400
    /// coordenadas, a força de cada uma dividida pela área bate com q(z)·Ca a menos de 1 %. Edifício de 120 m,
    /// categoria IV, γ = 1,2, ξ = 1,8.
    /// </summary>
    [Fact]
    public void DiscreteMatchesContinuousForUniformBuilding()
    {
        const double h = 120, width = 30, ca = 1.3, gamma = 1.2, xi = 1.8, q0 = 0.5;
        const int n = 400;
        var dz = h / n;
        var nodes = Enumerable.Range(1, n).Select(i => (i - 0.5) * dz)
            .Select(z => new DynamicWindNode(z, width * dz, 1, ca, Math.Pow(z / h, gamma))).ToList();
        var f = Wind.Discrete(nodes, q0, TerrainCategory.IV, xi);
        foreach (var i in new[] { 40, 200, 399 })
        {
            var expected = Wind.ContinuousPressure(nodes[i].Z, h, q0, TerrainCategory.IV, gamma, xi) * ca;
            Assert.Equal(1, f.Total[i] / nodes[i].Area / expected, 2);
        }
    }

    [Fact]
    public void EditionWithoutDynamicDataIsRefused() =>
        Assert.Throws<NotSupportedException>(() => new DynamicWind(Nbr6123.Edition1988));

    /// <summary>
    /// Caso dinâmico pela análise modal (9.4.1 a 9.4.3): prédio de 20 × 20 m com duas cotas de massa (z = 15 e 30 m,
    /// quatro nós de 50 t em cada, nós da base sem massa), forma do 1º modo em X −0,5 e −1 (o sinal vira para o topo
    /// andar com o vento), Ca = 1,3, V0 = 40 m/s, S1 = S3 = 1, categoria II (p = 0,15, bm = 1), ζ = 1 %, f1 = 0,25 Hz.
    /// Na mão: V̄p = 27,6 m/s, q̄0 = 0,46696 kN/m²; A1 = 20·30/2 = 300 m², A2 = 20·15/2 = 150 m²; ℓ1/h = (450/30)/30 = 0,5;
    /// X̄1 = q̄0·1,3·300·1,5^0,3 = 205,670 kN; X̄2 = q̄0·1,3·150·3^0,3 = 126,605 kN; Σβx = 1,3·(300·1,5^0,15·0,5 +
    /// 150·3^0,15) = 437,162; Σψx² = 200·0,25 + 200·1 = 250; X̂1 = q̄0·437,162/250·ξ·200·0,5 = 81,655·ξ kN;
    /// X̂2 = 163,309·ξ kN; cada nó leva 1/4 da cota.
    /// </summary>
    /// <summary>
    /// 2º modo no mesmo prédio (9.4.3 e 9.4.4): forma +1 em z = 15 e −1 no topo (o sinal vira: topo +1), f2 = 1 Hz.
    /// Na mão: médias iguais às do 1º modo; Σβx = 1,3·(−300·1,5^0,15 + 150·3^0,15) = −184,52; Σψx² = 400;
    /// FH = q̄0·(−184,52/400)·ξ2 = −0,21541·ξ2; X̂1 = FH·200·(−1) = 43,082·ξ2 e X̂2 = −43,082·ξ2, com ξ2 = ξ2*·C2
    /// (ξ2* pela Figura 21 em V̄p/(f2·L) = 27,6/1800, C2 pela Figura 25 com h = 30 m).
    /// </summary>
    [Fact]
    public void Segundo_modo_confere_a_mao()
    {
        var m = new StructuralModel();
        var id = 0;
        var masses = new Dictionary<int, double>();
        var shape = new Dictionary<int, double>();
        foreach (var (z, x) in new[] { (0.0, 0.0), (15.0, 1.0), (30.0, -1.0) })
            foreach (var (px, py) in new[] { (0.0, 0.0), (20.0, 0.0), (20.0, 20.0), (0.0, 20.0) })
            {
                m.AddNode(++id, px, py, z);
                masses[id] = z > 0 ? 50 : 0;
                shape[id] = x;
            }
        var c = Wind.AlongWindCase(m, 0, masses, shape, 1.0, 40, 1, 1, TerrainCategory.II, 0.01, 1.3, mode: 2);
        var reduced = 27.6 / 1800;
        var xi2 = Wind.DynamicFactor(TerrainCategory.II, 0.01, 30, reduced, 0.5) * Wind.SecondModeCorrection(30, reduced);
        Assert.Equal(xi2, c.Xi, 9);
        Assert.Equal(205.670, c.Levels[0].Mean, 3);
        Assert.Equal(43.082 * xi2, c.Levels[0].Fluctuating, 2);
        Assert.Equal(-43.082 * xi2, c.Levels[1].Fluctuating, 2);
        Assert.Contains("2º modo", c.Case.Name);
        Assert.Contains(c.Warnings, w => w.Contains("9.4.4"));
        // 9.4.4: os efeitos dos dois modos se combinam pela raiz da soma dos quadrados.
        Assert.Equal([5.0, 13.0], DynamicWind.Srss([3.0, 5.0], [4.0, 12.0]));
    }

    [Fact]
    public void Caso_dinamico_pela_forma_modal_confere_a_mao()
    {
        var m = new StructuralModel();
        var id = 0;
        var masses = new Dictionary<int, double>();
        var shape = new Dictionary<int, double>();
        foreach (var (z, x) in new[] { (0.0, 0.0), (15.0, -0.5), (30.0, -1.0) })
            foreach (var (px, py) in new[] { (0.0, 0.0), (20.0, 0.0), (20.0, 20.0), (0.0, 20.0) })
            {
                m.AddNode(++id, px, py, z);
                masses[id] = z > 0 ? 50 : 0;
                shape[id] = x;
            }
        var c = Wind.AlongWindCase(m, 0, masses, shape, 0.25, 40, 1, 1, TerrainCategory.II, 0.01, 1.3);
        var xi = Wind.DynamicFactor(TerrainCategory.II, 0.01, 30, 27.6 / (0.25 * 1800), 0.5);
        Assert.Equal(xi, c.Xi, 9);
        Assert.Equal(0.46696, c.ReferencePressure, 5);
        Assert.Equal([300.0, 150.0], c.Levels.Select(l => l.Area));
        Assert.Equal(205.670, c.Levels[0].Mean, 3);
        Assert.Equal(126.605, c.Levels[1].Mean, 3);
        Assert.Equal(81.655 * xi, c.Levels[0].Fluctuating, 2);
        Assert.Equal(163.309 * xi, c.Levels[1].Fluctuating, 2);
        var top = c.Case.NodalLoads.Where(l => l.Node.Z == 30).ToList();
        Assert.Equal(4, top.Count);
        Assert.All(top, l => Assert.Equal((126.605 + 163.309 * xi) / 4, l.Fx, 2));
        Assert.All(c.Case.NodalLoads, l => Assert.Equal(0, l.Fy));
        Assert.DoesNotContain(c.Case.NodalLoads, l => l.Node.Z == 0);
        // Vento a 90°: a face batida passa a ter a largura em X (20 m, igual aqui) e a força vai em +Y.
        Assert.All(Wind.AlongWindCase(m, 90, masses, shape, 0.25, 40, 1, 1, TerrainCategory.II, 0.01, 1.3).Case.NodalLoads, l => Assert.True(l.Fy > 0 && l.Fx == 0));
    }

    /// <summary>
    /// Com a análise modal do Motor: pilar em balanço de 30 m com 20 t a cada 3 m (massa só concentrada). A forma do
    /// 1º modo em X e as mesmas massas entram no caso; a soma das forças nodais é a soma das cotas e cresce com a altura.
    /// </summary>
    [Fact]
    public void Caso_dinamico_com_os_modos_do_motor()
    {
        var m = new StructuralModel();
        var steel = new Material("aço", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85);
        var section = new Section("pilar", 0.1, 8e-3, 8e-3, 1.6e-2);
        var nodes = Enumerable.Range(0, 11).Select(k => m.AddNode(k + 1, 0, 0, 3.0 * k)).ToList();
        for (var k = 0; k < 10; k++) m.AddMember(new Member(k + 1, nodes[k], nodes[k + 1], section, steel));
        m.AddSupport(Support.Fixed(nodes[0]));
        var masses = nodes.Skip(1).Select(n => new Reacao.Solver.NodalMass(n, 20)).ToList();
        var modal = Reacao.Solver.ModalAnalysis.Run(m, 2, new Reacao.Solver.ModalOptions { MaterialMass = false, NodalMasses = masses });
        var mode = modal.Modes.First(md => md.MassRatio[0] > 0.5);
        var c = Wind.AlongWindCase(m, 0, masses.ToDictionary(x => x.Node.Id, x => x.Mass), mode.Shape.ToDictionary(kv => kv.Key, kv => kv.Value.Ux),
            mode.Frequency, 40, 1, 1, TerrainCategory.III, 0.01, 1.2, width: 10);
        Assert.InRange(mode.Frequency, 0.2, 0.6);
        Assert.Equal(10, c.Levels.Count);
        Assert.Equal(c.Levels.Sum(l => l.Mean + l.Fluctuating), c.Case.NodalLoads.Sum(l => l.Fx), 6);
        Assert.True(c.Case.NodalLoads.Single(l => l.Node.Z == 30).Fx > c.Case.NodalLoads.Single(l => l.Node.Z == 3).Fx);
    }
}
