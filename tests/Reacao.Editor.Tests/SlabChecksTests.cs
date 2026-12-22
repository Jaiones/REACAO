using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Lajes na tela da NBR 6118 (Interface B). As contas são do Reacao.Codes; aqui se confere que os esforços do cálculo
// chegam certos: a laje apoiada em dois lados opostos trabalha como viga de 1 m, M = q·L²/8 no meio do vão (Martha,
// Análise de Estruturas, 2. ed., 2017, cap. 3; Timoshenko e Woinowsky-Krieger, Theory of Plates and Shells, 2. ed., 1959,
// cap. 1, flexão cilíndrica), e a punção recebe o normal do pilar que sustenta a laje.
public sealed class SlabChecksTests
{
    private const double E = 26_838_405, Q = 10, H = 0.16;

    private static readonly Material C30 = new("C30", E, 25, E / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };

    private static (StructuralModel Model, LoadCase Case) Slab(double lx, double ly)
    {
        var m = new StructuralModel();
        var outline = new[] { new Vector3(0, 0, 0), new Vector3(lx, 0, 0), new Vector3(lx, ly, 0), new Vector3(0, ly, 0) };
        m.SetPlate(new Plate(1, outline, H, C30, 0.5) { Name = "L1", LocalAxisX = new Vector3(1, 0, 0) });
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -Q));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        return (m, q);
    }

    private static ResultSet Run(StructuralModel m) => AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);

    [Fact]
    public void One_way_slab_gets_q_l2_over_8_and_the_steel_of_a_1_m_strip()
    {
        const double L = 4, B = 2;
        var (m, _) = Slab(L, B);
        var id = 1;
        for (var y = 0.0; y <= B + 1e-9; y += 0.5)
        {
            foreach (var x in new[] { 0.0, L })
            {
                var n = m.AddNode(id++, x, y, 0);
                m.AddSupport(new Support(n, [x == 0, true, true, false, false, false]));
            }
        }

        // O cálculo recusa modelo sem barras: um pendural fino, articulado, sob o nó 1 (rigidez desprezível na laje).
        var post = m.AddNode(100, 0, 0, -1);
        m.AddSupport(new Support(post, [true, true, true, false, false, false]));
        m.AddMember(new Member(100, post, m.GetNode(1), new Section("fio", 1e-4, 1e-10, 1e-10, 1e-10), C30));

        var set = Run(m);
        var row = Assert.Single(SlabChecks.Flexure(m, set));
        Assert.True(row.Ok, row.Error);
        // Centro do elemento mais perto do meio do vão: x = 1,75 m, M = q·x·(L − x)/2 = 19,7 kN·m/m (qL²/8 = 20).
        Assert.InRange(row.MdBottomX, 19.0, 21.0);
        Assert.True(Math.Abs(row.MdTopX) < 0.05 * row.MdBottomX);
        var cover = ConcreteCriteria.Default.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        Assert.Equal(H - cover - 0.005, row.D, 6);
        var concrete = new ConcreteDesignParameters(30);
        Assert.Equal(Math.Max(WoodArmer.SteelPerMeter(row.MdBottomX, H, row.D, concrete), row.AsMinBottom), row.AsBottomX, 9);
        Assert.Equal(SlabMinimumSteel.PerMeter(SlabSteelPosition.PositiveTwoWay, H, row.D, concrete), row.AsMinBottom, 9);
    }

    [Fact]
    public void Column_under_a_flat_slab_gets_punching_with_its_axial_force()
    {
        const double L = 4;
        var (m, _) = Slab(L, L);
        var id = 1;
        foreach (var (x, y) in new[] { (0.0, 0.0), (L, 0.0), (L, L), (0.0, L) })
            m.AddSupport(new Support(m.AddNode(id++, x, y, 0), [true, true, true, false, false, false]));
        var top = m.AddNode(10, L / 2, L / 2, 0);
        var bottom = m.AddNode(11, L / 2, L / 2, -3);
        m.AddSupport(new Support(bottom, [true, true, true, true, true, true]));
        const double c = 0.3;
        var section = new Section("30x30", c * c, Math.Pow(c, 4) / 12, Math.Pow(c, 4) / 12, 0.141 * Math.Pow(c, 4))
        {
            Bounds = new SectionBounds(-c / 2, c / 2, -c / 2, c / 2),
        };
        m.AddMember(new Member(1, bottom, top, section, C30) { Design = new MemberDesign { Role = MemberRole.Column } });

        var set = Run(m);
        var row = Assert.Single(SlabChecks.PunchingChecks(m, set));
        Assert.Equal(1, row.Column);
        Assert.Equal(PunchingPosition.Interior, row.Position);
        var n = new ResultDesignForces(set).ForcesAt(1, "ELU", 3)!;
        Assert.Equal(Math.Abs(n.N), row.Fsd, 6);
        Assert.InRange(row.Fsd, 0.2 * Q * L * L, Q * L * L); // o pilar central leva parte dos 160 kN
        Assert.True(row.Result.TauSdC > 0 && row.Result.TauRd1 > 0);
        Assert.Equal(Math.Max(row.Result.TauSdC / row.Result.TauRd2, row.Result.TauSdC1 / row.Result.TauRd1), row.Utilization, 9);
    }
}
