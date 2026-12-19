using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Connections.Analysis;
using Reacao.Core.Model;
using Reacao.Solver;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Rigidez das ligações de volta ao modelo (8.3): a mola entra na ponta da barra apoiada e a reanálise dá o momento da
/// viga com ligações elásticas.
/// </summary>
public class ConnectionSpringsTests
{
    private const double L = 6, Q = 10, Iy = 1e-4;

    private static StructuralModel Model(bool beamFromColumn = true, SectionAxis? axis = null)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var section = new Section("V", 0.006, Iy, 1e-5, 1e-7) { AxisOnLocalY = axis };
        var n1 = model.AddNode(1, 0, 0, 3);
        var n2 = model.AddNode(2, L, 0, 3);
        var n3 = model.AddNode(3, 0, 0, 0);
        var n4 = model.AddNode(4, L, 0, 0);
        model.AddMember(new Member(1, n3, n1, section, steel));
        model.AddMember(new Member(2, n4, n2, section, steel));
        var beam = model.AddMember(beamFromColumn ? new Member(3, n1, n2, section, steel) : new Member(3, n2, n1, section, steel));
        foreach (var n in new[] { n1, n2, n3, n4 })
        {
            model.AddSupport(Support.Fixed(n));
        }

        model.AddLoadCase(new LoadCase("G").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -Q)));
        var plate = new ConnectionPlate(0.016, 0.200, 0.300, "ASTM A36");
        var bolts = new BoltGroup(0.019, "ASTM F3125 A325", 4, 2, 0.070, 0.100, 0.040, 0.040);
        var weld = new FilletWeld(0.008, 0.300, 485_000);
        model.Connections = new SteelConnection[]
        {
            new EndPlateConnection(1, 1, 1, 3, SupportFace.ColumnFlange, plate, bolts, weld, weld),
            new EndPlateConnection(2, 2, 2, 3, SupportFace.ColumnFlange, plate, bolts, weld, weld),
        };
        return model;
    }

    /// <summary>
    /// Viga biengastada nos nós por molas k nas duas pontas, carga q uniforme. Pelas equações de inclinação-deflexão
    /// (Martha, Análise de Estruturas, 2ª ed., cap. 4, com a ligação elástica M = k·θ_rel da mesma seção), com giros
    /// das pontas θ e −θ em relação aos nós: M = qL²/12 − 2EIθ/L e θ = M/k, então M = (qL²/12)/(1 + 2EI/(kL)).
    /// Com k = 2EI/L, M = qL²/24, meio do engaste perfeito; com a barra no sentido inverso o resultado é o mesmo.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Mola_da_ligacao_reduz_o_momento_de_engaste(bool beamFromColumn)
    {
        var model = Model(beamFromColumn);
        var e = model.GetMember(3).Material.ElasticModulus;
        var k = 2 * e * Iy / L;

        var applied = ConnectionSprings.Apply(model, _ => k);

        var beam = applied.Model.GetMember(3);
        Assert.Equal(k, beam.ConnectionAtStart.My);
        Assert.Equal(k, beam.ConnectionAtEnd.My);
        Assert.Equal(double.PositiveInfinity, beam.ConnectionAtStart.Mz);
        Assert.Equal(double.PositiveInfinity, model.GetMember(3).ConnectionAtStart.My);
        Assert.Equal(2, applied.Notes.Count);
        Assert.Contains("semirrígida", applied.Notes[0]);

        var r = LinearStaticAnalysis.Run(applied.Model, applied.Model.LoadCases[0]);
        var end = r.MemberEnd(3);
        var expected = Q * L * L / 24;
        Assert.Equal(expected, Math.Abs(end.MyI), 6);
        Assert.Equal(expected, Math.Abs(end.MyJ), 6);

        var rigid = LinearStaticAnalysis.Run(model, model.LoadCases[0]).MemberEnd(3);
        Assert.Equal(Q * L * L / 12, Math.Abs(rigid.MyI), 6);
    }

    /// <summary>Perfil deitado: o eixo forte fica em torno de z local, e a mola vai para Mz.</summary>
    [Fact]
    public void Perfil_deitado_recebe_a_mola_em_Mz()
    {
        var beam = ConnectionSprings.Apply(Model(axis: SectionAxis.Y), _ => 500).Model.GetMember(3);
        Assert.Equal(500, beam.ConnectionAtStart.Mz);
        Assert.Equal(double.PositiveInfinity, beam.ConnectionAtStart.My);
    }

    /// <summary>Sem rigidez calculada, a ponta fica como estava e a nota diz por quê.</summary>
    [Fact]
    public void Sem_rigidez_a_ponta_nao_muda()
    {
        var applied = ConnectionSprings.Apply(Model(), c => c.Id == 1 ? null : 800);
        var beam = applied.Model.GetMember(3);
        Assert.Equal(double.PositiveInfinity, beam.ConnectionAtStart.My);
        Assert.Equal(800, beam.ConnectionAtEnd.My);
        Assert.Contains("sem rigidez", applied.Notes[0]);
    }
}
