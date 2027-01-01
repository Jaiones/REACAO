using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Laje de 4 × 1 m, h = 10 cm, C25, presa pelos cantos de x = 0 e puxada nos de x = 4. fctd = 0,7·0,3·25^(2/3)/1,4 = 1,28 MPa
// (NBR 6118:2023, 8.2.5): a seção fissura com 128 kN/m. Com 200 kN em cada canto a média é 400 kN/m; com 10 kN, 20 kN/m.
public sealed class PulledSlabTests
{
    [Theory]
    [InlineData(200, true)]
    [InlineData(10, false)]
    public void Slab_pulled_in_its_plane_beyond_fctd_warns(double force, bool warns)
    {
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 3), new(4, 0, 3), new(4, 1, 3), new(0, 1, 3)], 0.10, Concrete.FromFck(25).ToCoreMaterial(), 0.25));
        var lc = new LoadCase("tração");
        foreach (var (id, x, y) in new[] { (1, 0.0, 0.0), (2, 0.0, 1.0), (3, 4.0, 0.0), (4, 4.0, 1.0) })
        {
            var n = m.AddNode(id, x, y, 3);
            m.AddSupport(new Support(n, [x == 0, true, true, false, false, false]));
            if (x > 0)
                lc.Add(new NodalLoad(n, Fx: force));
        }

        m.AddLoadCase(lc);
        m.AddCombination("ELU", (lc, 1.0));
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        Assert.Contains(set.States, s => s.Name == "ELU" && s.State is not null);
        Assert.Equal(warns, set.Messages.Any(x => x.Code == "LAJE_TRACIONADA_NO_PLANO" && x.Entities.Contains(new EntityRef(EntityKind.Plate, 1))));
    }

    // A mesma laje, com a carga q (kN/m²) para baixo: o que a tração no plano pede nas barras e tira da cortante resistente.
    private static (StructuralModel Model, ResultSet Set) Pulled(double force, double q, SlabSystem? system = null)
    {
        var m = new StructuralModel();
        var h = system?.TotalHeight ?? 0.10;
        m.SetPlate(new Plate(1, [new(0, 0, 3), new(4, 0, 3), new(4, 1, 3), new(0, 1, 3)], h, Concrete.FromFck(25).ToCoreMaterial(), 0.25) { System = system });
        var lc = new LoadCase("carga");
        lc.Add(new PlatePressure(1, -q));
        foreach (var (id, x, y) in new[] { (1, 0.0, 0.0), (2, 0.0, 1.0), (3, 4.0, 0.0), (4, 4.0, 1.0) })
        {
            var n = m.AddNode(id, x, y, 3);
            m.AddSupport(new Support(n, [x == 0, true, true, false, false, false]));
            if (x > 0 && force > 0)
                lc.Add(new NodalLoad(n, Fx: force));
        }

        m.AddLoadCase(lc);
        m.AddCombination("ELU", (lc, 1.0));
        return (m, AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Tirante de 100 kN/m quase sem flexão: as duas faces juntas levam N/fyd = 2,3 cm²/m (equilíbrio), metade em cada uma; antes
    /// as barras não mudavam com a tração. Com flexão junto, a de baixo cresce.
    /// </summary>
    [Fact]
    public void Tension_in_the_plane_adds_steel_on_both_faces()
    {
        SlabFlexureRow Row(double force, double q) => Pulled(force, q) is var (m, set) ? Assert.Single(SlabChecks.Flexure(m, set)) : default!;
        const double half = 100 / 434_783.0 / 2;
        var tie = Row(50, 0.01);
        Assert.Null(tie.Error);
        Assert.True(tie.AsBottomX >= half && tie.AsTopX >= half, $"{tie.AsBottomX * 1e4:0.00} e {tie.AsTopX * 1e4:0.00} cm²/m");
        var (bent, both) = (Row(0, 3), Row(50, 3));
        Assert.True(both.AsBottomX > bent.AsBottomX + 100 / 434_783.0 / 2, $"{bent.AsBottomX * 1e4:0.00} e {both.AsBottomX * 1e4:0.00} cm²/m");
    }

    /// <summary>Nervurada em duas direções puxada: as barras de cada nervura levam a tração do entre-eixo, N·s/fyd, e a cortante resistente cai.</summary>
    [Fact]
    public void Tension_in_the_plane_reaches_the_ribs()
    {
        var system = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.5, RibWidth = 0.10, TotalHeight = 0.25, Topping = 0.05 };
        RibbedSlabRow Row(double force) => Pulled(force, 3, system) is var (m, set) ? Assert.Single(SlabChecks.Ribbed(m, set)) : default!;
        var (free, pulled) = (Row(0), Row(50));
        Assert.Null(pulled.Error);
        Assert.True(pulled.AsPositive > free.AsPositive + 100 * 0.5 / 434_783.0 / 2, $"{free.AsPositive * 1e4:0.00} e {pulled.AsPositive * 1e4:0.00} cm²");
        Assert.Equal(free.Vd, pulled.Vd, 0.02 * free.Vd);
        // VRd1 com a mesma armadura, menos 0,15·(N·s/Ac)·bw·d (19.4.1).
        var ac = 0.5 * 0.05 + 0.10 * 0.20;
        var vrd = SlabShear.VRd1(0.10, pulled.D, pulled.AsPositive, new ConcreteDesignParameters(25));
        Assert.True(pulled.ShearUtilization >= (pulled.Vd + 0.5 * 0.15 * 100 * 0.5 / ac * 0.10 * pulled.D) / vrd, $"{pulled.ShearUtilization:0.000}");
    }
}
